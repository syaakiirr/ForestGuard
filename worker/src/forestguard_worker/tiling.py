"""Offline tile-grid generation (the API also builds tiles in PostGIS)."""

from __future__ import annotations

import json
from pathlib import Path

import numpy as np
from shapely.geometry import box, mapping, shape
from shapely.ops import unary_union


def make_tiles(boundary_geojson: dict, size_deg: float = 0.1) -> list[dict]:
    geoms = [shape(f["geometry"]) for f in boundary_geojson["features"]]
    region = unary_union(geoms)
    w, s, e, n = region.bounds
    tiles = []
    for i, x in enumerate(np.arange(np.floor(w / size_deg) * size_deg, e, size_deg)):
        for j, y in enumerate(np.arange(np.floor(s / size_deg) * size_deg, n, size_deg)):
            cell = box(x, y, x + size_deg, y + size_deg)
            if cell.intersects(region):
                tiles.append({"type": "Feature", "geometry": mapping(cell),
                              "properties": {"code": f"T{round(x / size_deg):05d}_{round(y / size_deg):04d}",
                                             "coverage": round(cell.intersection(region).area / cell.area, 3)}})
    return tiles


def write_tiles(boundary: Path, size_deg: float, out: Path) -> int:
    tiles = make_tiles(json.loads(boundary.read_text(encoding="utf-8")), size_deg)
    out.write_text(json.dumps({"type": "FeatureCollection", "features": tiles}))
    return len(tiles)
