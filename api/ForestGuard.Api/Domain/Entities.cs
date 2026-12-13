using NetTopologySuite.Geometries;

namespace ForestGuard.Api.Domain;

public static class Roles
{
    public const string Applicant = "Applicant";       // company user who prepares applications
    public const string TeamLeader = "TeamLeader";     // company field team leader
    public const string Officer = "Officer";           // forestry officer: reviews, triages alerts
    public const string Supervisor = "Supervisor";     // approves permits, closes investigations
    public const string Admin = "Admin";               // system administration, datasets

    public const string Staff = Officer + "," + Supervisor + "," + Admin;
    public const string Approvers = Supervisor + "," + Admin;
    public const string Company = Applicant + "," + TeamLeader;
    public static readonly string[] All = [Applicant, TeamLeader, Officer, Supervisor, Admin];
}

public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Email { get; set; } = "";
    public string FullName { get; set; } = "";
    public string? Phone { get; set; }
    public string PasswordHash { get; set; } = "";
    public List<string> Roles { get; set; } = [];
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
}

public enum CompanyStatus { PendingVerification, Verified, Suspended, Rejected }

public class Company
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string RegistrationNo { get; set; } = "";
    public string Address { get; set; } = "";
    public string ContactEmail { get; set; } = "";
    public string? ContactPhone { get; set; }
    public CompanyStatus Status { get; set; } = CompanyStatus.PendingVerification;
    public Guid? VerifiedById { get; set; }
    public DateTime? VerifiedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<CompanyMember> Members { get; set; } = [];
}

public class CompanyMember
{
    public Guid CompanyId { get; set; }
    public Company? Company { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public string MemberRole { get; set; } = "Applicant"; // Representative | Applicant | TeamLeader
    public bool IsAuthorizedRepresentative { get; set; }
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
}

public enum ApplicationStatus { Draft, Submitted, UnderReview, InformationRequested, Approved, Rejected, Withdrawn }

public class PermitApplication
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ReferenceNo { get; set; } = "";
    public Guid CompanyId { get; set; }
    public Company? Company { get; set; }
    public Guid ApplicantId { get; set; }
    public User? Applicant { get; set; }
    public string PermitType { get; set; } = "Logging";
    public string ActivityDescription { get; set; } = "";
    public string LocationDescription { get; set; } = "";
    public DateOnly RequestedStart { get; set; }
    public DateOnly RequestedEnd { get; set; }
    public ApplicationStatus Status { get; set; } = ApplicationStatus.Draft;
    public int CurrentVersion { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public Guid? AssignedOfficerId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public List<PermitApplicationVersion> Versions { get; set; } = [];
    public List<PermitDocument> Documents { get; set; } = [];
    public List<ApplicationReview> Reviews { get; set; } = [];
}

/// <summary>Applicant-proposed geometry and attributes. Never used as a legal permit boundary.</summary>
public class PermitApplicationVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ApplicationId { get; set; }
    public int Version { get; set; }
    public MultiPolygon Geometry { get; set; } = null!;
    public double AreaHa { get; set; }
    public string? ChangeNote { get; set; }
    public Guid CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class PermitDocument
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ApplicationId { get; set; }
    public string DocumentType { get; set; } = "";
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }
    public string StorageKey { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public Guid UploadedById { get; set; }
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}

