using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ForestGuard.Api.Data;
using ForestGuard.Api.Domain;
using ForestGuard.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace ForestGuard.Api.Controllers;

[ApiController, Route("api/change-detections"), Authorize(Roles = Roles.Staff)]
public class ChangeDetectionsController(AppDbContext db, FileUrlSigner signer) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? bbox, [FromQuery] PermitMatch? match, [FromQuery] DateOnly? from, [FromQuery] Guid? jobId, [FromQuery] int take = 2000)
    {
        var q = db.ChangeDetections.AsQueryable();
        if (Bbox.Parse(bbox) is { } b) q = q.Where(c => c.Geometry.Intersects(b));
        if (match is not null) q = q.Where(c => c.PermitMatch == match);
        if (from is not null) q = q.Where(c => c.LastObserved >= from);
        if (jobId is not null) q = q.Where(c => c.JobId == jobId);
        var rows = await q.OrderByDescending(c => c.CreatedAt).Take(Math.Clamp(take, 1, 10000)).Select(c => new
        {
            c.Id, c.Geometry, c.AreaHa, c.FirstObserved, c.LastObserved, c.PermitMatch, c.PermitNo, c.ForestCategory, c.InProtectedZone, c.Score, c.QualityFlags,
            AlertId = db.DetectionAlerts.Where(a => a.ChangeDetectionId == c.Id).Select(a => (Guid?)a.Id).FirstOrDefault(),
        }).ToListAsync();
        return Ok(new
        {
            type = "FeatureCollection",
            features = rows.Select(r => new { type = "Feature", geometry = (Geometry)r.Geometry, properties = new { r.Id, r.AreaHa, r.FirstObserved, r.LastObserved, r.PermitMatch, r.PermitNo, r.ForestCategory, r.InProtectedZone, r.Score, r.QualityFlags, r.AlertId } }),
        });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var c = await db.ChangeDetections.FirstOrDefaultAsync(x => x.Id == id);
        if (c is null) return NotFound();
        return Ok(new { change = c, evidenceUrl = c.EvidenceKey is null ? null : signer.Sign(c.EvidenceKey) });
    }
}

public record AssignRequest(Guid OfficerId, string? Note);
public record AlertReviewRequest(AlertStatus Status, string? Note, string? Outcome);

