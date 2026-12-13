"""Job worker: claims jobs from the ForestGuard API, processes tiles, uploads results.

The worker never touches the database directly; business rules (permit matching,
alert creation) stay in the API. Jobs are idempotent on the API side and safe to
retry: a crash leaves the job Running until the API's stale-job reaper requeues it.
"""

from __future__ import annotations

import json
import logging
import os
import shutil
import socket
import threading
import time
import traceback
from dataclasses import asdict
from pathlib import Path

import httpx

from .detection import DetectionParams
from .pipeline import TileRequest, run_tile

LOG = logging.getLogger(__name__)


class ApiClient:
    def __init__(self, base_url: str, worker_key: str):
        self.http = httpx.Client(base_url=base_url.rstrip("/"), headers={"X-Worker-Key": worker_key}, timeout=120)

    def claim(self, worker_id: str) -> dict | None:
        r = self.http.post("/api/internal/jobs/claim", json={"workerId": worker_id})
        if r.status_code == 204:
            return None
        r.raise_for_status()
        return r.json()

    def heartbeat(self, job_id: str) -> bool:
        try:
            return self.http.post(f"/api/internal/jobs/{job_id}/heartbeat").status_code == 204
        except httpx.HTTPError:
            return True  # transient; the reaper tolerates missed beats

    def complete(self, job_id: str, result: dict, files: list[Path]) -> dict:
        handles = [(f.name, open(f, "rb")) for f in files]
        try:
            multipart = [("files", (name, fh, _ctype(name))) for name, fh in handles]
            r = self.http.post(f"/api/internal/jobs/{job_id}/complete", data={"result": json.dumps(result, default=str)},
                               files=multipart, timeout=600)
            r.raise_for_status()
            return r.json()
        finally:
            for _, fh in handles:
                fh.close()

    def fail(self, job_id: str, error: str, retryable: bool = True) -> None:
        try:
            self.http.post(f"/api/internal/jobs/{job_id}/fail", json={"error": error, "retryable": retryable})
        except httpx.HTTPError:
            LOG.exception("Could not report failure for job %s", job_id)


def _ctype(name: str) -> str:
    return {"png": "image/png", "tif": "image/tiff", "geojson": "application/geo+json"}.get(name.rsplit(".", 1)[-1], "application/octet-stream")


def _params(raw: dict | None) -> DetectionParams:
    p = DetectionParams()
    for k, v in (raw or {}).items():
        key = {"forestNdvi": "forest_ndvi", "forestNbr": "forest_nbr", "minDndvi": "min_dndvi", "minDnbr": "min_dnbr",
               "noiseK": "noise_k", "minObs": "min_obs", "mmuHa": "mmu_ha"}.get(k, k)
        if hasattr(p, key):
            setattr(p, key, type(getattr(p, key))(v))
    return p


def process_job(api: ApiClient, job: dict, work_dir: Path) -> dict:
    job_id = job["id"]
    out = work_dir / job_id
    raw = job.get("parameters") or {}
    req = TileRequest(
        bbox=tuple(job["bbox"]),
        before_start=job["before"][0], before_end=job["before"][1],
        after_start=job["after"][0], after_end=job["after"][1],
        resolution=float(raw.get("resolution", 10.0)),
        max_scenes=int(raw.get("maxScenes", raw.get("max_scenes", 12))),
        params=_params({k: v for k, v in raw.items() if k not in ("resolution", "maxScenes", "max_scenes")}),
        tile_id=job.get("tileId"),
    )

    stop = threading.Event()

    def beat():
        while not stop.wait(60):
            if not api.heartbeat(job_id):
                LOG.warning("Job %s no longer running on the API side (cancelled?)", job_id)

    t = threading.Thread(target=beat, daemon=True)
    t.start()
    try:
        outcome, *_ = run_tile(req, out)
    finally:
        stop.set()

    result = asdict(outcome)
    files: list[Path] = []
    for key in ("change_mask_tif", "dndvi_tif", "overview_png", "changes_geojson"):
        if key in outcome.files:
            files.append(Path(outcome.files[key]))
    for c in result["changes"]:
        png = Path(c.pop("evidence_png"))
        c["evidence_file"] = png.name
        files.append(png)
    summary = api.complete(job_id, result, files)
    if os.environ.get("FG_KEEP_OUTPUTS") != "1":
        shutil.rmtree(out, ignore_errors=True)
    return summary


def run_forever(work_dir: Path, once: bool = False) -> int:
    api = ApiClient(os.environ.get("FG_API_URL", "http://localhost:5080"), os.environ.get("FG_WORKER_KEY", "dev-worker-key"))
    worker_id = f"{socket.gethostname()}-{os.getpid()}"
    poll = float(os.environ.get("FG_POLL_SECONDS", "30"))
    LOG.info("Worker %s polling %s", worker_id, api.http.base_url)
    while True:
        try:
            job = api.claim(worker_id)
        except httpx.HTTPError as e:
            LOG.warning("Claim failed: %s", e)
            job = None
        if job is None:
            if once:
                LOG.info("No queued jobs")
                return 0
            time.sleep(poll)
            continue
        LOG.info("Processing job %s bbox=%s before=%s after=%s", job["id"], job["bbox"], job["before"], job["after"])
        try:
            summary = process_job(api, job, work_dir)
            LOG.info("Job %s done: %s", job["id"], summary)
        except Exception as e:  # noqa: BLE001 - report every failure to the API
            LOG.exception("Job %s failed", job["id"])
            retryable = not isinstance(e, ValueError)
            api.fail(job["id"], f"{type(e).__name__}: {e}\n{traceback.format_exc()[-3000:]}", retryable)
        if once:
            return 0
