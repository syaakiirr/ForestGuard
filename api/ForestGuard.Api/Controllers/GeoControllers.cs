using System.Text.Json;
using ForestGuard.Api.Data;
using ForestGuard.Api.Domain;
using ForestGuard.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NetTopologySuite.Geometries;

namespace ForestGuard.Api.Controllers;

public static class Bbox
{
    public static Polygon? Parse(string? bbox)
    {
        if (string.IsNullOrWhiteSpace(bbox)) return null;
        var p = bbox.Split(',').Select(s => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        if (p.Length != 4 || p[0] >= p[2] || p[1] >= p[3]) throw new ValidationException("bbox must be west,south,east,north");
        var poly = GeometryService.Factory.CreatePolygon([new(p[0], p[1]), new(p[2], p[1]), new(p[2], p[3]), new(p[0], p[3]), new(p[0], p[1])]);
        poly.SRID = AppDbContext.Srid;
        return poly;
    }
}

[ApiController, Route("api"), Authorize]
public class ForestLayersController(AppDbContext db) : ControllerBase
{
    [HttpGet("state-boundary")]
    public async Task<IActionResult> StateBoundary()
    {
        var rows = await db.AdminAreas.Where(a => a.Kind == "StateBoundary")
            .Join(db.GeospatialDatasets.Where(d => d.IsActive), a => a.DatasetId, d => d.Id, (a, d) => new { a.Name, a.Geometry, Dataset = d.Name, d.IsAuthoritative })
            .ToListAsync();
        return Ok(new { type = "FeatureCollection", features = rows.Select(r => new { type = "Feature", geometry = (Geometry)r.Geometry, properties = new { r.Name, r.Dataset, r.IsAuthoritative } }) });
    }

    [HttpGet("forest-zones")]
    public async Task<IActionResult> Zones([FromQuery] string? bbox, [FromQuery] string? category)
    {
        var q = db.ForestZones.Join(db.GeospatialDatasets.Where(d => d.IsActive), z => z.DatasetId, d => d.Id, (z, d) => new { z, d });
        if (Bbox.Parse(bbox) is { } b) q = q.Where(x => x.z.Geometry.Intersects(b));
        if (!string.IsNullOrEmpty(category)) q = q.Where(x => x.z.Category == category);
        var rows = await q.Take(5000).Select(x => new { x.z.Id, x.z.Name, x.z.Category, x.z.ReferenceId, x.z.LegalStatus, x.z.IsProtected, x.z.Geometry, Dataset = x.d.Name, x.d.IsAuthoritative }).ToListAsync();
        return Ok(new { type = "FeatureCollection", features = rows.Select(r => new { type = "Feature", geometry = (Geometry)r.Geometry, properties = new { r.Id, r.Name, r.Category, r.ReferenceId, r.LegalStatus, r.IsProtected, r.Dataset, r.IsAuthoritative } }) });
    }

    [HttpGet("forest-districts")]
    public Task<IActionResult> Districts([FromQuery] string? bbox) => Areas("ForestDistrict", bbox);

    [HttpGet("forest-compartments")]
    public Task<IActionResult> Compartments([FromQuery] string? bbox) => Areas("ForestCompartment", bbox);

    private async Task<IActionResult> Areas(string kind, string? bbox)
    {
        var q = db.AdminAreas.Where(a => a.Kind == kind).Join(db.GeospatialDatasets.Where(d => d.IsActive), a => a.DatasetId, d => d.Id, (a, d) => a);
        if (Bbox.Parse(bbox) is { } b) q = q.Where(a => a.Geometry.Intersects(b));
        var rows = await q.Take(5000).Select(a => new { a.Id, a.Code, a.Name, a.ParentName, a.Geometry }).ToListAsync();
        return Ok(new { type = "FeatureCollection", features = rows.Select(r => new { type = "Feature", geometry = (Geometry)r.Geometry, properties = new { r.Id, r.Code, r.Name, r.ParentName } }) });
    }
}

[ApiController, Route("api/datasets"), Authorize(Roles = Roles.Staff)]
public class DatasetsController(AppDbContext db, DatasetImportService importer, CurrentUser me, AuditService audit) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List() => Ok(await db.GeospatialDatasets.OrderByDescending(d => d.ImportedAt).ToListAsync());

    [HttpPost("import"), Authorize(Roles = Roles.Admin), RequestSizeLimit(200 * 1024 * 1024)]
    public async Task<IActionResult> Import([FromForm] DatasetImportRequest meta, IFormFile file)
    {
        await using var s = file.OpenReadStream();
        var ds = await importer.ImportAsync(s, meta, me.Id);
        return Ok(ds);
    }

