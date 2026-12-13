"""Scene discovery (STAC) and loading onto a common grid.

All network access for imagery lives here. Both periods are loaded onto the
SAME GeoBox so that pixel (i, j) is the same ground location in the baseline
and comparison composites.

Default catalogue: Microsoft Planetary Computer (Sentinel-2 L2A COGs, free,
URL signing without credentials). Copernicus Data Space Ecosystem exposes the
same collection through STAC but needs credentials for asset download; it can
be selected with FG_STAC_PROVIDER=cdse once credentials are configured
server-side.
"""

from __future__ import annotations

import datetime as dt
import logging
from dataclasses import dataclass, field

import numpy as np
import planetary_computer as pc
from odc.geo.geobox import GeoBox
from odc.geo.geom import BoundingBox
from pystac_client import Client

from . import radiometry as rm

LOG = logging.getLogger(__name__)

PC_STAC = "https://planetarycomputer.microsoft.com/api/stac/v1"
COLLECTION = "sentinel-2-l2a"
BANDS = ("B02", "B03", "B04", "B08", "B11", "B12", "SCL")
MAX_PIXELS = 25_000_000

BBox = tuple[float, float, float, float]


def utm_epsg(bbox: BBox) -> str:
    west, south, east, north = bbox
    lon, lat = (west + east) / 2, (south + north) / 2
    zone = int((lon + 180) // 6) + 1
    return f"EPSG:{(32600 if lat >= 0 else 32700) + zone}"


def validate_bbox(bbox: BBox) -> None:
    w, s, e, n = bbox
    if not (-180 <= w < e <= 180 and -90 <= s < n <= 90):
        raise ValueError(f"Invalid bbox {bbox}")


def build_geobox(bbox: BBox, resolution: float = 10.0) -> GeoBox:
    validate_bbox(bbox)
    crs = utm_epsg(bbox)
    gb = GeoBox.from_bbox(BoundingBox(*bbox, crs="EPSG:4326").to_crs(crs), resolution=resolution, tight=True)
    if gb.shape.x * gb.shape.y > MAX_PIXELS:
        raise ValueError(f"Tile too large: {gb.shape.x}x{gb.shape.y} px. Use smaller tiles.")
    return gb


@dataclass
class SceneInfo:
    id: str
    datetime: str
    cloud_cover: float | None
    tile: str | None
    processing_baseline: str | None
    footprint: dict
    assets: dict[str, str]
    collection: str = COLLECTION
    provider: str = "planetary-computer"


def search_scenes(bbox: BBox, start: str, end: str, max_cloud: float = 80.0, limit: int = 200, max_scenes: int | None = 12) -> list:
    """Return pystac Items for Sentinel-2 L2A intersecting bbox in [start, end].

    max_scenes keeps only the least-cloudy N acquisitions (download time is the
    dominant cost; 8-12 good scenes give a stable median in Pahang).
    """
    client = Client.open(PC_STAC, modifier=pc.sign_inplace)
    search = client.search(
        collections=[COLLECTION],
        bbox=list(bbox),
        datetime=f"{start}/{end}",
        query={"eo:cloud_cover": {"lt": max_cloud}},
        max_items=limit,
    )
    items = list(search.items())
    if max_scenes and len(items) > max_scenes:
        items.sort(key=lambda it: it.properties.get("eo:cloud_cover", 100.0))
        items = items[:max_scenes]
    items.sort(key=lambda it: it.datetime)
    LOG.info("STAC: %d scenes %s..%s (cloud<%s)", len(items), start, end, max_cloud)
    return items


def scene_info(item) -> SceneInfo:
    p = item.properties
    return SceneInfo(
        id=item.id,
        datetime=item.datetime.isoformat() if item.datetime else p.get("datetime"),
        cloud_cover=p.get("eo:cloud_cover"),
        tile=p.get("s2:mgrs_tile"),
        processing_baseline=p.get("s2:processing_baseline"),
        footprint=item.geometry,
        assets={k: v.href.split("?")[0] for k, v in item.assets.items() if k in BANDS},
    )


@dataclass
class Composite:
    """Median composite of one period on a fixed grid."""

    geobox: GeoBox
    bands: dict[str, np.ndarray]  # reflectance medians: B02,B03,B04,B08,B11,B12
    ndvi: np.ndarray
    nbr: np.ndarray
    ndmi: np.ndarray
    ndvi_noise: np.ndarray
    observations: np.ndarray
    scenes: list[SceneInfo] = field(default_factory=list)
    dates: list[str] = field(default_factory=list)

    @property
    def valid_fraction(self) -> float:
        return float(np.mean(self.observations > 0))


def build_composite(items: list, geobox: GeoBox, cloud_buffer_px: int = 2, extra_mask=None) -> Composite:
    """Load items onto geobox, mask per-pixel quality, and median-composite.

    extra_mask: optional callable(rgbnir: dict[str, ndarray]) -> bool ndarray of
    *invalid* pixels (e.g. OmniCloudMask), applied in addition to SCL.
    """
    import odc.stac

    if not items:
        raise ValueError("No scenes for composite")
    ds = odc.stac.load(
        items,
        bands=list(BANDS),
        geobox=geobox,
        groupby="solar_day",
        resampling={"SCL": "nearest", "*": "bilinear"},
        dtype="uint16",
        nodata=0,
        fail_on_error=False,
    )
    # Map solar-day groups back to a processing baseline (first item that day).
    baseline_by_day: dict[str, str | None] = {}
    for it in items:
        day = it.datetime.date().isoformat()
        baseline_by_day.setdefault(day, it.properties.get("s2:processing_baseline"))

    refl_names = [b for b in BANDS if b != "SCL"]
    stacks: dict[str, list[np.ndarray]] = {b: [] for b in refl_names}
    dates: list[str] = []
    for t in range(ds.sizes["time"]):
        day = np.datetime_as_string(ds.time.values[t], unit="D")
        apply_off = rm.needs_boa_offset(dt.date.fromisoformat(day), baseline_by_day.get(day))
        scl = ds["SCL"].values[t]
        invalid = ~rm.scl_valid_mask(scl)
        # Buffer around clouds/shadows: their edges are the main source of false loss.
        cloudish = np.isin(scl, (rm.SCL_CLOUD_SHADOW, rm.SCL_CLOUD_MEDIUM_PROB, rm.SCL_CLOUD_HIGH_PROB, rm.SCL_THIN_CIRRUS))
        invalid |= rm.dilate(cloudish, cloud_buffer_px)
        refl = {b: rm.to_reflectance(ds[b].values[t], apply_off) for b in refl_names}
        if extra_mask is not None:
            invalid |= extra_mask(refl)
        if invalid.all():
            continue
        for b in refl_names:
            r = refl[b]
            r[invalid] = np.nan
            stacks[b].append(r)
        dates.append(day)

    if not dates:
        raise ValueError("All observations masked (cloud/nodata)")
    arr = {b: np.stack(v) for b, v in stacks.items()}
    ndvi_stack = rm.ndvi(arr["B08"], arr["B04"])
    med = {b: rm.median_composite(v) for b, v in arr.items()}
    return Composite(
        geobox=geobox,
        bands=med,
        ndvi=rm.median_composite(ndvi_stack),
        nbr=rm.median_composite(rm.nbr(arr["B08"], arr["B12"])),
        ndmi=rm.median_composite(rm.ndmi(arr["B08"], arr["B11"])),
        ndvi_noise=rm.robust_noise(ndvi_stack),
        observations=rm.observation_count(ndvi_stack),
        scenes=[scene_info(i) for i in items],
        dates=dates,
    )
