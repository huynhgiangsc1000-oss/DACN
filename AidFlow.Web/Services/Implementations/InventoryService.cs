using AidFlow.Web.Data;
using AidFlow.Web.Models.Entities;
using AidFlow.Web.Models.ViewModels;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Services.Implementations;

public class InventoryService : IInventoryService
{
    private readonly AidFlowDbContext _context;
    private readonly IAuditLogService _auditLogService;

    public InventoryService(AidFlowDbContext context, IAuditLogService auditLogService)
    {
        _context = context;
        _auditLogService = auditLogService;
    }

    public async Task<InventoryIndexViewModel> GetInventoryDashboardAsync(
        int? warehouseId,
        int? supplyItemId,
        string? alertFilter,
        CancellationToken cancellationToken = default)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var soonCutoff = today.AddDays(30);

        var minAlerts = await _context.SupplyItems
            .AsNoTracking()
            .ToDictionaryAsync(s => s.SupplyItemId, s => s.MinStockAlert, cancellationToken);

        var summaryQuery = _context.VwAvailableInventoryByWarehouses.AsNoTracking().AsQueryable();
        if (warehouseId.HasValue)
        {
            summaryQuery = summaryQuery.Where(v => v.WarehouseId == warehouseId.Value);
        }
        if (supplyItemId.HasValue)
        {
            summaryQuery = summaryQuery.Where(v => v.SupplyItemId == supplyItemId.Value);
        }

        var summaryRaw = await summaryQuery
            .OrderBy(v => v.WarehouseName)
            .ThenBy(v => v.ItemName)
            .ToListAsync(cancellationToken);

        var summaryRows = summaryRaw.Select(v => new InventorySummaryRowViewModel
        {
            WarehouseId = v.WarehouseId,
            WarehouseCode = v.WarehouseCode,
            WarehouseName = v.WarehouseName,
            SupplyItemId = v.SupplyItemId,
            ItemCode = v.ItemCode,
            ItemName = v.ItemName,
            Unit = v.Unit,
            MinStockAlert = minAlerts.GetValueOrDefault(v.SupplyItemId, 0),
            TotalOnHand = v.TotalOnHand ?? 0,
            TotalReserved = v.TotalReserved ?? 0,
            TotalDamaged = v.TotalDamaged ?? 0,
            TotalExpired = v.TotalExpired ?? 0,
            TotalSafetyReserve = v.TotalSafetyReserve ?? 0,
            TotalAvailable = v.TotalAvailable ?? 0,
            NearestExpiryDate = v.NearestExpiryDate
        }).ToList();

        var batchQuery = _context.InventoryBatches
            .AsNoTracking()
            .Include(b => b.Warehouse)
            .Include(b => b.SupplyItem)
            .AsQueryable();

        if (warehouseId.HasValue)
        {
            batchQuery = batchQuery.Where(b => b.WarehouseId == warehouseId.Value);
        }
        if (supplyItemId.HasValue)
        {
            batchQuery = batchQuery.Where(b => b.SupplyItemId == supplyItemId.Value);
        }

        // Ưu tiên FEFO: lô có hạn sử dụng gần nhất xếp trước, không có HSD xuống cuối
        var batchEntities = await batchQuery
            .OrderBy(b => b.ExpiryDate == null)
            .ThenBy(b => b.ExpiryDate)
            .ThenBy(b => b.BatchCode)
            .ToListAsync(cancellationToken);

