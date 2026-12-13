# ForestGuard — System Architecture & Data Requirements

**Project:** ForestGuard — AI-Powered Illegal Logging Detection & Monitoring System  
**Monitoring scope:** All forest categories within Pahang, subject to authoritative boundary data  
**Permit source:** New applications submitted through ForestGuard  
**Primary detection approach:** Before-and-after satellite imagery change detection  
**Recommended stack:** React + TypeScript, ASP.NET Core, Python, PostgreSQL + PostGIS

---

## 1. Purpose and operating principles

ForestGuard is a statewide geospatial monitoring and permit-management platform. It accepts logging permit applications, stores proposed and approved work boundaries, monitors forest-cover change using satellite imagery, compares detected changes with valid permit areas, and routes suspicious changes to authorized officers for review.

The system must **not automatically declare an offence**. Satellite imagery can identify forest-cover change, but change may also result from fire, development, landslides, storms, or other causes. The correct system output is a potential unauthorized clearing alert requiring human verification.

Core principles:

1. Authoritative land and forest status data must determine the legal category of a location.
2. A permit is valid only after approval by the authorized authority and only within its approved boundary and validity period.
3. Every alert must be traceable to source imagery, processing parameters, geometry, and review history.
4. Statewide processing must be tile-based and incremental.
5. Detection performance must be validated against Malaysian tropical-forest examples before operational claims are made.

## 2. Scope and assumptions

### In scope

- All forest categories in Pahang, including Permanent Reserved Forest, government land forest, wildlife reserves, national parks, and other officially classified forest areas where authoritative data is available.
- Company and applicant registration.
- New permit application, document submission, proposed polygon drawing, review, approval, rejection, expiry, and amendment workflow.
- Satellite scene discovery and acquisition when suitable new imagery becomes available.
- Before-and-after forest-cover change detection.
- Spatial comparison of detected changes against forest categories and approved, active permit boundaries.
- Alert triage, officer investigation, evidence management, and reporting.
- Audit trail and role-based access control.

### Important scope boundary

“All forests” is a business requirement, not yet a verified GIS dataset. The project must obtain an authoritative, current, and legally interpretable spatial layer for each forest/land category. Do not infer legal forest status from green pixels in satellite imagery.

### Permit-source decision

New applications are created in ForestGuard. To avoid false alerts from existing valid concessions, provide an officer-only **legacy permit registration/import** capability for permits that remain valid but were issued outside ForestGuard. This does not require a full integration with legacy systems in the MVP.

## 3. Recommended architecture

Use a modular monolith for the business application and a separately deployed Python geospatial processing service. Avoid premature microservices.

```mermaid
flowchart TD
    U[Company Users and Forestry Officers] --> FE[React + TypeScript Web App]
    FE --> API[ASP.NET Core Web API]
    API --> AUTH[Identity and RBAC]
    API --> DB[(PostgreSQL + PostGIS)]
    API --> OBJ[(S3-compatible Object Storage)]
    API --> JOBS[Background Job Scheduler]
    JOBS --> WORKER[Python Geospatial Worker]
    WORKER --> STAC[Copernicus Data Space STAC]
    STAC --> SAT[Sentinel-2 / Sentinel-1 Assets]
    WORKER --> OBJ
    WORKER --> DB
    DB --> API
    API --> FE
```

### Components

| Component | Responsibility | Suggested technology |
|---|---|---|
| Web client | Permit portal, maps, dashboards, review screens | React, TypeScript, Tailwind |
| GIS frontend | Display layers, draw/edit permit polygons, inspect alerts | Leaflet or OpenLayers |
| Application API | Business rules, workflow, validation, reporting | ASP.NET Core Web API |
| Authentication | Login, role and permission enforcement | ASP.NET Core Identity, JWT/cookie auth |
| Spatial database | Users, permits, geometries, detections, audit records | PostgreSQL + PostGIS |
| Processing service | Satellite ingestion, raster processing, change detection | Python |
| Raster tooling | Read, warp, mask, tile, calculate raster indices | GDAL, Rasterio, NumPy |
| Vector tooling | Geometry operations and vectorization | GeoPandas, Shapely |
| Object storage | Raw/derived imagery, evidence, documents | S3-compatible storage |
| Job orchestration | Scheduled catalogue checks, retries, job status | Hangfire or ASP.NET BackgroundService |
| Optional queue | Decouple high-volume processing jobs | Redis / message broker |

