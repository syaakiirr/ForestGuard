"""Unit tests for the radiometry and change rules. No network: composites are synthetic arrays."""
from __future__ import annotations

import datetime as dt

import numpy as np
import pytest
from shapely.geometry import shape

from forestguard_worker import radiometry as rad
from forestguard_worker.detection import DetectionParams, detect_loss
from forestguard_worker.stac import Composite, build_geobox, utm_epsg
from forestguard_worker.tiling import make_tiles

BBOX = (102.20, 3.30, 102.21, 3.31)  # about 111 x 111 px at 10 m


# ---------- radiometry ----------

def test_boa_offset_cutoff_by_date_and_baseline():
    assert not rad.needs_boa_offset(dt.date(2022, 1, 24))
    assert rad.needs_boa_offset(dt.date(2022, 1, 25))
    # The baseline in the metadata wins over the date.
    assert not rad.needs_boa_offset(dt.date(2023, 5, 1), "03.01")
    assert rad.needs_boa_offset(dt.date(2021, 5, 1), "05.00")


def test_to_reflectance_applies_offset_and_keeps_nodata():
    dn = np.array([0, 1000, 3000, 500], dtype=np.uint16)
    r = rad.to_reflectance(dn, apply_offset=True)
    assert np.isnan(r[0])
    assert r[1] == pytest.approx(0.0)
    assert r[2] == pytest.approx(0.2)
    assert r[3] == 0.0  # negative after offset clipped to 0
    assert rad.to_reflectance(np.array([3000], dtype=np.uint16), apply_offset=False)[0] == pytest.approx(0.3)


def test_scl_mask_keeps_land_water_and_unclassified_only():
    scl = np.arange(12)
    assert rad.scl_valid_mask(scl).nonzero()[0].tolist() == [4, 5, 6, 7]


def test_dilate_grows_mask():
    m = np.zeros((7, 7), bool)
    m[3, 3] = True
    assert rad.dilate(m, 2).sum() > rad.dilate(m, 1).sum() > 1
    assert rad.dilate(m, 0) is m


def test_indices_and_composites():
    assert rad.ndvi(np.array([0.4]), np.array([0.1]))[0] == pytest.approx(0.6)
    assert np.isnan(rad.ndvi(np.array([0.0]), np.array([0.0]))[0])
    stack = np.array([[0.8], [0.7], [np.nan], [0.9]], dtype=np.float32)
    assert rad.median_composite(stack)[0] == pytest.approx(0.8)
    assert rad.observation_count(stack)[0] == 3
    assert rad.robust_noise(stack)[0] > 0


# ---------- grid ----------

def test_utm_zone_for_pahang_and_geobox_size():
    assert utm_epsg(BBOX) == "EPSG:32648"
    gb = build_geobox(BBOX)
    assert 100 < gb.shape.x < 125 and 100 < gb.shape.y < 125


# ---------- loss rule ----------

def composite(ndvi: np.ndarray, nbr: np.ndarray, obs: int = 5, noise: float = 0.02) -> Composite:
    gb = build_geobox(BBOX)
    shp = (gb.shape.y, gb.shape.x)
    assert ndvi.shape == shp
    return Composite(geobox=gb, bands={}, ndvi=ndvi.astype(np.float32), nbr=nbr.astype(np.float32),
                     ndmi=np.zeros(shp, np.float32), ndvi_noise=np.full(shp, noise, np.float32),
                     observations=np.full(shp, obs, np.int16))


@pytest.fixture
def grid():
    gb = build_geobox(BBOX)
    return gb.shape.y, gb.shape.x


def forest(grid):
    return np.full(grid, 0.85), np.full(grid, 0.55)


