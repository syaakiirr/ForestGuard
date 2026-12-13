"""Evidence products: true-colour previews, change overlays and GeoTIFF export."""

from __future__ import annotations

from pathlib import Path

import numpy as np
import rasterio
from PIL import Image, ImageDraw

from .stac import Composite


def true_color(comp: Composite, gain: float = 3.5, gamma: float = 0.8) -> np.ndarray:
    """uint8 RGB (H, W, 3) from median reflectance; NaN rendered black."""
    rgb = np.dstack([comp.bands["B04"], comp.bands["B03"], comp.bands["B02"]])
    rgb = np.clip(np.nan_to_num(rgb) * gain, 0, 1) ** gamma
    return (rgb * 255).astype(np.uint8)


def overlay_mask(rgb: np.ndarray, mask: np.ndarray, color=(255, 40, 40), alpha: float = 0.55) -> np.ndarray:
    out = rgb.astype(np.float32).copy()
    sel = mask == 1
    out[sel] = out[sel] * (1 - alpha) + np.array(color, dtype=np.float32) * alpha
    return out.astype(np.uint8)


def crop_window(bbox_px: tuple[int, int, int, int], shape: tuple[int, int], pad: int = 40) -> tuple[slice, slice]:
    r0, c0, r1, c1 = bbox_px
    side = max(r1 - r0, c1 - c0) + 2 * pad
    rc, cc = (r0 + r1) // 2, (c0 + c1) // 2
    rs, cs = max(rc - side // 2, 0), max(cc - side // 2, 0)
    return slice(rs, min(rs + side, shape[0])), slice(cs, min(cs + side, shape[1]))


def save_png(arr: np.ndarray, path: Path, min_size: int = 256) -> Path:
    img = Image.fromarray(arr)
    if max(img.size) < min_size:
        scale = int(np.ceil(min_size / max(img.size)))
        img = img.resize((img.width * scale, img.height * scale), Image.NEAREST)
    path.parent.mkdir(parents=True, exist_ok=True)
    img.save(path, optimize=True)
    return path


def before_after_panel(before_rgb: np.ndarray, after_rgb: np.ndarray, mask: np.ndarray, labels=("Before", "After", "Detected loss")) -> np.ndarray:
    """Side-by-side panel: before | after | after with loss overlay."""
    tiles = [before_rgb, after_rgb, overlay_mask(after_rgb, mask)]
    h = max(t.shape[0] for t in tiles)
    scale = max(1, int(np.ceil(256 / h)))
    tiles = [np.kron(t, np.ones((scale, scale, 1), dtype=np.uint8)) for t in tiles]
    gap = np.full((tiles[0].shape[0], 6, 3), 255, dtype=np.uint8)
    panel = np.concatenate([tiles[0], gap, tiles[1], gap, tiles[2]], axis=1)
    img = Image.fromarray(panel)
    d = ImageDraw.Draw(img)
    w = tiles[0].shape[1] + 6
    for i, lab in enumerate(labels):
        d.rectangle([i * w + 4, 4, i * w + 8 + 7 * len(lab), 20], fill=(0, 0, 0))
        d.text((i * w + 6, 6), lab, fill=(255, 255, 255))
    return np.asarray(img)


def write_geotiff(path: Path, arr: np.ndarray, comp: Composite, nodata=None) -> Path:
    gb = comp.geobox
    path.parent.mkdir(parents=True, exist_ok=True)
    count = 1 if arr.ndim == 2 else arr.shape[0]
    with rasterio.open(
        path, "w", driver="GTiff", height=arr.shape[-2], width=arr.shape[-1], count=count,
        dtype=arr.dtype, crs=str(gb.crs), transform=gb.affine, nodata=nodata,
        compress="deflate", tiled=True,
    ) as dst:
        if arr.ndim == 2:
            dst.write(arr, 1)
        else:
            dst.write(arr)
    return path