[ApiController, Route("api/alerts"), Authorize(Roles = Roles.Staff)]
public class AlertsController(AppDbContext db, CurrentUser me, AuditService audit, FileUrlSigner signer, IObjectStorage storage) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] AlertStatus? status, [FromQuery] AlertPriority? priority, [FromQuery] string? district, [FromQuery] bool mine = false, [FromQuery] int take = 500)
    {
        var q = db.DetectionAlerts.AsQueryable();
        if (status is not null) q = q.Where(a => a.Status == status);
        if (priority is not null) q = q.Where(a => a.Priority == priority);
        if (mine) q = q.Where(a => a.AssignedToId == me.Id);
        if (!string.IsNullOrEmpty(district)) q = q.Where(a => a.District == district);
        return Ok(await q.OrderByDescending(a => a.Priority).ThenByDescending(a => a.CreatedAt).Take(Math.Clamp(take, 1, 5000)).Select(a => new
        {
            a.Id, a.ReferenceNo, a.Reason, a.Priority, a.Status, a.ForestCategory, a.District, a.PermitMatch, a.CreatedAt, a.UpdatedAt,
            AssignedTo = a.AssignedTo != null ? a.AssignedTo.FullName : null,
            a.Change!.AreaHa, a.Change.AreaOutsidePermitHa, a.Change.FirstObserved, a.Change.LastObserved, a.Change.Score, a.Change.PermitNo, a.Change.InProtectedZone,
            Centroid = new[] { a.Change.Geometry.Centroid.X, a.Change.Geometry.Centroid.Y },
        }).ToListAsync());
    }

    [HttpGet("geojson")]
    public async Task<IActionResult> GeoJson([FromQuery] bool openOnly = true)
    {
        var rows = await db.DetectionAlerts.Where(a => !openOnly || (a.Status != AlertStatus.Resolved && a.Status != AlertStatus.Dismissed))
            .Select(a => new { a.Id, a.ReferenceNo, a.Priority, a.Status, a.PermitMatch, a.Change!.AreaHa, a.Change.Geometry }).ToListAsync();
        return Ok(new { type = "FeatureCollection", features = rows.Select(r => new { type = "Feature", geometry = (Geometry)r.Geometry, properties = new { r.Id, r.ReferenceNo, r.Priority, r.Status, r.PermitMatch, r.AreaHa } }) });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var a = await db.DetectionAlerts.Include(x => x.Change).Include(x => x.AssignedTo).FirstOrDefaultAsync(x => x.Id == id);
        if (a is null) return NotFound();
        var c = a.Change!;
        var job = await db.ProcessingJobs.Where(j => j.Id == c.JobId).Select(j => new { j.Id, j.BeforeStart, j.BeforeEnd, j.AfterStart, j.AfterEnd, j.Provenance, j.OverviewKey }).FirstAsync();
        var scenes = await db.JobScenes.Where(s => s.JobId == c.JobId).Join(db.SatelliteScenes, js => js.SceneId, s => s.Id, (js, s) => new { js.Period, s.Id, s.AcquiredAt, s.CloudCover }).OrderBy(s => s.AcquiredAt).ToListAsync();
        var cases = await db.InvestigationCases.Where(x => x.AlertId == id).Select(x => new { x.Id, x.CaseNo, x.Status, x.Outcome }).ToListAsync();
        var history = await db.AuditLogs.Where(l => l.EntityType == nameof(DetectionAlert) && l.EntityId == id.ToString()).OrderBy(l => l.At)
            .Select(l => new { l.At, l.UserEmail, l.Action, l.Details }).ToListAsync();
        var repeats = await db.ChangeDetections.Where(x => x.QualityFlags.Contains("repeat_of:" + c.Id)).Select(x => new { x.Id, x.LastObserved, x.AreaHa }).ToListAsync();
        return Ok(new
        {
            a.Id, a.ReferenceNo, a.Reason, a.Priority, a.Status, a.ForestCategory, a.District, a.PermitMatch, a.Outcome, a.ResolutionNote, a.CreatedAt, a.UpdatedAt,
            AssignedTo = a.AssignedTo is null ? null : new { a.AssignedTo.Id, a.AssignedTo.FullName },
            Change = new
            {
                c.Id, c.Geometry, c.AreaHa, c.FirstObserved, c.LastObserved, c.BaselineStart, c.BaselineEnd, c.Algorithm, c.AlgorithmVersion,
                c.MeanDeltaNdvi, c.MeanDeltaNbr, c.MeanNdviBefore, c.MeanNdviAfter, c.MinObservations, c.Score, c.QualityFlags,
                c.ForestCategory, c.ForestZoneName, c.InProtectedZone, c.District, c.PermitMatch, c.PermitId, c.PermitNo, c.PermitOverlapFraction, c.AreaOutsidePermitHa,
                EvidenceUrl = c.EvidenceKey is null ? null : signer.Sign(c.EvidenceKey),
            },
            Job = new { job.Id, job.BeforeStart, job.BeforeEnd, job.AfterStart, job.AfterEnd, Provenance = job.Provenance is null ? (JsonElement?)null : JsonDocument.Parse(job.Provenance).RootElement, OverviewUrl = job.OverviewKey is null ? null : signer.Sign(job.OverviewKey) },
            Scenes = scenes, Cases = cases, History = history, RepeatObservations = repeats,
        });
    }

    [HttpPost("{id:guid}/assign")]
    public async Task<IActionResult> Assign(Guid id, AssignRequest r)
    {
        var a = await db.DetectionAlerts.FindAsync(id) ?? throw new DomainException("Alert not found", 404);
        var officer = await db.Users.FindAsync(r.OfficerId);
        if (officer is null || !officer.IsActive || !(officer.Roles.Contains(Roles.Officer) || officer.Roles.Contains(Roles.Supervisor))) throw new ValidationException("Assignee must be an active officer");
        if (a.Status is AlertStatus.Resolved or AlertStatus.Dismissed) throw new DomainException("Alert is closed");
        a.AssignedToId = officer.Id;
        if (a.Status == AlertStatus.New) a.Status = AlertStatus.Assigned;
        a.UpdatedAt = DateTime.UtcNow;
        audit.Log("AlertAssigned", nameof(DetectionAlert), id, new { officer = officer.Email, r.Note });
        await db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Officer triage. Dismissing or resolving requires a note; resolution is a human decision.</summary>
    [HttpPost("{id:guid}/review")]
    public async Task<IActionResult> Review(Guid id, AlertReviewRequest r)
    {
        var a = await db.DetectionAlerts.FindAsync(id) ?? throw new DomainException("Alert not found", 404);
        if (r.Status is AlertStatus.Resolved or AlertStatus.Dismissed)
        {
            if (string.IsNullOrWhiteSpace(r.Note)) throw new ValidationException("A note is required to resolve or dismiss an alert");
            if (r.Outcome is not null && !InvestigationOutcomes.All.Contains(r.Outcome)) throw new ValidationException("Unknown outcome");
            a.Outcome = r.Outcome ?? (r.Status == AlertStatus.Dismissed ? InvestigationOutcomes.FalsePositive : null);
            a.ResolutionNote = r.Note;
        }
        var from = a.Status;
        a.Status = r.Status;
        if (a.AssignedToId is null && r.Status != AlertStatus.New) a.AssignedToId = me.Id;
        a.UpdatedAt = DateTime.UtcNow;
        audit.Log("AlertReviewed", nameof(DetectionAlert), id, new { from, to = r.Status, r.Note, r.Outcome });
        await db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Evidence package (zip): alert JSON with provenance, change GeoJSON, before/after panel and job products.</summary>
    [HttpGet("{id:guid}/evidence-package")]
    public async Task<IActionResult> EvidencePackage(Guid id)
    {
        var a = await db.DetectionAlerts.Include(x => x.Change).FirstOrDefaultAsync(x => x.Id == id);
        if (a is null) return NotFound();
        var c = a.Change!;
        var job = await db.ProcessingJobs.FirstAsync(j => j.Id == c.JobId);
        var scenes = await db.JobScenes.Where(s => s.JobId == c.JobId).Join(db.SatelliteScenes, js => js.SceneId, s => s.Id, (js, s) => new { js.Period, s.Id, s.Provider, s.Collection, s.AcquiredAt, s.CloudCover, s.ProcessingBaseline, s.Assets }).ToListAsync();
        var files = await db.EvidenceFiles.Where(f => f.ChangeDetectionId == c.Id || (f.JobId == c.JobId && f.ChangeDetectionId == null)).ToListAsync();

        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            var opts = new JsonSerializerOptions(GeometryService.GeoJson) { WriteIndented = true };
            opts.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
            var manifest = new
            {
                notice = "Potential unauthorized clearing alert generated from satellite change detection. This is not a legal finding; field verification by an authorized officer is required.",
                generatedAt = DateTime.UtcNow, generatedBy = me.Email,
                alert = new { a.ReferenceNo, a.Reason, a.Priority, a.Status, a.PermitMatch, a.ForestCategory, a.District, a.Outcome, a.ResolutionNote, a.CreatedAt },
                change = new { c.Id, c.AreaHa, c.FirstObserved, c.LastObserved, c.BaselineStart, c.BaselineEnd, c.Algorithm, c.AlgorithmVersion, c.MeanDeltaNdvi, c.MeanDeltaNbr, c.MeanNdviBefore, c.MeanNdviAfter, c.MinObservations, c.Score, scoreMeaning = "0-1 spectral change strength with observation support; not a probability of illegality", c.QualityFlags, c.ForestZoneName, c.InProtectedZone, c.PermitNo, c.PermitOverlapFraction, c.AreaOutsidePermitHa },
                job = new { job.Id, job.BeforeStart, job.BeforeEnd, job.AfterStart, job.AfterEnd, provenance = job.Provenance is null ? (JsonElement?)null : JsonDocument.Parse(job.Provenance).RootElement },
                scenes = scenes.Select(s => new { s.Period, s.Id, s.Provider, s.Collection, s.AcquiredAt, s.CloudCover, s.ProcessingBaseline, assets = s.Assets is null ? (JsonElement?)null : JsonDocument.Parse(s.Assets).RootElement }),
                files = files.Select(f => new { f.FileName, f.Kind, f.Sha256, f.SizeBytes }),
            };
            await Write(zip, "alert.json", JsonSerializer.Serialize(manifest, opts));
            await Write(zip, "change.geojson", JsonSerializer.Serialize(new { type = "FeatureCollection", features = new[] { new { type = "Feature", geometry = (Geometry)c.Geometry, properties = new { a.ReferenceNo, c.AreaHa } } } }, opts));
            foreach (var f in files)
            {
                var obj = await storage.GetAsync(f.StorageKey);
                if (obj is null) continue;
                var entry = zip.CreateEntry((f.ChangeDetectionId is null ? "job/" : "") + f.FileName);
                await using var es = entry.Open();
                await using var src = obj.Value.Stream;
                await src.CopyToAsync(es);
            }
        }
        audit.Log("EvidencePackageExported", nameof(DetectionAlert), id);
        await db.SaveChangesAsync();
        ms.Position = 0;
        return File(ms, "application/zip", $"{a.ReferenceNo}-evidence.zip");
    }

    private static async Task Write(ZipArchive z, string name, string text)
    {
        await using var s = z.CreateEntry(name).Open();
        await s.WriteAsync(Encoding.UTF8.GetBytes(text));
    }
}

