using AidFlow.Web.Data;
using AidFlow.Web.Helpers;
using AidFlow.Web.Models.ViewModels;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Controllers;

[Authorize]
public class ReliefRequestsController : Controller
{
    private readonly IReliefRequestService _requestService;
    private readonly AidFlowDbContext _context;

    public ReliefRequestsController(IReliefRequestService requestService, AidFlowDbContext context)
    {
        _requestService = requestService;
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> Index(string? status, string? keyword, bool onlyPotentialDuplicate = false, CancellationToken cancellationToken = default)
    {
        int? requesterFilter = User.IsOnlyRequester() ? User.GetUserId() : null;
        var requests = await _requestService.GetRequestsAsync(requesterFilter, status, keyword, onlyPotentialDuplicate, cancellationToken);

        return View(new ReliefRequestListFilterViewModel
        {
            Status = status,
            Keyword = keyword,
            OnlyPotentialDuplicate = onlyPotentialDuplicate,
            Requests = requests
        });
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken = default)
    {
        var model = await _requestService.GetRequestDetailsAsync(
            id,
            User.GetUserId(),
            User.IsOnlyRequester(),
            User.IsInRole("VERIFIER"),
            User.IsInRole("COORDINATOR"),
            User.IsInRole("ADMIN"),
            cancellationToken);

        if (model is null)
        {
            return NotFound();
        }

        return View(model);
    }

    [HttpGet]
    [Authorize(Roles = "REQUESTER,ADMIN")]
    public async Task<IActionResult> Create(CancellationToken cancellationToken = default)
    {
        var model = new CreateReliefRequestViewModel
        {
            ContactName = User.FindFirst("FullName")?.Value ?? string.Empty
        };
        await PopulateDropdownsAsync(model, cancellationToken);
        return View(model);
    }

    [HttpPost]
    [Authorize(Roles = "REQUESTER,ADMIN")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateReliefRequestViewModel model, CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid)
        {
            await PopulateDropdownsAsync(model, cancellationToken);
            return View(model);
        }

        var result = await _requestService.CreateRequestAsync(
            model,
            User.GetUserId(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.ErrorMessage ?? "Không thể tạo yêu cầu cứu trợ.");
            await PopulateDropdownsAsync(model, cancellationToken);
            return View(model);
        }

        TempData["SuccessMessage"] = "Đã tiếp nhận yêu cầu cứu trợ và chuyển sang hàng chờ xác minh.";
        return RedirectToAction(nameof(Details), new { id = result.EntityId });
    }

    [HttpGet]
    [Authorize(Roles = "REQUESTER,ADMIN")]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken = default)
    {
        var details = await _requestService.GetRequestDetailsAsync(
            id,
            User.GetUserId(),
            User.IsOnlyRequester(),
            User.IsInRole("VERIFIER"),
            User.IsInRole("COORDINATOR"),
            User.IsInRole("ADMIN"),
            cancellationToken);

        if (details is null)
        {
            return NotFound();
        }

        if (!details.CanEditAsRequester)
        {
            TempData["ErrorMessage"] = "Chỉ có thể bổ sung thông tin khi yêu cầu ở trạng thái Cần bổ sung.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var req = details.Request;
        var model = new CreateReliefRequestViewModel
        {
            RequestId = req.RequestId,
            RequestCode = req.RequestCode,
            AreaId = req.AreaId,
            ContactName = req.ContactName,
            ContactPhone = req.ContactPhone,
            AddressDetail = req.AddressDetail,
            DisasterType = req.DisasterType,
            AffectedPeopleCount = req.AffectedPeopleCount,
            UrgencyLevel = req.UrgencyLevel,
            Description = req.Description,
            Items = req.ReliefRequestItems.Select(i => new ReliefRequestItemInputModel
            {
                SupplyItemId = i.SupplyItemId,
                RequestedQty = i.RequestedQty,
                Note = i.Note
            }).ToList()
        };

        await PopulateDropdownsAsync(model, cancellationToken);
        return View(model);
    }

    [HttpPost]
    [Authorize(Roles = "REQUESTER,ADMIN")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(CreateReliefRequestViewModel model, CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid)
        {
            await PopulateDropdownsAsync(model, cancellationToken);
            return View(model);
        }

        var result = await _requestService.ResubmitRequestAsync(
            model,
            User.GetUserId(),
            User.IsInRole("ADMIN"),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.ErrorMessage ?? "Không thể cập nhật yêu cầu.");
            await PopulateDropdownsAsync(model, cancellationToken);
            return View(model);
        }

        TempData["SuccessMessage"] = "Đã cập nhật bổ sung thông tin và gửi lại xác minh.";
        return RedirectToAction(nameof(Details), new { id = result.EntityId });
    }

    private async Task PopulateDropdownsAsync(CreateReliefRequestViewModel model, CancellationToken cancellationToken)
    {
        model.Areas = await _context.Areas
            .AsNoTracking()
            .Where(a => a.IsActive)
            .OrderBy(a => a.Province)
            .ThenBy(a => a.AreaName)
            .Select(a => new SelectListItem
            {
                Value = a.AreaId.ToString(),
                Text = a.AreaName == a.Province ? a.AreaName : $"{a.AreaName} ({a.Province})"
            })
            .ToListAsync(cancellationToken);

        model.SupplyItems = await _context.SupplyItems
            .AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.ItemName)
            .Select(s => new SelectListItem
            {
                Value = s.SupplyItemId.ToString(),
                Text = $"{s.ItemName} ({s.Unit})"
            })
            .ToListAsync(cancellationToken);

        if (model.Items.Count == 0)
        {
            model.Items.Add(new ReliefRequestItemInputModel());
        }
    }
}
