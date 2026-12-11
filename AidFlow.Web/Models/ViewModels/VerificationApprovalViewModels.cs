using System.ComponentModel.DataAnnotations;
using AidFlow.Web.Models.Entities;

namespace AidFlow.Web.Models.ViewModels;

public class VerificationQueueViewModel
{
    public List<ReliefRequest> PendingRequests { get; set; } = new();
    public List<RequestVerification> RecentVerifications { get; set; } = new();
}

public class VerificationItemInputModel
{
    public int RequestItemId { get; set; }
    public int SupplyItemId { get; set; }
    public string ItemCode { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public int RequestedQty { get; set; }

    [Range(0, 1_000_000, ErrorMessage = "Số lượng xác minh không được âm.")]
    public int VerifiedQty { get; set; }
}

public class VerifyRequestViewModel
{
    public int RequestId { get; set; }
    public ReliefRequest? Request { get; set; }

    [Required(ErrorMessage = "Vui lòng chọn kết quả xác minh.")]
    [Display(Name = "Kết quả xác minh")]
    public string VerificationResult { get; set; } = "VALID";

    [Range(1, 4, ErrorMessage = "Mức độ ưu tiên từ 1 đến 4.")]
    [Display(Name = "Đề xuất mức ưu tiên")]
    public byte SuggestedPriority { get; set; } = 2;

    [Required(ErrorMessage = "Vui lòng nhập ghi chú xác minh.")]
    [StringLength(500)]
    [Display(Name = "Ghi chú kết quả xác minh")]
    public string Notes { get; set; } = string.Empty;

    public List<VerificationItemInputModel> Items { get; set; } = new();
}

public class ApprovalQueueViewModel
{
    public List<ReliefRequest> VerifiedRequests { get; set; } = new();
    public List<RequestApproval> RecentApprovals { get; set; } = new();
}

public class ApprovalItemComparisonViewModel
{
    public string ItemCode { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public int RequestedQty { get; set; }
    public int? VerifiedQty { get; set; }
    public int TotalAvailableInSystem { get; set; }
}

public class ApproveRequestViewModel
{
    public int RequestId { get; set; }
    public ReliefRequest? Request { get; set; }
    public RequestVerification? LatestVerification { get; set; }
    public List<ApprovalItemComparisonViewModel> ItemComparisons { get; set; } = new();

    [Required(ErrorMessage = "Vui lòng chọn quyết định phê duyệt.")]
    [Display(Name = "Quyết định phê duyệt")]
    public string Decision { get; set; } = "APPROVED";

    [Required(ErrorMessage = "Vui lòng nhập lý do phê duyệt / từ chối (QĐ04).")]
    [StringLength(500)]
    [Display(Name = "Lý do / Ghi chú quyết định (bắt buộc theo QĐ04)")]
    public string Reason { get; set; } = string.Empty;
}
