"""Deterministic check of permit-aware alert logic (architecture doc §5.3) against a running dev API.

It registers fixture permits (active, expired, suspended, not-yet-valid) and a protected zone in an
otherwise empty part of Pahang, posts a synthetic worker result whose change polygons have known
relationships to them, and asserts the permit match, alert creation and priority for each case.
A second job re-posts one change to check repeat-observation suppression.

Run (API on :5080, dev seed enabled):
    worker/.venv/Scripts/python scripts/verify_permit_matching.py

Fixtures use permit numbers TEST/MATCH/<cell>/* in a cell with no earlier detections or permits. The test zone dataset is
deactivated at the end so it does not affect real classification.
"""
from __future__ import annotations

import json
import math
import os
import sys
import uuid
from pathlib import Path

import httpx

API = os.environ.get("FG_API_URL", "http://localhost:5080")
WORKER_KEY = os.environ.get("FG_WORKER_KEY", "dev-worker-key")
ROOT = Path(__file__).resolve().parents[1]
SETTINGS = ROOT / "api" / "ForestGuard.Api" / "appsettings.Development.json"


# The scenario is written for the cell 102.70-102.80 E, 3.90-4.00 N and shifted to a free cell per run,
# so earlier runs' change records never turn a later run's changes into repeat observations.
DX = DY = 0.0
CELLS = [(102.6 + 0.1 * i, 3.7 + 0.1 * j) for j in range(6) for i in range(4)]


def box(x0: float, y0: float, x1: float, y1: float) -> dict:
    x0, x1, y0, y1 = x0 + DX, x1 + DX, y0 + DY, y1 + DY
    return {"type": "Polygon", "coordinates": [[[x0, y0], [x1, y0], [x1, y1], [x0, y1], [x0, y0]]]}


def area_ha(x0: float, y0: float, x1: float, y1: float) -> float:
    lat = math.radians((y0 + y1) / 2 + DY)
    return round((x1 - x0) * 111_320 * math.cos(lat) * (y1 - y0) * 110_574 / 10_000, 3)


def bounds(geom: dict) -> tuple[float, float, float, float]:
    pts = [pt for ring in (geom["coordinates"] if geom["type"] == "Polygon" else [r for poly in geom["coordinates"] for r in poly]) for pt in ring]
    xs, ys = [pt[0] for pt in pts], [pt[1] for pt in pts]
    return min(xs), min(ys), max(xs), max(ys)


def center(geom: dict) -> tuple[float, float]:
    x0, y0, x1, y1 = bounds(geom)
    return (x0 + x1) / 2, (y0 + y1) / 2


def dist(a: tuple[float, float], b: tuple[float, float]) -> float:
    return math.hypot(a[0] - b[0], a[1] - b[1])


def login(c: httpx.Client) -> None:
    pw = json.loads(SETTINGS.read_text(encoding="utf-8"))["Seed"]["DemoPassword"]
    r = c.post("/api/auth/login", json={"email": "admin@forestguard.local", "password": pw})
    r.raise_for_status()
    c.headers["Authorization"] = f"Bearer {r.json()['token']}"


def ensure_permit(c: httpx.Client, no: str, valid_from: str, valid_to: str, geom: dict) -> str:
    existing = [p for p in c.get("/api/permits", params={"q": no}).json() if p["permitNo"] == no]
    if existing:
        return existing[0]["id"]
    r = c.post("/api/permits/legacy", json={
        "permitNo": no, "holderName": "Syarikat Ujian Padanan", "permitType": "LoggingLicence",
        "approvalAuthority": "Ujian automatik", "validFrom": valid_from, "validTo": valid_to,
        "status": "Active", "geometry": geom, "notes": "Fixture for verify_permit_matching.py",
    })
    if r.status_code >= 400:
        sys.exit(f"Cannot register {no}: {r.status_code} {r.text}")
    return r.json()["id"]


