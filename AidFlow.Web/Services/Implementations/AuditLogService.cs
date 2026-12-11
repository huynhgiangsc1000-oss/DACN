using System.Text.Json;
using AidFlow.Web.Data;
using AidFlow.Web.Models.Entities;
using AidFlow.Web.Services.Interfaces;

namespace AidFlow.Web.Services.Implementations;

public class AuditLogService : IAuditLogService
{
    private readonly AidFlowDbContext _context;

    public AuditLogService(AidFlowDbContext context)
    {
        _context = context;
    }

    public async Task LogAsync(
        int? userId,
        string action,
        string entityName,
        string entityId,
        object? oldData = null,
        object? newData = null,
        string? reason = null,
        string? ipAddress = null,
        CancellationToken cancellationToken = default)
    {
        var log = new AuditLog
        {
            UserId = userId,
            Action = action,
            EntityName = entityName,
            EntityId = entityId,
            OldDataJson = oldData is null ? null : JsonSerializer.Serialize(oldData),
            NewDataJson = newData is null ? null : JsonSerializer.Serialize(newData),
            Reason = reason,
            IpAddress = ipAddress,
            CreatedAt = DateTime.UtcNow
        };

        _context.AuditLogs.Add(log);
        await _context.SaveChangesAsync(cancellationToken);
    }
}