public class ApplicationReview
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ApplicationId { get; set; }
    public string Action { get; set; } = ""; // Submitted | ReviewStarted | InformationRequested | Approved | Rejected | Resubmitted | Withdrawn
    public string? Comment { get; set; }
    public Guid ActorId { get; set; }
    public string? ActorName { get; set; }
    public int? Version { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public enum PermitStatus { Active, Suspended, Revoked, Closed }

public class Permit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string PermitNo { get; set; } = "";
    public Guid? ApplicationId { get; set; }
    public Guid? CompanyId { get; set; }
    public Company? Company { get; set; }
    public string HolderName { get; set; } = "";
    public string PermitType { get; set; } = "Logging";
    public bool IsLegacy { get; set; }
    public string ApprovalAuthority { get; set; } = "";
    public Guid ApprovedById { get; set; }
    public DateTime ApprovedAt { get; set; } = DateTime.UtcNow;
    public DateOnly ValidFrom { get; set; }
    public DateOnly ValidTo { get; set; }
    /// <summary>Current administrative status. Historical status is in StatusEvents.</summary>
    public PermitStatus Status { get; set; } = PermitStatus.Active;
    public string? Conditions { get; set; }
    public int CurrentBoundaryVersion { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<PermitBoundaryVersion> Boundaries { get; set; } = [];
    public List<PermitStatusEvent> StatusEvents { get; set; } = [];
}

/// <summary>Approved, versioned legal boundary. Effective interval supports observation-date matching.</summary>
public class PermitBoundaryVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PermitId { get; set; }
    public int Version { get; set; }
    public MultiPolygon Geometry { get; set; } = null!;
    public double AreaHa { get; set; }
    public DateTime EffectiveFrom { get; set; }
    public DateTime? EffectiveTo { get; set; }
    public string Reason { get; set; } = "";
    public Guid CreatedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class PermitStatusEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PermitId { get; set; }
    public PermitStatus Status { get; set; }
    public DateTime EffectiveFrom { get; set; }
    public string? Reason { get; set; }
    public Guid ActorId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class GeospatialDataset
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Layer { get; set; } = ""; // StateBoundary | ForestZone | ForestDistrict | ForestCompartment
    public string Custodian { get; set; } = "";
    public string? SourceUrl { get; set; }
    public string? License { get; set; }
    public bool IsAuthoritative { get; set; }
    public string SourceCrs { get; set; } = "EPSG:4326";
    public string Version { get; set; } = "1";
    public DateOnly? EffectiveDate { get; set; }
    public string? RefreshSchedule { get; set; }
    public int FeatureCount { get; set; }
    public int InvalidGeometriesRepaired { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    public Guid ImportedById { get; set; }
    public DateTime ImportedAt { get; set; } = DateTime.UtcNow;
}

public static class ForestCategories
{
    public const string PermanentReservedForest = "PermanentReservedForest";
    public const string StateLandForest = "StateLandForest";
    public const string WildlifeReserve = "WildlifeReserve";
    public const string NationalPark = "NationalPark";
    public const string OtherForest = "OtherForest";
    public const string ProtectedZone = "ProtectedZone";
    public static readonly string[] All = [PermanentReservedForest, StateLandForest, WildlifeReserve, NationalPark, OtherForest, ProtectedZone];
    public static readonly string[] Protected = [WildlifeReserve, NationalPark, ProtectedZone];
}

public class ForestZone
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DatasetId { get; set; }
    public string Category { get; set; } = ForestCategories.OtherForest;
    public string Name { get; set; } = "";
    public string? ReferenceId { get; set; }
    public string? LegalStatus { get; set; }
    public string? Restrictions { get; set; }
    public bool IsProtected { get; set; }
    public MultiPolygon Geometry { get; set; } = null!;
    public string? Properties { get; set; } // jsonb
}

public class AdminArea
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DatasetId { get; set; }
    public string Kind { get; set; } = ""; // StateBoundary | ForestDistrict | ForestCompartment
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? ParentName { get; set; }
    public MultiPolygon Geometry { get; set; } = null!;
}

public class MonitoringTile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = "";
    public Polygon Geometry { get; set; } = null!;
    public bool IsActive { get; set; } = true;
    public string LastStatus { get; set; } = "NeverProcessed"; // Completed | AwaitingImagery | Failed
    public DateTime? LastProcessedAt { get; set; }
    public DateOnly? LastComparisonEnd { get; set; }
    public double? LastValidFraction { get; set; }
}

