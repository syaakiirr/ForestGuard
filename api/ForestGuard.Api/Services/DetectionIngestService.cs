using System.Text.Json;
using System.Text.Json.Serialization;
using ForestGuard.Api.Data;
using ForestGuard.Api.Domain;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace ForestGuard.Api.Services;

public class WorkerSceneDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("datetime")] public DateTime? Datetime { get; set; }
    [JsonPropertyName("cloud_cover")] public double? CloudCover { get; set; }
    [JsonPropertyName("tile")] public string? Tile { get; set; }
    [JsonPropertyName("processing_baseline")] public string? ProcessingBaseline { get; set; }
    [JsonPropertyName("footprint")] public JsonElement? Footprint { get; set; }
    [JsonPropertyName("assets")] public Dictionary<string, string>? Assets { get; set; }
    [JsonPropertyName("collection")] public string Collection { get; set; } = "sentinel-2-l2a";
    [JsonPropertyName("provider")] public string Provider { get; set; } = "planetary-computer";
}

public class WorkerChangeDto
{
    [JsonPropertyName("geometry")] public JsonElement Geometry { get; set; }
    [JsonPropertyName("area_ha")] public double AreaHa { get; set; }
    [JsonPropertyName("mean_dndvi")] public double MeanDndvi { get; set; }
    [JsonPropertyName("mean_dnbr")] public double MeanDnbr { get; set; }
    [JsonPropertyName("mean_ndvi_before")] public double MeanNdviBefore { get; set; }
    [JsonPropertyName("mean_ndvi_after")] public double MeanNdviAfter { get; set; }
    [JsonPropertyName("min_observations")] public int MinObservations { get; set; }
    [JsonPropertyName("score")] public double Score { get; set; }
    [JsonPropertyName("quality_flags")] public List<string> QualityFlags { get; set; } = [];
    [JsonPropertyName("first_observed")] public DateOnly? FirstObserved { get; set; }
    [JsonPropertyName("last_observed")] public DateOnly? LastObserved { get; set; }
    [JsonPropertyName("evidence_file")] public string? EvidenceFile { get; set; }
}

public class WorkerResultDto
{
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("message")] public string? Message { get; set; }
    [JsonPropertyName("stats")] public JsonElement? Stats { get; set; }
    [JsonPropertyName("provenance")] public JsonElement? Provenance { get; set; }
    [JsonPropertyName("before_scenes")] public List<WorkerSceneDto> BeforeScenes { get; set; } = [];
    [JsonPropertyName("after_scenes")] public List<WorkerSceneDto> AfterScenes { get; set; } = [];
    [JsonPropertyName("after_dates")] public List<string> AfterDates { get; set; } = [];
    [JsonPropertyName("changes")] public List<WorkerChangeDto> Changes { get; set; } = [];
}

public record IngestSummary(int Changes, int Alerts, int RepeatObservations, int WithinPermit);

/// <summary>Turns worker output into change records, permit-aware assessments and alerts (idempotent per job).</summary>
public class DetectionIngestService(AppDbContext db, SpatialValidationService spatial, IObjectStorage storage, AuditService audit, ILogger<DetectionIngestService> log)
{
    public const double RepeatOverlap = 0.5;
    public const int RepeatLookbackDays = 400;

