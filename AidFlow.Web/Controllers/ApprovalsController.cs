using AidFlow.Web.Helpers;
using AidFlow.Web.Models.ViewModels;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AidFlow.Web.Controllers;

[Authorize(Roles = "COORDINATOR,ADMIN")]
public class ApprovalsController : Controller
{
    private readonly IReliefRequestService _requestService;

    public ApprovalsController(IReliefRequestService requestService)
    {
        _requestService = requestService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken = default)
    {
        var model = new ApprovalQueueViewModel
        {
            VerifiedRequests = await _requestService.GetPendingApprovalQueueAsync(cancellationToken),
            RecentApprovals = await _requestService.GetRecentApprovalsAsync(15, cancellationToken)
        };

        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Approve(int id, CancellationToken cancellationToken = default)
    {
        var model = await _requestService.BuildApproveViewModelAsync(id, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(ApproveRequestViewModel model, CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid)
        {
            var reloaded = await _requestService.BuildApproveViewModelAsync(model.RequestId, cancellationToken);
            if (reloaded is not null)
            {
                model.Request = reloaded.Request;
                model.LatestVerification = reloaded.LatestVerification;
                model.ItemComparisons = reloaded.ItemComparisons;
            }
            return View(model);
        }

        var result = await _requestService.SubmitApprovalAsync(
            model,
            User.GetUserId(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.ErrorMessage ?? "Không thể lưu quyết định phê duyệt.");
            var reloaded = await _requestService.BuildApproveViewModelAsync(model.RequestId, cancellationToken);
            if (reloaded is not null)
            {
                model.Request = reloaded.Request;
                model.LatestVerification = reloaded.LatestVerification;
                model.ItemComparisons = reloaded.ItemComparisons;
            }
            return View(model);
        }

        TempData["SuccessMessage"] = "Đã ghi nhận quyết định phê duyệt (QĐ04).";
        return RedirectToAction(nameof(Index));
    }
}