### Architectural boundaries

- ASP.NET Core owns users, companies, permits, approvals, alerts, investigations, and audit logs.
- Python owns imagery discovery/acquisition, preprocessing, raster analysis, vectorization, and processing metrics.
- PostGIS owns authoritative spatial queries and spatial relationships.
- Object storage owns large raster files and uploaded evidence. Do not store large GeoTIFF blobs directly in relational tables.
- The frontend must not call Copernicus credentials or processing services directly.

## 4. Main modules

1. **Identity & Access Management**
   - Company users, team leaders, forestry officers, supervisors, and system administrators.
   - Role-based permissions and organization-level data isolation.
   - Secure password/session management and audit events.

2. **Company Management**
   - Company profile, registration details, authorized representatives, and status.
   - Link applicants and team leaders to their company.

3. **Permit Management**
   - New permit applications and supporting documents.
   - Draw proposed polygon on the map.
   - Validate geometry, overlaps, allowed zones, and required attributes.
   - Officer review, request for correction, approval, rejection, expiry, suspension, and amendment.
   - Store submitted geometry separately from the final approved geometry.
   - Officer-only legacy permit registration for valid existing permits.

4. **Forest Geospatial Management**
   - Pahang boundary and forest-category layers.
   - Forest districts, compartments, protected zones, and known forest cover.
   - Dataset source, custodian, date, coordinate reference system, version, and update history.

5. **Satellite Monitoring**
   - Periodic STAC catalogue discovery.
   - Select scenes covering Pahang and relevant tiles.
   - Apply cloud/shadow and data-quality masks.
   - Create consistent baseline and comparison composites.
   - Track coverage gaps and processing status.

6. **Change Detection & Spatial Validation**
   - Detect likely forest-cover loss.
   - Convert raster change masks into polygons.
   - Filter noise and minimum mapping unit.
   - Intersect changes with forest categories and approved permits.
   - Check permit validity on the observation date.
   - Create potential violation alerts, not automatic legal findings.

7. **Enforcement & Reporting**
   - Alert triage, assignment, investigation notes, field verification, and outcome.
   - Evidence package with before/after previews, dates, polygons, source IDs, confidence/quality indicators, and processing version.
   - Exportable reports and audit history.

## 5. Core workflows

### 5.1 Permit workflow

```mermaid
flowchart TD
    A[Company registers] --> B[Applicant creates permit application]
    B --> C[Draw proposed polygon]
    C --> D[Upload required documents]
    D --> E[Submit application]
    E --> F[Officer reviews]
    F -->|More information| B
    F -->|Reject| G[Rejected]
    F -->|Approve| H[Approved boundary and validity recorded]
    H --> I[Permit becomes active within approved dates]
```

The approved boundary must be immutable from the applicant's perspective. Any amendment must create a versioned review event and preserve the prior approved geometry.

### 5.2 Satellite monitoring workflow

```mermaid
flowchart TD
    A[Scheduled catalogue check] --> B{New suitable scene?}
    B -->|No| A
    B -->|Yes| C[Acquire scene assets]
    C --> D[Validate coverage and quality]
    D --> E[Cloud and shadow masking]
    E --> F[Align to common grid]
    F --> G[Build baseline/comparison composites]
    G --> H[Run forest change detection]
    H --> I[Vectorize and filter change areas]
    I --> J[Compare with forest and permit layers]
    J --> K[Create potential alerts]
    K --> L[Officer verification]
```

Process only new suitable observations. A scheduler may check the catalogue daily, but this does not mean a new cloud-free image is guaranteed every day.

### 5.3 Spatial decision logic

| Observation | System treatment |
|---|---|
| Change intersects an active approved permit polygon on the observation date | Record as change within approved area; retain for monitoring |
| Change lies outside all active approved permit polygons | Potential unauthorized clearing alert |
| Change intersects a permit that was expired on the observation date | Potential violation alert for review |
| Change falls in a protected/restricted zone | High-priority review, subject to authoritative zone rules |
| Change is outside known forest layers | Classify as unknown/out-of-scope or data-gap; do not silently discard |
| Image quality is insufficient | No automated decision; mark tile as awaiting suitable imagery |

Permit validation must consider approval status, approved geometry, start/end dates, suspension status, and any applicable restrictions.

## 6. Data requirements

### 6.1 Authoritative geospatial reference data

