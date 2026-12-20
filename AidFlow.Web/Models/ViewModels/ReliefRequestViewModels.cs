using System.ComponentModel.DataAnnotations;
using AidFlow.Web.Models.Entities;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace AidFlow.Web.Models.ViewModels;

public class ReliefRequestItemInputModel
{
    [Required(ErrorMessage = "Vui lòng chọn mặt hàng.")]
    public int SupplyItemId { get; set; }

    [Range(1, 1_000_000, ErrorMessage = "Số lượng yêu cầu phải lớn hơn 0.")]
    public int RequestedQty { get; set; } = 1;

    [StringLength(255)]
    public string? Note { get; set; }
}

public class CreateReliefRequestViewModel : IValidatableObject
{
    public int? RequestId { get; set; }
    public string? RequestCode { get; set; }

    [Required(ErrorMessage = "Vui lòng chọn khu vực bị ảnh hưởng.")]
    [Display(Name = "Khu vực bị ảnh hưởng")]
    public int AreaId { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập tên người liên hệ.")]
    [StringLength(150)]
    [Display(Name = "Người liên hệ")]
    public string ContactName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập số điện thoại liên hệ.")]
    [StringLength(20)]
    [Display(Name = "Số điện thoại")]
    public string ContactPhone { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập địa chỉ chi tiết.")]
    [StringLength(300)]
    [Display(Name = "Địa chỉ chi tiết")]
    public string AddressDetail { get; set; } = string.Empty;

    [Range(typeof(decimal), "-90", "90", ErrorMessage = "Vĩ độ phải từ -90 đến 90.")]
    [Display(Name = "Vĩ độ (Google Maps)")]
    public decimal? Latitude { get; set; }

    [Range(typeof(decimal), "-180", "180", ErrorMessage = "Kinh độ phải từ -180 đến 180.")]
    [Display(Name = "Kinh độ (Google Maps)")]
    public decimal? Longitude { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập loại sự cố / thiên tai.")]
    [StringLength(80)]
    [Display(Name = "Loại thiên tai / sự cố")]
    public string DisasterType { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập số người cần hỗ trợ.")]
    [Range(1, 1_000_000, ErrorMessage = "Số người cần hỗ trợ phải lớn hơn 0.")]
    [Display(Name = "Số người cần hỗ trợ")]
    public int AffectedPeopleCount { get; set; } = 1;

    [Range(1, 4, ErrorMessage = "Mức độ khẩn cấp từ 1 đến 4.")]
    [Display(Name = "Mức độ khẩn cấp tự đánh giá")]
    public byte UrgencyLevel { get; set; } = 2;

    [Required(ErrorMessage = "Vui lòng mô tả tình hình thiệt hại và nhu cầu (QĐ02).")]
    [Display(Name = "Mô tả thiệt hại & nhu cầu")]
    public string Description { get; set; } = string.Empty;

    public List<ReliefRequestItemInputModel> Items { get; set; } = new()
    {
        new ReliefRequestItemInputModel()
    };

    public IEnumerable<SelectListItem> Areas { get; set; } = Enumerable.Empty<SelectListItem>();
    public IEnumerable<SelectListItem> SupplyItems { get; set; } = Enumerable.Empty<SelectListItem>();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var validItems = Items.Where(i => i.SupplyItemId > 0).ToList();
        if (validItems.Count == 0)
        {
            yield return new ValidationResult("Yêu cầu cứu trợ phải có ít nhất 1 mặt hàng cần hỗ trợ (QĐ02).", new[] { nameof(Items) });
        }

        var duplicatedItem = validItems
            .GroupBy(i => i.SupplyItemId)
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicatedItem is not null)
        {
            yield return new ValidationResult("Không được chọn trùng mặt hàng trong cùng một yêu cầu.", new[] { nameof(Items) });
        }
    }
}

public class ReliefRequestListFilterViewModel
{
    public string? Status { get; set; }
    public string? Keyword { get; set; }
    public bool OnlyPotentialDuplicate { get; set; }
    public List<ReliefRequest> Requests { get; set; } = new();
}

public class TimelineStepViewModel
{
    public string Code { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public bool IsCompleted { get; set; }
    public bool IsCurrent { get; set; }
}

public class ManualSupplyOptionViewModel
{
    public int SupplyItemId { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public int TotalAvailable { get; set; }
    public int TotalSafetyReserve { get; set; }
}

public class ReliefRequestDetailsViewModel
{
    public ReliefRequest Request { get; set; } = null!;
    public List<TimelineStepViewModel> Timeline { get; set; } = new();
    public bool CanEditAsRequester { get; set; }
    public bool CanVerify { get; set; }
    public bool CanApprove { get; set; }
    public List<ManualSupplyOptionViewModel> AvailableSupplyItems { get; set; } = new();
}
