using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using ForestGuard.Api.Data;
using ForestGuard.Api.Domain;
using Microsoft.IdentityModel.Tokens;

namespace ForestGuard.Api.Services;

public class JwtOptions
{
    public string Key { get; set; } = "";
    public string Issuer { get; set; } = "forestguard";
    public string Audience { get; set; } = "forestguard-web";
    public int ExpiryMinutes { get; set; } = 480;
}

public class TokenService(Microsoft.Extensions.Options.IOptions<JwtOptions> opt)
{
    public string Create(User u, Guid? companyId)
    {
        var o = opt.Value;
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, u.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, u.Email),
            new("name", u.FullName),
        };
        claims.AddRange(u.Roles.Select(r => new Claim(ClaimTypes.Role, r)));
        if (companyId is not null) claims.Add(new Claim("company_id", companyId.Value.ToString()));
        var creds = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(o.Key)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(o.Issuer, o.Audience, claims, expires: DateTime.UtcNow.AddMinutes(o.ExpiryMinutes), signingCredentials: creds);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

/// <summary>Who is calling. Company isolation is enforced from the token's company_id, never from request input.</summary>
public class CurrentUser(IHttpContextAccessor http)
{
    private ClaimsPrincipal? P => http.HttpContext?.User;
    public bool IsAuthenticated => P?.Identity?.IsAuthenticated == true;
    public Guid Id => Guid.TryParse(P?.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? P?.FindFirstValue(ClaimTypes.NameIdentifier), out var g) ? g : Guid.Empty;
    public string Email => P?.FindFirstValue(JwtRegisteredClaimNames.Email) ?? P?.FindFirstValue(ClaimTypes.Email) ?? "";
    public string Name => P?.FindFirstValue("name") ?? Email;
    public Guid? CompanyId => Guid.TryParse(P?.FindFirstValue("company_id"), out var g) ? g : null;
    public bool IsInRole(string r) => P?.IsInRole(r) == true;
    public bool IsStaff => IsInRole(Roles.Officer) || IsInRole(Roles.Supervisor) || IsInRole(Roles.Admin);
    public string? Ip => http.HttpContext?.Connection.RemoteIpAddress?.ToString();
}

public class AuditService(AppDbContext db, CurrentUser user)
{
    /// <summary>Adds an audit row to the current unit of work; persisted with the caller's SaveChanges.</summary>
    public void Log(string action, string entityType, object? entityId, object? details = null)
    {
        db.AuditLogs.Add(new AuditLog
        {
            UserId = user.IsAuthenticated ? user.Id : null,
            UserEmail = user.IsAuthenticated ? user.Email : null,
            Action = action,
            EntityType = entityType,
            EntityId = entityId?.ToString(),
            Details = details is null ? null : JsonSerializer.Serialize(details),
            IpAddress = user.Ip,
        });
    }
}

public static class RefNo
{
    public static string New(string prefix) =>
        $"{prefix}-{DateTime.UtcNow:yyyyMMdd}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(3))}";
}

public record StoredObject(string Key, long Size, string Sha256);

public interface IObjectStorage
{
    Task<StoredObject> PutAsync(string key, Stream content, string contentType, CancellationToken ct = default);
    Task<(Stream Stream, string ContentType)?> GetAsync(string key, CancellationToken ct = default);
}

public class StorageOptions
{
    public string Provider { get; set; } = "FileSystem"; // FileSystem | S3
    public string RootPath { get; set; } = "storage";
    public string? ServiceUrl { get; set; }
    public string Bucket { get; set; } = "forestguard";
    public string? AccessKey { get; set; }
    public string? SecretKey { get; set; }
    public string Region { get; set; } = "us-east-1";
}

internal static class StorageUtil
{
    public static string SafeKey(string key)
    {
        var k = key.Replace('\\', '/').TrimStart('/');
        if (k.Contains("..") || k.Length == 0) throw new ArgumentException("Invalid storage key");
        return k;
    }

    public static async Task<(MemoryStream ms, string sha)> Buffer(Stream s, CancellationToken ct)
    {
        var ms = new MemoryStream();
        await s.CopyToAsync(ms, ct);
        ms.Position = 0;
        var sha = Convert.ToHexString(SHA256.HashData(ms.ToArray())).ToLowerInvariant();
        ms.Position = 0;
        return (ms, sha);
    }

    public static string ContentTypeFor(string key) => Path.GetExtension(key).ToLowerInvariant() switch
    {
        ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".pdf" => "application/pdf",
        ".tif" or ".tiff" => "image/tiff", ".json" or ".geojson" => "application/json",
        _ => "application/octet-stream",
    };
}

public class FileSystemStorage(Microsoft.Extensions.Options.IOptions<StorageOptions> opt) : IObjectStorage
{
    private string Root => Path.GetFullPath(opt.Value.RootPath);

    private string PathFor(string key)
    {
        var full = Path.GetFullPath(Path.Combine(Root, StorageUtil.SafeKey(key)));
        if (!full.StartsWith(Root, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Invalid storage key");
        return full;
    }

    public async Task<StoredObject> PutAsync(string key, Stream content, string contentType, CancellationToken ct = default)
    {
        var (ms, sha) = await StorageUtil.Buffer(content, ct);
        var path = PathFor(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using (var f = File.Create(path)) await ms.CopyToAsync(f, ct);
        return new StoredObject(StorageUtil.SafeKey(key), ms.Length, sha);
    }

    public Task<(Stream, string)?> GetAsync(string key, CancellationToken ct = default)
    {
        var path = PathFor(key);
        if (!File.Exists(path)) return Task.FromResult<(Stream, string)?>(null);
        return Task.FromResult<(Stream, string)?>((File.OpenRead(path), StorageUtil.ContentTypeFor(key)));
    }
}

public class S3Storage : IObjectStorage
{
    private readonly AmazonS3Client _s3;
    private readonly string _bucket;

    public S3Storage(Microsoft.Extensions.Options.IOptions<StorageOptions> opt)
    {
        var o = opt.Value;
        var cfg = new AmazonS3Config { ForcePathStyle = true, AuthenticationRegion = o.Region };
        if (!string.IsNullOrEmpty(o.ServiceUrl)) cfg.ServiceURL = o.ServiceUrl;
        else cfg.RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(o.Region);
        _s3 = string.IsNullOrEmpty(o.AccessKey) ? new AmazonS3Client(cfg) : new AmazonS3Client(o.AccessKey, o.SecretKey, cfg);
        _bucket = o.Bucket;
    }

    public async Task<StoredObject> PutAsync(string key, Stream content, string contentType, CancellationToken ct = default)
    {
        var (ms, sha) = await StorageUtil.Buffer(content, ct);
        var k = StorageUtil.SafeKey(key);
        await _s3.PutObjectAsync(new PutObjectRequest { BucketName = _bucket, Key = k, InputStream = ms, ContentType = contentType }, ct);
        return new StoredObject(k, ms.Length, sha);
    }

    public async Task<(Stream, string)?> GetAsync(string key, CancellationToken ct = default)
    {
        try
        {
            var r = await _s3.GetObjectAsync(_bucket, StorageUtil.SafeKey(key), ct);
            return (r.ResponseStream, r.Headers.ContentType);
        }
        catch (AmazonS3Exception e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }
}
