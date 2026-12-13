"""Sentinel-2 L2A radiometry, quality masking, indices and compositing.

No network access here, so everything is unit-testable.

Parts of this module (BOA offset handling, SCL masking, NaN-based
compositing) are adapted from lubna-ishaq/satellite-change-detection,
MIT License, Copyright (c) 2026 Lubna Ishaq.
"""

from __future__ import annotations

import datetime as dt
import warnings

import numpy as np

# Since processing baseline 04.00 (acquisitions from 2022-01-25) L2A digital
# numbers carry a -1000 offset. Without correcting it, a 2021 vs 2024
# comparison shows a fake change everywhere.
BASELINE_04_00_CUTOFF = dt.date(2022, 1, 25)
BOA_ADD_OFFSET = -1000.0
BOA_QUANTIFICATION_VALUE = 10000.0
MAD_TO_SIGMA = 1.4826

# Scene Classification Layer classes
SCL_NO_DATA = 0
SCL_SATURATED = 1
SCL_DARK_AREA = 2
SCL_CLOUD_SHADOW = 3
SCL_VEGETATION = 4
SCL_NOT_VEGETATED = 5
SCL_WATER = 6
SCL_UNCLASSIFIED = 7
SCL_CLOUD_MEDIUM_PROB = 8
SCL_CLOUD_HIGH_PROB = 9
SCL_THIN_CIRRUS = 10
SCL_SNOW = 11

# Kept classes. Unclassified (7) is kept because freshly cleared tropical
# ground is often labelled 7; dropping it would hide exactly what we want.
VALID_SCL_CLASSES: tuple[int, ...] = (
    SCL_VEGETATION,
    SCL_NOT_VEGETATED,
    SCL_WATER,
    SCL_UNCLASSIFIED,
)


def needs_boa_offset(acquired: dt.date, processing_baseline: str | None = None) -> bool:
    """True when the scene's DNs include the baseline 04.00 offset."""
    if processing_baseline:
        try:
            major = int(str(processing_baseline).split(".")[0])
            return major >= 4
        except ValueError:
            pass
    return acquired >= BASELINE_04_00_CUTOFF


def to_reflectance(dn: np.ndarray, apply_offset: bool) -> np.ndarray:
    """Convert L2A digital numbers to surface reflectance (float32, NaN for nodata)."""
    arr = dn.astype(np.float32)
    nodata = arr == 0
    if apply_offset:
        arr = arr + BOA_ADD_OFFSET
    arr = arr / BOA_QUANTIFICATION_VALUE
    arr[nodata] = np.nan
    # Negative reflectance after offset correction is noise around 0.
    arr = np.where(arr < 0, 0.0, arr)
    arr[nodata] = np.nan
    return arr


def scl_valid_mask(scl: np.ndarray, valid: tuple[int, ...] = VALID_SCL_CLASSES) -> np.ndarray:
    return np.isin(scl, valid)


def dilate(mask: np.ndarray, pixels: int) -> np.ndarray:
    """Grow a boolean mask (used to buffer cloud and shadow edges)."""
    if pixels <= 0:
        return mask
    from scipy.ndimage import binary_dilation

    return binary_dilation(mask, iterations=pixels)


def normalized_difference(a: np.ndarray, b: np.ndarray) -> np.ndarray:
    with np.errstate(divide="ignore", invalid="ignore"):
        denom = a + b
        out = (a - b) / denom
    out = np.where(np.isfinite(out), out, np.nan)
    return out.astype(np.float32)


def ndvi(nir: np.ndarray, red: np.ndarray) -> np.ndarray:
    return normalized_difference(nir, red)


def nbr(nir: np.ndarray, swir2: np.ndarray) -> np.ndarray:
    """Normalised Burn Ratio. Drops sharply when canopy is removed (NIR down, SWIR up)."""
    return normalized_difference(nir, swir2)


def ndmi(nir: np.ndarray, swir1: np.ndarray) -> np.ndarray:
    """Normalised Difference Moisture Index (canopy water content)."""
    return normalized_difference(nir, swir1)


def median_composite(stack: np.ndarray) -> np.ndarray:
    """Per-pixel median over time (axis 0), ignoring NaN. All-NaN pixels stay NaN."""
    with warnings.catch_warnings():
        warnings.simplefilter("ignore", category=RuntimeWarning)
        return np.nanmedian(stack, axis=0).astype(np.float32)


def observation_count(stack: np.ndarray) -> np.ndarray:
    return np.sum(np.isfinite(stack), axis=0).astype(np.int16)


def robust_noise(stack: np.ndarray) -> np.ndarray:
    """Scaled median absolute deviation per pixel: temporal noise of a composite."""
    with warnings.catch_warnings():
        warnings.simplefilter("ignore", category=RuntimeWarning)
        med = np.nanmedian(stack, axis=0)
        mad = np.nanmedian(np.abs(stack - med), axis=0)
    return (mad * MAD_TO_SIGMA).astype(np.float32)
