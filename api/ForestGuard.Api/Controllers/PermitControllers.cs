using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using ForestGuard.Api.Data;
using ForestGuard.Api.Domain;
using ForestGuard.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

using ValidationException = ForestGuard.Api.Services.ValidationException;

namespace ForestGuard.Api.Controllers;

public record ApplicationInput(
    [Required] string PermitType,
    [Required] string ActivityDescription,
    [Required] string LocationDescription,
    DateOnly RequestedStart,
    DateOnly RequestedEnd,
    JsonElement? Geometry,
    string? ChangeNote);

public record ReviewComment(string? Comment);

public record ApproveRequest(
    string? PermitNo,
    [Required] string ApprovalAuthority,
    DateOnly ValidFrom,
    DateOnly ValidTo,
    string? Conditions,
    JsonElement? ApprovedGeometry,
    string? Comment);

public static class Docs
{
    public static readonly string[] Types = ["ApplicationForm", "SitePlan", "CompanyRegistration", "EnvironmentalAssessment", "LandOwnerConsent", "Other"];
    public static readonly string[] RequiredForSubmission = ["ApplicationForm", "SitePlan"];
    public const long MaxBytes = 20 * 1024 * 1024;

    /// <summary>Content sniffing: the declared type and extension are not trusted.</summary>
    public static string? Sniff(byte[] head) => head switch
    {
        [0x25, 0x50, 0x44, 0x46, ..] => "application/pdf",
        [0x89, 0x50, 0x4E, 0x47, ..] => "image/png",
        [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
        _ => null,
    };
}

[ApiController, Route("api/permit-applications"), Authorize]
public class PermitApplicationsController(AppDbContext db, CurrentUser me, AuditService audit, GeometryService geo, IObjectStorage storage, FileUrlSigner signer) : ControllerBase
{
    private IQueryable<PermitApplication> Visible()
    {
        var q = db.PermitApplications.AsQueryable();
        return me.IsStaff ? q : q.Where(a => a.CompanyId == me.CompanyId);
    }

    private async Task<PermitApplication> Load(Guid id)
    {
        var a = await Visible().Include(x => x.Versions).Include(x => x.Documents).Include(x => x.Reviews).Include(x => x.Company)
            .AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id);
        return a ?? throw new DomainException("Application not found", 404);
    }

