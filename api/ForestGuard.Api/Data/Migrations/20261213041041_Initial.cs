using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ForestGuard.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:postgis", ",,");

            migrationBuilder.CreateTable(
                name: "admin_areas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    dataset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    code = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    parent_name = table.Column<string>(type: "text", nullable: true),
                    geometry = table.Column<MultiPolygon>(type: "geometry(MultiPolygon,4326)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_admin_areas", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "audit_logs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    user_email = table.Column<string>(type: "text", nullable: true),
                    action = table.Column<string>(type: "text", nullable: false),
                    entity_type = table.Column<string>(type: "text", nullable: false),
                    entity_id = table.Column<string>(type: "text", nullable: true),
                    details = table.Column<string>(type: "jsonb", nullable: true),
                    ip_address = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_audit_logs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "change_detections",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    job_id = table.Column<Guid>(type: "uuid", nullable: false),
                    geometry = table.Column<MultiPolygon>(type: "geometry(MultiPolygon,4326)", nullable: false),
                    area_ha = table.Column<double>(type: "double precision", nullable: false),
                    first_observed = table.Column<DateOnly>(type: "date", nullable: false),
                    last_observed = table.Column<DateOnly>(type: "date", nullable: false),
                    baseline_start = table.Column<DateOnly>(type: "date", nullable: false),
                    baseline_end = table.Column<DateOnly>(type: "date", nullable: false),
                    algorithm = table.Column<string>(type: "text", nullable: false),
                    algorithm_version = table.Column<string>(type: "text", nullable: false),
                    mean_delta_ndvi = table.Column<double>(type: "double precision", nullable: false),
                    mean_delta_nbr = table.Column<double>(type: "double precision", nullable: false),
                    mean_ndvi_before = table.Column<double>(type: "double precision", nullable: false),
                    mean_ndvi_after = table.Column<double>(type: "double precision", nullable: false),
                    min_observations = table.Column<int>(type: "integer", nullable: false),
                    score = table.Column<double>(type: "double precision", nullable: false),
                    quality_flags = table.Column<List<string>>(type: "text[]", nullable: false),
                    forest_category = table.Column<string>(type: "text", nullable: false),
                    forest_zone_id = table.Column<Guid>(type: "uuid", nullable: true),
                    forest_zone_name = table.Column<string>(type: "text", nullable: true),
                    in_protected_zone = table.Column<bool>(type: "boolean", nullable: false),
                    district = table.Column<string>(type: "text", nullable: true),
                    permit_match = table.Column<string>(type: "text", nullable: false),
                    permit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    permit_no = table.Column<string>(type: "text", nullable: true),
                    permit_overlap_fraction = table.Column<double>(type: "double precision", nullable: false),
                    area_outside_permit_ha = table.Column<double>(type: "double precision", nullable: false),
                    evidence_key = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_change_detections", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "companies",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    registration_no = table.Column<string>(type: "text", nullable: false),
                    address = table.Column<string>(type: "text", nullable: false),
                    contact_email = table.Column<string>(type: "text", nullable: false),
                    contact_phone = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    verified_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    verified_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_companies", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "evidence_files",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    change_detection_id = table.Column<Guid>(type: "uuid", nullable: true),
                    case_id = table.Column<Guid>(type: "uuid", nullable: true),
                    job_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kind = table.Column<string>(type: "text", nullable: false),
                    file_name = table.Column<string>(type: "text", nullable: false),
                    content_type = table.Column<string>(type: "text", nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    storage_key = table.Column<string>(type: "text", nullable: false),
                    sha256 = table.Column<string>(type: "text", nullable: false),
                    uploaded_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_evidence_files", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "forest_zones",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    dataset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    reference_id = table.Column<string>(type: "text", nullable: true),
                    legal_status = table.Column<string>(type: "text", nullable: true),
                    restrictions = table.Column<string>(type: "text", nullable: true),
                    is_protected = table.Column<bool>(type: "boolean", nullable: false),
                    geometry = table.Column<MultiPolygon>(type: "geometry(MultiPolygon,4326)", nullable: false),
                    properties = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_forest_zones", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "geospatial_datasets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    layer = table.Column<string>(type: "text", nullable: false),
                    custodian = table.Column<string>(type: "text", nullable: false),
                    source_url = table.Column<string>(type: "text", nullable: true),
                    license = table.Column<string>(type: "text", nullable: true),
                    is_authoritative = table.Column<bool>(type: "boolean", nullable: false),
                    source_crs = table.Column<string>(type: "text", nullable: false),
                    version = table.Column<string>(type: "text", nullable: false),
                    effective_date = table.Column<DateOnly>(type: "date", nullable: true),
                    refresh_schedule = table.Column<string>(type: "text", nullable: true),
                    feature_count = table.Column<int>(type: "integer", nullable: false),
                    invalid_geometries_repaired = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    notes = table.Column<string>(type: "text", nullable: true),
                    imported_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    imported_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_geospatial_datasets", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "job_scenes",
                columns: table => new
                {
                    job_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scene_id = table.Column<string>(type: "text", nullable: false),
                    period = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_job_scenes", x => new { x.job_id, x.scene_id, x.period });
                });

            migrationBuilder.CreateTable(
                name: "monitoring_tiles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "text", nullable: false),
                    geometry = table.Column<Polygon>(type: "geometry(Polygon,4326)", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    last_status = table.Column<string>(type: "text", nullable: false),
                    last_processed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    last_comparison_end = table.Column<DateOnly>(type: "date", nullable: true),
                    last_valid_fraction = table.Column<double>(type: "double precision", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_monitoring_tiles", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "satellite_scenes",
                columns: table => new
                {
                    id = table.Column<string>(type: "text", nullable: false),
                    provider = table.Column<string>(type: "text", nullable: false),
                    collection = table.Column<string>(type: "text", nullable: false),
                    acquired_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    mgrs_tile = table.Column<string>(type: "text", nullable: true),
                    cloud_cover = table.Column<double>(type: "double precision", nullable: true),
                    processing_baseline = table.Column<string>(type: "text", nullable: true),
                    footprint = table.Column<Geometry>(type: "geometry(Geometry,4326)", nullable: true),
                    assets = table.Column<string>(type: "jsonb", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_satellite_scenes", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    full_name = table.Column<string>(type: "text", nullable: false),
                    phone = table.Column<string>(type: "text", nullable: true),
                    password_hash = table.Column<string>(type: "text", nullable: false),
                    roles = table.Column<List<string>>(type: "text[]", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_login_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_users", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "permits",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    permit_no = table.Column<string>(type: "text", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: true),
                    company_id = table.Column<Guid>(type: "uuid", nullable: true),
                    holder_name = table.Column<string>(type: "text", nullable: false),
                    permit_type = table.Column<string>(type: "text", nullable: false),
                    is_legacy = table.Column<bool>(type: "boolean", nullable: false),
                    approval_authority = table.Column<string>(type: "text", nullable: false),
                    approved_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    approved_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    conditions = table.Column<string>(type: "text", nullable: true),
                    current_boundary_version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_permits", x => x.id);
                    table.ForeignKey(
                        name: "fk_permits_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "processing_jobs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    job_type = table.Column<string>(type: "text", nullable: false),
                    tile_id = table.Column<Guid>(type: "uuid", nullable: true),
                    area = table.Column<Polygon>(type: "geometry(Polygon,4326)", nullable: false),
                    before_start = table.Column<DateOnly>(type: "date", nullable: false),
                    before_end = table.Column<DateOnly>(type: "date", nullable: false),
                    after_start = table.Column<DateOnly>(type: "date", nullable: false),
                    after_end = table.Column<DateOnly>(type: "date", nullable: false),
                    parameters = table.Column<string>(type: "jsonb", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    max_attempts = table.Column<int>(type: "integer", nullable: false),
                    claimed_by = table.Column<string>(type: "text", nullable: true),
                    claimed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    finished_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    message = table.Column<string>(type: "text", nullable: true),
                    error = table.Column<string>(type: "text", nullable: true),
                    stats = table.Column<string>(type: "jsonb", nullable: true),
                    provenance = table.Column<string>(type: "jsonb", nullable: true),
                    overview_key = table.Column<string>(type: "text", nullable: true),
                    requested_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_processing_jobs", x => x.id);
                    table.ForeignKey(
                        name: "fk_processing_jobs_monitoring_tiles_tile_id",
                        column: x => x.tile_id,
                        principalTable: "monitoring_tiles",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "company_members",
                columns: table => new
                {
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    member_role = table.Column<string>(type: "text", nullable: false),
                    is_authorized_representative = table.Column<bool>(type: "boolean", nullable: false),
                    joined_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_company_members", x => new { x.company_id, x.user_id });
                    table.ForeignKey(
                        name: "fk_company_members_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_company_members_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "detection_alerts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reference_no = table.Column<string>(type: "text", nullable: false),
                    change_detection_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false),
                    priority = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    forest_category = table.Column<string>(type: "text", nullable: false),
                    district = table.Column<string>(type: "text", nullable: true),
                    permit_match = table.Column<string>(type: "text", nullable: false),
                    assigned_to_id = table.Column<Guid>(type: "uuid", nullable: true),
                    outcome = table.Column<string>(type: "text", nullable: true),
                    resolution_note = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_detection_alerts", x => x.id);
                    table.ForeignKey(
                        name: "fk_detection_alerts_change_detections_change_detection_id",
                        column: x => x.change_detection_id,
                        principalTable: "change_detections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_detection_alerts_users_assigned_to_id",
                        column: x => x.assigned_to_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "permit_applications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reference_no = table.Column<string>(type: "text", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    applicant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    permit_type = table.Column<string>(type: "text", nullable: false),
                    activity_description = table.Column<string>(type: "text", nullable: false),
                    location_description = table.Column<string>(type: "text", nullable: false),
                    requested_start = table.Column<DateOnly>(type: "date", nullable: false),
                    requested_end = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    current_version = table.Column<int>(type: "integer", nullable: false),
                    submitted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    assigned_officer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_permit_applications", x => x.id);
                    table.ForeignKey(
                        name: "fk_permit_applications_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_permit_applications_users_applicant_id",
                        column: x => x.applicant_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "permit_boundary_versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    permit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    geometry = table.Column<MultiPolygon>(type: "geometry(MultiPolygon,4326)", nullable: false),
                    area_ha = table.Column<double>(type: "double precision", nullable: false),
                    effective_from = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    effective_to = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    reason = table.Column<string>(type: "text", nullable: false),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_permit_boundary_versions", x => x.id);
                    table.ForeignKey(
                        name: "fk_permit_boundary_versions_permits_permit_id",
                        column: x => x.permit_id,
                        principalTable: "permits",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "permit_status_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    permit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    effective_from = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: true),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_permit_status_events", x => x.id);
                    table.ForeignKey(
                        name: "fk_permit_status_events_permits_permit_id",
                        column: x => x.permit_id,
                        principalTable: "permits",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "investigation_cases",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    case_no = table.Column<string>(type: "text", nullable: false),
                    alert_id = table.Column<Guid>(type: "uuid", nullable: false),
                    opened_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    lead_officer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    field_visit_date = table.Column<DateOnly>(type: "date", nullable: true),
                    findings = table.Column<string>(type: "text", nullable: true),
                    outcome = table.Column<string>(type: "text", nullable: true),
                    closed_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    closed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_investigation_cases", x => x.id);
                    table.ForeignKey(
                        name: "fk_investigation_cases_detection_alerts_alert_id",
                        column: x => x.alert_id,
                        principalTable: "detection_alerts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "application_reviews",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "text", nullable: false),
                    comment = table.Column<string>(type: "text", nullable: true),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_name = table.Column<string>(type: "text", nullable: true),
                    version = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_application_reviews", x => x.id);
                    table.ForeignKey(
                        name: "fk_application_reviews_permit_applications_application_id",
                        column: x => x.application_id,
                        principalTable: "permit_applications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "permit_application_versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    geometry = table.Column<MultiPolygon>(type: "geometry(MultiPolygon,4326)", nullable: false),
                    area_ha = table.Column<double>(type: "double precision", nullable: false),
                    change_note = table.Column<string>(type: "text", nullable: true),
                    created_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_permit_application_versions", x => x.id);
                    table.ForeignKey(
                        name: "fk_permit_application_versions_permit_applications_application",
                        column: x => x.application_id,
                        principalTable: "permit_applications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "permit_documents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_type = table.Column<string>(type: "text", nullable: false),
                    file_name = table.Column<string>(type: "text", nullable: false),
                    content_type = table.Column<string>(type: "text", nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    storage_key = table.Column<string>(type: "text", nullable: false),
                    sha256 = table.Column<string>(type: "text", nullable: false),
                    uploaded_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uploaded_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_permit_documents", x => x.id);
                    table.ForeignKey(
                        name: "fk_permit_documents_permit_applications_application_id",
                        column: x => x.application_id,
                        principalTable: "permit_applications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "case_notes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    author_name = table.Column<string>(type: "text", nullable: false),
                    text = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_case_notes", x => x.id);
                    table.ForeignKey(
                        name: "fk_case_notes_investigation_cases_case_id",
                        column: x => x.case_id,
                        principalTable: "investigation_cases",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_admin_areas_geometry",
                table: "admin_areas",
                column: "geometry")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_admin_areas_kind",
                table: "admin_areas",
                column: "kind");

            migrationBuilder.CreateIndex(
                name: "ix_application_reviews_application_id",
                table: "application_reviews",
                column: "application_id");

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_at",
                table: "audit_logs",
                column: "at");

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_entity_type_entity_id",
                table: "audit_logs",
                columns: new[] { "entity_type", "entity_id" });

            migrationBuilder.CreateIndex(
                name: "ix_case_notes_case_id",
                table: "case_notes",
                column: "case_id");

            migrationBuilder.CreateIndex(
                name: "ix_change_detections_geometry",
                table: "change_detections",
                column: "geometry")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_change_detections_job_id",
                table: "change_detections",
                column: "job_id");

            migrationBuilder.CreateIndex(
                name: "ix_companies_registration_no",
                table: "companies",
                column: "registration_no",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_company_members_user_id",
                table: "company_members",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_detection_alerts_assigned_to_id",
                table: "detection_alerts",
                column: "assigned_to_id");

            migrationBuilder.CreateIndex(
                name: "ix_detection_alerts_change_detection_id",
                table: "detection_alerts",
                column: "change_detection_id");

            migrationBuilder.CreateIndex(
                name: "ix_detection_alerts_reference_no",
                table: "detection_alerts",
                column: "reference_no",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_detection_alerts_status",
                table: "detection_alerts",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_forest_zones_category",
                table: "forest_zones",
                column: "category");

            migrationBuilder.CreateIndex(
                name: "ix_forest_zones_geometry",
                table: "forest_zones",
                column: "geometry")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_investigation_cases_alert_id",
                table: "investigation_cases",
                column: "alert_id");

            migrationBuilder.CreateIndex(
                name: "ix_investigation_cases_case_no",
                table: "investigation_cases",
                column: "case_no",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_monitoring_tiles_code",
                table: "monitoring_tiles",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_monitoring_tiles_geometry",
                table: "monitoring_tiles",
                column: "geometry")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_permit_application_versions_application_id_version",
                table: "permit_application_versions",
                columns: new[] { "application_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_permit_application_versions_geometry",
                table: "permit_application_versions",
                column: "geometry")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_permit_applications_applicant_id",
                table: "permit_applications",
                column: "applicant_id");

            migrationBuilder.CreateIndex(
                name: "ix_permit_applications_company_id",
                table: "permit_applications",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_permit_applications_reference_no",
                table: "permit_applications",
                column: "reference_no",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_permit_boundary_versions_geometry",
                table: "permit_boundary_versions",
                column: "geometry")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_permit_boundary_versions_permit_id_version",
                table: "permit_boundary_versions",
                columns: new[] { "permit_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_permit_documents_application_id",
                table: "permit_documents",
                column: "application_id");

            migrationBuilder.CreateIndex(
                name: "ix_permit_status_events_permit_id",
                table: "permit_status_events",
                column: "permit_id");

            migrationBuilder.CreateIndex(
                name: "ix_permits_company_id",
                table: "permits",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_permits_permit_no",
                table: "permits",
                column: "permit_no",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_processing_jobs_idempotency_key",
                table: "processing_jobs",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_processing_jobs_status",
                table: "processing_jobs",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_processing_jobs_tile_id",
                table: "processing_jobs",
                column: "tile_id");

            migrationBuilder.CreateIndex(
                name: "ix_satellite_scenes_acquired_at",
                table: "satellite_scenes",
                column: "acquired_at");

            migrationBuilder.CreateIndex(
                name: "ix_users_email",
                table: "users",
                column: "email",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "admin_areas");

            migrationBuilder.DropTable(
                name: "application_reviews");

            migrationBuilder.DropTable(
                name: "audit_logs");

            migrationBuilder.DropTable(
                name: "case_notes");

            migrationBuilder.DropTable(
                name: "company_members");

            migrationBuilder.DropTable(
                name: "evidence_files");

            migrationBuilder.DropTable(
                name: "forest_zones");

            migrationBuilder.DropTable(
                name: "geospatial_datasets");

            migrationBuilder.DropTable(
                name: "job_scenes");

            migrationBuilder.DropTable(
                name: "permit_application_versions");

            migrationBuilder.DropTable(
                name: "permit_boundary_versions");

            migrationBuilder.DropTable(
                name: "permit_documents");

            migrationBuilder.DropTable(
                name: "permit_status_events");

            migrationBuilder.DropTable(
                name: "processing_jobs");

            migrationBuilder.DropTable(
                name: "satellite_scenes");

            migrationBuilder.DropTable(
                name: "investigation_cases");

            migrationBuilder.DropTable(
                name: "permit_applications");

            migrationBuilder.DropTable(
                name: "permits");

            migrationBuilder.DropTable(
                name: "monitoring_tiles");

            migrationBuilder.DropTable(
                name: "detection_alerts");

            migrationBuilder.DropTable(
                name: "companies");

            migrationBuilder.DropTable(
                name: "change_detections");

            migrationBuilder.DropTable(
                name: "users");
        }
    }
}