public class SatelliteScene
{
    public string Id { get; set; } = "";
    public string Provider { get; set; } = "";
    public string Collection { get; set; } = "";
    public DateTime AcquiredAt { get; set; }
    public string? MgrsTile { get; set; }
    public double? CloudCover { get; set; }
    public string? ProcessingBaseline { get; set; }
    public Geometry? Footprint { get; set; }
    public string? Assets { get; set; } // jsonb
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public enum JobStatus { Queued, Running, Completed, InsufficientImagery, NoScenes, Failed, Cancelled }

public class ProcessingJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string JobType { get; set; } = "ChangeDetection";
    public Guid? TileId { get; set; }
    public MonitoringTile? Tile { get; set; }
    public Polygon Area { get; set; } = null!;
    public DateOnly BeforeStart { get; set; }
    public DateOnly BeforeEnd { get; set; }
    public DateOnly AfterStart { get; set; }
    public DateOnly AfterEnd { get; set; }
    public string? Parameters { get; set; } // jsonb
    public JobStatus Status { get; set; } = JobStatus.Queued;
    public string IdempotencyKey { get; set; } = "";
    public int Attempts { get; set; }
    public int MaxAttempts { get; set; } = 3;
    public string? ClaimedBy { get; set; }
    public DateTime? ClaimedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string? Message { get; set; }
    public string? Error { get; set; }
    public string? Stats { get; set; } // jsonb
    public string? Provenance { get; set; } // jsonb
    public string? OverviewKey { get; set; }
    public Guid? RequestedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class JobScene
{
    public Guid JobId { get; set; }
    public string SceneId { get; set; } = "";
    public string Period { get; set; } = ""; // before | after
}

public enum PermitMatch
{
    WithinActivePermit,
    PartiallyOutsidePermit,
    OutsidePermit,
    ExpiredPermit,
    SuspendedOrRevokedPermit,
    NotYetValidPermit,
}

public class ChangeDetection
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid JobId { get; set; }
    public MultiPolygon Geometry { get; set; } = null!;
    public double AreaHa { get; set; }
    public DateOnly FirstObserved { get; set; }
    public DateOnly LastObserved { get; set; }
    public DateOnly BaselineStart { get; set; }
    public DateOnly BaselineEnd { get; set; }
    public string Algorithm { get; set; } = "";
    public string AlgorithmVersion { get; set; } = "";
    public double MeanDeltaNdvi { get; set; }
    public double MeanDeltaNbr { get; set; }
    public double MeanNdviBefore { get; set; }
    public double MeanNdviAfter { get; set; }
    public int MinObservations { get; set; }
    /// <summary>0-1 change-strength score (spectral magnitude + observation support). Not a probability of illegality.</summary>
    public double Score { get; set; }
    public List<string> QualityFlags { get; set; } = [];
    public string ForestCategory { get; set; } = "Unclassified";
    public Guid? ForestZoneId { get; set; }
    public string? ForestZoneName { get; set; }
    public bool InProtectedZone { get; set; }
    public string? District { get; set; }
    public PermitMatch PermitMatch { get; set; }
    public Guid? PermitId { get; set; }
    public string? PermitNo { get; set; }
    public double PermitOverlapFraction { get; set; }
    public double AreaOutsidePermitHa { get; set; }
    public string? EvidenceKey { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public enum AlertStatus { New, Assigned, UnderReview, FieldVerification, Resolved, Dismissed }
public enum AlertPriority { Low, Medium, High }

public class DetectionAlert
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ReferenceNo { get; set; } = "";
    public Guid ChangeDetectionId { get; set; }
    public ChangeDetection? Change { get; set; }
    public string Reason { get; set; } = "";
    public AlertPriority Priority { get; set; }
    public AlertStatus Status { get; set; } = AlertStatus.New;
    public string ForestCategory { get; set; } = "";
    public string? District { get; set; }
    public PermitMatch PermitMatch { get; set; }
    public Guid? AssignedToId { get; set; }
    public User? AssignedTo { get; set; }
    public string? Outcome { get; set; }
    public string? ResolutionNote { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public static class InvestigationOutcomes
{
    public const string ConfirmedUnauthorizedClearing = "ConfirmedUnauthorizedClearing";
    public const string AuthorizedActivity = "AuthorizedActivity";
    public const string NaturalCause = "NaturalCause";
    public const string OtherLandUseChange = "OtherLandUseChange";
    public const string FalsePositive = "FalsePositive";
    public const string Inconclusive = "Inconclusive";
    public static readonly string[] All = [ConfirmedUnauthorizedClearing, AuthorizedActivity, NaturalCause, OtherLandUseChange, FalsePositive, Inconclusive];
}

public class InvestigationCase
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string CaseNo { get; set; } = "";
    public Guid AlertId { get; set; }
    public DetectionAlert? Alert { get; set; }
    public Guid OpenedById { get; set; }
    public Guid? LeadOfficerId { get; set; }
    public string Status { get; set; } = "Open"; // Open | FieldVerification | PendingClosure | Closed
    public DateOnly? FieldVisitDate { get; set; }
    public string? Findings { get; set; }
    public string? Outcome { get; set; }
    public Guid? ClosedById { get; set; }
    public DateTime? ClosedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<CaseNote> Notes { get; set; } = [];
}

public class CaseNote
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CaseId { get; set; }
    public Guid AuthorId { get; set; }
    public string AuthorName { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class EvidenceFile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ChangeDetectionId { get; set; }
    public Guid? CaseId { get; set; }
    public Guid? JobId { get; set; }
    public string Kind { get; set; } = ""; // BeforeAfterPanel | ChangeMask | FieldPhoto | Report | Other
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }
    public string StorageKey { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public Guid? UploadedById { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class AuditLog
{
    public long Id { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public Guid? UserId { get; set; }
    public string? UserEmail { get; set; }
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public string? EntityId { get; set; }
    public string? Details { get; set; } // jsonb
    public string? IpAddress { get; set; }
}