    [HttpPost("{id:guid}/active"), Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> SetActive(Guid id, [FromQuery] bool active)
    {
        var d = await db.GeospatialDatasets.FindAsync(id);
        if (d is null) return NotFound();
        d.IsActive = active;
        audit.Log("DatasetActiveChanged", nameof(GeospatialDataset), id, new { active });
        await db.SaveChangesAsync();
        return NoContent();
    }
}

public record CreateJobRequest(Guid? TileId, JsonElement? Area, DateOnly? BeforeStart, DateOnly? BeforeEnd, DateOnly? AfterStart, DateOnly? AfterEnd, bool AllTiles, JsonElement? Parameters);

[ApiController, Route("api/monitoring"), Authorize(Roles = Roles.Staff)]
public class MonitoringController(AppDbContext db, CurrentUser me, AuditService audit, TileService tiles, IOptions<MonitoringOptions> mon, FileUrlSigner signer) : ControllerBase
{
    [HttpGet("coverage")]
    public async Task<IActionResult> Coverage()
    {
        var rows = await db.MonitoringTiles.Where(t => t.IsActive).Select(t => new
        {
            t.Id, t.Code, t.Geometry, t.LastStatus, t.LastProcessedAt, t.LastComparisonEnd, t.LastValidFraction,
            Pending = db.ProcessingJobs.Any(j => j.TileId == t.Id && (j.Status == JobStatus.Queued || j.Status == JobStatus.Running)),
        }).ToListAsync();
        var summary = rows.GroupBy(r => r.LastStatus).ToDictionary(g => g.Key, g => g.Count());
        return Ok(new
        {
            summary, total = rows.Count,
            type = "FeatureCollection",
            features = rows.Select(r => new { type = "Feature", geometry = (Geometry)r.Geometry, properties = new { r.Id, r.Code, r.LastStatus, r.LastProcessedAt, r.LastComparisonEnd, r.LastValidFraction, r.Pending } }),
        });
    }