    private void RequireOwnerEditable(PermitApplication a)
    {
        if (me.IsStaff || a.CompanyId != me.CompanyId) throw new DomainException("Only the applicant company can edit this application", 403);
        if (a.Status is not (ApplicationStatus.Draft or ApplicationStatus.InformationRequested))
            throw new DomainException($"Application cannot be edited in status {a.Status}");
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] ApplicationStatus? status, [FromQuery] string? q)
    {
        var query = Visible();
        if (status is not null) query = query.Where(a => a.Status == status);
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(a => a.ReferenceNo.Contains(q) || a.Company!.Name.Contains(q) || a.LocationDescription.Contains(q));
        var rows = await query.OrderByDescending(a => a.UpdatedAt).Take(500).Select(a => new
        {
            a.Id, a.ReferenceNo, a.PermitType, a.Status, CompanyName = a.Company!.Name, a.LocationDescription,
            a.RequestedStart, a.RequestedEnd, a.SubmittedAt, a.UpdatedAt, a.CurrentVersion,
            AreaHa = a.Versions.Where(v => v.Version == a.CurrentVersion).Select(v => (double?)v.AreaHa).FirstOrDefault(),
        }).ToListAsync();
        return Ok(rows);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var a = await Load(id);
        var permit = await db.Permits.Where(p => p.ApplicationId == id).Select(p => new { p.Id, p.PermitNo }).FirstOrDefaultAsync();
        return Ok(new
        {
            a.Id, a.ReferenceNo, a.PermitType, a.ActivityDescription, a.LocationDescription, a.RequestedStart, a.RequestedEnd,
            a.Status, a.CurrentVersion, a.SubmittedAt, a.CreatedAt, a.UpdatedAt,
            Company = new { a.Company!.Id, a.Company.Name, a.Company.RegistrationNo, a.Company.Status },
            Versions = a.Versions.OrderByDescending(v => v.Version).Select(v => new { v.Version, v.AreaHa, v.ChangeNote, v.CreatedAt, v.Geometry }),
            Documents = a.Documents.OrderBy(d => d.UploadedAt).Select(d => new { d.Id, d.DocumentType, d.FileName, d.ContentType, d.SizeBytes, d.Sha256, d.UploadedAt, Url = signer.Sign(d.StorageKey) }),
            Reviews = a.Reviews.OrderBy(r => r.CreatedAt).Select(r => new { r.Action, r.Comment, r.ActorName, r.Version, r.CreatedAt }),
            Permit = permit,
        });
    }

    [HttpPost("validate-geometry")]
    public async Task<IActionResult> ValidateGeometry([FromBody] JsonElement geometry, [FromQuery] Guid? applicationId)
    {
        var r = await geo.ValidatePermitPolygonAsync(geometry, applicationId);
        return Ok(new { valid = true, r.AreaHa, r.Warnings });
    }

    [HttpPost, Authorize(Roles = Roles.Company)]
    public async Task<IActionResult> Create(ApplicationInput r)
    {
        if (me.CompanyId is not { } cid) throw new DomainException("Your account is not linked to a company", 403);
        var company = await db.Companies.FindAsync(cid);
        if (company!.Status is CompanyStatus.Suspended or CompanyStatus.Rejected) throw new DomainException($"Company is {company.Status}", 403);
        ValidateDates(r);
        var a = new PermitApplication
        {
            ReferenceNo = RefNo.New("APP"), CompanyId = cid, ApplicantId = me.Id, PermitType = r.PermitType,
            ActivityDescription = r.ActivityDescription, LocationDescription = r.LocationDescription,
            RequestedStart = r.RequestedStart, RequestedEnd = r.RequestedEnd,
        };
        List<string> warnings = [];
        if (r.Geometry is { ValueKind: JsonValueKind.Object } g)
        {
            var chk = await geo.ValidatePermitPolygonAsync(g);
            warnings = chk.Warnings;
            a.CurrentVersion = 1;
            a.Versions.Add(new PermitApplicationVersion { Version = 1, Geometry = chk.Geometry, AreaHa = chk.AreaHa, ChangeNote = r.ChangeNote ?? "Initial", CreatedById = me.Id });
        }
        db.PermitApplications.Add(a);
        audit.Log("ApplicationCreated", nameof(PermitApplication), a.Id, new { a.ReferenceNo });
        await db.SaveChangesAsync();
        return Ok(new { a.Id, a.ReferenceNo, warnings });
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, ApplicationInput r)
    {
        var a = await Load(id);
        RequireOwnerEditable(a);
        ValidateDates(r);
        a.PermitType = r.PermitType; a.ActivityDescription = r.ActivityDescription; a.LocationDescription = r.LocationDescription;
        a.RequestedStart = r.RequestedStart; a.RequestedEnd = r.RequestedEnd; a.UpdatedAt = DateTime.UtcNow;
        List<string> warnings = [];
        if (r.Geometry is { ValueKind: JsonValueKind.Object } g)
        {
            var chk = await geo.ValidatePermitPolygonAsync(g, a.Id);
            warnings = chk.Warnings;
            var current = a.Versions.FirstOrDefault(v => v.Version == a.CurrentVersion);
            if (current is null || !current.Geometry.EqualsExact(chk.Geometry, 1e-9))
            {
                a.CurrentVersion++;
                db.PermitApplicationVersions.Add(new PermitApplicationVersion { ApplicationId = a.Id, Version = a.CurrentVersion, Geometry = chk.Geometry, AreaHa = chk.AreaHa, ChangeNote = r.ChangeNote, CreatedById = me.Id });
            }
        }
        audit.Log("ApplicationUpdated", nameof(PermitApplication), a.Id, new { a.CurrentVersion });
        await db.SaveChangesAsync();
        return Ok(new { a.Id, a.CurrentVersion, warnings });
    }

    [HttpPost("{id:guid}/documents"), RequestSizeLimit(Docs.MaxBytes + 1024 * 1024)]
    public async Task<IActionResult> Upload(Guid id, [FromForm] string documentType, IFormFile file)
    {
        var a = await Load(id);
        RequireOwnerEditable(a);
        if (!Docs.Types.Contains(documentType)) throw new ValidationException($"documentType must be one of {string.Join(", ", Docs.Types)}");
        if (file.Length == 0 || file.Length > Docs.MaxBytes) throw new ValidationException("File must be between 1 byte and 20 MB");
        var head = new byte[8];
        await using (var s = file.OpenReadStream()) _ = await s.ReadAsync(head);
        var type = Docs.Sniff(head) ?? throw new ValidationException("Only PDF, PNG and JPEG documents are accepted");
        var safeName = Path.GetFileName(file.FileName).Replace(' ', '_');
        await using var stream = file.OpenReadStream();
        var docId = Guid.NewGuid();
        var so = await storage.PutAsync($"applications/{a.Id}/{docId}{Path.GetExtension(safeName)}", stream, type);
        var doc = new PermitDocument { Id = docId, ApplicationId = a.Id, DocumentType = documentType, FileName = safeName, ContentType = type, SizeBytes = so.Size, StorageKey = so.Key, Sha256 = so.Sha256, UploadedById = me.Id };
        db.PermitDocuments.Add(doc);
        // Malware scanning hook: integrate ClamAV/Defender before enabling public registration in production.
        audit.Log("DocumentUploaded", nameof(PermitApplication), a.Id, new { doc.Id, doc.DocumentType, doc.FileName, doc.Sha256 });
        await db.SaveChangesAsync();
        return Ok(new { doc.Id, doc.FileName, doc.Sha256 });
    }

    [HttpDelete("{id:guid}/documents/{docId:guid}")]
    public async Task<IActionResult> DeleteDocument(Guid id, Guid docId)
    {
        var a = await Load(id);
        RequireOwnerEditable(a);
        var d = a.Documents.FirstOrDefault(x => x.Id == docId) ?? throw new DomainException("Document not found", 404);
        db.PermitDocuments.Remove(d);
        audit.Log("DocumentRemoved", nameof(PermitApplication), a.Id, new { d.Id, d.FileName, d.Sha256 });
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpPost("{id:guid}/submit")]
    public async Task<IActionResult> Submit(Guid id, ReviewComment c)
    {
        var a = await Load(id);
        RequireOwnerEditable(a);
        var errors = new List<string>();
        if (a.CurrentVersion == 0) errors.Add("Draw the proposed area polygon");
        var missing = Docs.RequiredForSubmission.Where(t => a.Documents.All(d => d.DocumentType != t)).ToList();
        if (missing.Count > 0) errors.Add("Missing required documents: " + string.Join(", ", missing));
        if (errors.Count > 0) throw new ValidationException("Application is incomplete", errors);
        var resubmit = a.Status == ApplicationStatus.InformationRequested;
        a.Status = ApplicationStatus.Submitted;
        a.SubmittedAt = DateTime.UtcNow; a.UpdatedAt = DateTime.UtcNow;
        AddReview(a, resubmit ? "Resubmitted" : "Submitted", c.Comment);
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpPost("{id:guid}/withdraw")]
    public async Task<IActionResult> Withdraw(Guid id, ReviewComment c)
    {
        var a = await Load(id);
        if (me.IsStaff || a.CompanyId != me.CompanyId) return Forbid();
        if (a.Status is ApplicationStatus.Approved or ApplicationStatus.Rejected or ApplicationStatus.Withdrawn) throw new DomainException("Application is closed");
        a.Status = ApplicationStatus.Withdrawn; a.UpdatedAt = DateTime.UtcNow;
        AddReview(a, "Withdrawn", c.Comment);
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpPost("{id:guid}/start-review"), Authorize(Roles = Roles.Staff)]
    public async Task<IActionResult> StartReview(Guid id)
    {
        var a = await Load(id);
        if (a.Status != ApplicationStatus.Submitted) throw new DomainException("Only submitted applications can be taken for review");
        a.Status = ApplicationStatus.UnderReview; a.AssignedOfficerId = me.Id; a.UpdatedAt = DateTime.UtcNow;
        AddReview(a, "ReviewStarted", null);
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpPost("{id:guid}/request-information"), Authorize(Roles = Roles.Staff)]
    public async Task<IActionResult> RequestInformation(Guid id, ReviewComment c)
    {
        if (string.IsNullOrWhiteSpace(c.Comment)) throw new ValidationException("Explain what information is required");
        var a = await Load(id);
        if (a.Status is not (ApplicationStatus.Submitted or ApplicationStatus.UnderReview)) throw new DomainException($"Cannot request information in status {a.Status}");
        a.Status = ApplicationStatus.InformationRequested; a.UpdatedAt = DateTime.UtcNow;
        AddReview(a, "InformationRequested", c.Comment);
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpPost("{id:guid}/reject"), Authorize(Roles = Roles.Approvers)]
    public async Task<IActionResult> Reject(Guid id, ReviewComment c)
    {
        if (string.IsNullOrWhiteSpace(c.Comment)) throw new ValidationException("A rejection reason is required");
        var a = await Load(id);
        if (a.Status is not (ApplicationStatus.Submitted or ApplicationStatus.UnderReview)) throw new DomainException($"Cannot reject in status {a.Status}");
        a.Status = ApplicationStatus.Rejected; a.UpdatedAt = DateTime.UtcNow;
        AddReview(a, "Rejected", c.Comment);
        await db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Approval by the authorized authority creates the legal permit with its own versioned boundary.</summary>
    [HttpPost("{id:guid}/approve"), Authorize(Roles = Roles.Approvers)]
    public async Task<IActionResult> Approve(Guid id, ApproveRequest r)
    {
        var a = await Load(id);
        if (a.Status is not (ApplicationStatus.Submitted or ApplicationStatus.UnderReview)) throw new DomainException($"Cannot approve in status {a.Status}");
        if (a.Company!.Status != CompanyStatus.Verified) throw new DomainException("Company must be verified before a permit can be approved");
        if (r.ValidTo <= r.ValidFrom) throw new ValidationException("ValidTo must be after ValidFrom");

        MultiPolygon boundary;
        double areaHa;
        string reason;
        if (r.ApprovedGeometry is { ValueKind: JsonValueKind.Object } ag)
        {
            var chk = await geo.ValidatePermitPolygonAsync(ag, a.Id);
            boundary = chk.Geometry; areaHa = chk.AreaHa; reason = "Approved with officer-modified boundary";
        }
        else
        {
            var v = a.Versions.First(x => x.Version == a.CurrentVersion);
            boundary = (MultiPolygon)v.Geometry.Copy(); areaHa = v.AreaHa; reason = $"Approved as proposed (application version {v.Version})";
        }
        var permitNo = string.IsNullOrWhiteSpace(r.PermitNo) ? RefNo.New("PMT") : r.PermitNo.Trim();
        if (await db.Permits.AnyAsync(p => p.PermitNo == permitNo)) throw new DomainException("Permit number already exists");

        var effective = r.ValidFrom.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var permit = new Permit
        {
            PermitNo = permitNo, ApplicationId = a.Id, CompanyId = a.CompanyId, HolderName = a.Company.Name, PermitType = a.PermitType,
            ApprovalAuthority = r.ApprovalAuthority, ApprovedById = me.Id, ValidFrom = r.ValidFrom, ValidTo = r.ValidTo,
            Conditions = r.Conditions, CurrentBoundaryVersion = 1,
        };
        permit.Boundaries.Add(new PermitBoundaryVersion { Version = 1, Geometry = boundary, AreaHa = areaHa, EffectiveFrom = effective, Reason = reason, CreatedById = me.Id });
        permit.StatusEvents.Add(new PermitStatusEvent { Status = PermitStatus.Active, EffectiveFrom = effective, Reason = "Approved", ActorId = me.Id });
        db.Permits.Add(permit);
        a.Status = ApplicationStatus.Approved; a.UpdatedAt = DateTime.UtcNow;
        AddReview(a, "Approved", r.Comment ?? $"Permit {permitNo} issued");
        audit.Log("PermitApproved", nameof(Permit), permit.Id, new { permitNo, a.ReferenceNo, r.ValidFrom, r.ValidTo, areaHa });
        await db.SaveChangesAsync();
        return Ok(new { permit.Id, permit.PermitNo });
    }

    private void AddReview(PermitApplication a, string action, string? comment)
    {
        db.ApplicationReviews.Add(new ApplicationReview { ApplicationId = a.Id, Action = action, Comment = comment, ActorId = me.Id, ActorName = me.Name, Version = a.CurrentVersion });
        audit.Log("Application" + action, nameof(PermitApplication), a.Id, new { a.ReferenceNo, comment, a.CurrentVersion });
    }

    private static void ValidateDates(ApplicationInput r)
    {
        if (r.RequestedEnd <= r.RequestedStart) throw new ValidationException("Requested end must be after start");
    }
}

