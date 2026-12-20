using System.Data.Common;
using AidFlow.Web.Data;
using AidFlow.Web.Hubs;
using AidFlow.Web.Models.Entities;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Services.Implementations;

public class InventoryAlertBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHubContext<NotificationsHub> _hubContext;
    private readonly ILogger<InventoryAlertBackgroundService> _logger;

    public InventoryAlertBackgroundService(
        IServiceScopeFactory scopeFactory,
        IHubContext<NotificationsHub> hubContext,
        ILogger<InventoryAlertBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _hubContext = hubContext;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await ScanAsync(stoppingToken);
            }
            catch (DbUpdateException exception)
            {
                _logger.LogError(exception, "Could not persist AidFlow alerts.");
            }
            catch (DbException exception)
            {
                _logger.LogError(exception, "Could not read AidFlow data for alerts.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task ScanAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AidFlowDbContext>();
        var now = DateTime.UtcNow;
        var alertUsers = await context.UserRoles
            .AsNoTracking()
            .Where(ur => ur.Role.RoleCode == "WAREHOUSE"
                || ur.Role.RoleCode == "COORDINATOR"
                || ur.Role.RoleCode == "ADMIN")
            .Select(ur => ur.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var supplyThresholds = await context.SupplyItems
            .AsNoTracking()
            .ToDictionaryAsync(i => i.SupplyItemId, i => i.MinStockAlert, cancellationToken);
        var inventory = await context.VwAvailableInventoryByWarehouses
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        foreach (var row in inventory.Where(row =>
            (row.TotalAvailable ?? 0) <= supplyThresholds.GetValueOrDefault(row.SupplyItemId, 0)))
        {
            await AddNotificationsAsync(
                context,
                alertUsers,
                "LOW_STOCK",
                "Tồn kho thấp",
                $"{row.ItemName} tại {row.WarehouseName} còn {row.TotalAvailable ?? 0}, dưới ngưỡng cảnh báo.",
                $"WAREHOUSE:{row.WarehouseId}",
                row.SupplyItemId,
                now,
                cancellationToken);
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var expiringBatches = await context.InventoryBatches
            .AsNoTracking()
            .Include(b => b.SupplyItem)
            .Where(b => b.ExpiryDate.HasValue
                && b.ExpiryDate.Value >= today
                && b.ExpiryDate.Value <= today.AddDays(30)
                && b.AvailableQty > 0)
            .ToListAsync(cancellationToken);
        foreach (var batch in expiringBatches)
        {
            var message = $"{batch.SupplyItem.ItemName}, lô {batch.BatchCode}, hết hạn {batch.ExpiryDate:dd/MM/yyyy}.";
            await AddNotificationsAsync(
                context, alertUsers, "EXPIRING_SOON", "Hàng sắp hết hạn",
                message, "INVENTORY_BATCH", batch.BatchId, now, cancellationToken);
        }

        var overdueDeliveries = await context.DeliveryOrders
            .AsNoTracking()
            .Where(d => (d.Status == "ASSIGNED" && d.AssignedAt < now.AddHours(-24))
                || (d.Status == "IN_TRANSIT" && d.StartedAt < now.AddHours(-24)))
            .Select(d => new { d.DeliveryOrderId, d.DeliveryCode, d.DeliveryStaffId, d.RequestId })
            .ToListAsync(cancellationToken);
        foreach (var delivery in overdueDeliveries)
        {
            var targets = alertUsers.Append(delivery.DeliveryStaffId).Distinct().ToList();
            await AddNotificationsAsync(
                context, targets, "DELIVERY_DELAY", "Đơn giao hàng bị chậm",
                $"Đơn {delivery.DeliveryCode} đã quá 24 giờ chưa hoàn tất.",
                "DELIVERY_ORDER", delivery.DeliveryOrderId, now, cancellationToken);
        }

        var automationService = scope.ServiceProvider.GetRequiredService<IAutomationService>();
        await automationService.RunAutomationScanAsync(cancellationToken);
    }

    private async Task AddNotificationsAsync(
        AidFlowDbContext context,
        IReadOnlyCollection<int> userIds,
        string type,
        string title,
        string message,
        string referenceType,
        int referenceId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return;
        }

        var recentUserIds = await context.Notifications
            .AsNoTracking()
            .Where(n => n.NotificationType == type
                && n.ReferenceType == referenceType
                && n.ReferenceId == referenceId
                && n.CreatedAt >= now.AddHours(-12)
                && userIds.Contains(n.UserId))
            .Select(n => n.UserId)
            .ToListAsync(cancellationToken);

        var newNotifications = userIds.Except(recentUserIds).Select(userId => new Notification
        {
            UserId = userId,
            Title = title,
            Message = message,
            NotificationType = type,
            ReferenceType = referenceType,
            ReferenceId = referenceId,
            IsRead = false,
            CreatedAt = now
        }).ToList();
        if (newNotifications.Count == 0)
        {
            return;
        }

        context.Notifications.AddRange(newNotifications);
        await context.SaveChangesAsync(cancellationToken);
        foreach (var notification in newNotifications)
        {
            await _hubContext.Clients.User(notification.UserId.ToString())
                .SendAsync("NotificationReceived", new
                {
                    notification.Title,
                    notification.Message,
                    notification.NotificationType
                }, cancellationToken);
        }
    }
}
