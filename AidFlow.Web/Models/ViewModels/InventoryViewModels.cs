using System.ComponentModel.DataAnnotations;
using AidFlow.Web.Models.Entities;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace AidFlow.Web.Models.ViewModels;

public class InventorySummaryRowViewModel
{
    public int WarehouseId { get; set; }
    public string WarehouseCode { get; set; } = string.Empty;
    public string WarehouseName { get; set; } = string.Empty;
    public int SupplyItemId { get; set; }
    public string ItemCode { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public int MinStockAlert { get; set; }
    public int TotalOnHand { get; set; }
    public int TotalReserved { get; set; }
    public int TotalDamaged { get; set; }
    public int TotalExpired { get; set; }
    public int TotalSafetyReserve { get; set; }
    public int TotalAvailable { get; set; }
    public DateOnly? NearestExpiryDate { get; set; }
    public bool IsLowStock => TotalAvailable <= MinStockAlert;
}

public class InventoryBatchRowViewModel
{
    public int BatchId { get; set; }
    public string BatchCode { get; set; } = string.Empty;
    public string WarehouseName { get; set; } = string.Empty;
    public string ItemCode { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public DateOnly ReceivedDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public int OnHandQty { get; set; }
    public int ReservedQty { get; set; }
    public int DamagedQty { get; set; }
    public int ExpiredQty { get; set; }
    public int SafetyReserveQty { get; set; }
    public int AvailableQty { get; set; }
    public bool IsExpired { get; set; }
    public bool IsExpiringSoon { get; set; }
}

public class InventoryIndexViewModel
{
    public int? WarehouseId { get; set; }
    public int? SupplyItemId { get; set; }
    public string? AlertFilter { get; set; }
    public int LowStockCount { get; set; }
    public int ExpiringSoonCount { get; set; }
    public int ExpiredBatchCount { get; set; }
    public int TotalSafetyReserveUnits { get; set; }
    public List<InventorySummaryRowViewModel> SummaryRows { get; set; } = new();
    public List<InventoryBatchRowViewModel> Batches { get; set; } = new();
    public IEnumerable<SelectListItem> Warehouses { get; set; } = Enumerable.Empty<SelectListItem>();
    public IEnumerable<SelectListItem> SupplyItems { get; set; } = Enumerable.Empty<SelectListItem>();
}

public class ImportInventoryViewModel : IValidatableObject
{
    [Display(Name = "Nhập vào lô hiện có (tùy chọn)")]
    public int? ExistingBatchId { get; set; }

    [Display(Name = "Kho nhập")]
    public int WarehouseId { get; set; }

    [Display(Name = "Mặt hàng")]
    public int SupplyItemId { get; set; }

    [StringLength(50)]
    [Display(Name = "Mã lô (tự sinh nếu để trống)")]
    public string? BatchCode { get; set; }

    [Display(Name = "Ngày nhập")]
    public DateOnly ReceivedDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [Display(Name = "Hạn sử dụng")]
    public DateOnly? ExpiryDate { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập số lượng.")]
    [Range(1, 10_000_000, ErrorMessage = "Số lượng nhập phải lớn hơn 0.")]
    [Display(Name = "Số lượng nhập")]
    public int Quantity { get; set; } = 1;

    [Range(0, 10_000_000, ErrorMessage = "Số lượng dự trữ phòng thiếu không hợp lệ.")]
    [Display(Name = "Trích vào dự trữ phòng thiếu")]
    public int SafetyReserveQty { get; set; } = 0;

    [StringLength(500)]
    [Display(Name = "Ghi chú nhập kho")]
    public string? Note { get; set; }

    public IEnumerable<SelectListItem> Warehouses { get; set; } = Enumerable.Empty<SelectListItem>();
    public IEnumerable<SelectListItem> SupplyItems { get; set; } = Enumerable.Empty<SelectListItem>();
    public IEnumerable<SelectListItem> ExistingBatches { get; set; } = Enumerable.Empty<SelectListItem>();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!ExistingBatchId.HasValue)
        {
            if (WarehouseId <= 0)
            {
                yield return new ValidationResult("Vui lòng chọn kho nhập.", new[] { nameof(WarehouseId) });
            }
            if (SupplyItemId <= 0)
            {
                yield return new ValidationResult("Vui lòng chọn mặt hàng.", new[] { nameof(SupplyItemId) });
            }
        }
        if (SafetyReserveQty > Quantity)
        {
            yield return new ValidationResult("Số lượng trích dự trữ phòng thiếu không được vượt quá số lượng nhập.", new[] { nameof(SafetyReserveQty) });
        }
    }
}

public class AdjustInventoryViewModel
{
    public int BatchId { get; set; }
    public string BatchCode { get; set; } = string.Empty;
    public string WarehouseName { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public int CurrentOnHandQty { get; set; }
    public int ReservedQty { get; set; }
    public int DamagedQty { get; set; }
    public int ExpiredQty { get; set; }
    public int CurrentSafetyReserveQty { get; set; }
    public int MinimumAllowedOnHand => ReservedQty + DamagedQty + ExpiredQty;

    [Required(ErrorMessage = "Vui lòng nhập số lượng thực tồn mới.")]
    [Range(0, 10_000_000, ErrorMessage = "Số lượng thực tồn không hợp lệ.")]
    [Display(Name = "Thực tồn mới sau kiểm kê")]
    public int NewOnHandQty { get; set; }

    [Range(0, 10_000_000, ErrorMessage = "Số lượng dự trữ phòng thiếu không hợp lệ.")]
    [Display(Name = "Số lượng dự trữ phòng thiếu mới")]
    public int NewSafetyReserveQty { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập lý do điều chỉnh kiểm kê.")]
    [StringLength(500)]
    [Display(Name = "Lý do điều chỉnh")]
    public string Note { get; set; } = string.Empty;
}

public class MarkBatchStatusViewModel
{
    public int BatchId { get; set; }
    public string BatchCode { get; set; } = string.Empty;
    public string WarehouseName { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public int AvailableQty { get; set; }

    [Required]
    [Display(Name = "Loại ghi nhận")]
    public string ActionType { get; set; } = "MARK_DAMAGED";

    [Required(ErrorMessage = "Vui lòng nhập số lượng.")]
    [Range(1, 10_000_000, ErrorMessage = "Số lượng phải lớn hơn 0.")]
    [Display(Name = "Số lượng ghi nhận")]
    public int Quantity { get; set; } = 1;

    [Required(ErrorMessage = "Vui lòng nhập nguyên nhân / ghi chú.")]
    [StringLength(500)]
    [Display(Name = "Nguyên nhân / Ghi chú")]
    public string Note { get; set; } = string.Empty;
}

public class InventoryTransactionsViewModel
{
    public int? WarehouseId { get; set; }
    public int? SupplyItemId { get; set; }
    public string? TransactionType { get; set; }
    public List<InventoryTransaction> Transactions { get; set; } = new();
    public IEnumerable<SelectListItem> Warehouses { get; set; } = Enumerable.Empty<SelectListItem>();
    public IEnumerable<SelectListItem> SupplyItems { get; set; } = Enumerable.Empty<SelectListItem>();
}
