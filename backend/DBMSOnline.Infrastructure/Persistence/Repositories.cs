using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using DBMSOnline.Domain.Entities;
using DBMSOnline.Domain.Interfaces;

namespace DBMSOnline.Infrastructure.Persistence;

public class AuditLogRepository : IAuditLogRepository
{
    private readonly AppDbContext _context;

    public AuditLogRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<List<AuditLog>> GetAllAsync()
    {
        return await _context.AuditLogs.AsNoTracking().ToListAsync();
    }

    public async Task AddAsync(AuditLog log)
    {
        await _context.AuditLogs.AddAsync(log);
        await _context.SaveChangesAsync();
    }
}

public class ReportRepository : IReportRepository
{
    private readonly AppDbContext _context;

    public ReportRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<List<SavedReport>> GetAllAsync()
    {
        return await _context.SavedReports.AsNoTracking().OrderByDescending(r => r.CreatedAt).ToListAsync();
    }

    public async Task<SavedReport?> GetByIdAsync(Guid id)
    {
        return await _context.SavedReports.FindAsync(id);
    }

    public async Task AddAsync(SavedReport report)
    {
        await _context.SavedReports.AddAsync(report);
        await _context.SaveChangesAsync();
    }

    public async Task UpdateAsync(SavedReport report)
    {
        _context.SavedReports.Update(report);
        await _context.SaveChangesAsync();
    }

    public async Task DeleteAsync(SavedReport report)
    {
        _context.SavedReports.Remove(report);
        await _context.SaveChangesAsync();
    }
}

public class DatabaseBackupRepository : IDatabaseBackupRepository
{
    private readonly AppDbContext _context;

    public DatabaseBackupRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<List<DatabaseBackup>> GetByConnectionIdAsync(Guid connectionId)
    {
        return await _context.DatabaseBackups
            .AsNoTracking()
            .Where(b => b.ConnectionId == connectionId)
            .OrderByDescending(b => b.CreatedAt)
            .ToListAsync();
    }

    public async Task<DatabaseBackup?> GetByIdAsync(Guid id)
    {
        return await _context.DatabaseBackups.FindAsync(id);
    }

    public async Task AddAsync(DatabaseBackup backup)
    {
        await _context.DatabaseBackups.AddAsync(backup);
        await _context.SaveChangesAsync();
    }
}

public class DatabaseBridgeRepository : IDatabaseBridgeRepository
{
    private readonly AppDbContext _context;

    public DatabaseBridgeRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<List<DatabaseBridge>> GetAllAsync()
    {
        return await _context.DatabaseBridges
            .AsNoTracking()
            .OrderByDescending(b => b.CreatedAt)
            .ToListAsync();
    }

    public async Task<DatabaseBridge?> GetByIdAsync(Guid id)
    {
        return await _context.DatabaseBridges.FindAsync(id);
    }

    public async Task AddAsync(DatabaseBridge bridge)
    {
        await _context.DatabaseBridges.AddAsync(bridge);
        await _context.SaveChangesAsync();
    }

    public async Task UpdateAsync(DatabaseBridge bridge)
    {
        _context.DatabaseBridges.Update(bridge);
        await _context.SaveChangesAsync();
    }

    public async Task DeleteAsync(DatabaseBridge bridge)
    {
        _context.DatabaseBridges.Remove(bridge);
        await _context.SaveChangesAsync();
    }
}

public class MigrationJobRepository : IMigrationJobRepository
{
    private readonly AppDbContext _context;

    public MigrationJobRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<List<MigrationJob>> GetAllAsync()
    {
        return await _context.MigrationJobs
            .AsNoTracking()
            .OrderByDescending(j => j.CreatedAt)
            .Take(100)
            .ToListAsync();
    }

    public async Task<MigrationJob?> GetByIdAsync(Guid id)
    {
        return await _context.MigrationJobs.FindAsync(id);
    }

    public async Task AddAsync(MigrationJob job)
    {
        await _context.MigrationJobs.AddAsync(job);
        await _context.SaveChangesAsync();
    }
}

public class BridgeIntegrationRepository : IBridgeIntegrationRepository
{
    private readonly AppDbContext _context;