public record LegacyPermitRequest(
    [Required] string PermitNo, [Required] string HolderName, Guid? CompanyId, [Required] string PermitType,
    [Required] string ApprovalAuthority, DateOnly ValidFrom, DateOnly ValidTo, string? Conditions,
    PermitStatus Status, [Required] JsonElement Geometry, string? Notes);

public record AmendBoundaryRequest([Required] JsonElement Geometry, DateOnly EffectiveFrom, [Required] string Reason);
public record PermitStatusRequest(PermitStatus Status, DateOnly EffectiveFrom, [Required] string Reason);

[ApiController, Route("api/permits"), Authorize]
public class PermitsController(AppDbContext db, CurrentUser me, AuditService audit, GeometryService geo) : ControllerBase
{
    private IQueryable<Permit> Visible() => me.IsStaff ? db.Permits : db.Permits.Where(p => p.CompanyId == me.CompanyId);

    public static string EffectiveStatus(PermitStatus s, DateOnly validFrom, DateOnly validTo, DateOnly today) =>
        s != PermitStatus.Active ? s.ToString() : today > validTo ? "Expired" : today < validFrom ? "NotYetValid" : "Active";

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? q)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var query = Visible();
        if (!string.IsNullOrWhiteSpace(q)) query = query.Where(p => p.PermitNo.Contains(q) || p.HolderName.Contains(q));
        var rows = await query.OrderByDescending(p => p.ApprovedAt).Take(1000).Select(p => new
        {
            p.Id, p.PermitNo, p.HolderName, p.PermitType, p.IsLegacy, p.Status, p.ValidFrom, p.ValidTo, p.ApprovedAt, p.CurrentBoundaryVersion,
            AreaHa = p.Boundaries.Where(b => b.Version == p.CurrentBoundaryVersion).Select(b => b.AreaHa).FirstOrDefault(),
        }).ToListAsync();
        return Ok(rows.Select(p => new { p.Id, p.PermitNo, p.HolderName, p.PermitType, p.IsLegacy, p.Status, EffectiveStatus = EffectiveStatus(p.Status, p.ValidFrom, p.ValidTo, today), p.ValidFrom, p.ValidTo, p.ApprovedAt, p.CurrentBoundaryVersion, p.AreaHa }));
    }

    /// <summary>GeoJSON FeatureCollection of current permit boundaries for the map.</summary>
    [HttpGet("map")]
    public async Task<IActionResult> Map([FromQuery] bool activeOnly = false)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var rows = await Visible().SelectMany(p => p.Boundaries.Where(b => b.Version == p.CurrentBoundaryVersion), (p, b) => new
        {
            p.Id, p.PermitNo, p.HolderName, p.Status, p.ValidFrom, p.ValidTo, p.IsLegacy, b.AreaHa, b.Geometry,
        }).ToListAsync();
        var feats = rows.Select(r => new { r, es = EffectiveStatus(r.Status, r.ValidFrom, r.ValidTo, today) })
            .Where(x => !activeOnly || x.es == "Active")
            .Select(x => new
            {
                type = "Feature", geometry = (Geometry)x.r.Geometry,
                properties = new { x.r.Id, x.r.PermitNo, x.r.HolderName, status = x.es, x.r.ValidFrom, x.r.ValidTo, x.r.IsLegacy, x.r.AreaHa },
            });
        return Ok(new { type = "FeatureCollection", features = feats });
    }

    [HttpGet("active")]
    public Task<IActionResult> Active() => Map(true);

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var p = await Visible().Include(x => x.Boundaries).Include(x => x.StatusEvents).AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id);
        if (p is null) return NotFound();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return Ok(new
        {
            p.Id, p.PermitNo, p.HolderName, p.CompanyId, p.PermitType, p.IsLegacy, p.ApplicationId, p.ApprovalAuthority, p.ApprovedAt,
            p.ValidFrom, p.ValidTo, p.Status, EffectiveStatus = EffectiveStatus(p.Status, p.ValidFrom, p.ValidTo, today), p.Conditions, p.CurrentBoundaryVersion,
            Boundaries = p.Boundaries.OrderByDescending(b => b.Version).Select(b => new { b.Version, b.AreaHa, b.EffectiveFrom, b.EffectiveTo, b.Reason, b.CreatedAt, b.Geometry }),
            StatusHistory = p.StatusEvents.OrderBy(e => e.EffectiveFrom).Select(e => new { e.Status, e.EffectiveFrom, e.Reason, e.CreatedAt }),
        });
    }

    [HttpGet("{id:guid}/boundary")]
    public async Task<IActionResult> Boundary(Guid id)
    {
        var b = await Visible().Where(p => p.Id == id)
            .SelectMany(p => p.Boundaries.Where(x => x.Version == p.CurrentBoundaryVersion)).FirstOrDefaultAsync();
        return b is null ? NotFound() : Ok(new { type = "Feature", geometry = (Geometry)b.Geometry, properties = new { b.Version, b.AreaHa, b.EffectiveFrom } });
    }

    /// <summary>Officer registration of a still-valid permit issued outside ForestGuard (prevents false alerts).</summary>
    [HttpPost("legacy"), Authorize(Roles = Roles.Staff)]
    public async Task<IActionResult> RegisterLegacy(LegacyPermitRequest r)
    {
        if (r.ValidTo <= r.ValidFrom) throw new ValidationException("ValidTo must be after ValidFrom");
        if (await db.Permits.AnyAsync(p => p.PermitNo == r.PermitNo.Trim())) throw new DomainException("Permit number already exists");
        var chk = await geo.ValidatePermitPolygonAsync(r.Geometry);
        var eff = r.ValidFrom.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var p = new Permit
        {
            PermitNo = r.PermitNo.Trim(), HolderName = r.HolderName, CompanyId = r.CompanyId, PermitType = r.PermitType, IsLegacy = true,
            ApprovalAuthority = r.ApprovalAuthority, ApprovedById = me.Id, ValidFrom = r.ValidFrom, ValidTo = r.ValidTo,
            Conditions = r.Conditions, Status = r.Status, CurrentBoundaryVersion = 1,
        };
        p.Boundaries.Add(new PermitBoundaryVersion { Version = 1, Geometry = chk.Geometry, AreaHa = chk.AreaHa, EffectiveFrom = eff, Reason = "Legacy permit registration" + (r.Notes is null ? "" : ": " + r.Notes), CreatedById = me.Id });
        p.StatusEvents.Add(new PermitStatusEvent { Status = PermitStatus.Active, EffectiveFrom = eff, Reason = "Legacy registration", ActorId = me.Id });
        if (r.Status != PermitStatus.Active)
            p.StatusEvents.Add(new PermitStatusEvent { Status = r.Status, EffectiveFrom = DateTime.UtcNow, Reason = "Status at legacy registration", ActorId = me.Id });
        db.Permits.Add(p);
        audit.Log("LegacyPermitRegistered", nameof(Permit), p.Id, new { p.PermitNo, p.HolderName, r.ValidFrom, r.ValidTo, chk.AreaHa });
        await db.SaveChangesAsync();
        return Ok(new { p.Id, p.PermitNo, chk.Warnings });
    }

    /// <summary>Boundary amendment: closes the current version and adds a new one; history is preserved.</summary>
    [HttpPost("{id:guid}/amend-boundary"), Authorize(Roles = Roles.Approvers)]
    public async Task<IActionResult> Amend(Guid id, AmendBoundaryRequest r)
    {
        var p = await db.Permits.Include(x => x.Boundaries).FirstOrDefaultAsync(x => x.Id == id) ?? throw new DomainException("Permit not found", 404);
        var chk = await geo.ValidatePermitPolygonAsync(r.Geometry);
        var eff = r.EffectiveFrom.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var cur = p.Boundaries.First(b => b.Version == p.CurrentBoundaryVersion);
        if (eff <= cur.EffectiveFrom) throw new ValidationException("Amendment must take effect after the current boundary's effective date");
        cur.EffectiveTo = eff;
        p.CurrentBoundaryVersion++;
        db.PermitBoundaryVersions.Add(new PermitBoundaryVersion { PermitId = p.Id, Version = p.CurrentBoundaryVersion, Geometry = chk.Geometry, AreaHa = chk.AreaHa, EffectiveFrom = eff, Reason = r.Reason, CreatedById = me.Id });
        audit.Log("PermitBoundaryAmended", nameof(Permit), p.Id, new { p.PermitNo, from = cur.Version, to = p.CurrentBoundaryVersion, r.Reason, r.EffectiveFrom, chk.AreaHa });
        await db.SaveChangesAsync();
        return Ok(new { p.CurrentBoundaryVersion, chk.Warnings });
    }

    [HttpPost("{id:guid}/status"), Authorize(Roles = Roles.Approvers)]
    public async Task<IActionResult> SetStatus(Guid id, PermitStatusRequest r)
    {
        var p = await db.Permits.FindAsync(id) ?? throw new DomainException("Permit not found", 404);
        var from = p.Status;
        p.Status = r.Status;
        db.PermitStatusEvents.Add(new PermitStatusEvent { PermitId = id, Status = r.Status, EffectiveFrom = r.EffectiveFrom.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), Reason = r.Reason, ActorId = me.Id });
        audit.Log("PermitStatusChanged", nameof(Permit), id, new { p.PermitNo, from, to = r.Status, r.EffectiveFrom, r.Reason });
        await db.SaveChangesAsync();
        return NoContent();
    }
}
