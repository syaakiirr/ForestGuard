using System.Security.Cryptography;
using System.Text;
using ForestGuard.Api.Data;
using ForestGuard.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ForestGuard.Api.Services;

public class WorkerOptions
{
    public string ApiKey { get; set; } = "";
    public int StaleJobMinutes { get; set; } = 120;
}

public class MonitoringOptions
{
    /// <summary>When true, the scheduler enqueues statewide tile jobs automatically.</summary>
    public bool AutoSchedule { get; set; }
    public int CadenceDays { get; set; } = 30;
    public int ComparisonWindowDays { get; set; } = 90;
    public double TileSizeDeg { get; set; } = 0.1;
}

public class SeedOptions
{
    public bool DemoUsers { get; set; }
    public string DemoPassword { get; set; } = "";
    public string? StateBoundaryPath { get; set; }
}

public class ValidationExceptionFilter : IExceptionFilter
{
    public void OnException(ExceptionContext ctx)
    {
        switch (ctx.Exception)
        {
            case ValidationException v:
                ctx.Result = new BadRequestObjectResult(new { error = v.Message, errors = v.Errors });
                ctx.ExceptionHandled = true;
                break;
            case DomainException d:
                ctx.Result = new ObjectResult(new { error = d.Message }) { StatusCode = d.StatusCode };
                ctx.ExceptionHandled = true;
                break;
        }
    }
}

public class DomainException(string message, int statusCode = 409) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

/// <summary>Requires the X-Worker-Key header (Python processing worker → API).</summary>
public class WorkerKeyAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext ctx)
    {
        var opt = ctx.HttpContext.RequestServices.GetRequiredService<IOptions<WorkerOptions>>().Value;
        var given = ctx.HttpContext.Request.Headers["X-Worker-Key"].ToString();
        if (string.IsNullOrEmpty(opt.ApiKey) || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(opt.ApiKey)))
            ctx.Result = new UnauthorizedResult();
    }
}

/// <summary>Short-lived HMAC-signed URLs so browsers can load private images without exposing storage.</summary>
public class FileUrlSigner(IOptions<JwtOptions> jwt)
{
    private readonly byte[] _key = SHA256.HashData(Encoding.UTF8.GetBytes("files:" + jwt.Value.Key));

    public string Sign(string key, TimeSpan? ttl = null)
    {
        var exp = DateTimeOffset.UtcNow.Add(ttl ?? TimeSpan.FromMinutes(10)).ToUnixTimeSeconds();
        return $"/api/files/signed?key={Uri.EscapeDataString(key)}&exp={exp}&sig={Sig(key, exp)}";
    }

    public bool Verify(string key, long exp, string sig) =>
        exp >= DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sig(key, exp)), Encoding.ASCII.GetBytes(sig ?? ""));

    private string Sig(string key, long exp) =>
        Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{key}|{exp}"))).ToLowerInvariant();
}

public class TileService(AppDbContext db)
{
    /// <summary>Rebuild the square processing grid over the active state boundary (PostGIS ST_SquareGrid).</summary>
    public async Task<int> RegenerateAsync(double sizeDeg)
    {
        var state = await db.ActiveStateBoundary().FirstOrDefaultAsync()
                    ?? throw new DomainException("State boundary not loaded", 400);
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE monitoring_tiles SET is_active = false;
            INSERT INTO monitoring_tiles (id, code, geometry, is_active, last_status)
            SELECT gen_random_uuid(),
                   'T' || lpad((round(ST_XMin(g.geom) / {sizeDeg}))::int::text, 5, '0') || '_' || lpad((round(ST_YMin(g.geom) / {sizeDeg}))::int::text, 4, '0'),
                   ST_SetSRID(g.geom, 4326), true, 'NeverProcessed'
            FROM ST_SquareGrid({sizeDeg}, {state}) g
            WHERE ST_Intersects(g.geom, {state})
            ON CONFLICT (code) DO UPDATE SET is_active = true, geometry = EXCLUDED.geometry;");
        return await db.MonitoringTiles.CountAsync(t => t.IsActive);
    }
}

public static class Seeder
{
    public static async Task RunAsync(IServiceProvider root)
    {
        using var scope = root.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDbContext>();
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Seeder");
        var seed = sp.GetRequiredService<IOptions<SeedOptions>>().Value;
        var mon = sp.GetRequiredService<IOptions<MonitoringOptions>>().Value;

        for (var i = 0; ; i++)
        {
            try { await db.Database.MigrateAsync(); break; }
            catch (Exception e) when (i < 15) { log.LogWarning("DB not ready ({Msg}); retrying", e.Message); await Task.Delay(2000); }
        }

        if (seed.DemoUsers && !string.IsNullOrEmpty(seed.DemoPassword))
        {
            var hasher = new PasswordHasher<User>();
            foreach (var (email, name, role) in new[]
                     {
                         ("admin@forestguard.local", "System Administrator", Roles.Admin),
                         ("supervisor@forestguard.local", "Forestry Supervisor", Roles.Supervisor),
                         ("officer@forestguard.local", "Forestry Officer", Roles.Officer),
                     })
            {
                if (await db.Users.AnyAsync(u => u.Email == email)) continue;
                var u = new User { Email = email, FullName = name, Roles = [role] };
                u.PasswordHash = hasher.HashPassword(u, seed.DemoPassword);
                db.Users.Add(u);
                log.LogInformation("Seeded demo user {Email}", email);
            }
            await db.SaveChangesAsync();
        }

        if (!string.IsNullOrEmpty(seed.StateBoundaryPath) && File.Exists(seed.StateBoundaryPath)
            && !await db.AdminAreas.AnyAsync(a => a.Kind == "StateBoundary"))
        {
            var importer = sp.GetRequiredService<DatasetImportService>();
            await using var fs = File.OpenRead(seed.StateBoundaryPath);
            var ds = await importer.ImportAsync(fs, new DatasetImportRequest
            {
                Name = "Pahang state boundary (geoBoundaries, non-authoritative)",
                Layer = "StateBoundary",
                Custodian = "geoBoundaries / OpenStreetMap contributors",
                SourceUrl = "https://www.geoboundaries.org/",
                License = "ODbL 1.0",
                IsAuthoritative = false,
                Notes = "Placeholder until the official boundary is obtained from the data custodian (JUPEM / state).",
                NameField = "name",
                CodeField = "code",
            }, Guid.Empty);
            log.LogInformation("Imported state boundary dataset {Id}", ds.Id);
            var tiles = await sp.GetRequiredService<TileService>().RegenerateAsync(mon.TileSizeDeg);
            log.LogInformation("Generated {N} monitoring tiles", tiles);
        }
    }
}
