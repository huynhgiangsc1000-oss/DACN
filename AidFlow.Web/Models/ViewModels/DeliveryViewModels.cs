using System.ComponentModel.DataAnnotations;
using AidFlow.Web.Models.Entities;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace AidFlow.Web.Models.ViewModels;

public class DeliveryIndexViewModel
{
    public List<DeliveryOrder> Deliveries { get; set; } = new();
    public List<StockIssueVoucher> AvailableVouchers { get; set; } = new();
}

public class UpdateDeliveryViewModel
{
    public int DeliveryOrderId { get; set; }
    [BindNever, ValidateNever]
    public DeliveryOrder Delivery { get; set; } = null!;
    public string Status { get; set; } = string.Empty;

    [StringLength(500)]
    public string? FailureOrPartialReason { get; set; }

    public List<DeliveryQuantityLineViewModel> Items { get; set; } = new();
}

public class ConfirmHandoverViewModel
{
    public int DeliveryOrderId { get; set; }
    [BindNever, ValidateNever]
    public DeliveryOrder Delivery { get; set; } = null!;

    [StringLength(500)]
    public string? Reason { get; set; }

    public List<DeliveryQuantityLineViewModel> Items { get; set; } = new();
}

public class DeliveryQuantityLineViewModel
{
    public int DeliveryItemId { get; set; }
    [BindNever, ValidateNever]
    public string ItemName { get; set; } = string.Empty;
    [BindNever, ValidateNever]
    public string Unit { get; set; } = string.Empty;
    [BindNever, ValidateNever]
    public int IssuedQty { get; set; }

    [Range(0, 1_000_000)]
    public int DeliveredQty { get; set; }

    [Range(0, 1_000_000)]
    public int ReceivedQty { get; set; }

    [Range(0, 1_000_000)]
    public int DamagedQty { get; set; }
}

public class ResolveDiscrepancyViewModel
{
    [BindNever, ValidateNever]
    public List<DiscrepancyReport> Reports { get; set; } = new();
    public int DiscrepancyId { get; set; }

    [Required]
    public string ResolutionAction { get; set; } = "NOTE_ONLY";

    [Range(1, 1_000_000, ErrorMessage = "Số lượng thực hiện phải lớn hơn 0.")]
    public int? ActionQty { get; set; }

    public bool UseSafetyReserve { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập kết quả xử lý."), StringLength(500)]
    public string ResolutionNote { get; set; } = string.Empty;
}
