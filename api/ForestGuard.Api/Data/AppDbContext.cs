using ForestGuard.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace ForestGuard.Api.Data;

public static class QueryExtensions
{
    public static IQueryable<NetTopologySuite.Geometries.MultiPolygon> ActiveStateBoundary(this AppDbContext db) =>
        db.AdminAreas.Where(a => a.Kind == "StateBoundary")
            .Join(db.GeospatialDatasets.Where(d => d.IsActive), a => a.DatasetId, d => d.Id, (a, d) => new { a.Geometry, d.ImportedAt })
            .OrderByDescending(x => x.ImportedAt).Select(x => x.Geometry);
}

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public const int Srid = 4326;

    public DbSet<User> Users => Set<User>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<CompanyMember> CompanyMembers => Set<CompanyMember>();
    public DbSet<PermitApplication> PermitApplications => Set<PermitApplication>();
    public DbSet<PermitApplicationVersion> PermitApplicationVersions => Set<PermitApplicationVersion>();
    public DbSet<PermitDocument> PermitDocuments => Set<PermitDocument>();
    public DbSet<ApplicationReview> ApplicationReviews => Set<ApplicationReview>();
    public DbSet<Permit> Permits => Set<Permit>();
    public DbSet<PermitBoundaryVersion> PermitBoundaryVersions => Set<PermitBoundaryVersion>();
    public DbSet<PermitStatusEvent> PermitStatusEvents => Set<PermitStatusEvent>();
    public DbSet<GeospatialDataset> GeospatialDatasets => Set<GeospatialDataset>();
    public DbSet<ForestZone> ForestZones => Set<ForestZone>();
    public DbSet<AdminArea> AdminAreas => Set<AdminArea>();
    public DbSet<MonitoringTile> MonitoringTiles => Set<MonitoringTile>();
    public DbSet<SatelliteScene> SatelliteScenes => Set<SatelliteScene>();
    public DbSet<ProcessingJob> ProcessingJobs => Set<ProcessingJob>();
    public DbSet<JobScene> JobScenes => Set<JobScene>();
    public DbSet<ChangeDetection> ChangeDetections => Set<ChangeDetection>();
    public DbSet<DetectionAlert> DetectionAlerts => Set<DetectionAlert>();
    public DbSet<InvestigationCase> InvestigationCases => Set<InvestigationCase>();
    public DbSet<CaseNote> CaseNotes => Set<CaseNote>();
    public DbSet<EvidenceFile> EvidenceFiles => Set<EvidenceFile>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasPostgresExtension("postgis");

        b.Entity<User>(e =>
        {
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(256);
        });
        b.Entity<Company>(e =>
        {
            e.HasIndex(x => x.RegistrationNo).IsUnique();
            e.Property(x => x.Status).HasConversion<string>();
        });
        b.Entity<CompanyMember>(e =>
        {
            e.HasKey(x => new { x.CompanyId, x.UserId });
            e.HasOne(x => x.Company).WithMany(c => c.Members).HasForeignKey(x => x.CompanyId);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
        });
        b.Entity<PermitApplication>(e =>
        {
            e.HasIndex(x => x.ReferenceNo).IsUnique();
            e.Property(x => x.Status).HasConversion<string>();
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId);
            e.HasOne(x => x.Applicant).WithMany().HasForeignKey(x => x.ApplicantId);
            e.HasMany(x => x.Versions).WithOne().HasForeignKey(v => v.ApplicationId);
            e.HasMany(x => x.Documents).WithOne().HasForeignKey(v => v.ApplicationId);
            e.HasMany(x => x.Reviews).WithOne().HasForeignKey(v => v.ApplicationId);
        });
        b.Entity<PermitApplicationVersion>(e =>
        {
            e.HasIndex(x => new { x.ApplicationId, x.Version }).IsUnique();
            e.Property(x => x.Geometry).HasColumnType($"geometry(MultiPolygon,{Srid})");
            e.HasIndex(x => x.Geometry).HasMethod("gist");
        });
        b.Entity<Permit>(e =>
        {
            e.HasIndex(x => x.PermitNo).IsUnique();
            e.Property(x => x.Status).HasConversion<string>();
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId);
            e.HasMany(x => x.Boundaries).WithOne().HasForeignKey(v => v.PermitId);
            e.HasMany(x => x.StatusEvents).WithOne().HasForeignKey(v => v.PermitId);
        });
        b.Entity<PermitBoundaryVersion>(e =>
        {
            e.HasIndex(x => new { x.PermitId, x.Version }).IsUnique();
            e.Property(x => x.Geometry).HasColumnType($"geometry(MultiPolygon,{Srid})");
            e.HasIndex(x => x.Geometry).HasMethod("gist");
        });
        b.Entity<PermitStatusEvent>(e => e.Property(x => x.Status).HasConversion<string>());
        b.Entity<ForestZone>(e =>
        {
            e.Property(x => x.Geometry).HasColumnType($"geometry(MultiPolygon,{Srid})");
            e.HasIndex(x => x.Geometry).HasMethod("gist");
            e.HasIndex(x => x.Category);
            e.Property(x => x.Properties).HasColumnType("jsonb");
        });
        b.Entity<AdminArea>(e =>
        {
            e.Property(x => x.Geometry).HasColumnType($"geometry(MultiPolygon,{Srid})");
            e.HasIndex(x => x.Geometry).HasMethod("gist");
            e.HasIndex(x => x.Kind);
        });
        b.Entity<MonitoringTile>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Geometry).HasColumnType($"geometry(Polygon,{Srid})");
            e.HasIndex(x => x.Geometry).HasMethod("gist");
        });
        b.Entity<SatelliteScene>(e =>
        {
            e.Property(x => x.Footprint).HasColumnType($"geometry(Geometry,{Srid})");
            e.Property(x => x.Assets).HasColumnType("jsonb");
            e.HasIndex(x => x.AcquiredAt);
        });
        b.Entity<ProcessingJob>(e =>
        {
            e.HasIndex(x => x.IdempotencyKey).IsUnique();
            e.HasIndex(x => x.Status);
            e.Property(x => x.Status).HasConversion<string>();
            e.Property(x => x.Area).HasColumnType($"geometry(Polygon,{Srid})");
            e.Property(x => x.Parameters).HasColumnType("jsonb");
            e.Property(x => x.Stats).HasColumnType("jsonb");
            e.Property(x => x.Provenance).HasColumnType("jsonb");
            e.HasOne(x => x.Tile).WithMany().HasForeignKey(x => x.TileId);
        });
        b.Entity<JobScene>(e => e.HasKey(x => new { x.JobId, x.SceneId, x.Period }));
        b.Entity<ChangeDetection>(e =>
        {
            e.Property(x => x.Geometry).HasColumnType($"geometry(MultiPolygon,{Srid})");
            e.HasIndex(x => x.Geometry).HasMethod("gist");
            e.Property(x => x.PermitMatch).HasConversion<string>();
            e.HasIndex(x => x.JobId);
        });
        b.Entity<DetectionAlert>(e =>
        {
            e.HasIndex(x => x.ReferenceNo).IsUnique();
            e.HasIndex(x => x.Status);
            e.Property(x => x.Status).HasConversion<string>();
            e.Property(x => x.Priority).HasConversion<string>();
            e.Property(x => x.PermitMatch).HasConversion<string>();
            e.HasOne(x => x.Change).WithMany().HasForeignKey(x => x.ChangeDetectionId);
            e.HasOne(x => x.AssignedTo).WithMany().HasForeignKey(x => x.AssignedToId);
        });
        b.Entity<InvestigationCase>(e =>
        {
            e.HasIndex(x => x.CaseNo).IsUnique();
            e.HasOne(x => x.Alert).WithMany().HasForeignKey(x => x.AlertId);
            e.HasMany(x => x.Notes).WithOne().HasForeignKey(n => n.CaseId);
        });
        b.Entity<AuditLog>(e =>
        {
            e.Property(x => x.Details).HasColumnType("jsonb");
            e.HasIndex(x => x.At);
            e.HasIndex(x => new { x.EntityType, x.EntityId });
        });
    }
}