public record OpenCaseRequest(Guid AlertId, Guid? LeadOfficerId, string? Note);
public record UpdateCaseRequest(string? Status, DateOnly? FieldVisitDate, string? Findings, Guid? LeadOfficerId);
public record NoteRequest(string Text);
public record CloseCaseRequest(string Outcome, string Findings);

[ApiController, Route("api/investigations"), Authorize(Roles = Roles.Staff)]
public class InvestigationsController(AppDbContext db, CurrentUser me, AuditService audit, IObjectStorage storage, FileUrlSigner signer) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status) =>
        Ok(await db.InvestigationCases.Where(c => status == null || c.Status == status).OrderByDescending(c => c.CreatedAt).Select(c => new
        {
            c.Id, c.CaseNo, c.Status, c.Outcome, c.FieldVisitDate, c.CreatedAt, c.ClosedAt, AlertRef = c.Alert!.ReferenceNo, c.AlertId, c.Alert.Priority,
            LeadOfficer = db.Users.Where(u => u.Id == c.LeadOfficerId).Select(u => u.FullName).FirstOrDefault(),
        }).ToListAsync());

    [HttpPost]
    public async Task<IActionResult> Open(OpenCaseRequest r)
    {
        var alert = await db.DetectionAlerts.FindAsync(r.AlertId) ?? throw new DomainException("Alert not found", 404);
        if (await db.InvestigationCases.AnyAsync(c => c.AlertId == r.AlertId && c.Status != "Closed")) throw new DomainException("An open case already exists for this alert");
        var c = new InvestigationCase { CaseNo = RefNo.New("CASE"), AlertId = alert.Id, OpenedById = me.Id, LeadOfficerId = r.LeadOfficerId ?? me.Id };
        if (!string.IsNullOrWhiteSpace(r.Note)) c.Notes.Add(new CaseNote { AuthorId = me.Id, AuthorName = me.Name, Text = r.Note });
        db.InvestigationCases.Add(c);
        alert.Status = AlertStatus.UnderReview; alert.UpdatedAt = DateTime.UtcNow;
        alert.AssignedToId ??= c.LeadOfficerId;
        audit.Log("CaseOpened", nameof(InvestigationCase), c.Id, new { c.CaseNo, alert.ReferenceNo });
        audit.Log("AlertReviewed", nameof(DetectionAlert), alert.Id, new { to = AlertStatus.UnderReview, c.CaseNo });
        await db.SaveChangesAsync();
        return Ok(new { c.Id, c.CaseNo });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var c = await db.InvestigationCases.Include(x => x.Notes).Include(x => x.Alert).FirstOrDefaultAsync(x => x.Id == id);
        if (c is null) return NotFound();
        var evidence = await db.EvidenceFiles.Where(f => f.CaseId == id).OrderBy(f => f.CreatedAt).ToListAsync();
        var lead = await db.Users.Where(u => u.Id == c.LeadOfficerId).Select(u => new { u.Id, u.FullName }).FirstOrDefaultAsync();
        return Ok(new
        {
            c.Id, c.CaseNo, c.Status, c.FieldVisitDate, c.Findings, c.Outcome, c.CreatedAt, c.ClosedAt, LeadOfficer = lead,
            Alert = new { c.Alert!.Id, c.Alert.ReferenceNo, c.Alert.Reason, c.Alert.Priority, c.Alert.Status },
            Notes = c.Notes.OrderBy(n => n.CreatedAt).Select(n => new { n.AuthorName, n.Text, n.CreatedAt }),
            Evidence = evidence.Select(f => new { f.Id, f.Kind, f.FileName, f.ContentType, f.SizeBytes, f.Sha256, f.CreatedAt, Url = signer.Sign(f.StorageKey) }),
        });
    }

    [HttpPatch("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdateCaseRequest r)
    {
        var c = await db.InvestigationCases.Include(x => x.Alert).FirstOrDefaultAsync(x => x.Id == id) ?? throw new DomainException("Case not found", 404);
        if (c.Status == "Closed") throw new DomainException("Case is closed");
        if (r.Status is not null)
        {
            if (r.Status is not ("Open" or "FieldVerification" or "PendingClosure")) throw new ValidationException("Invalid status");
            c.Status = r.Status;
            if (r.Status == "FieldVerification") { c.Alert!.Status = AlertStatus.FieldVerification; c.Alert.UpdatedAt = DateTime.UtcNow; }
        }
        if (r.FieldVisitDate is not null) c.FieldVisitDate = r.FieldVisitDate;
        if (r.Findings is not null) c.Findings = r.Findings;
        if (r.LeadOfficerId is not null) c.LeadOfficerId = r.LeadOfficerId;
        audit.Log("CaseUpdated", nameof(InvestigationCase), id, r);
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpPost("{id:guid}/notes")]
    public async Task<IActionResult> AddNote(Guid id, NoteRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Text)) throw new ValidationException("Note text is required");
        if (!await db.InvestigationCases.AnyAsync(c => c.Id == id)) return NotFound();
        db.CaseNotes.Add(new CaseNote { CaseId = id, AuthorId = me.Id, AuthorName = me.Name, Text = r.Text });
        audit.Log("CaseNoteAdded", nameof(InvestigationCase), id);
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpPost("{id:guid}/evidence"), RequestSizeLimit(60 * 1024 * 1024)]
    public async Task<IActionResult> UploadEvidence(Guid id, [FromForm] string kind, IFormFile file)
    {
        var c = await db.InvestigationCases.FindAsync(id) ?? throw new DomainException("Case not found", 404);
        if (c.Status == "Closed") throw new DomainException("Case is closed");
        if (file.Length == 0 || file.Length > 50 * 1024 * 1024) throw new ValidationException("File must be 1 byte - 50 MB");
        var head = new byte[8];
        await using (var s0 = file.OpenReadStream()) _ = await s0.ReadAsync(head);
        var type = Docs.Sniff(head) ?? throw new ValidationException("Only PDF, PNG and JPEG evidence is accepted");
        var fid = Guid.NewGuid();
        await using var s = file.OpenReadStream();
        var so = await storage.PutAsync($"cases/{id}/{fid}{Path.GetExtension(file.FileName)}", s, type);
        db.EvidenceFiles.Add(new EvidenceFile { Id = fid, CaseId = id, Kind = kind, FileName = Path.GetFileName(file.FileName), ContentType = type, SizeBytes = so.Size, StorageKey = so.Key, Sha256 = so.Sha256, UploadedById = me.Id });
        audit.Log("CaseEvidenceUploaded", nameof(InvestigationCase), id, new { fid, file.FileName, so.Sha256 });
        await db.SaveChangesAsync();
        return Ok(new { id = fid, so.Sha256 });
    }

    /// <summary>Closing a case records the human outcome and resolves the alert. Supervisor sign-off.</summary>
    [HttpPost("{id:guid}/close"), Authorize(Roles = Roles.Approvers)]
    public async Task<IActionResult> Close(Guid id, CloseCaseRequest r)
    {
        if (!InvestigationOutcomes.All.Contains(r.Outcome)) throw new ValidationException($"Outcome must be one of {string.Join(", ", InvestigationOutcomes.All)}");
        if (string.IsNullOrWhiteSpace(r.Findings)) throw new ValidationException("Findings are required");
        var c = await db.InvestigationCases.Include(x => x.Alert).FirstOrDefaultAsync(x => x.Id == id) ?? throw new DomainException("Case not found", 404);
        if (c.Status == "Closed") throw new DomainException("Case already closed");
        c.Status = "Closed"; c.Outcome = r.Outcome; c.Findings = r.Findings; c.ClosedAt = DateTime.UtcNow; c.ClosedById = me.Id;
        var a = c.Alert!;
        a.Status = r.Outcome is InvestigationOutcomes.FalsePositive or InvestigationOutcomes.AuthorizedActivity ? AlertStatus.Dismissed : AlertStatus.Resolved;
        a.Outcome = r.Outcome; a.ResolutionNote = $"Case {c.CaseNo}: {r.Findings}"; a.UpdatedAt = DateTime.UtcNow;
        audit.Log("CaseClosed", nameof(InvestigationCase), id, new { c.CaseNo, r.Outcome });
        audit.Log("AlertReviewed", nameof(DetectionAlert), a.Id, new { to = a.Status, r.Outcome, c.CaseNo });
        await db.SaveChangesAsync();
        return NoContent();
    }
}

