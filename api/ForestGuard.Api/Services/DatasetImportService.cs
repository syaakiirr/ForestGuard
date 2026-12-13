using System.Text.Json;
using ForestGuard.Api.Data;
using ForestGuard.Api.Domain;
using NetTopologySuite.Geometries;

namespace ForestGuard.Api.Services;

public class DatasetImportRequest
{
    public string Name { get; set; } = "";
    /// <summary>StateBoundary | ForestZone | ForestDistrict | ForestCompartment</summary>
    public string Layer { get; set; } = "";
    public string Custodian { get; set; } = "";
    public string? SourceUrl { get; set; }
    public string? License { get; set; }
    public bool IsAuthoritative { get; set; }
    public string Version { get; set; } = "1";
    public DateOnly? EffectiveDate { get; set; }
    public string? RefreshSchedule { get; set; }
    public string? Notes { get; set; }
    /// <summary>Fixed category for every feature (ForestZone layer), or use CategoryField.</summary>
    public string? Category { get; set; }
    public string? CategoryField { get; set; }
    public string? NameField { get; set; }
    public string? CodeField { get; set; }
    public string? LegalStatusField { get; set; }
    public string? ParentField { get; set; }
    /// <summary>Deactivate this dataset once the new one is imported (versioned replacement).</summary>
    public Guid? ReplacesDatasetId { get; set; }
}

/// <summary>Imports GeoJSON (EPSG:4326) reference layers with provenance. Invalid geometries are repaired and counted.</summary>
public class DatasetImportService(AppDbContext db, AuditService audit)
{
    public static readonly string[] Layers = ["StateBoundary", "ForestZone", "ForestDistrict", "ForestCompartment"];

    public async Task<GeospatialDataset> ImportAsync(Stream geojson, DatasetImportRequest r, Guid userId, CancellationToken ct = default)
    {
        if (!Layers.Contains(r.Layer)) throw new ValidationException($"Layer must be one of {string.Join(", ", Layers)}");
        if (string.IsNullOrWhiteSpace(r.Name) || string.IsNullOrWhiteSpace(r.Custodian))
            throw new ValidationException("Name and custodian are required (dataset provenance)");
        if (r.Layer == "ForestZone" && r.Category is null && r.CategoryField is null)
            throw new ValidationException("ForestZone import needs Category or CategoryField");
        if (r.Category is not null && !ForestCategories.All.Contains(r.Category))
            throw new ValidationException($"Category must be one of {string.Join(", ", ForestCategories.All)}");

        using var doc = await JsonDocument.ParseAsync(geojson, cancellationToken: ct);
        var root = doc.RootElement;
        if (root.TryGetProperty("crs", out var crs))
        {
            var name = crs.GetRawText();
            if (!name.Contains("4326") && !name.Contains("CRS84"))
                throw new ValidationException("GeoJSON must be in EPSG:4326 / CRS84. Reproject before import (e.g. ogr2ogr -t_srs EPSG:4326).");
        }
        if (root.GetProperty("type").GetString() != "FeatureCollection") throw new ValidationException("Expected a FeatureCollection");

        var ds = new GeospatialDataset
        {
            Name = r.Name, Layer = r.Layer, Custodian = r.Custodian, SourceUrl = r.SourceUrl, License = r.License,
            IsAuthoritative = r.IsAuthoritative, Version = r.Version, EffectiveDate = r.EffectiveDate,
            RefreshSchedule = r.RefreshSchedule, Notes = r.Notes, ImportedById = userId,
        };
        db.GeospatialDatasets.Add(ds);

        int count = 0, repaired = 0, idx = 0;
        var errors = new List<string>();
        foreach (var f in root.GetProperty("features").EnumerateArray())
        {
            idx++;
            var props = f.TryGetProperty("properties", out var p) && p.ValueKind == JsonValueKind.Object ? p : default;
            string? Prop(string? field) => field is not null && props.ValueKind == JsonValueKind.Object && props.TryGetProperty(field, out var v)
                ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString()) : null;

            Geometry? g;
            try { g = f.GetProperty("geometry").Deserialize<Geometry>(GeometryService.GeoJson); }
            catch (Exception e) { errors.Add($"Feature {idx}: {e.Message}"); continue; }
            if (g is null || g.IsEmpty) { errors.Add($"Feature {idx}: empty geometry"); continue; }
            if (!g.IsValid) repaired++;
            MultiPolygon mp;
            try { mp = GeometryService.Repair(g); }
            catch (Exception e) { errors.Add($"Feature {idx}: {e.Message}"); continue; }
            if (mp.IsEmpty) { errors.Add($"Feature {idx}: not polygonal"); continue; }

            var name = Prop(r.NameField) ?? $"{r.Layer} {idx}";
            var code = Prop(r.CodeField) ?? idx.ToString();
            if (r.Layer == "ForestZone")
            {
                var cat = r.Category ?? Prop(r.CategoryField);
                if (cat is null || !ForestCategories.All.Contains(cat)) { errors.Add($"Feature {idx}: unknown category '{cat}'"); continue; }
                db.ForestZones.Add(new ForestZone
                {
                    DatasetId = ds.Id, Category = cat, Name = name, ReferenceId = Prop(r.CodeField),
                    LegalStatus = Prop(r.LegalStatusField), IsProtected = ForestCategories.Protected.Contains(cat),
                    Geometry = mp, Properties = props.ValueKind == JsonValueKind.Object ? props.GetRawText() : null,
                });
            }
            else
            {
                db.AdminAreas.Add(new AdminArea { DatasetId = ds.Id, Kind = r.Layer, Code = code, Name = name, ParentName = Prop(r.ParentField), Geometry = mp });
            }
            count++;
        }
        if (count == 0) throw new ValidationException("No valid features imported", errors.Take(20).ToList());

        ds.FeatureCount = count;
        ds.InvalidGeometriesRepaired = repaired;
        if (errors.Count > 0) ds.Notes = (ds.Notes + $"\nSkipped {errors.Count} feature(s): " + string.Join("; ", errors.Take(10))).Trim();

        if (r.ReplacesDatasetId is { } old && await db.GeospatialDatasets.FindAsync([old], ct) is { } prev) prev.IsActive = false;
        if (r.Layer == "StateBoundary")
            foreach (var prev2 in db.GeospatialDatasets.Where(d => d.Layer == "StateBoundary" && d.Id != ds.Id)) prev2.IsActive = false;

        audit.Log("DatasetImported", nameof(GeospatialDataset), ds.Id, new { ds.Name, ds.Layer, count, repaired, skipped = errors.Count });
        await db.SaveChangesAsync(ct);
        return ds;
    }
}