def ensure_zone(c: httpx.Client, geom: dict) -> str:
    fc = {"type": "FeatureCollection", "features": [{"type": "Feature", "geometry": geom, "properties": {"name": "Zon Ujian Hidupan Liar"}}]}
    r = c.post("/api/datasets/import", data={
        "Layer": "ForestZone", "Name": "TEST zone for verify_permit_matching", "Custodian": "Ujian automatik",
        "IsAuthoritative": "false", "Version": "test", "Category": "WildlifeReserve", "NameField": "name",
    }, files={"file": ("zone.geojson", json.dumps(fc), "application/geo+json")})
    if r.status_code >= 400:
        sys.exit(f"Cannot import zone: {r.status_code} {r.text}")
    return r.json()["id"]


def run_job(c: httpx.Client, w: httpx.Client, area: dict, periods: tuple[str, str, str, str], changes: list[dict]) -> tuple[str, dict]:
    bs, be, as_, ae = periods
    r = c.post("/api/monitoring/jobs", json={"area": area, "beforeStart": bs, "beforeEnd": be, "afterStart": as_, "afterEnd": ae, "allTiles": False,
                                              "parameters": {"testRun": str(uuid.uuid4())}})
    r.raise_for_status()
    job_id = r.json()["ids"][0]
    # Claim until we get our job (other queued jobs are put back by failing them as retryable).
    for _ in range(50):
        cl = w.post("/api/internal/jobs/claim", json={"workerId": "verify-permit-matching"})
        if cl.status_code == 204:
            sys.exit("Our job was not claimable")
        got = cl.json()
        if got["id"] == job_id:
            break
        w.post(f"/api/internal/jobs/{got['id']}/fail", json={"error": "released by verify script", "retryable": True})
    result = {
        "status": "completed", "message": "synthetic result", "stats": {"valid_before": 1.0, "valid_after": 1.0},
        "provenance": {"algorithm": "synthetic-test", "algorithm_version": "0"},
        "before_scenes": [], "after_scenes": [], "after_dates": [], "changes": changes,
    }
    done = w.post(f"/api/internal/jobs/{job_id}/complete", data={"result": json.dumps(result)})
    if done.status_code >= 400:
        sys.exit(f"Ingest failed: {done.status_code} {done.text}")
    return job_id, done.json()


def change(x0: float, y0: float, x1: float, y1: float, last: str) -> dict:
    return {"geometry": box(x0, y0, x1, y1), "area_ha": area_ha(x0, y0, x1, y1), "mean_dndvi": -0.4, "mean_dnbr": -0.45,
            "mean_ndvi_before": 0.8, "mean_ndvi_after": 0.35, "min_observations": 5, "score": 0.6, "quality_flags": [],
            "first_observed": "2025-06-01", "last_observed": last}


