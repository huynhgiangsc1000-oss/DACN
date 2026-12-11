using System.ComponentModel.DataAnnotations;
using AidFlow.Web.Models.Entities;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace AidFlow.Web.Models.ViewModels;

public class StockIssueIndexViewModel
{
    public List<AllocationPlan> Allocations { get; set; } = new();
}

public class ConfirmStockIssueViewModel
{
    public int VoucherId { get; set; }
    [BindNever, ValidateNever]
    public StockIssueVoucher Voucher { get; set; } = null!;
    public List<StockIssueLineViewModel> Items { get; set; } = new();
}

public class StockIssueLineViewModel
{
    public int IssueItemId { get; set; }
    [BindNever, ValidateNever]
    public string ItemName { get; set; } = string.Empty;
    [BindNever, ValidateNever]
    public string BatchCode { get; set; } = string.Empty;
    [BindNever, ValidateNever]
    public string Unit { get; set; } = string.Empty;
    [BindNever, ValidateNever]
    public int PlannedQty { get; set; }

    [Range(0, 1_000_000, ErrorMessage = "Số lượng xuất thực tế không hợp lệ.")]
    public int ActualIssuedQty { get; set; }
}
