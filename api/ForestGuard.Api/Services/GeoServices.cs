using System.Text.Json;
using ForestGuard.Api.Data;
using ForestGuard.Api.Domain;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO.Converters;

namespace ForestGuard.Api.Services;

public class ValidationException(string message, IReadOnlyList<string>? errors = null) : Exception(message)
{
    public IReadOnlyList<string> Errors { get; } = errors ?? [message];
}

public record GeometryCheck(MultiPolygon Geometry, double AreaHa, List<string> Warnings);

public class PermitGeometryOptions
{
    public double MinAreaHa { get; set; } = 0.1;
    public double MaxAreaHa { get; set; } = 10000;
    public int MaxVertices { get; set; } = 10000;
    public bool BlockProtectedZones { get; set; } = true;
}

public class GeometryService(AppDbContext db, Microsoft.Extensions.Options.IOptions<PermitGeometryOptions> opt)
{
    public static readonly GeometryFactory Factory = NtsGeometryServices.Instance.CreateGeometryFactory(AppDbContext.Srid);

    public static readonly JsonSerializerOptions GeoJson = CreateGeoJsonOptions();

    private static JsonSerializerOptions CreateGeoJsonOptions()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        o.Converters.Add(new GeoJsonConverterFactory(Factory));
        return o;
    }

    /// <summary>Parse a GeoJSON geometry, Feature or single-feature FeatureCollection into a MultiPolygon (EPSG:4326).</summary>
    public static MultiPolygon ParsePolygonal(JsonElement json)
    {
        var el = json;
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty("type", out var t))
            throw new ValidationException("Geometry must be a GeoJSON object");
        var type = t.GetString();
        if (type == "FeatureCollection")
        {
            var feats = el.GetProperty("features");
            if (feats.GetArrayLength() != 1) throw new ValidationException("FeatureCollection must contain exactly one feature");
            el = feats[0];
            type = "Feature";
        }
        if (type == "Feature") el = el.GetProperty("geometry");
        if (el.TryGetProperty("crs", out _))
            throw new ValidationException("Only EPSG:4326 (RFC 7946) GeoJSON is accepted; remove the 'crs' member and reproject.");
        Geometry? g;
        try { g = el.Deserialize<Geometry>(GeoJson); }
        catch (Exception e) { throw new ValidationException($"Invalid GeoJSON geometry: {e.Message}"); }
        return ToMulti(g ?? throw new ValidationException("Empty geometry"));
    }

    public static MultiPolygon ToMulti(Geometry g)
    {
        g.SRID = AppDbContext.Srid;
        return g switch
        {
            MultiPolygon mp => mp,
            Polygon p => Factory.CreateMultiPolygon([p]),
            GeometryCollection gc when gc.Geometries.All(x => x is Polygon or MultiPolygon) =>
                Factory.CreateMultiPolygon(gc.Geometries.SelectMany(x => x is MultiPolygon m ? m.Geometries.Cast<Polygon>() : [(Polygon)x]).ToArray()),
            _ => throw new ValidationException($"Expected Polygon or MultiPolygon, got {g.GeometryType}"),
        };
    }

    /// <summary>Repair geometry for imported reference data (not for applicant input).</summary>
    public static MultiPolygon Repair(Geometry g)
    {
        var fixedG = g.IsValid ? g : NetTopologySuite.Geometries.Utilities.GeometryFixer.Fix(g);
        var polys = Enumerable.Range(0, fixedG.NumGeometries).Select(fixedG.GetGeometryN)
            .SelectMany(x => x is MultiPolygon m ? m.Geometries.Cast<Polygon>() : x is Polygon p ? [p] : []).ToArray();
        var mp = Factory.CreateMultiPolygon(polys);
        mp.SRID = AppDbContext.Srid;
        return mp;
    }

    public async Task<double> AreaHaAsync(Geometry g) =>
        await db.Database.SqlQuery<double>($"SELECT ST_Area({g}::geography) / 10000.0 AS \"Value\"").SingleAsync();

    /// <summary>Server-side validation of an applicant/officer-drawn permit polygon.</summary>
    public async Task<GeometryCheck> ValidatePermitPolygonAsync(JsonElement json, Guid? excludeApplicationId = null)
    {
        var o = opt.Value;
        var g = ParsePolygonal(json);
        var errors = new List<string>();
        var warnings = new List<string>();

        if (g.IsEmpty) throw new ValidationException("Geometry is empty");
        if (g.NumPoints > o.MaxVertices) errors.Add($"Too many vertices ({g.NumPoints} > {o.MaxVertices})");
        var env = g.EnvelopeInternal;
        if (env.MinX < -180 || env.MaxX > 180 || env.MinY < -90 || env.MaxY > 90)
            errors.Add("Coordinates are not longitude/latitude (EPSG:4326)");
        if (!g.IsValid)
        {
            var reason = new NetTopologySuite.Operation.Valid.IsValidOp(g).ValidationError;
            errors.Add($"Polygon is not valid: {reason?.Message} at {reason?.Coordinate}. Fix self-intersections and ring order.");
        }
        if (errors.Count > 0) throw new ValidationException("Geometry validation failed", errors);

        var area = await AreaHaAsync(g);
        if (area < o.MinAreaHa) errors.Add($"Area {area:F2} ha is below minimum {o.MinAreaHa} ha");
        if (area > o.MaxAreaHa) errors.Add($"Area {area:F0} ha exceeds maximum {o.MaxAreaHa} ha");

        var state = await db.ActiveStateBoundary().FirstOrDefaultAsync();
        if (state is null) warnings.Add("State boundary not loaded: location check skipped");
        else
        {
            var inside = await db.Database.SqlQuery<double>(
                $"SELECT COALESCE(ST_Area(ST_Intersection({g}, {state})::geography) / NULLIF(ST_Area({g}::geography),0), 0) AS \"Value\"").SingleAsync();
            if (inside < 0.99) errors.Add($"Polygon must lie within Pahang ({inside:P0} inside)");
        }

        var protectedHits = await db.ForestZones.Where(z => z.IsProtected && z.Geometry.Intersects(g))
            .Select(z => z.Category + ": " + z.Name).Take(5).ToListAsync();
        if (protectedHits.Count > 0)
        {
            var msg = "Overlaps protected/restricted zone(s): " + string.Join("; ", protectedHits);
            if (o.BlockProtectedZones) errors.Add(msg); else warnings.Add(msg);
        }

        var today = DateTime.UtcNow;
        var permitHits = await db.PermitBoundaryVersions
            .Where(b => b.EffectiveTo == null && b.Geometry.Intersects(g))
            .Join(db.Permits.Where(p => p.Status == PermitStatus.Active), b => b.PermitId, p => p.Id, (b, p) => p.PermitNo)
            .Distinct().Take(5).ToListAsync();
        if (permitHits.Count > 0) warnings.Add("Overlaps existing permit(s): " + string.Join(", ", permitHits));

        var pending = await db.PermitApplicationVersions
            .Join(db.PermitApplications, v => v.ApplicationId, a => a.Id, (v, a) => new { v, a })
            .Where(x => x.a.Id != excludeApplicationId && x.v.Version == x.a.CurrentVersion
                        && (x.a.Status == ApplicationStatus.Submitted || x.a.Status == ApplicationStatus.UnderReview)
                        && x.v.Geometry.Intersects(g))
            .Select(x => x.a.ReferenceNo).Take(5).ToListAsync();
        if (pending.Count > 0) warnings.Add("Overlaps pending application(s): " + string.Join(", ", pending));

        var inForest = await db.ForestZones.AnyAsync(z => z.Geometry.Intersects(g));
        if (!inForest && await db.ForestZones.AnyAsync()) warnings.Add("Polygon does not intersect any registered forest zone");

        if (errors.Count > 0) throw new ValidationException("Geometry validation failed", errors);
        return new GeometryCheck(g, Math.Round(area, 3), warnings);
    }
}