| Dataset | Required attributes | Purpose | Priority |
|---|---|---|---|
| Pahang state boundary | Geometry, source, version | Overall monitoring boundary | Critical |
| Forest cover baseline | Geometry/raster, observation date, class | Identify forested areas | Critical |
| Permanent Reserved Forest (HSK) | Boundary, gazette/reference ID, status | Legal forest category | Critical |
| Government land forest | Boundary, land status, custodian | Forest category | Critical |
| Wildlife reserves | Boundary, legal designation, status | Protected-area checks | Critical |
| National parks | Boundary, designation, status | Protected-area checks | Critical |
| Other/private forest areas | Boundary, category, legal status | Complete “all forests” scope | High |
| Forest compartments | Compartment ID, district, geometry | Operational reference | High |
| Forest districts | District ID/name, geometry | Assignment and dashboard filters | High |
| Protected/sensitive zones | Zone type, restrictions, geometry | Risk prioritization | High |
| Historical forest cover | Geometry/raster, date, class | Baseline and historical analysis | Critical |
| Existing valid permits/licences | Permit ID, boundary, dates, status | Prevent false alerts from legacy permits | Critical |

For every dataset, capture: custodian, source URL/system, license/permission, date created, date updated, effective date, coordinate reference system (CRS), geometry validity, scale/resolution, completeness, and refresh schedule.

A Pahang Forestry ArcGIS MapServer has been identified as a potential starting point. Its layers include forest cover, Permanent Reserved Forest, compartments, forest districts, logging licences, land-use permits, and encroached areas. Availability does not imply permission, completeness, or current validity; confirm these with the data custodian before operational use.

### 6.2 Permit and company data

**Company**
- Company ID and registered name
- Registration number and registration evidence
- Address and contact details
- Authorized representatives
- Account status and verification status

**Applicant/user**
- User ID, name, email, phone
- Company association
- Role and permission set
- Account verification and status

**Permit application**
- Application ID and permit type
- Applicant and company IDs
- Submission timestamp
- Proposed activity and location
- Proposed polygon and area (hectares)
- Supporting document references
- Application status and review history

**Approved permit**
- Permit number/reference
- Approval authority and officer
- Approved polygon (versioned)
- Valid-from and valid-to dates
- Conditions/restrictions
- Status: active, expired, suspended, revoked, closed
- Approval timestamp and evidence

Do not treat an applicant-drawn polygon as an approved permit boundary.

### 6.3 Satellite data

**Primary:** Sentinel-2 Level-2A surface reflectance.

**Supporting:** Sentinel-1 SAR where optical imagery is blocked by persistent cloud or where radar adds useful evidence.

Store metadata for every scene:
- Provider and collection ID
- Scene/product ID and asset URLs
- Acquisition/observation time
- Tile identifier and spatial footprint
- Cloud-cover metadata and pixel-level quality summary
- Processing level and bands used
- CRS, resolution, nodata and data lineage
- Download/checksum status

A 10 m Sentinel-2 band does not guarantee reliable detection of every 10 m clearing. Detection depends on patch size, shape, canopy, terrain, image quality, temporal spacing, and validation results. Define a minimum detectable clearing area through experiments.

### 6.4 Change-detection and alert data

Each change record should contain:
- Change ID and geometry
- First-observed date and comparison date range
- Estimated area in hectares
- Input scene IDs and baseline/comparison composite IDs
- Detection method and model/software version
- Spectral/change metrics and quality flags
- Confidence or score with documented meaning
- Forest category intersection
- Permit intersection and permit validity result
- Processing job ID and reproducibility metadata

Each alert should contain:
- Alert ID and linked change IDs
- Alert reason and priority
- Affected forest category and district
- Permit match result
- Status: new, assigned, under review, field verification, resolved, dismissed
- Assigned officer, timestamps, notes, and outcome
- Evidence references and audit events

## 7. Initial database design

Suggested logical tables:

| Table | Key fields / purpose |
|---|---|
| `users` | User identity and account status |
| `roles` / `user_roles` | Role-based access |
| `companies` | Registered logging companies |
| `company_members` | User-to-company relationship |
| `permit_applications` | Application metadata and workflow state |
| `permit_application_versions` | Versioned proposed geometry and application changes |
| `permit_documents` | Document metadata and object-storage key |
| `permits` | Approved permit, dates, status, authority |
| `permit_boundary_versions` | Versioned approved geometry |
| `forest_zones` | Forest and protected-area boundaries/categories |
| `forest_compartments` | Compartment reference data |
| `geospatial_datasets` | Provenance and version of imported layers |
| `satellite_scenes` | Scene catalogue and metadata |
| `processing_jobs` | Job status, inputs, outputs, errors, retries |
| `change_detections` | Detected change polygons and metrics |
| `detection_alerts` | Reviewable potential violation alerts |
| `investigation_cases` | Officer investigation and outcome |
| `evidence_files` | Stored imagery, reports, attachments |
| `audit_logs` | Append-only record of sensitive actions |