    [HttpPost("tiles/regenerate"), Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> Regenerate([FromQuery] double? sizeDeg)
    {
        var n = await tiles.RegenerateAsync(sizeDeg ?? mon.Value.TileSizeDeg);
        audit.Log("TilesRegenerated", nameof(MonitoringTile), null, new { n, sizeDeg });
        await db.SaveChangesAsync();
        return Ok(new { tiles = n });
    }

    [HttpGet("jobs")]
    public async Task<IActionResult> Jobs([FromQuery] JobStatus? status, [FromQuery] int take = 200) =>
        Ok(await db.ProcessingJobs.Where(j => status == null || j.Status == status).OrderByDescending(j => j.CreatedAt).Take(Math.Clamp(take, 1, 1000))
            .Select(j => new
            {
                j.Id, j.JobType, TileCode = j.Tile != null ? j.Tile.Code : null, j.Status, j.BeforeStart, j.BeforeEnd, j.AfterStart, j.AfterEnd,
                j.Attempts, j.CreatedAt, j.StartedAt, j.FinishedAt, j.Message, j.Error,
                Changes = db.ChangeDetections.Count(c => c.JobId == j.Id),
                Alerts = db.DetectionAlerts.Count(a => a.Change!.JobId == j.Id),
            }).ToListAsync());

    [HttpGet("jobs/{id:guid}")]
    public async Task<IActionResult> Job(Guid id)
    {
        var j = await db.ProcessingJobs.Include(x => x.Tile).FirstOrDefaultAsync(x => x.Id == id);
        if (j is null) return NotFound();
        var scenes = await db.JobScenes.Where(s => s.JobId == id)
            .Join(db.SatelliteScenes, js => js.SceneId, s => s.Id, (js, s) => new { js.Period, s.Id, s.AcquiredAt, s.CloudCover, s.MgrsTile, s.ProcessingBaseline })
            .OrderBy(s => s.AcquiredAt).ToListAsync();
        var files = await db.EvidenceFiles.Where(f => f.JobId == id && f.ChangeDetectionId == null).Select(f => new { f.FileName, f.Kind, f.SizeBytes, f.Sha256, f.StorageKey }).ToListAsync();
        return Ok(new
        {
            j.Id, j.JobType, TileCode = j.Tile?.Code, j.Area, j.Status, j.BeforeStart, j.BeforeEnd, j.AfterStart, j.AfterEnd, j.Attempts, j.MaxAttempts,
            j.ClaimedBy, j.CreatedAt, j.StartedAt, j.FinishedAt, j.Message, j.Error,
            Parameters = j.Parameters is null ? (JsonElement?)null : JsonDocument.Parse(j.Parameters).RootElement,
            Stats = j.Stats is null ? (JsonElement?)null : JsonDocument.Parse(j.Stats).RootElement,
            Provenance = j.Provenance is null ? (JsonElement?)null : JsonDocument.Parse(j.Provenance).RootElement,
            OverviewUrl = j.OverviewKey is null ? null : signer.Sign(j.OverviewKey),
            Files = files.Select(f => new { f.FileName, f.Kind, f.SizeBytes, f.Sha256, Url = signer.Sign(f.StorageKey) }),
            Scenes = scenes,
        });
    }

    /// <summary>Queue change detection for one tile, a custom area (GeoJSON polygon), or all active tiles.</summary>
    [HttpPost("jobs")]
    public async Task<IActionResult> CreateJob(CreateJobRequest r)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        JobPeriods Periods(DateOnly? last)
        {
            if (r.BeforeStart is { } bs && r.BeforeEnd is { } be && r.AfterStart is { } @as && r.AfterEnd is { } ae)
            {
                if (be <= bs || ae <= @as || @as < be) throw new ValidationException("Periods must be ordered: before_start < before_end <= after_start < after_end");
                return new JobPeriods(bs, be, @as, ae);
            }
            return JobFactory.DefaultPeriods(today, mon.Value.ComparisonWindowDays, last);
        }
        object? param = r.Parameters is { ValueKind: JsonValueKind.Object } p ? p : null;

        var targets = new List<(Polygon area, Guid? tileId, DateOnly? last)>();
        if (r.AllTiles)
            targets.AddRange((await db.MonitoringTiles.Where(t => t.IsActive).ToListAsync()).Select(t => ((Polygon)t.Geometry.Copy(), (Guid?)t.Id, t.LastComparisonEnd)));
        else if (r.TileId is { } tid)
        {
            var t = await db.MonitoringTiles.FindAsync(tid) ?? throw new DomainException("Tile not found", 404);
            targets.Add(((Polygon)t.Geometry.Copy(), t.Id, t.LastComparisonEnd));
        }
        else if (r.Area is { ValueKind: JsonValueKind.Object } a)
        {
            var mp = GeometryService.ParsePolygonal(a);
            var env = mp.EnvelopeInternal;
            if (env.Width > 0.3 || env.Height > 0.3) throw new ValidationException("Custom area must be within 0.3° x 0.3°; use tiles for larger areas");
            targets.Add(((Polygon)mp.Envelope, null, null));
        }
        else throw new ValidationException("Provide tileId, area or allTiles");

        var created = new List<Guid>();
        foreach (var (area, tileId, last) in targets)
        {
            var job = JobFactory.Create(area, Periods(last), tileId, me.Id, param);
            if (await db.ProcessingJobs.AnyAsync(j => j.IdempotencyKey == job.IdempotencyKey && j.Status != JobStatus.Failed && j.Status != JobStatus.Cancelled)) continue;
            var old = await db.ProcessingJobs.FirstOrDefaultAsync(j => j.IdempotencyKey == job.IdempotencyKey);
            if (old is not null) db.ProcessingJobs.Remove(old); // retry of a failed/cancelled job with identical inputs
            db.ProcessingJobs.Add(job);
            created.Add(job.Id);
        }
        audit.Log("JobsQueued", nameof(ProcessingJob), null, new { count = created.Count, r.TileId, r.AllTiles });
        await db.SaveChangesAsync();
        return Ok(new { created = created.Count, skippedDuplicates = targets.Count - created.Count, ids = created });
    }

