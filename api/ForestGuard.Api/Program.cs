using System.Text;
using System.Text.Json.Serialization;
using ForestGuard.Api.Data;
using ForestGuard.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using NetTopologySuite.IO.Converters;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;

builder.Services.Configure<JwtOptions>(cfg.GetSection("Jwt"));
builder.Services.Configure<StorageOptions>(cfg.GetSection("Storage"));
builder.Services.Configure<PermitGeometryOptions>(cfg.GetSection("PermitGeometry"));
builder.Services.Configure<WorkerOptions>(cfg.GetSection("Worker"));
builder.Services.Configure<MonitoringOptions>(cfg.GetSection("Monitoring"));
builder.Services.Configure<SeedOptions>(cfg.GetSection("Seed"));

var jwtKey = cfg["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || jwtKey.Length < 32)
    throw new InvalidOperationException("Jwt:Key must be configured (>= 32 chars). Use user-secrets or the FG_JWT_KEY env var.");

builder.Services.AddDbContext<AppDbContext>(o => o
    .UseNpgsql(cfg.GetConnectionString("Default"), n => n.UseNetTopologySuite())
    .UseSnakeCaseNamingConvention());

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<CurrentUser>();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<GeometryService>();
builder.Services.AddScoped<SpatialValidationService>();
builder.Services.AddScoped<DetectionIngestService>();
builder.Services.AddScoped<DatasetImportService>();
builder.Services.AddScoped<TileService>();
builder.Services.AddSingleton<TokenService>();
builder.Services.AddSingleton<FileUrlSigner>();
builder.Services.AddSingleton<IObjectStorage>(sp =>
    sp.GetRequiredService<IOptions<StorageOptions>>().Value.Provider.Equals("S3", StringComparison.OrdinalIgnoreCase)
        ? new S3Storage(sp.GetRequiredService<IOptions<StorageOptions>>())
        : new FileSystemStorage(sp.GetRequiredService<IOptions<StorageOptions>>()));
builder.Services.AddHostedService<MonitoringScheduler>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = cfg["Jwt:Issuer"] ?? "forestguard",
        ValidAudience = cfg["Jwt:Audience"] ?? "forestguard-web",
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        RoleClaimType = System.Security.Claims.ClaimTypes.Role,
        NameClaimType = "name",
    };
});
builder.Services.AddAuthorization();

builder.Services.AddControllers(o => o.Filters.Add<ValidationExceptionFilter>())
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        o.JsonSerializerOptions.Converters.Add(new GeoJsonConverterFactory(GeometryService.Factory));
        o.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
    });
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = 200 * 1024 * 1024);
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 200 * 1024 * 1024);

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins((cfg["Cors:Origins"] ?? "http://localhost:5173").Split(',', StringSplitOptions.RemoveEmptyEntries))
    .AllowAnyHeader().AllowAnyMethod()));

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "ForestGuard API", Version = "v1" });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT" });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }] = []
    });
    c.MapType<NetTopologySuite.Geometries.Geometry>(() => new OpenApiSchema { Type = "object", Description = "GeoJSON geometry" });
    c.MapType<NetTopologySuite.Geometries.MultiPolygon>(() => new OpenApiSchema { Type = "object", Description = "GeoJSON MultiPolygon" });
    c.MapType<NetTopologySuite.Geometries.Polygon>(() => new OpenApiSchema { Type = "object", Description = "GeoJSON Polygon" });
    c.CustomSchemaIds(t => t.FullName);
});

var app = builder.Build();

await Seeder.RunAsync(app.Services);

app.UseSwagger();
app.UseSwaggerUI();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();

public partial class Program;