Use PostGIS geometry columns with a consistent project CRS. Use spatial indexes (GiST) for polygon queries. Store GeoJSON for API interchange where appropriate, but use PostGIS geometry for spatial operations. Large rasters and evidence files belong in object storage, with references and metadata in PostgreSQL.

## 8. Python processing pipeline

Suggested processing stages:

1. **Discovery:** Query STAC by Pahang/tile footprint, collection, date, and quality criteria.
2. **Acquisition:** Download only required assets; verify integrity and record provenance.
3. **Quality control:** Check coverage, nodata, cloud/shadow fraction, and valid pixels.
4. **Preprocessing:** Reproject/align scenes to a common grid and apply masks.
5. **Compositing:** Select comparable seasonal/temporal baseline and comparison observations to reduce phenology effects.
6. **Feature generation:** Calculate appropriate spectral indices and/or model inputs.
7. **Change detection:** Begin with interpretable spectral threshold/baseline methods; evaluate segmentation models only with suitable labelled data.
8. **Post-processing:** Remove noise, apply minimum mapping unit, and vectorize.
9. **Spatial validation:** Intersect with forest categories and permit boundaries using observation-date validity.
10. **Alert creation:** Send candidate changes to the application API with full provenance and quality metadata.

For statewide scale, partition the area into manageable tiles. Make jobs idempotent, retryable, observable, and safe to resume. Avoid reprocessing unchanged historical tiles unless the baseline, algorithm, or input data changes.

## 9. Model strategy and validation

Do not assume YOLO is the right model. The task is multi-temporal forest-cover change detection, not simply object detection.

Recommended MVP sequence:
1. Establish a baseline using Sentinel-2 surface reflectance, cloud/shadow masks, seasonal comparability, and spectral change indicators.
2. Compare results with known forest-loss reference data and manually verified Pahang examples.
3. Collect labelled examples of clear-cut logging and confusing non-logging changes (fire, plantation cycles, development, landslide, storm damage, cloud/shadow artefacts).
4. Evaluate a segmentation/change-detection model if the baseline is insufficient and labelled data is available.
5. Report precision, recall, false-alert rate, area-estimation error, and minimum detectable clearing size.

Do not publish an accuracy percentage until it has been measured on representative, geographically independent Malaysian test data.

## 10. API boundaries

Initial API groups (endpoint names are illustrative):

| Group | Example endpoints |
|---|---|
| Authentication | `POST /api/auth/login`, `POST /api/auth/register` |
| Companies | `GET/POST /api/companies`, `GET /api/companies/{id}` |
| Permits | `POST /api/permit-applications`, `GET /api/permit-applications/{id}` |
| Permit review | `POST /api/permit-applications/{id}/approve`, `/reject`, `/request-information` |
| Permit map | `GET /api/permits/active`, `GET /api/permits/{id}/boundary` |
| Forest layers | `GET /api/forest-zones`, `GET /api/forest-districts` |
| Monitoring | `GET /api/monitoring/coverage`, `GET /api/satellite-scenes` |
| Detections | `GET /api/change-detections`, `GET /api/change-detections/{id}` |
| Alerts | `GET /api/alerts`, `POST /api/alerts/{id}/assign`, `/review` |
| Investigations | `POST /api/investigations`, `PATCH /api/investigations/{id}` |
| Reports | `GET /api/reports/monitoring`, `GET /api/reports/alerts` |

Secure officer-only endpoints. Validate all geometry server-side, including coordinate reference system, geometry validity, allowed area, polygon size, and topology constraints.

## 11. Security, governance, and audit

- Enforce role-based access and company-level data isolation.
- Apply least-privilege access to uploaded permits, imagery, and investigation evidence.
- Validate file type, size, malware scanning policy, and storage access.
- Keep secrets and Copernicus credentials server-side.
- Use signed/short-lived object-storage URLs for private files.
- Log approvals, rejections, geometry edits, permit status changes, alert actions, exports, and administrative changes.
- Preserve version history for submitted and approved geometries.
- Define data retention, backup, disaster recovery, and evidence integrity policies.
- Obtain written permission and licensing terms for authoritative forestry datasets.