    [HttpPost("jobs/{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id)
    {
        var j = await db.ProcessingJobs.FindAsync(id);
        if (j is null) return NotFound();
        if (j.Status is not (JobStatus.Queued or JobStatus.Running)) throw new DomainException("Job is not active");
        j.Status = JobStatus.Cancelled;
        j.FinishedAt = DateTime.UtcNow;
        audit.Log("JobCancelled", nameof(ProcessingJob), id);
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpGet("/api/satellite-scenes")]
    public async Task<IActionResult> Scenes([FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] int take = 200) =>
        Ok(await db.SatelliteScenes.Where(s => (from == null || s.AcquiredAt >= from) && (to == null || s.AcquiredAt <= to))
            .OrderByDescending(s => s.AcquiredAt).Take(Math.Clamp(take, 1, 2000))
            .Select(s => new { s.Id, s.Provider, s.Collection, s.AcquiredAt, s.MgrsTile, s.CloudCover, s.ProcessingBaseline }).ToListAsync());
}

public record ClaimRequest(string WorkerId);
public record FailRequest(string Error, bool Retryable = true);

/// <summary>Internal endpoints for the Python worker. Business rules (spatial validation, alerts) stay in the API.</summary>
[ApiController, Route("api/internal"), WorkerKey, AllowAnonymous]
public class WorkerController(AppDbContext db, DetectionIngestService ingest) : ControllerBase
{
    /// <summary>Atomically claim the oldest queued job (FOR UPDATE SKIP LOCKED: safe with many workers).</summary>
    [HttpPost("jobs/claim")]
    public async Task<IActionResult> Claim(ClaimRequest r)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var ids = await db.Database.SqlQuery<Guid>($@"
            SELECT id AS ""Value"" FROM processing_jobs WHERE status = 'Queued'
            ORDER BY created_at LIMIT 1 FOR UPDATE SKIP LOCKED").ToListAsync();
        if (ids.Count == 0) return NoContent();
        var j = await db.ProcessingJobs.FindAsync(ids[0]);
        j!.Status = JobStatus.Running; j.ClaimedBy = r.WorkerId; j.ClaimedAt = DateTime.UtcNow; j.StartedAt = DateTime.UtcNow; j.Attempts++;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        var env = j.Area.EnvelopeInternal;
        return Ok(new
        {
            j.Id, j.JobType, j.TileId, bbox = new[] { env.MinX, env.MinY, env.MaxX, env.MaxY },
            before = new[] { j.BeforeStart.ToString("yyyy-MM-dd"), j.BeforeEnd.ToString("yyyy-MM-dd") },
            after = new[] { j.AfterStart.ToString("yyyy-MM-dd"), j.AfterEnd.ToString("yyyy-MM-dd") },
            parameters = j.Parameters is null ? (JsonElement?)null : JsonDocument.Parse(j.Parameters).RootElement,
            j.Attempts,
        });
    }

    [HttpPost("jobs/{id:guid}/heartbeat")]
    public async Task<IActionResult> Heartbeat(Guid id)
    {
        var j = await db.ProcessingJobs.FindAsync(id);
        if (j is null || j.Status != JobStatus.Running) return Conflict(new { error = "Job not running" });
        j.ClaimedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Multipart: part "result" (JSON) + evidence/product files named as referenced in the JSON.</summary>
    [HttpPost("jobs/{id:guid}/complete"), RequestSizeLimit(500 * 1024 * 1024), RequestFormLimits(MultipartBodyLengthLimit = 500 * 1024 * 1024)]
    public async Task<IActionResult> Complete(Guid id, [FromForm] string result)
    {
        var j = await db.ProcessingJobs.FindAsync(id);
        if (j is null) return NotFound();
        if (j.Status == JobStatus.Cancelled) return Conflict(new { error = "Job was cancelled" });
        var dto = JsonSerializer.Deserialize<WorkerResultDto>(result) ?? throw new ValidationException("Invalid result JSON");
        var files = Request.Form.Files.GroupBy(f => f.FileName).ToDictionary(g => g.Key, g => g.First());
        var summary = await ingest.IngestAsync(j, dto, files);
        return Ok(summary);
    }

    [HttpPost("jobs/{id:guid}/fail")]
    public async Task<IActionResult> Fail(Guid id, FailRequest r)
    {
        var j = await db.ProcessingJobs.FindAsync(id);
        if (j is null) return NotFound();
        j.Error = r.Error.Length > 4000 ? r.Error[..4000] : r.Error;
        j.ClaimedBy = null;
        j.Status = r.Retryable && j.Attempts < j.MaxAttempts ? JobStatus.Queued : JobStatus.Failed;
        if (j.Status == JobStatus.Failed) j.FinishedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new { j.Status });
    }
}

[ApiController, Route("api/files")]
public class FilesController(IObjectStorage storage, FileUrlSigner signer) : ControllerBase
{
    /// <summary>Serves private objects only with a valid, unexpired signature issued by an authorized endpoint.</summary>
    [HttpGet("signed"), AllowAnonymous]
    public async Task<IActionResult> Signed([FromQuery] string key, [FromQuery] long exp, [FromQuery] string sig)
    {
        if (!signer.Verify(key, exp, sig)) return StatusCode(403);
        var obj = await storage.GetAsync(key);
        if (obj is null) return NotFound();
        Response.Headers.CacheControl = "private, max-age=300";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(obj.Value.Stream, obj.Value.ContentType, enableRangeProcessing: true);
    }
}