public record SpatialAssessment(
    string ForestCategory, Guid? ForestZoneId, string? ForestZoneName, bool InProtectedZone, string? District,
    PermitMatch PermitMatch, Guid? PermitId, string? PermitNo, double OverlapFraction, double AreaOutsideHa,
    bool RaiseAlert, AlertPriority Priority, string Reason);

/// <summary>
/// Compares a detected change with legal forest layers and with permits valid during the observation window
/// (architecture doc §5.3). Produces a potential-violation assessment, never a legal finding.
/// </summary>
public class SpatialValidationService(AppDbContext db)
{
    public const double WithinThreshold = 0.95;
    public const double MinOutsideHa = 0.5;
    public const double LargeAreaHa = 5.0;

    private record ZoneHit(Guid Id, string Category, string Name, bool IsProtected);
    private record PermitHit(Guid Id, string PermitNo, DateOnly ValidFrom, DateOnly ValidTo);

    public async Task<SpatialAssessment> AssessAsync(MultiPolygon g, double areaHa, DateOnly windowStart, DateOnly windowEnd, CancellationToken ct = default)
    {
        var zone = await db.Database.SqlQuery<ZoneHit>($@"
            SELECT z.id, z.category, z.name, z.is_protected
            FROM forest_zones z JOIN geospatial_datasets d ON d.id = z.dataset_id AND d.is_active
            WHERE ST_Intersects(z.geometry, {g})
            ORDER BY z.is_protected DESC, ST_Area(ST_Intersection(z.geometry, {g})) DESC
            LIMIT 1").FirstOrDefaultAsync(ct);

        var district = await db.Database.SqlQuery<string>($@"
            SELECT a.name AS ""Value"" FROM admin_areas a JOIN geospatial_datasets d ON d.id = a.dataset_id AND d.is_active
            WHERE a.kind = 'ForestDistrict' AND ST_Intersects(a.geometry, {g})
            ORDER BY ST_Area(ST_Intersection(a.geometry, {g})) DESC LIMIT 1").FirstOrDefaultAsync(ct);

        var ws = windowStart.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var we = windowEnd.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);

        // Permits whose boundary version was in effect at some point of the window and intersects the change,
        // plus permits whose validity has not started yet (their first boundary only takes effect at ValidFrom,
        // so without this a clearing before the start date would be misreported as "outside any permit").
        var candidates = await db.Database.SqlQuery<PermitHit>($@"
            SELECT DISTINCT p.id, p.permit_no, p.valid_from, p.valid_to
            FROM permits p JOIN permit_boundary_versions b ON b.permit_id = p.id
            WHERE ((b.effective_from <= {we} AND (b.effective_to IS NULL OR b.effective_to > {ws}))
                   OR (p.valid_from > {windowEnd} AND b.version = 1))
              AND ST_Intersects(b.geometry, {g})").ToListAsync(ct);

        var ids = candidates.Select(c => c.Id).ToList();
        var events = await db.PermitStatusEvents.Where(e => ids.Contains(e.PermitId)).OrderBy(e => e.EffectiveFrom).ToListAsync(ct);

        bool ActiveDuringWindow(Guid id)
        {
            var ev = events.Where(e => e.PermitId == id).ToList();
            if (ev.Count == 0) return true;
            var atStart = ev.LastOrDefault(e => e.EffectiveFrom <= ws)?.Status ?? ev.First().Status;
            return atStart == PermitStatus.Active || ev.Any(e => e.EffectiveFrom > ws && e.EffectiveFrom <= we && e.Status == PermitStatus.Active);
        }

        var valid = candidates.Where(c => c.ValidFrom <= windowEnd && c.ValidTo >= windowStart && ActiveDuringWindow(c.Id)).ToList();
        double overlap = 0;
        if (valid.Count > 0)
        {
            var vids = valid.Select(v => v.Id).ToArray();
            overlap = await db.Database.SqlQuery<double>($@"
                SELECT COALESCE(ST_Area(ST_Intersection({g}, ST_Union(b.geometry))::geography) / NULLIF(ST_Area({g}::geography), 0), 0) AS ""Value""
                FROM permit_boundary_versions b
                WHERE b.permit_id = ANY({vids}) AND b.effective_from <= {we} AND (b.effective_to IS NULL OR b.effective_to > {ws})").SingleAsync(ct);
        }

        var category = zone?.Category ?? "Unclassified";
        var prot = zone?.IsProtected ?? false;
        var outsideHa = Math.Round(areaHa * (1 - overlap), 3);
        PermitMatch match;
        PermitHit? permit = valid.FirstOrDefault();
        string reason;

        if (overlap >= WithinThreshold || (overlap > 0 && outsideHa < MinOutsideHa))
        {
            match = PermitMatch.WithinActivePermit;
            reason = $"Perubahan dalam kawasan permit aktif yang diluluskan {permit?.PermitNo}";
        }
        else if (overlap > 0)
        {
            match = PermitMatch.PartiallyOutsidePermit;
            reason = $"{outsideHa:F2} ha kehilangan hutan melepasi sempadan diluluskan permit {permit?.PermitNo}";
        }
        else
        {
            var invalid = candidates.FirstOrDefault();
            permit = invalid;
            if (invalid is null)
            {
                match = PermitMatch.OutsidePermit;
                reason = "Kehilangan litupan hutan di luar semua kawasan permit aktif yang diluluskan";
            }
            else if (!ActiveDuringWindow(invalid.Id))
            {
                match = PermitMatch.SuspendedOrRevokedPermit;
                reason = $"Kehilangan litupan hutan dalam permit {invalid.PermitNo} yang digantung atau dibatalkan dalam tempoh pemerhatian";
            }
            else if (invalid.ValidTo < windowStart)
            {
                match = PermitMatch.ExpiredPermit;
                reason = $"Kehilangan litupan hutan dalam permit {invalid.PermitNo} yang tamat tempoh pada {invalid.ValidTo:yyyy-MM-dd}";
            }
            else
            {
                match = PermitMatch.NotYetValidPermit;
                reason = $"Kehilangan litupan hutan dalam permit {invalid.PermitNo} sebelum tarikh sah bermula {invalid.ValidFrom:yyyy-MM-dd}";
            }
        }

        var raise = match != PermitMatch.WithinActivePermit;
        AlertPriority priority;
        if (prot || match is PermitMatch.ExpiredPermit or PermitMatch.SuspendedOrRevokedPermit || outsideHa >= LargeAreaHa)
            priority = AlertPriority.High;
        else if (zone is not null) priority = AlertPriority.Medium;
        else priority = AlertPriority.Low;

        if (prot && raise) reason += $"; terletak dalam zon dilindungi atau terhad ({zone!.Name})";
        if (zone is null && raise) reason += "; di luar lapisan hutan sah yang diketahui (jurang data pengelasan)";

        return new SpatialAssessment(category, zone?.Id, zone?.Name, prot, district, match, permit?.Id, permit?.PermitNo,
            Math.Round(overlap, 4), match == PermitMatch.WithinActivePermit ? 0 : outsideHa, raise, priority, reason);
    }
}