def main() -> int:
    c = httpx.Client(base_url=API, timeout=60)
    w = httpx.Client(base_url=API, timeout=60, headers={"X-Worker-Key": WORKER_KEY})
    login(c)

    global DX, DY
    permit_boxes = [bounds(f["geometry"]) for f in c.get("/api/permits/map").json()["features"]]
    for bx, by in CELLS:
        probe = f"{bx},{by},{bx + 0.1},{by + 0.1}"
        clash = any(x0 < bx + 0.1 and x1 > bx and y0 < by + 0.1 and y1 > by for x0, y0, x1, y1 in permit_boxes)
        if not clash and not c.get("/api/change-detections", params={"bbox": probe, "take": 1}).json()["features"]:
            DX, DY = round(bx - 102.70, 4), round(by - 3.90, 4)
            break
    else:
        sys.exit("No free test cell left; reset the dev database to run again")
    tag = f"{102.70 + DX:.1f}N{3.90 + DY:.1f}"
    print(f"test cell: {102.70 + DX:.2f}-{102.80 + DX:.2f} E, {3.90 + DY:.2f}-{4.00 + DY:.2f} N")

    # Fixtures (central Pahang, 102.70–102.80 E, 3.90–4.00 N).
    ensure_permit(c, f"TEST/MATCH/{tag}/ACTIVE", "2024-01-01", "2027-12-31", box(102.70, 3.90, 102.72, 3.92))
    ensure_permit(c, f"TEST/MATCH/{tag}/EXPIRED", "2020-01-01", "2024-12-31", box(102.74, 3.90, 102.76, 3.92))
    sus = ensure_permit(c, f"TEST/MATCH/{tag}/SUSPENDED", "2024-01-01", "2027-12-31", box(102.70, 3.94, 102.72, 3.96))
    ensure_permit(c, f"TEST/MATCH/{tag}/FUTURE", "2026-01-01", "2028-12-31", box(102.74, 3.94, 102.76, 3.96))
    detail = c.get(f"/api/permits/{sus}").json()
    if detail.get("status") != "Suspended":
        c.post(f"/api/permits/{sus}/status", json={"status": "Suspended", "effectiveFrom": "2025-01-01", "reason": "Fixture: suspended before observation window"}).raise_for_status()
    zone_ds = ensure_zone(c, box(102.77, 3.97, 102.80, 4.00))

    last = "2025-08-31"
    cases = [
        # name, change, expected match, expect alert, expected priority
        ("inside active permit", change(102.705, 3.905, 102.707, 3.907, last), "WithinActivePermit", False, None),
        ("10% outside, < 0.5 ha outside", change(102.7191, 3.910, 102.7201, 3.911, last), "WithinActivePermit", False, None),
        ("75% outside active permit, > 5 ha", change(102.719, 3.903, 102.723, 3.909, last), "PartiallyOutsidePermit", True, "High"),
        ("50% outside active permit, small", change(102.719, 3.912, 102.721, 3.914, last), "PartiallyOutsidePermit", True, "Low"),
        ("outside every permit, no zone layer", change(102.730, 3.930, 102.732, 3.932, last), "OutsidePermit", True, "Low"),
        ("inside expired permit", change(102.745, 3.905, 102.747, 3.907, last), "ExpiredPermit", True, "High"),
        ("inside suspended permit", change(102.705, 3.945, 102.707, 3.947, last), "SuspendedOrRevokedPermit", True, "High"),
        ("inside not-yet-valid permit", change(102.745, 3.945, 102.747, 3.947, last), "NotYetValidPermit", True, "Low"),
        ("inside protected zone", change(102.780, 3.980, 102.782, 3.982, last), "OutsidePermit", True, "High"),
    ]
    area = box(102.70, 3.90, 102.80, 4.00)
    job_id, summary = run_job(c, w, area, ("2025-01-01", "2025-03-31", "2025-06-01", "2025-08-31"), [x[1] for x in cases])
    print("ingest:", summary)

    fc = c.get("/api/change-detections", params={"jobId": job_id}).json()
    feats = fc["features"]
    failures = 0
    for name, ch, want_match, want_alert, want_prio in cases:
        f = next((f for f in feats if dist(center(f["geometry"]), center(ch["geometry"])) < 1e-5), None)
        if f is None:
            print(f"FAIL {name}: change not found"); failures += 1; continue
        p = f["properties"]
        alert_id = p.get("alertId")
        prio = c.get(f"/api/alerts/{alert_id}").json()["priority"] if alert_id else None
        ok = p["permitMatch"] == want_match and bool(alert_id) == want_alert and prio == want_prio
        print(f"{'ok  ' if ok else 'FAIL'} {name}: match={p['permitMatch']} alert={bool(alert_id)} priority={prio}"
              + ("" if ok else f"  (expected {want_match}, {want_alert}, {want_prio})"))
        failures += not ok

    # Repeat observation: same "outside" clearing seen again by a later job must not raise a second alert.
    rep = cases[4][1]
    job2, summary2 = run_job(c, w, area, ("2025-01-01", "2025-05-31", "2025-09-01", "2025-11-30"), [dict(rep, last_observed="2025-11-30")])
    f2 = c.get("/api/change-detections", params={"jobId": job2}).json()["features"]
    ok = len(f2) == 1 and f2[0]["properties"].get("alertId") is None and summary2["repeatObservations"] == 1
    print(f"{'ok  ' if ok else 'FAIL'} repeat observation suppressed: {summary2}")
    failures += not ok

    c.post(f"/api/datasets/{zone_ds}/active", params={"active": "false"})
    print(f"\n{len(cases) + 1 - failures}/{len(cases) + 1} checks passed")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