        var batches = batchEntities.Select(b =>
        {
            var rawAvailable = b.AvailableQty ?? (b.OnHandQty - b.ReservedQty - b.DamagedQty - b.ExpiredQty - b.SafetyReserveQty);
            var isExpired = b.ExpiryDate.HasValue && b.ExpiryDate.Value < today && rawAvailable > 0;
            var available = isExpired ? 0 : rawAvailable;
            var isExpiringSoon = b.ExpiryDate.HasValue && b.ExpiryDate.Value >= today && b.ExpiryDate.Value <= soonCutoff && available > 0;

            return new InventoryBatchRowViewModel
            {
                BatchId = b.BatchId,
                BatchCode = b.BatchCode,
                WarehouseName = b.Warehouse.WarehouseName,
                ItemCode = b.SupplyItem.ItemCode,
                ItemName = b.SupplyItem.ItemName,
                Unit = b.SupplyItem.Unit,
                ReceivedDate = b.ReceivedDate,
                ExpiryDate = b.ExpiryDate,
                OnHandQty = b.OnHandQty,
                ReservedQty = b.ReservedQty,
                DamagedQty = b.DamagedQty,
                ExpiredQty = b.ExpiredQty,
                SafetyReserveQty = b.SafetyReserveQty,
                AvailableQty = available,
                IsExpired = isExpired,
                IsExpiringSoon = isExpiringSoon
            };
        }).ToList();

        var lowStockCount = summaryRows.Count(r => r.IsLowStock);
        var expiringSoonCount = batches.Count(b => b.IsExpiringSoon);
        var expiredBatchCount = batches.Count(b => b.IsExpired);
        var totalSafetyReserveUnits = summaryRows.Sum(r => r.TotalSafetyReserve);

        if (alertFilter == "LOW_STOCK")
        {
            summaryRows = summaryRows.Where(r => r.IsLowStock).ToList();
        }
        else if (alertFilter == "EXPIRING")
        {
            batches = batches.Where(b => b.IsExpiringSoon || b.IsExpired).ToList();
        }

