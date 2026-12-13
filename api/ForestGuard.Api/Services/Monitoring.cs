using System.Text.Json;
using ForestGuard.Api.Data;
using ForestGuard.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NetTopologySuite.Geometries;

namespace ForestGuard.Api.Services;

public record JobPeriods(DateOnly BeforeStart, DateOnly BeforeEnd, DateOnly AfterStart, DateOnly AfterEnd);

public static class JobFactory
{
    /// <summary>
    /// Default operational periods: comparison = last N days; baseline = the same calendar window one year
    /// earlier (seasonal comparability reduces phenology and monsoon effects).
    /// </summary>
    public static JobPeriods DefaultPeriods(DateOnly today, int windowDays, DateOnly? lastComparisonEnd = null)
    {
        var afterEnd = today;
        var afterStart = today.AddDays(-windowDays);
        if (lastComparisonEnd is { } l && l > afterStart && l < afterEnd) afterStart = l.AddDays(-windowDays / 3);
        return new JobPeriods(afterStart.AddYears(-1), afterEnd.AddYears(-1), afterStart, afterEnd);
    }

    public static ProcessingJob Create(Polygon area, JobPeriods p, Guid? tileId, Guid? requestedBy, object? parameters = null)
    {
        area.SRID = AppDbContext.Srid;
        var paramJson = parameters is null ? null : JsonSerializer.Serialize(parameters);
        var key = $"{tileId?.ToString() ?? area.EnvelopeInternal.ToString()}|{p.BeforeStart:yyyyMMdd}-{p.BeforeEnd:yyyyMMdd}|{p.AfterStart:yyyyMMdd}-{p.AfterEnd:yyyyMMdd}|{paramJson}";
        return new ProcessingJob
        {
            TileId = tileId, Area = area, BeforeStart = p.BeforeStart, BeforeEnd = p.BeforeEnd, AfterStart = p.AfterStart,
            AfterEnd = p.AfterEnd, Parameters = paramJson, RequestedById = requestedBy,
            IdempotencyKey = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)))[..32],
        };
    }
}

/// <summary>Requeues stalled jobs and (optionally) enqueues statewide tile jobs on a cadence.</summary>
public class MonitoringScheduler(IServiceProvider sp, IOptions<MonitoringOptions> mon, IOptions<WorkerOptions> worker, ILogger<MonitoringScheduler> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await Task.Delay(TimeSpan.FromSeconds(10), stop);
        while (!stop.IsCancellationRequested)
        {
            try { await TickAsync(stop); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Scheduler tick failed"); }
            await Task.Delay(TimeSpan.FromMinutes(5), stop);
        }
    }

    public async Task TickAsync(CancellationToken ct)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var staleBefore = DateTime.UtcNow.AddMinutes(-worker.Value.StaleJobMinutes);
        var stale = await db.ProcessingJobs.Where(j => j.Status == JobStatus.Running && j.ClaimedAt < staleBefore).ToListAsync(ct);
        foreach (var j in stale)
        {
            j.Status = j.Attempts >= j.MaxAttempts ? JobStatus.Failed : JobStatus.Queued;
            j.Error = $"Worker {j.ClaimedBy} stopped reporting (attempt {j.Attempts})";
            j.ClaimedBy = null;
            log.LogWarning("Job {Id} stale -> {Status}", j.Id, j.Status);
        }

        if (mon.Value.AutoSchedule)
        {
            var due = DateTime.UtcNow.AddDays(-mon.Value.CadenceDays);
            var busy = db.ProcessingJobs.Where(j => j.Status == JobStatus.Queued || j.Status == JobStatus.Running).Select(j => j.TileId);
            var tiles = await db.MonitoringTiles.Where(t => t.IsActive && (t.LastProcessedAt == null || t.LastProcessedAt < due) && !busy.Contains(t.Id))
                .OrderBy(t => t.LastProcessedAt).Take(200).ToListAsync(ct);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            foreach (var t in tiles)
            {
                var job = JobFactory.Create((Polygon)t.Geometry.Copy(), JobFactory.DefaultPeriods(today, mon.Value.ComparisonWindowDays, t.LastComparisonEnd), t.Id, null);
                if (!await db.ProcessingJobs.AnyAsync(j => j.IdempotencyKey == job.IdempotencyKey, ct)) db.ProcessingJobs.Add(job);
            }
            if (tiles.Count > 0) log.LogInformation("Scheduled {N} tile jobs", tiles.Count);
        }
        await db.SaveChangesAsync(ct);
    }
}