    public async Task<IngestSummary> IngestAsync(ProcessingJob job, WorkerResultDto r, IReadOnlyDictionary<string, IFormFile> files, CancellationToken ct = default)
    {
        if (job.Status is JobStatus.Completed or JobStatus.InsufficientImagery or JobStatus.NoScenes)
            throw new DomainException($"Job already finished ({job.Status})");

        job.Status = r.Status switch
        {
            "completed" => JobStatus.Completed,
            "insufficient_imagery" => JobStatus.InsufficientImagery,
            "no_scenes" => JobStatus.NoScenes,
            _ => throw new ValidationException($"Unknown status '{r.Status}'"),
        };
        job.Message = r.Message;
        job.Stats = r.Stats?.GetRawText();
        job.Provenance = r.Provenance?.GetRawText();
        job.FinishedAt = DateTime.UtcNow;

        await UpsertScenesAsync(job, r.BeforeScenes, "before", ct);
        await UpsertScenesAsync(job, r.AfterScenes, "after", ct);

        if (files.TryGetValue("overview.png", out var ov))
        {
            await using var s = ov.OpenReadStream();
            job.OverviewKey = (await storage.PutAsync($"jobs/{job.Id}/overview.png", s, "image/png", ct)).Key;
        }
        foreach (var name in new[] { "change_mask.tif", "dndvi.tif", "changes.geojson" })
        {
            if (!files.TryGetValue(name, out var f)) continue;
            await using var s = f.OpenReadStream();
            var so = await storage.PutAsync($"jobs/{job.Id}/{name}", s, f.ContentType, ct);
            db.EvidenceFiles.Add(new EvidenceFile { JobId = job.Id, Kind = name.EndsWith(".tif") ? "Raster" : "Vector", FileName = name, ContentType = f.ContentType, SizeBytes = so.Size, StorageKey = so.Key, Sha256 = so.Sha256 });
        }

        int alerts = 0, repeats = 0, within = 0;
        var algo = r.Provenance is { } pv && pv.TryGetProperty("algorithm", out var a) ? a.GetString() ?? "" : "";
        var algoVer = r.Provenance is { } pv2 && pv2.TryGetProperty("algorithm_version", out var av) ? av.GetString() ?? "" : "";

        foreach (var c in r.Changes)
        {
            MultiPolygon g;
            try { g = GeometryService.Repair(GeometryService.ParsePolygonal(c.Geometry)); }
            catch (Exception e) { log.LogWarning("Skipping invalid change geometry in job {Job}: {Err}", job.Id, e.Message); continue; }

            var first = c.FirstObserved ?? job.AfterStart;
            var last = c.LastObserved ?? job.AfterEnd;
            var cd = new ChangeDetection
            {
                JobId = job.Id, Geometry = g, AreaHa = c.AreaHa, FirstObserved = first, LastObserved = last,
                BaselineStart = job.BeforeStart, BaselineEnd = job.BeforeEnd, Algorithm = algo, AlgorithmVersion = algoVer,
                MeanDeltaNdvi = c.MeanDndvi, MeanDeltaNbr = c.MeanDnbr, MeanNdviBefore = c.MeanNdviBefore,
                MeanNdviAfter = c.MeanNdviAfter, MinObservations = c.MinObservations, Score = c.Score,
                QualityFlags = [.. c.QualityFlags],
            };

            var since = DateTime.UtcNow.AddDays(-RepeatLookbackDays);
            var repeatOf = await db.Database.SqlQuery<Guid>($@"
                SELECT c.id AS ""Value"" FROM change_detections c
                WHERE c.created_at >= {since} AND c.job_id <> {job.Id} AND ST_Intersects(c.geometry, {g})
                  AND ST_Area(ST_Intersection(c.geometry, {g})) / NULLIF(ST_Area({g}), 0) >= {RepeatOverlap}
                ORDER BY c.created_at LIMIT 1").ToListAsync(ct);

            var asm = await spatial.AssessAsync(g, c.AreaHa, job.BeforeEnd, last, ct);
            cd.ForestCategory = asm.ForestCategory; cd.ForestZoneId = asm.ForestZoneId; cd.ForestZoneName = asm.ForestZoneName;
            cd.InProtectedZone = asm.InProtectedZone; cd.District = asm.District; cd.PermitMatch = asm.PermitMatch;
            cd.PermitId = asm.PermitId; cd.PermitNo = asm.PermitNo; cd.PermitOverlapFraction = asm.OverlapFraction;
            cd.AreaOutsidePermitHa = asm.AreaOutsideHa;

            if (c.EvidenceFile is not null && files.TryGetValue(c.EvidenceFile, out var ef))
            {
                await using var s = ef.OpenReadStream();
                var so = await storage.PutAsync($"jobs/{job.Id}/changes/{cd.Id}.png", s, "image/png", ct);
                cd.EvidenceKey = so.Key;
                db.EvidenceFiles.Add(new EvidenceFile { ChangeDetectionId = cd.Id, JobId = job.Id, Kind = "BeforeAfterPanel", FileName = ef.FileName, ContentType = "image/png", SizeBytes = so.Size, StorageKey = so.Key, Sha256 = so.Sha256 });
            }

            if (repeatOf.Count > 0)
            {
                cd.QualityFlags.Add("repeat_observation");
                cd.QualityFlags.Add($"repeat_of:{repeatOf[0]}");
                repeats++;
            }
            db.ChangeDetections.Add(cd);

            if (asm.PermitMatch == PermitMatch.WithinActivePermit) within++;
            if (asm.RaiseAlert && repeatOf.Count == 0)
            {
                db.DetectionAlerts.Add(new DetectionAlert
                {
                    ReferenceNo = RefNo.New("ALR"), ChangeDetectionId = cd.Id, Reason = asm.Reason, Priority = asm.Priority,
                    ForestCategory = asm.ForestCategory, District = asm.District, PermitMatch = asm.PermitMatch,
                });
                alerts++;
            }
        }

        if (job.TileId is { } tid && await db.MonitoringTiles.FindAsync([tid], ct) is { } tile)
        {
            tile.LastProcessedAt = DateTime.UtcNow;
            tile.LastStatus = job.Status switch
            {
                JobStatus.Completed => "Completed",
                _ => "AwaitingImagery",
            };
            if (job.Status == JobStatus.Completed) tile.LastComparisonEnd = job.AfterEnd;
            if (r.Stats is { } st && st.TryGetProperty("valid_after", out var va) && va.TryGetDouble(out var vf)) tile.LastValidFraction = vf;
        }

        audit.Log("JobCompleted", nameof(ProcessingJob), job.Id, new { job.Status, changes = r.Changes.Count, alerts, repeats, within });
        await db.SaveChangesAsync(ct);
        return new IngestSummary(r.Changes.Count, alerts, repeats, within);
    }

    private async Task UpsertScenesAsync(ProcessingJob job, List<WorkerSceneDto> scenes, string period, CancellationToken ct)
    {
        foreach (var s in scenes)
        {
            if (string.IsNullOrEmpty(s.Id)) continue;
            if (await db.SatelliteScenes.FindAsync([s.Id], ct) is null)
            {
                Geometry? fp = null;
                if (s.Footprint is { } f)
                {
                    try { fp = f.Deserialize<Geometry>(GeometryService.GeoJson); if (fp is not null) fp.SRID = AppDbContext.Srid; } catch { /* keep null */ }
                }
                db.SatelliteScenes.Add(new SatelliteScene
                {
                    Id = s.Id, Provider = s.Provider, Collection = s.Collection, AcquiredAt = (s.Datetime ?? DateTime.UtcNow).ToUniversalTime(),
                    MgrsTile = s.Tile, CloudCover = s.CloudCover, ProcessingBaseline = s.ProcessingBaseline, Footprint = fp,
                    Assets = s.Assets is null ? null : JsonSerializer.Serialize(s.Assets),
                });
            }
            if (!await db.JobScenes.AnyAsync(j => j.JobId == job.Id && j.SceneId == s.Id && j.Period == period, ct)
                && !db.JobScenes.Local.Any(j => j.JobId == job.Id && j.SceneId == s.Id && j.Period == period))
                db.JobScenes.Add(new JobScene { JobId = job.Id, SceneId = s.Id, Period = period });
        }
    }
}
