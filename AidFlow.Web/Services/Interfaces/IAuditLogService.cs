namespace AidFlow.Web.Services.Interfaces;

public interface IAuditLogService
{
    Task LogAsync(
        int? userId,
        string action,
        string entityName,
        string entityId,
        object? oldData = null,
        object? newData = null,
        string? reason = null,
        string? ipAddress = null,
        CancellationToken cancellationToken = default);
}