[ApiController, Route("api/reports"), Authorize(Roles = Roles.Staff)]
public class ReportsController(AppDbContext db, AuditService audit) : ControllerBase
{
    [HttpGet("summary")]
    public async Task<IActionResult> Summary()
    {
        var since = DateTime.UtcNow.AddDays(-30);
        return Ok(new
        {
            alerts = new
            {
                open = await db.DetectionAlerts.CountAsync(a => a.Status != AlertStatus.Resolved && a.Status != AlertStatus.Dismissed),
                highOpen = await db.DetectionAlerts.CountAsync(a => a.Priority == AlertPriority.High && a.Status != AlertStatus.Resolved && a.Status != AlertStatus.Dismissed),
                last30Days = await db.DetectionAlerts.CountAsync(a => a.CreatedAt >= since),
                byStatus = await db.DetectionAlerts.GroupBy(a => a.Status).Select(g => new { status = g.Key, count = g.Count() }).ToListAsync(),
                byOutcome = await db.DetectionAlerts.Where(a => a.Outcome != null).GroupBy(a => a.Outcome).Select(g => new { outcome = g.Key, count = g.Count() }).ToListAsync(),
            },
            detections = new
            {
                total = await db.ChangeDetections.CountAsync(),
                areaHa = Math.Round(await db.ChangeDetections.SumAsync(c => (double?)c.AreaHa) ?? 0, 2),
                byMatch = await db.ChangeDetections.GroupBy(c => c.PermitMatch).Select(g => new { match = g.Key, count = g.Count(), areaHa = g.Sum(x => x.AreaHa) }).ToListAsync(),
            },
            permits = new
            {
                pendingApplications = await db.PermitApplications.CountAsync(a => a.Status == ApplicationStatus.Submitted || a.Status == ApplicationStatus.UnderReview),
                active = await db.Permits.CountAsync(p => p.Status == PermitStatus.Active && p.ValidTo >= DateOnly.FromDateTime(DateTime.UtcNow)),
                legacy = await db.Permits.CountAsync(p => p.IsLegacy),
            },
            monitoring = new
            {
                tiles = await db.MonitoringTiles.CountAsync(t => t.IsActive),
                byStatus = await db.MonitoringTiles.Where(t => t.IsActive).GroupBy(t => t.LastStatus).Select(g => new { status = g.Key, count = g.Count() }).ToListAsync(),
                jobs = await db.ProcessingJobs.GroupBy(j => j.Status).Select(g => new { status = g.Key, count = g.Count() }).ToListAsync(),
                scenes = await db.SatelliteScenes.CountAsync(),
            },
            companies = new { pendingVerification = await db.Companies.CountAsync(c => c.Status == CompanyStatus.PendingVerification) },
        });
    }

