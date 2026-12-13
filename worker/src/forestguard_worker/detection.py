"""Forest-cover loss detection between two composites on the same grid.

Method (interpretable baseline, per the architecture doc section 9):

1. Forest in baseline: NDVI_before >= forest_ndvi and NBR_before >= forest_nbr.
2. Loss: dNDVI <= -min_dndvi AND dNBR <= -min_dnbr AND NDVI_after < forest_ndvi,
   where d* = after - before. Canopy removal lowers NIR and raises SWIR, so NBR
   drops faster than NDVI; requiring both suppresses haze and phenology.
3. Significance: |dNDVI| must exceed k * combined temporal noise (MAD) where
   noise is available.
4. Both periods must have >= min_obs valid observations at the pixel.
5. Morphological opening, then a minimum mapping unit (MMU) in hectares.

Output polygons carry metrics and quality flags. `score` is a 0-1 change
strength indicator, NOT a probability of illegal logging.
"""

from __future__ import annotations

from dataclasses import asdict, dataclass

import numpy as np
from pyproj import Transformer
from rasterio import features
from scipy import ndimage
from shapely.geometry import mapping, shape
from shapely.ops import transform as shp_transform

from .stac import Composite

ALGORITHM = "fg-spectral-delta"
ALGORITHM_VERSION = "0.1.0"


@dataclass
class DetectionParams:
    forest_ndvi: float = 0.60
    forest_nbr: float = 0.35
    min_dndvi: float = 0.15
    min_dnbr: float = 0.20
    noise_k: float = 2.0
    min_obs: int = 1
    mmu_ha: float = 0.5
    opening_iterations: int = 1
    simplify_m: float = 5.0

    def to_dict(self) -> dict:
        return asdict(self)


@dataclass
class ChangePolygon:
    geometry: dict  # GeoJSON, EPSG:4326
    area_ha: float
    mean_dndvi: float
    mean_dnbr: float
    mean_ndvi_before: float
    mean_ndvi_after: float
    min_observations: int
    score: float
    quality_flags: list[str]
    bbox_px: tuple[int, int, int, int]  # row0, col0, row1, col1 in the grid


@dataclass
class DetectionResult:
    mask: np.ndarray  # uint8: 0 none, 1 loss, 255 no-data
    forest_before: np.ndarray
    polygons: list[ChangePolygon]
    params: DetectionParams
    stats: dict


def detect_loss(before: Composite, after: Composite, params: DetectionParams | None = None) -> DetectionResult:
    p = params or DetectionParams()
    gb = before.geobox
    if before.ndvi.shape != after.ndvi.shape:
        raise ValueError("Composites are not on the same grid")

    dndvi = after.ndvi - before.ndvi
    dnbr = after.nbr - before.nbr
    valid = (
        np.isfinite(dndvi)
        & np.isfinite(dnbr)
        & (before.observations >= p.min_obs)
        & (after.observations >= p.min_obs)
    )
    forest = valid & (before.ndvi >= p.forest_ndvi) & (before.nbr >= p.forest_nbr)

    noise = np.sqrt(np.nan_to_num(before.ndvi_noise) ** 2 + np.nan_to_num(after.ndvi_noise) ** 2)
    significant = np.where(noise > 0, np.abs(dndvi) > p.noise_k * noise, True)

    with np.errstate(invalid="ignore"):
        loss = forest & (dndvi <= -p.min_dndvi) & (dnbr <= -p.min_dnbr) & (after.ndvi < p.forest_ndvi) & significant
    if p.opening_iterations:
        loss = ndimage.binary_opening(loss, iterations=p.opening_iterations)

    res = abs(gb.resolution.x)
    px_ha = (res * res) / 10_000
    mmu_px = max(1, int(np.ceil(p.mmu_ha / px_ha)))
    labels, n = ndimage.label(loss)
    if n:
        sizes = ndimage.sum(loss, labels, index=np.arange(1, n + 1))
        keep = np.zeros(n + 1, dtype=bool)
        keep[1:] = sizes >= mmu_px
        loss = keep[labels]
        labels, n = ndimage.label(loss)

    mask = np.zeros(loss.shape, dtype=np.uint8)
    mask[loss] = 1
    mask[~valid] = 255

    to_wgs = Transformer.from_crs(str(gb.crs), "EPSG:4326", always_xy=True).transform
    affine = gb.affine
    polys: list[ChangePolygon] = []
    objects = ndimage.find_objects(labels)
    for geom, value in features.shapes(labels.astype(np.int32), mask=loss, transform=affine, connectivity=8):
        lab = int(value)
        if lab == 0:
            continue
        g = shape(geom)
        if p.simplify_m:
            g = g.simplify(p.simplify_m, preserve_topology=True)
        sel = labels == lab
        sl = objects[lab - 1]
        min_obs = int(min(before.observations[sel].min(), after.observations[sel].min()))
        m_dndvi = float(np.nanmean(dndvi[sel]))
        m_dnbr = float(np.nanmean(dnbr[sel]))
        flags: list[str] = []
        if min_obs < 2:
            flags.append("low_observation_count")
        # Touching no-data or the tile edge: geometry may be truncated.
        r0, r1 = max(sl[0].start - 1, 0), min(sl[0].stop + 1, mask.shape[0])
        c0, c1 = max(sl[1].start - 1, 0), min(sl[1].stop + 1, mask.shape[1])
        if (mask[r0:r1, c0:c1] == 255).any():
            flags.append("adjacent_nodata")
        if sl[0].start == 0 or sl[1].start == 0 or sl[0].stop == mask.shape[0] or sl[1].stop == mask.shape[1]:
            flags.append("touches_tile_edge")
        score = (
            0.5 * float(np.clip((-m_dnbr - p.min_dnbr) / 0.4, 0, 1))
            + 0.3 * float(np.clip((-m_dndvi - p.min_dndvi) / 0.4, 0, 1))
            + 0.2 * float(np.clip(min_obs / 3, 0, 1))
        )
        polys.append(
            ChangePolygon(
                geometry=mapping(shp_transform(to_wgs, g)),
                area_ha=round(g.area / 10_000, 3),
                mean_dndvi=round(m_dndvi, 4),
                mean_dnbr=round(m_dnbr, 4),
                mean_ndvi_before=round(float(np.nanmean(before.ndvi[sel])), 4),
                mean_ndvi_after=round(float(np.nanmean(after.ndvi[sel])), 4),
                min_observations=min_obs,
                score=round(score, 3),
                quality_flags=flags,
                bbox_px=(sl[0].start, sl[1].start, sl[0].stop, sl[1].stop),
            )
        )
    polys.sort(key=lambda c: c.area_ha, reverse=True)
    stats = {
        "grid_shape": list(mask.shape),
        "resolution_m": res,
        "crs": str(gb.crs),
        "valid_fraction": round(float(valid.mean()), 4),
        "forest_fraction_of_valid": round(float(forest.sum() / max(valid.sum(), 1)), 4),
        "loss_pixels": int(loss.sum()),
        "loss_ha": round(float(loss.sum() * px_ha), 3),
        "polygon_count": len(polys),
        "mmu_pixels": mmu_px,
    }
    return DetectionResult(mask=mask, forest_before=forest, polygons=polys, params=p, stats=stats)
