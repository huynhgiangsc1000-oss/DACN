using AidFlow.Web.Data;
using AidFlow.Web.Helpers;
using AidFlow.Web.Hubs;
using AidFlow.Web.Models.Entities;
using AidFlow.Web.Models.ViewModels;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Controllers;

[Authorize]
public class ReliefRequestsController : Controller
{
    private readonly IReliefRequestService _requestService;
    private readonly AidFlowDbContext _context;
    private readonly IHubContext<NotificationsHub> _hubContext;
    private readonly IAuditLogService _auditLogService;
    private readonly IEmergencyDispatchService _dispatchService;

    public ReliefRequestsController(
        IReliefRequestService requestService,
        AidFlowDbContext context,
        IHubContext<NotificationsHub> hubContext,
        IAuditLogService auditLogService,
        IEmergencyDispatchService dispatchService)
    {
        _requestService = requestService;
        _context = context;
        _hubContext = hubContext;
        _auditLogService = auditLogService;
        _dispatchService = dispatchService;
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
            Latitude = req.Latitude,
            Longitude = req.Longitude,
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

    [HttpPost]
    [Authorize(Roles = "COORDINATOR,WAREHOUSE,ADMIN")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> NotifyWarehouse(
        int requestId,
        int warehouseId,
        string? note,
        CancellationToken cancellationToken = default)
    {
        var request = await _context.ReliefRequests
            .AsNoTracking()
            .Include(r => r.Area)
            .FirstOrDefaultAsync(r => r.RequestId == requestId, cancellationToken);

        var warehouse = await _context.Warehouses
            .AsNoTracking()
            .Include(w => w.ManagerUser)
            .FirstOrDefaultAsync(w => w.WarehouseId == warehouseId, cancellationToken);

        if (request is null || warehouse is null)
        {
            TempData["ErrorMessage"] = "Không tìm thấy yêu cầu hoặc kho cần liên hệ.";
            return RedirectToAction(nameof(Details), new { id = requestId });
        }

        var now = DateTime.UtcNow;
        var warehouseUserIds = await _context.UserRoles
            .AsNoTracking()
            .Where(ur => ur.User.IsActive && !ur.User.IsLocked && ur.Role.RoleCode == "WAREHOUSE")
            .Select(ur => ur.UserId)
            .ToListAsync(cancellationToken);

        if (warehouse.ManagerUserId.HasValue && !warehouseUserIds.Contains(warehouse.ManagerUserId.Value))
        {
            warehouseUserIds.Add(warehouse.ManagerUserId.Value);
        }

        var cleanNote = string.IsNullOrWhiteSpace(note) ? "Đề nghị kiểm tra lệnh phân bổ và xuất hàng cứu trợ ngay." : note.Trim();
        var title = $"Yêu cầu xuất kho gấp #{request.RequestCode}";
        var message = $"[{warehouse.WarehouseName}] Cần xuất cứu trợ cho {request.Area.AreaName} ({request.AffectedPeopleCount} người). Ghi chú: {cleanNote}";
        if (title.Length > 200) title = title[..200];
        if (message.Length > 500) message = message[..500];

        foreach (var uid in warehouseUserIds.Distinct())
        {
            _context.Notifications.Add(new Notification
            {
                UserId = uid,
                Title = title,
                Message = message,
                NotificationType = "WAREHOUSE_PING",
                ReferenceType = "RELIEF_REQUEST",
                ReferenceId = requestId,
                IsRead = false,
                CreatedAt = now
            });
        }

        await _context.SaveChangesAsync(cancellationToken);

        foreach (var uid in warehouseUserIds.Distinct())
        {
            try
            {
                await _hubContext.Clients.User(uid.ToString())
                    .SendAsync("NotificationReceived", new
                    {
                        Title = title,
                        Message = message,
                        NotificationType = "WAREHOUSE_PING"
                    }, cancellationToken);
            }
            catch
            {
                // Ignore SignalR failure
            }
        }

        await _auditLogService.LogAsync(
            User.GetUserId(),
            "NOTIFY_WAREHOUSE",
            "RELIEF_REQUEST",
            requestId.ToString(),
            null,
            new { request.RequestCode, warehouse.WarehouseCode, warehouse.WarehouseName, Note = cleanNote },
            $"Gửi lệnh nhắc xuất kho khẩn tới {warehouse.WarehouseName}",
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        TempData["SuccessMessage"] = $"Đã gửi lệnh nhắc xuất kho khẩn và thông báo SignalR tới {warehouse.WarehouseName} (Thủ kho: {warehouse.ManagerUser?.FullName ?? "Nhân viên kho"} - {warehouse.ManagerUser?.PhoneNumber ?? "N/A"}).";
        return RedirectToAction(nameof(Details), new { id = requestId });
    }

    [HttpPost]
    [Authorize(Roles = "COORDINATOR,VERIFIER,WAREHOUSE,ADMIN")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ProcessCallback(
        int requestId,
        string outcome,
        string? disasterType,
        int? affectedPeopleCount,
        string? notes,
        CancellationToken cancellationToken = default)
    {
        var result = await _dispatchService.ProcessCallbackUpdateAsync(
            new CallbackVerificationInput(requestId, outcome, disasterType, affectedPeopleCount, notes),
            User.GetUserId(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        TempData[result.Success ? "SuccessMessage" : "ErrorMessage"] = result.Message;
        return RedirectToAction(nameof(Details), new { id = requestId });
    }

    [HttpPost]
    [Authorize(Roles = "COORDINATOR,VERIFIER,ADMIN")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ManualFieldAssessment(
        int requestId,
        byte urgencyLevel,
        string? disasterType,
        int? affectedPeopleCount,
        string? notes,
        bool autoAllocateAndCreateVoucher = true,
        int[]? supplyItemIds = null,
        int[]? quantities = null,
        CancellationToken cancellationToken = default)
    {
        var items = new List<ManualSupplyAdditionItem>();
        if (supplyItemIds is not null && quantities is not null)
        {
            var count = Math.Min(supplyItemIds.Length, quantities.Length);
            for (var i = 0; i < count; i++)
            {
                if (supplyItemIds[i] > 0 && quantities[i] > 0)
                {
                    items.Add(new ManualSupplyAdditionItem(supplyItemIds[i], quantities[i]));
                }
            }
        }

        var result = await _dispatchService.ProcessManualFieldAssessmentAsync(
            new ManualFieldAssessmentInput(
                requestId,
                urgencyLevel,
                disasterType,
                affectedPeopleCount,
                notes,
                autoAllocateAndCreateVoucher,
                items),
            User.GetUserId(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        TempData[result.Success ? "SuccessMessage" : "ErrorMessage"] = result.Message;
        return RedirectToAction(nameof(Details), new { id = requestId });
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