    [HttpGet("alerts.csv")]
    public async Task<IActionResult> AlertsCsv([FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        var rows = await db.DetectionAlerts.Where(a => (from == null || a.CreatedAt >= from) && (to == null || a.CreatedAt <= to))
            .OrderBy(a => a.CreatedAt).Select(a => new
            {
                a.ReferenceNo, a.CreatedAt, a.Priority, a.Status, a.PermitMatch, a.ForestCategory, a.District, a.Outcome,
                a.Change!.AreaHa, a.Change.AreaOutsidePermitHa, a.Change.FirstObserved, a.Change.LastObserved, a.Change.PermitNo, a.Change.Score,
                X = a.Change.Geometry.Centroid.X, Y = a.Change.Geometry.Centroid.Y, AssignedTo = a.AssignedTo != null ? a.AssignedTo.FullName : "", a.Reason,
            }).ToListAsync();
        var sb = new StringBuilder("reference,created_at,priority,status,permit_match,forest_category,district,outcome,area_ha,area_outside_permit_ha,first_observed,last_observed,permit_no,score,lon,lat,assigned_to,reason\n");
        static string E(object? v)
        {
            var s = Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "";
            if (s.Length > 0 && "=+-@".Contains(s[0])) s = "'" + s; // CSV formula-injection guard
            return s.Contains(',') || s.Contains('"') || s.Contains('\n') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }
        foreach (var r in rows)
            sb.AppendLine(string.Join(",", new object?[] { r.ReferenceNo, r.CreatedAt.ToString("o"), r.Priority, r.Status, r.PermitMatch, r.ForestCategory, r.District, r.Outcome, r.AreaHa, r.AreaOutsidePermitHa, r.FirstObserved, r.LastObserved, r.PermitNo, r.Score, Math.Round(r.X, 6), Math.Round(r.Y, 6), r.AssignedTo, r.Reason }.Select(E)));
        audit.Log("ReportExported", "Report", "alerts.csv", new { from, to, rows = rows.Count });
        await db.SaveChangesAsync();
        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", $"forestguard-alerts-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    [HttpGet("monitoring")]
    public async Task<IActionResult> Monitoring() => Ok(await db.ProcessingJobs.Where(j => j.FinishedAt != null)
        .GroupBy(j => new { j.FinishedAt!.Value.Year, j.FinishedAt.Value.Month })
        .Select(g => new { g.Key.Year, g.Key.Month, jobs = g.Count(), completed = g.Count(j => j.Status == JobStatus.Completed), awaitingImagery = g.Count(j => j.Status == JobStatus.InsufficientImagery || j.Status == JobStatus.NoScenes), failed = g.Count(j => j.Status == JobStatus.Failed) })
        .OrderBy(x => x.Year).ThenBy(x => x.Month).ToListAsync());
}

[ApiController, Route("api/audit-logs"), Authorize(Roles = Roles.Approvers)]
public class AuditLogsController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? entityType, [FromQuery] string? entityId, [FromQuery] string? action, [FromQuery] int take = 300) =>
        Ok(await db.AuditLogs.Where(l => (entityType == null || l.EntityType == entityType) && (entityId == null || l.EntityId == entityId) && (action == null || l.Action == action))
            .OrderByDescending(l => l.Id).Take(Math.Clamp(take, 1, 5000)).ToListAsync());
}
