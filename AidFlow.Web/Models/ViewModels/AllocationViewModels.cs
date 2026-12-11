using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace AidFlow.Web.Models.ViewModels;

public class CreateAllocationViewModel
{
    public int RequestId { get; set; }
    public string RequestCode { get; set; } = string.Empty;
    public string AreaName { get; set; } = string.Empty;
    public string RequestStatus { get; set; } = string.Empty;

    [StringLength(500)]
    public string? Note { get; set; }

    public List<AllocationDemandLineViewModel> Items { get; set; } = new();
}

public class AllocationDemandLineViewModel
{
    public int RequestItemId { get; set; }
    public int SupplyItemId { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public int VerifiedQty { get; set; }
    public int PreviouslyAllocatedQty { get; set; }

    [Display(Name = "Lô hàng")]
    public int? BatchId { get; set; }

    [Range(0, 1_000_000, ErrorMessage = "Số lượng phân bổ không hợp lệ.")]
    [Display(Name = "Số lượng")]
    public int Quantity { get; set; }

    public IEnumerable<SelectListItem> AvailableBatches { get; set; } = Enumerable.Empty<SelectListItem>();
}