    public BridgeIntegrationRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<List<BridgeVirtualEndpoint>> GetEndpointsAsync(Guid? bridgeId = null)
    {
        var query = _context.BridgeVirtualEndpoints.AsNoTracking().AsQueryable();
        if (bridgeId.HasValue && bridgeId.Value != Guid.Empty)
            query = query.Where(e => e.BridgeId == bridgeId.Value);
        return await query.OrderByDescending(e => e.CreatedAt).ToListAsync();
    }

    public async Task<BridgeVirtualEndpoint?> GetEndpointByIdAsync(Guid id)
        => await _context.BridgeVirtualEndpoints.FindAsync(id);

    public async Task<BridgeVirtualEndpoint?> GetEndpointBySlugAsync(string slug)
    {
        var normalized = (slug ?? string.Empty).Trim().ToLowerInvariant();
        return await _context.BridgeVirtualEndpoints
            .FirstOrDefaultAsync(e => e.Slug.ToLower() == normalized);
    }

    public async Task AddEndpointAsync(BridgeVirtualEndpoint endpoint)
    {
        await _context.BridgeVirtualEndpoints.AddAsync(endpoint);
        await _context.SaveChangesAsync();
    }

    public async Task UpdateEndpointAsync(BridgeVirtualEndpoint endpoint)
    {
        _context.BridgeVirtualEndpoints.Update(endpoint);
        await _context.SaveChangesAsync();
    }

    public async Task DeleteEndpointAsync(BridgeVirtualEndpoint endpoint)
    {
        _context.BridgeVirtualEndpoints.Remove(endpoint);
        await _context.SaveChangesAsync();
    }

    public async Task<List<BridgeSyncSchedule>> GetSchedulesAsync(Guid? bridgeId = null)
    {
        var query = _context.BridgeSyncSchedules.AsNoTracking().AsQueryable();
        if (bridgeId.HasValue && bridgeId.Value != Guid.Empty)
            query = query.Where(s => s.BridgeId == bridgeId.Value);
        return await query.OrderByDescending(s => s.CreatedAt).ToListAsync();
    }

    public async Task<List<BridgeSyncSchedule>> GetDueSchedulesAsync(DateTime utcNow)
    {
        return await _context.BridgeSyncSchedules
            .Where(s => s.IsEnabled && s.NextRunAt <= utcNow)
            .OrderBy(s => s.NextRunAt)
            .ToListAsync();
    }

    public async Task<BridgeSyncSchedule?> GetScheduleByIdAsync(Guid id)
        => await _context.BridgeSyncSchedules.FindAsync(id);

    public async Task AddScheduleAsync(BridgeSyncSchedule schedule)
    {
        await _context.BridgeSyncSchedules.AddAsync(schedule);
        await _context.SaveChangesAsync();
    }

    public async Task UpdateScheduleAsync(BridgeSyncSchedule schedule)
    {
        _context.BridgeSyncSchedules.Update(schedule);
        await _context.SaveChangesAsync();
    }

    public async Task DeleteScheduleAsync(BridgeSyncSchedule schedule)
    {
        _context.BridgeSyncSchedules.Remove(schedule);
        await _context.SaveChangesAsync();
    }

    public async Task<List<BridgeSyncRunLog>> GetRunLogsAsync(Guid? bridgeId = null, Guid? scheduleId = null, int take = 50)
    {
        var query = _context.BridgeSyncRunLogs.AsNoTracking().AsQueryable();
        if (bridgeId.HasValue && bridgeId.Value != Guid.Empty)
            query = query.Where(r => r.BridgeId == bridgeId.Value);
        if (scheduleId.HasValue && scheduleId.Value != Guid.Empty)
            query = query.Where(r => r.ScheduleId == scheduleId.Value);
        return await query
            .OrderByDescending(r => r.StartedAt)
            .Take(Math.Clamp(take, 1, 200))
            .ToListAsync();
    }

    public async Task AddRunLogAsync(BridgeSyncRunLog runLog)
    {
        await _context.BridgeSyncRunLogs.AddAsync(runLog);
        await _context.SaveChangesAsync();
    }
}