        return new InventoryIndexViewModel
        {
            WarehouseId = warehouseId,
            SupplyItemId = supplyItemId,
            AlertFilter = alertFilter,
            LowStockCount = lowStockCount,
            ExpiringSoonCount = expiringSoonCount,
            ExpiredBatchCount = expiredBatchCount,
            TotalSafetyReserveUnits = totalSafetyReserveUnits,
            SummaryRows = summaryRows,
            Batches = batches,
            Warehouses = await GetWarehouseSelectListAsync(cancellationToken),
            SupplyItems = await GetSupplyItemSelectListAsync(cancellationToken)
        };
    }

    public async Task<ServiceResult> ImportAsync(
        ImportInventoryViewModel model,
        int performedBy,
        string? ipAddress,
        CancellationToken cancellationToken = default)
    {
        if (model.Quantity <= 0)
        {
            return new ServiceResult(false, "Số lượng nhập phải lớn hơn 0.");
        }

        if (model.SafetyReserveQty < 0 || model.SafetyReserveQty > model.Quantity)
        {
            return new ServiceResult(false, "Số lượng dự trữ phòng thiếu phải từ 0 đến bằng số lượng nhập.");
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        InventoryBatch batch;
        int beforeOnHand;
        int beforeSafetyReserve;

        if (model.ExistingBatchId.HasValue)
        {
            var existing = await _context.InventoryBatches
                .FirstOrDefaultAsync(b => b.BatchId == model.ExistingBatchId.Value, cancellationToken);

            if (existing is null)
            {
                return new ServiceResult(false, "Không tìm thấy lô hàng đã chọn.");
            }

            batch = existing;
            beforeOnHand = batch.OnHandQty;
            beforeSafetyReserve = batch.SafetyReserveQty;
            batch.OnHandQty += model.Quantity;
            batch.SafetyReserveQty += model.SafetyReserveQty;
            batch.UpdatedAt = DateTime.UtcNow;
        }
        else
        {
            var batchCode = string.IsNullOrWhiteSpace(model.BatchCode)
                ? await GenerateUniqueBatchCodeAsync(model.SupplyItemId, cancellationToken)
                : model.BatchCode.Trim().ToUpperInvariant();

            var duplicateCode = await _context.InventoryBatches
                .AsNoTracking()
                .AnyAsync(b => b.BatchCode == batchCode, cancellationToken);
            if (duplicateCode)
            {
                return new ServiceResult(false, $"Mã lô '{batchCode}' đã tồn tại.");
            }

            beforeOnHand = 0;
            beforeSafetyReserve = 0;
            batch = new InventoryBatch
            {
                BatchCode = batchCode,
                WarehouseId = model.WarehouseId,
                SupplyItemId = model.SupplyItemId,
                ReceivedDate = model.ReceivedDate,
                ExpiryDate = model.ExpiryDate,
                OnHandQty = model.Quantity,
                ReservedQty = 0,
                DamagedQty = 0,
                ExpiredQty = 0,
                SafetyReserveQty = model.SafetyReserveQty,
                UpdatedAt = DateTime.UtcNow
            };

            _context.InventoryBatches.Add(batch);
            await _context.SaveChangesAsync(cancellationToken);
        }

        var transCode = await GenerateUniqueTransactionCodeAsync("IMP", cancellationToken);
        var importNote = string.IsNullOrWhiteSpace(model.Note) ? "Nhập kho hàng cứu trợ" : model.Note.Trim();
        if (model.SafetyReserveQty > 0)
        {
            importNote = $"{importNote} (trích {model.SafetyReserveQty} vào dự trữ phòng thiếu)";
        }

        var invTrans = new InventoryTransaction
        {
            TransactionCode = transCode,
            BatchId = batch.BatchId,
            TransactionType = "IMPORT",
            Quantity = model.Quantity,
            BeforeOnHand = beforeOnHand,
            AfterOnHand = batch.OnHandQty,
            ReferenceType = "MANUAL",
            PerformedBy = performedBy,
            PerformedAt = DateTime.UtcNow,
            Note = importNote.Length > 500 ? importNote[..500] : importNote
        };

        _context.InventoryTransactions.Add(invTrans);

        if (model.SafetyReserveQty > 0)
        {
            var reserveTransCode = await GenerateUniqueTransactionCodeAsync("SAF", cancellationToken);
            _context.InventoryTransactions.Add(new InventoryTransaction
            {
                TransactionCode = reserveTransCode,
                BatchId = batch.BatchId,
                TransactionType = "SAFETY_RESERVE",
                Quantity = model.SafetyReserveQty,
                BeforeOnHand = batch.OnHandQty,
                AfterOnHand = batch.OnHandQty,
                ReferenceType = "MANUAL",
                PerformedBy = performedBy,
                PerformedAt = DateTime.UtcNow,
                Note = $"Trích lập dự trữ phòng thiếu khi nhập kho ({beforeSafetyReserve} → {batch.SafetyReserveQty})"
            });
        }

        await _context.SaveChangesAsync(cancellationToken);

        await _auditLogService.LogAsync(
            performedBy,
            "IMPORT",
            "InventoryBatches",
            batch.BatchId.ToString(),
            oldData: new { OnHandQty = beforeOnHand, SafetyReserveQty = beforeSafetyReserve },
            newData: new { batch.BatchCode, OnHandQty = batch.OnHandQty, AddedQty = model.Quantity, SafetyReserveQty = batch.SafetyReserveQty },
            reason: invTrans.Note,
            ipAddress: ipAddress,
            cancellationToken: cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new ServiceResult(true, null, batch.BatchId);
    }

    public async Task<AdjustInventoryViewModel?> BuildAdjustViewModelAsync(int batchId, CancellationToken cancellationToken = default)
    {
        var batch = await _context.InventoryBatches
            .AsNoTracking()
            .Include(b => b.Warehouse)
            .Include(b => b.SupplyItem)
            .FirstOrDefaultAsync(b => b.BatchId == batchId, cancellationToken);

        if (batch is null)
        {
            return null;
        }

        return new AdjustInventoryViewModel
        {
            BatchId = batch.BatchId,
            BatchCode = batch.BatchCode,
            WarehouseName = batch.Warehouse.WarehouseName,
            ItemName = batch.SupplyItem.ItemName,
            Unit = batch.SupplyItem.Unit,
            CurrentOnHandQty = batch.OnHandQty,
            ReservedQty = batch.ReservedQty,
            DamagedQty = batch.DamagedQty,
            ExpiredQty = batch.ExpiredQty,
            CurrentSafetyReserveQty = batch.SafetyReserveQty,
            NewOnHandQty = batch.OnHandQty,
            NewSafetyReserveQty = batch.SafetyReserveQty
        };
    }

    public async Task<ServiceResult> AdjustAsync(
        AdjustInventoryViewModel model,
        int performedBy,
        string? ipAddress,
        CancellationToken cancellationToken = default)
    {
        var batch = await _context.InventoryBatches
            .FirstOrDefaultAsync(b => b.BatchId == model.BatchId, cancellationToken);

        if (batch is null)
        {
            return new ServiceResult(false, "Không tìm thấy lô hàng.");
        }

        if (model.NewSafetyReserveQty < 0)
        {
            return new ServiceResult(false, "Số lượng dự trữ phòng thiếu không được âm.");
        }

        var minAllowed = batch.ReservedQty + batch.DamagedQty + batch.ExpiredQty + model.NewSafetyReserveQty;
        if (model.NewOnHandQty < minAllowed)
        {
            return new ServiceResult(
                false,
                $"Thực tồn mới ({model.NewOnHandQty}) không được nhỏ hơn tổng đã giữ chỗ + hỏng + hết hạn + dự trữ phòng thiếu mới ({minAllowed}).");
        }

        if (model.NewOnHandQty == batch.OnHandQty && model.NewSafetyReserveQty == batch.SafetyReserveQty)
        {
            return new ServiceResult(false, "Thực tồn và số lượng dự trữ phòng thiếu không thay đổi so với hiện tại.");
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        var beforeOnHand = batch.OnHandQty;
        var beforeSafetyReserve = batch.SafetyReserveQty;
        var diffQty = Math.Abs(model.NewOnHandQty - beforeOnHand);
        var safetyDiff = Math.Abs(model.NewSafetyReserveQty - beforeSafetyReserve);

        batch.OnHandQty = model.NewOnHandQty;
        batch.SafetyReserveQty = model.NewSafetyReserveQty;
        batch.UpdatedAt = DateTime.UtcNow;

        if (diffQty > 0)
        {
            var transCode = await GenerateUniqueTransactionCodeAsync("ADJ", cancellationToken);
            _context.InventoryTransactions.Add(new InventoryTransaction
            {
                TransactionCode = transCode,
                BatchId = batch.BatchId,
                TransactionType = "ADJUST",
                Quantity = diffQty,
                BeforeOnHand = beforeOnHand,
                AfterOnHand = batch.OnHandQty,
                ReferenceType = "MANUAL",
                PerformedBy = performedBy,
                PerformedAt = DateTime.UtcNow,
                Note = model.Note.Trim()
            });
        }

        if (safetyDiff > 0)
        {
            var safetyCode = await GenerateUniqueTransactionCodeAsync("SAF", cancellationToken);
            var actionDesc = model.NewSafetyReserveQty > beforeSafetyReserve
                ? $"Tăng dự trữ phòng thiếu ({beforeSafetyReserve} → {model.NewSafetyReserveQty})"
                : $"Huy động dự trữ phòng thiếu ({beforeSafetyReserve} → {model.NewSafetyReserveQty})";
            var safetyNote = $"{actionDesc}: {model.Note.Trim()}";
            _context.InventoryTransactions.Add(new InventoryTransaction
            {
                TransactionCode = safetyCode,
                BatchId = batch.BatchId,
                TransactionType = "SAFETY_RESERVE",
                Quantity = safetyDiff,
                BeforeOnHand = batch.OnHandQty,
                AfterOnHand = batch.OnHandQty,
                ReferenceType = "MANUAL",
                PerformedBy = performedBy,
                PerformedAt = DateTime.UtcNow,
                Note = safetyNote.Length > 500 ? safetyNote[..500] : safetyNote
            });
        }

        await _context.SaveChangesAsync(cancellationToken);

        await _auditLogService.LogAsync(
            performedBy,
            diffQty > 0 ? "ADJUST" : "SAFETY_RESERVE",
            "InventoryBatches",
            batch.BatchId.ToString(),
            oldData: new { OnHandQty = beforeOnHand, SafetyReserveQty = beforeSafetyReserve },
            newData: new { OnHandQty = batch.OnHandQty, SafetyReserveQty = batch.SafetyReserveQty },
            reason: model.Note.Trim(),
            ipAddress: ipAddress,
            cancellationToken: cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new ServiceResult(true, null, batch.BatchId);
    }

    public async Task<MarkBatchStatusViewModel?> BuildMarkStatusViewModelAsync(
        int batchId,
        string? defaultActionType,
        CancellationToken cancellationToken = default)
    {
        var batch = await _context.InventoryBatches
            .AsNoTracking()
            .Include(b => b.Warehouse)
            .Include(b => b.SupplyItem)
            .FirstOrDefaultAsync(b => b.BatchId == batchId, cancellationToken);

        if (batch is null)
        {
            return null;
        }

        var available = batch.AvailableQty ?? (batch.OnHandQty - batch.ReservedQty - batch.DamagedQty - batch.ExpiredQty - batch.SafetyReserveQty);
        var actionType = defaultActionType is "MARK_EXPIRED" or "MARK_DAMAGED"
            ? defaultActionType
            : "MARK_DAMAGED";

        return new MarkBatchStatusViewModel
        {
            BatchId = batch.BatchId,
            BatchCode = batch.BatchCode,
            WarehouseName = batch.Warehouse.WarehouseName,
            ItemName = batch.SupplyItem.ItemName,
            Unit = batch.SupplyItem.Unit,
            AvailableQty = available,
            ActionType = actionType
        };
    }

    public async Task<ServiceResult> MarkDamagedOrExpiredAsync(
        MarkBatchStatusViewModel model,
        int performedBy,
        string? ipAddress,
        CancellationToken cancellationToken = default)
    {
        if (model.ActionType is not ("MARK_DAMAGED" or "MARK_EXPIRED"))
        {
            return new ServiceResult(false, "Loại ghi nhận không hợp lệ.");
        }

        if (model.Quantity <= 0)
        {
            return new ServiceResult(false, "Số lượng ghi nhận phải lớn hơn 0.");
        }

        var batch = await _context.InventoryBatches
            .FirstOrDefaultAsync(b => b.BatchId == model.BatchId, cancellationToken);

        if (batch is null)
        {
            return new ServiceResult(false, "Không tìm thấy lô hàng.");
        }

        var available = batch.OnHandQty - batch.ReservedQty - batch.DamagedQty - batch.ExpiredQty - batch.SafetyReserveQty;
        if (model.Quantity > available)
        {
            return new ServiceResult(
                false,
                $"Số lượng ghi nhận ({model.Quantity}) vượt quá tồn khả dụng hiện tại ({available}) của lô.");
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        var oldSnapshot = new { batch.DamagedQty, batch.ExpiredQty, Available = available };

        if (model.ActionType == "MARK_DAMAGED")
        {
            batch.DamagedQty += model.Quantity;
        }
        else
        {
            batch.ExpiredQty += model.Quantity;
        }
        batch.UpdatedAt = DateTime.UtcNow;

        var prefix = model.ActionType == "MARK_DAMAGED" ? "DMG" : "EXP";
        var transCode = await GenerateUniqueTransactionCodeAsync(prefix, cancellationToken);

        var invTrans = new InventoryTransaction
        {
            TransactionCode = transCode,
            BatchId = batch.BatchId,
            TransactionType = model.ActionType,
            Quantity = model.Quantity,
            BeforeOnHand = batch.OnHandQty,
            AfterOnHand = batch.OnHandQty,
            ReferenceType = "MANUAL",
            PerformedBy = performedBy,
            PerformedAt = DateTime.UtcNow,
            Note = model.Note.Trim()
        };

        _context.InventoryTransactions.Add(invTrans);
        await _context.SaveChangesAsync(cancellationToken);

        await _auditLogService.LogAsync(
            performedBy,
            model.ActionType,
            "InventoryBatches",
            batch.BatchId.ToString(),
            oldData: oldSnapshot,
            newData: new { batch.DamagedQty, batch.ExpiredQty },
            reason: model.Note.Trim(),
            ipAddress: ipAddress,
            cancellationToken: cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new ServiceResult(true, null, batch.BatchId);
    }

    public async Task<InventoryTransactionsViewModel> GetTransactionsAsync(
        int? warehouseId,
        int? supplyItemId,
        string? transactionType,
        CancellationToken cancellationToken = default)
    {
        var query = _context.InventoryTransactions
            .AsNoTracking()
            .Include(t => t.Batch)
                .ThenInclude(b => b.Warehouse)
            .Include(t => t.Batch)
                .ThenInclude(b => b.SupplyItem)
            .Include(t => t.PerformedByNavigation)
            .AsQueryable();

        if (warehouseId.HasValue)
        {
            query = query.Where(t => t.Batch.WarehouseId == warehouseId.Value);
        }
        if (supplyItemId.HasValue)
        {
            query = query.Where(t => t.Batch.SupplyItemId == supplyItemId.Value);
        }
        if (!string.IsNullOrWhiteSpace(transactionType))
        {
            query = query.Where(t => t.TransactionType == transactionType);
        }

        var list = await query
            .OrderByDescending(t => t.PerformedAt)
            .Take(200)
            .ToListAsync(cancellationToken);

        return new InventoryTransactionsViewModel
        {
            WarehouseId = warehouseId,
            SupplyItemId = supplyItemId,
            TransactionType = transactionType,
            Transactions = list,
            Warehouses = await GetWarehouseSelectListAsync(cancellationToken),
            SupplyItems = await GetSupplyItemSelectListAsync(cancellationToken)
        };
    }

    private async Task<List<SelectListItem>> GetWarehouseSelectListAsync(CancellationToken cancellationToken)
    {
        return await _context.Warehouses
            .AsNoTracking()
            .Where(w => w.IsActive)
            .OrderBy(w => w.WarehouseName)
            .Select(w => new SelectListItem
            {
                Value = w.WarehouseId.ToString(),
                Text = $"{w.WarehouseCode} - {w.WarehouseName}"
            })
            .ToListAsync(cancellationToken);
    }

    private async Task<List<SelectListItem>> GetSupplyItemSelectListAsync(CancellationToken cancellationToken)
    {
        return await _context.SupplyItems
            .AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.ItemName)
            .Select(s => new SelectListItem
            {
                Value = s.SupplyItemId.ToString(),
                Text = $"{s.ItemCode} - {s.ItemName} ({s.Unit})"
            })
            .ToListAsync(cancellationToken);
    }

    private async Task<string> GenerateUniqueBatchCodeAsync(int supplyItemId, CancellationToken cancellationToken)
    {
        var itemCode = await _context.SupplyItems
            .AsNoTracking()
            .Where(s => s.SupplyItemId == supplyItemId)
            .Select(s => s.ItemCode)
            .FirstOrDefaultAsync(cancellationToken) ?? "ITEM";

        var prefix = $"LOT-{itemCode.Replace("ITEM-", "")}-{DateTime.UtcNow:yyyyMMdd}-";
        for (var i = 0; i < 10; i++)
        {
            var candidate = $"{prefix}{Random.Shared.Next(100, 999)}";
            var exists = await _context.InventoryBatches.AsNoTracking().AnyAsync(b => b.BatchCode == candidate, cancellationToken);
            if (!exists)
            {
                return candidate;
            }
        }

        return $"LOT-{DateTime.UtcNow:yyyyMMddHHmmss}";
    }

    private async Task<string> GenerateUniqueTransactionCodeAsync(string prefix, CancellationToken cancellationToken)
    {
        for (var i = 0; i < 10; i++)
        {
            var candidate = $"{prefix}-{DateTime.UtcNow:yyyyMMddHHmmss}-{Random.Shared.Next(100, 999)}";
            var exists = await _context.InventoryTransactions.AsNoTracking().AnyAsync(t => t.TransactionCode == candidate, cancellationToken);
            if (!exists)
            {
                return candidate;
            }
        }

        return $"{prefix}-{Guid.NewGuid():N}"[..30];
    }
}
