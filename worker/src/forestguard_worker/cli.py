"""Command line: `pilot` (Phase 0 experiment), `tiles` (statewide grid), `run` (job worker)."""

from __future__ import annotations

import argparse
import json
import logging
import sys
from pathlib import Path

from .detection import DetectionParams
from .pipeline import TileRequest, run_tile


def _bbox(s: str) -> tuple[float, float, float, float]:
    parts = [float(x) for x in s.split(",")]
    if len(parts) != 4:
        raise argparse.ArgumentTypeError("bbox must be west,south,east,north")
    return tuple(parts)  # type: ignore[return-value]


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(prog="forestguard-worker")
    ap.add_argument("-v", "--verbose", action="store_true")
    sub = ap.add_subparsers(dest="cmd", required=True)

    p = sub.add_parser("pilot", help="Run one before/after change-detection experiment")
    p.add_argument("--bbox", type=_bbox, required=True, help="west,south,east,north (EPSG:4326)")
    p.add_argument("--before", required=True, help="YYYY-MM-DD/YYYY-MM-DD")
    p.add_argument("--after", required=True, help="YYYY-MM-DD/YYYY-MM-DD")
    p.add_argument("--resolution", type=float, default=10.0)
    p.add_argument("--max-cloud", type=float, default=80.0)
    p.add_argument("--mmu-ha", type=float, default=0.5)
    p.add_argument("--out", type=Path, default=Path("output/pilot"))

    t = sub.add_parser("tiles", help="Generate the processing tile grid for a boundary GeoJSON")
    t.add_argument("--boundary", type=Path, required=True)
    t.add_argument("--size-deg", type=float, default=0.1)
    t.add_argument("--out", type=Path, required=True)

    r = sub.add_parser("run", help="Poll the ForestGuard API for processing jobs")
    r.add_argument("--once", action="store_true", help="Process at most one job and exit")
    r.add_argument("--work-dir", type=Path, default=Path("output/jobs"))

    a = ap.parse_args(argv)
    logging.basicConfig(level=logging.DEBUG if a.verbose else logging.INFO,
                        format="%(asctime)s %(levelname)s %(name)s: %(message)s")

    if a.cmd == "pilot":
        b0, b1 = a.before.split("/")
        a0, a1 = a.after.split("/")
        req = TileRequest(a.bbox, b0, b1, a0, a1, a.resolution, a.max_cloud, params=DetectionParams(mmu_ha=a.mmu_ha))
        outcome, *_ = run_tile(req, a.out)
        print(json.dumps({"status": outcome.status, "message": outcome.message, "stats": outcome.stats,
                          "before_dates": outcome.before_dates, "after_dates": outcome.after_dates,
                          "top_changes": [{k: c[k] for k in ("area_ha", "mean_dndvi", "mean_dnbr", "score", "quality_flags")}
                                          for c in outcome.changes[:10]]}, indent=2))
        return 0 if outcome.status == "completed" else 2
    if a.cmd == "tiles":
        from .tiling import write_tiles

        n = write_tiles(a.boundary, a.size_deg, a.out)
        print(f"{n} tiles -> {a.out}")
        return 0
    if a.cmd == "run":
        from .runner import run_forever

        return run_forever(a.work_dir, once=a.once)
    return 1


if __name__ == "__main__":
    sys.exit(main())