## 12. Non-functional requirements

| Area | Requirement |
|---|---|
| Scalability | Tile-based, incremental processing across Pahang |
| Reliability | Retryable jobs, idempotency, failure tracking |
| Traceability | Full scene, algorithm, and processing provenance |
| Spatial performance | Spatial indexes and bounded queries |
| Security | RBAC, organization isolation, secure file access |
| Auditability | Immutable or append-only audit events |
| Accuracy | Measured precision/recall and false-alert rate |
| Availability | Graceful handling of missing/cloudy imagery |
| Maintainability | Modular application and separately testable worker |
| Human oversight | Officer verification before enforcement action |

## 13. Phased implementation plan

### Phase 0 — Data and feasibility (first priority)
- Confirm forest categories and authoritative data custodians.
- Obtain Pahang boundary and available forest/permit layers.
- Confirm access, licensing, freshness, and CRS.
- Select a representative pilot area in Pahang.
- Acquire at least one suitable before/after Sentinel-2 pair.
- Run a small change-detection experiment and inspect results manually.

**Exit criteria:** Data can be acquired, aligned, masked, compared, and exported as a georeferenced change layer. Known false positives and limitations are documented.

### Phase 1 — GIS foundation
- Set up PostgreSQL/PostGIS.
- Import and validate reference boundaries.
- Build map layer API and map interface.
- Add dataset provenance and versioning.

### Phase 2 — Permit workflow
- Company and user registration.
- Application and document submission.
- Polygon drawing and geometry validation.
- Officer review and approval.
- Approved-boundary versioning and legacy permit registration.

### Phase 3 — Satellite processing MVP
- STAC discovery and scene metadata.
- Acquisition and cloud masking.
- Tile-based baseline/comparison pipeline.
- Initial change detection and GeoTIFF/GeoJSON outputs.
- Processing job tracking.

### Phase 4 — Permit-aware detection
- Spatial intersection with forest categories.
- Compare against approved permits valid on the observation date.
- Generate candidate alerts and evidence packages.

### Phase 5 — Enforcement dashboard
- Alert triage and assignment.
- Investigation workflow and officer outcomes.
- Reports, filters, map visualizations, and audit history.

### Phase 6 — Statewide operationalization
- Expand validated processing across all supported forest categories.
- Monitor data gaps and pipeline failures.
- Optimize concurrency, storage, and job scheduling.
- Add Sentinel-1 support where justified by cloud-related gaps.
- Establish operational accuracy and review KPIs.

## 14. Risks and unresolved decisions

| Risk / unknown | Why it matters | Required action |
|---|---|---|
| “All forests” not represented by one complete layer | Missing categories create blind spots | Obtain authoritative layers and category definitions |
| Existing valid permits absent from ForestGuard | Legitimate activity may be flagged | Register/import active legacy permits |
| Cloud cover and revisit gaps | Delayed or missing observations | Quality gates and optional SAR support |
| Small clearings below practical resolution | Missed detections | Define minimum mapping unit through testing |
| Tropical vegetation and seasonal changes | False positives | Seasonal composites and local validation |
| Non-logging causes of forest loss | False accusations | Human review and field verification |
| Data licensing/access | Legal and operational dependency | Obtain written approval from data custodians |
| Permit boundary amendments | Incorrect historical matching | Version geometries and use observation-date validity |

### Decisions required from the client / forestry authority

1. Exact legal and operational definition of “all forests”.
2. Authoritative custodian and update frequency for each forest-category layer.
3. Authority responsible for permit approval and its workflow.
4. Required permit documents, conditions, and validity rules.
5. Whether active legacy permits can be registered/imported.
6. Minimum clearing size and acceptable alert delay.
7. Access to verified examples of legal logging, illegal clearing, and non-logging forest loss.
8. Who can access sensitive imagery, permit records, and investigation evidence.

---

## 15. Recommended immediate next action

Do not start by building every dashboard page. First run **Phase 0** on a representative Pahang pilot area. Prove that Sentinel-2 imagery can reveal meaningful clear-cut changes under local cloud, terrain, and vegetation conditions, and that official permit/forest boundaries can be overlaid correctly. The outcome should determine the detection method, minimum detectable area, processing cadence, and realistic operational scope.
