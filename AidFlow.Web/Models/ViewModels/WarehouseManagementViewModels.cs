using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace AidFlow.Web.Models.ViewModels;

public class WarehouseListRowViewModel
{
    public int WarehouseId { get; set; }
    public string WarehouseCode { get; set; } = string.Empty;
    public string WarehouseName { get; set; } = string.Empty;
    public string AreaName { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string? ManagerName { get; set; }
    public int BatchCount { get; set; }
    public int ItemCount { get; set; }
    public int AvailableItemCount { get; set; }
    public bool IsActive { get; set; }
}

public class WarehouseFormViewModel
{
    public int WarehouseId { get; set; }

    [Required, StringLength(30)]
    [RegularExpression(@"^[A-Za-z0-9][A-Za-z0-9_-]*$", ErrorMessage = "Mã kho chỉ gồm chữ, số, gạch ngang hoặc gạch dưới.")]
    [Display(Name = "Mã kho")]
    public string WarehouseCode { get; set; } = string.Empty;

    [Required, StringLength(150)]
    [Display(Name = "Tên kho")]
    public string WarehouseName { get; set; } = string.Empty;

    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn khu vực.")]
    [Display(Name = "Tỉnh/thành phố")]
    public int AreaId { get; set; }

    [Required, StringLength(255)]
    [Display(Name = "Địa chỉ")]
    public string Address { get; set; } = string.Empty;

    [Range(typeof(decimal), "-90", "90", ErrorMessage = "Vĩ độ phải từ -90 đến 90.")]
    [Display(Name = "Vĩ độ")]
    public decimal? Latitude { get; set; }

    [Range(typeof(decimal), "-180", "180", ErrorMessage = "Kinh độ phải từ -180 đến 180.")]
    [Display(Name = "Kinh độ")]
    public decimal? Longitude { get; set; }

    [Display(Name = "Quản lý kho")]
    public int? ManagerUserId { get; set; }

    [Display(Name = "Đang hoạt động")]
    public bool IsActive { get; set; } = true;

    [BindNever, ValidateNever]
    public IEnumerable<SelectListItem> Areas { get; set; } = Enumerable.Empty<SelectListItem>();

    [BindNever, ValidateNever]
    public IEnumerable<SelectListItem> Managers { get; set; } = Enumerable.Empty<SelectListItem>();
}

public class SupplyItemListRowViewModel
{
    public int SupplyItemId { get; set; }
    public string ItemCode { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public int MinStockAlert { get; set; }
    public bool HasExpiryDate { get; set; }
    public bool IsActive { get; set; }
    public int BatchCount { get; set; }
}

public class SupplyItemFormViewModel
{
    public int SupplyItemId { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn nhóm hàng.")]
    [Display(Name = "Nhóm hàng")]
    public int CategoryId { get; set; }

    [Required, StringLength(40)]
    [RegularExpression(@"^[A-Za-z0-9][A-Za-z0-9_-]*$", ErrorMessage = "Mã hàng chỉ gồm chữ, số, gạch ngang hoặc gạch dưới.")]
    [Display(Name = "Mã hàng")]
    public string ItemCode { get; set; } = string.Empty;

    [Required, StringLength(150)]
    [Display(Name = "Tên mặt hàng")]
    public string ItemName { get; set; } = string.Empty;

    [Required, StringLength(30)]
    [Display(Name = "Đơn vị tính")]
    public string Unit { get; set; } = string.Empty;

    [Range(0, 1_000_000)]
    [Display(Name = "Ngưỡng cảnh báo tồn thấp")]
    public int MinStockAlert { get; set; } = 10;

    [Display(Name = "Mặt hàng có hạn sử dụng")]
    public bool HasExpiryDate { get; set; } = true;

    [Display(Name = "Đang kinh doanh")]
    public bool IsActive { get; set; } = true;

    [BindNever, ValidateNever]
    public IEnumerable<SelectListItem> Categories { get; set; } = Enumerable.Empty<SelectListItem>();
}
