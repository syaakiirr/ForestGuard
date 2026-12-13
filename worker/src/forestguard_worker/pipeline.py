"""End-to-end processing for one tile: discover -> composite -> detect -> evidence."""

from __future__ import annotations

import datetime as dt
import json
import logging
import time
from dataclasses import asdict, dataclass, field
from pathlib import Path

import numpy as np

from . import evidence as ev
from .detection import ALGORITHM, ALGORITHM_VERSION, DetectionParams, DetectionResult, detect_loss
from .stac import BBox, Composite, build_composite, build_geobox, search_scenes

LOG = logging.getLogger(__name__)


@dataclass
class TileRequest:
    bbox: BBox
    before_start: str
    before_end: str
    after_start: str
    after_end: str
    resolution: float = 10.0
    max_scene_cloud: float = 80.0
    max_scenes: int = 12
    min_valid_fraction: float = 0.30
    params: DetectionParams = field(default_factory=DetectionParams)
    tile_id: str | None = None


@dataclass
class TileOutcome:
    status: str  # completed | insufficient_imagery | no_scenes
    message: str
    stats: dict
    before_scenes: list[dict]
    after_scenes: list[dict]
    before_dates: list[str]
    after_dates: list[str]
    changes: list[dict]
    files: dict[str, str]
    provenance: dict


def _cloud_masker():
    """Optional OmniCloudMask (DPIRD-DMA, MIT) on top of SCL. Enabled with FG_OMNICLOUDMASK=1."""
    import os

    if os.environ.get("FG_OMNICLOUDMASK") != "1":
        return None
    try:
        from omnicloudmask import predict_from_array
    except ImportError:
        LOG.warning("FG_OMNICLOUDMASK=1 but omnicloudmask not installed; using SCL only")
        return None

    def mask(refl: dict[str, np.ndarray]) -> np.ndarray:
        arr = np.stack([np.nan_to_num(refl["B04"]), np.nan_to_num(refl["B03"]), np.nan_to_num(refl["B08"])])
        pred = predict_from_array(arr)  # 0 clear, 1 thick cloud, 2 thin cloud, 3 shadow
        return pred[0] > 0

    return mask


def run_tile(req: TileRequest, out_dir: Path) -> tuple[TileOutcome, Composite | None, Composite | None, DetectionResult | None]:
    t0 = time.time()
    out_dir.mkdir(parents=True, exist_ok=True)
    gb = build_geobox(req.bbox, req.resolution)
    before_items = search_scenes(req.bbox, req.before_start, req.before_end, req.max_scene_cloud, max_scenes=req.max_scenes)
    after_items = search_scenes(req.bbox, req.after_start, req.after_end, req.max_scene_cloud, max_scenes=req.max_scenes)
    prov = {
        "algorithm": ALGORITHM,
        "algorithm_version": ALGORITHM_VERSION,
        "params": req.params.to_dict(),
        "grid": {"crs": str(gb.crs), "resolution_m": req.resolution, "shape": list(gb.shape.yx)},
        "bbox": list(req.bbox),
        "periods": {"before": [req.before_start, req.before_end], "after": [req.after_start, req.after_end]},
        "stac": "planetary-computer/sentinel-2-l2a",
        "cloud_mask": "SCL+buffer" + ("+omnicloudmask" if _cloud_masker() else ""),
        "processed_at": dt.datetime.now(dt.timezone.utc).isoformat(),
    }
    if not before_items or not after_items:
        msg = f"No scenes: before={len(before_items)} after={len(after_items)}"
        return TileOutcome("no_scenes", msg, {}, [], [], [], [], [], {}, prov), None, None, None

    masker = _cloud_masker()
    try:
        before = build_composite(before_items, gb, extra_mask=masker)
        after = build_composite(after_items, gb, extra_mask=masker)
    except ValueError as e:  # every observation masked by cloud/nodata
        return TileOutcome("insufficient_imagery", str(e), {}, [], [], [], [], [], {}, prov), None, None, None
    LOG.info("valid fraction before=%.2f after=%.2f", before.valid_fraction, after.valid_fraction)

    scenes_b = [asdict(s) for s in before.scenes]
    scenes_a = [asdict(s) for s in after.scenes]
    if min(before.valid_fraction, after.valid_fraction) < req.min_valid_fraction:
        msg = f"Insufficient clear pixels (before={before.valid_fraction:.2f}, after={after.valid_fraction:.2f})"
        return (
            TileOutcome("insufficient_imagery", msg, {"valid_before": before.valid_fraction, "valid_after": after.valid_fraction},
                        scenes_b, scenes_a, before.dates, after.dates, [], {}, prov),
            before, after, None,
        )

    det = detect_loss(before, after, req.params)
    rgb_b, rgb_a = ev.true_color(before), ev.true_color(after)
    files = {
        "change_mask_tif": str(ev.write_geotiff(out_dir / "change_mask.tif", det.mask, before, nodata=255)),
        "dndvi_tif": str(ev.write_geotiff(out_dir / "dndvi.tif", (after.ndvi - before.ndvi).astype(np.float32), before, nodata=np.nan)),
        "before_png": str(ev.save_png(rgb_b, out_dir / "before.png")),
        "after_png": str(ev.save_png(rgb_a, out_dir / "after.png")),
        "overview_png": str(ev.save_png(ev.before_after_panel(rgb_b, rgb_a, det.mask), out_dir / "overview.png")),
    }
    changes = []
    for i, c in enumerate(det.polygons):
        win = ev.crop_window(c.bbox_px, det.mask.shape)
        panel = ev.before_after_panel(rgb_b[win], rgb_a[win], det.mask[win])
        evid = ev.save_png(panel, out_dir / "changes" / f"change_{i:04d}.png")
        d = asdict(c)
        d.pop("bbox_px")
        d["evidence_png"] = str(evid)
        d["first_observed"] = after.dates[0] if after.dates else None
        d["last_observed"] = after.dates[-1] if after.dates else None
        changes.append(d)

    fc = {"type": "FeatureCollection", "features": [
        {"type": "Feature", "geometry": c["geometry"], "properties": {k: v for k, v in c.items() if k != "geometry"}}
        for c in changes]}
    (out_dir / "changes.geojson").write_text(json.dumps(fc))
    files["changes_geojson"] = str(out_dir / "changes.geojson")

    stats = det.stats | {"valid_before": round(before.valid_fraction, 4), "valid_after": round(after.valid_fraction, 4),
                         "seconds": round(time.time() - t0, 1)}
    outcome = TileOutcome("completed", f"{len(changes)} change polygons, {stats['loss_ha']} ha", stats,
                          scenes_b, scenes_a, before.dates, after.dates, changes, files, prov)
    (out_dir / "result.json").write_text(json.dumps(asdict(outcome), indent=2, default=str))
    return outcome, before, after, det