def test_clearing_is_detected_with_correct_area(grid):
    nd0, nb0 = forest(grid)
    nd1, nb1 = nd0.copy(), nb0.copy()
    nd1[30:60, 30:60] = 0.35  # 30 x 30 px = 9 ha cleared
    nb1[30:60, 30:60] = 0.05
    res = detect_loss(composite(nd0, nb0), composite(nd1, nb1))
    assert len(res.polygons) == 1
    p = res.polygons[0]
    assert p.area_ha == pytest.approx(9.0, rel=0.05)
    assert p.mean_dndvi == pytest.approx(-0.5, abs=1e-3)
    assert 0 < p.score <= 1
    assert shape(p.geometry).is_valid
    lon, lat = shape(p.geometry).centroid.coords[0]
    assert BBOX[0] < lon < BBOX[2] and BBOX[1] < lat < BBOX[3]
    assert res.stats["loss_ha"] == pytest.approx(9.0, rel=0.01)


def test_patch_below_mmu_is_dropped(grid):
    nd0, nb0 = forest(grid)
    nd1, nb1 = nd0.copy(), nb0.copy()
    nd1[10:16, 10:16] = 0.3  # 36 px = 0.36 ha < 0.5 ha
    nb1[10:16, 10:16] = 0.0
    assert detect_loss(composite(nd0, nb0), composite(nd1, nb1)).polygons == []
    assert len(detect_loss(composite(nd0, nb0), composite(nd1, nb1), DetectionParams(mmu_ha=0.3)).polygons) == 1


def test_non_forest_baseline_is_ignored(grid):
    nd0, nb0 = np.full(grid, 0.45), np.full(grid, 0.2)  # plantation/scrub, not forest
    nd1, nb1 = nd0 - 0.3, nb0 - 0.3
    res = detect_loss(composite(nd0, nb0), composite(nd1, nb1))
    assert res.polygons == [] and res.stats["forest_fraction_of_valid"] == 0


def test_drop_within_noise_or_without_nbr_signal_is_ignored(grid):
    nd0, nb0 = forest(grid)
    # Large NDVI drop but noisy pixels: not significant.
    nd1 = nd0.copy(); nd1[20:60, 20:60] = 0.55
    nb1 = nb0.copy(); nb1[20:60, 20:60] = 0.2
    assert detect_loss(composite(nd0, nb0, noise=0.2), composite(nd1, nb1, noise=0.2)).polygons == []
    # NDVI drop without the NBR drop (e.g. haze or phenology): not loss.
    assert detect_loss(composite(nd0, nb0), composite(nd1, nb0.copy())).polygons == []


def test_nodata_is_marked_and_flagged(grid):
    nd0, nb0 = forest(grid)
    nd1, nb1 = nd0.copy(), nb0.copy()
    nd1[30:60, 30:60] = 0.3; nb1[30:60, 30:60] = 0.0
    nd1[30:60, 60:70] = np.nan  # cloud next to the clearing
    res = detect_loss(composite(nd0, nb0), composite(nd1, nb1))
    assert (res.mask == 255).sum() == 300
    assert "adjacent_nodata" in res.polygons[0].quality_flags


def test_mismatched_grids_are_rejected(grid):
    nd0, nb0 = forest(grid)
    a = composite(nd0, nb0)
    b = composite(nd0, nb0)
    b.ndvi = b.ndvi[:-1]
    with pytest.raises(ValueError):
        detect_loss(a, b)


# ---------- tiling ----------

def test_tiles_cover_boundary_without_empty_cells():
    square = {"type": "FeatureCollection", "features": [{"type": "Feature", "properties": {},
              "geometry": {"type": "Polygon", "coordinates": [[[102.0, 3.0], [102.25, 3.0], [102.25, 3.25], [102.0, 3.25], [102.0, 3.0]]]}}]}
    tiles = make_tiles(square, 0.1)
    assert len(tiles) == 9  # 3 x 3 full cells; the share inside the boundary is in "coverage"
    covered = sum(shape(t["geometry"]).area * t["properties"]["coverage"] for t in tiles)
    assert covered == pytest.approx(0.0625, rel=0.01)
    assert min(t["properties"]["coverage"] for t in tiles) == pytest.approx(0.25, abs=0.01)
