using AidFlow.Web.Helpers;
using AidFlow.Web.Models.ViewModels;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AidFlow.Web.Controllers;

[Authorize(Roles = "VERIFIER,ADMIN")]
public class VerificationsController : Controller
{
    private readonly IReliefRequestService _requestService;

    public VerificationsController(IReliefRequestService requestService)
    {
        _requestService = requestService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken = default)
    {
        var model = new VerificationQueueViewModel
        {
            PendingRequests = await _requestService.GetPendingVerificationQueueAsync(cancellationToken),
            RecentVerifications = await _requestService.GetRecentVerificationsAsync(15, cancellationToken)
        };

        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Verify(int id, CancellationToken cancellationToken = default)
    {
        var model = await _requestService.BuildVerifyViewModelAsync(id, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Verify(VerifyRequestViewModel model, CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid)
        {
            var reloaded = await _requestService.BuildVerifyViewModelAsync(model.RequestId, cancellationToken);
            if (reloaded is not null)
            {
                model.Request = reloaded.Request;
            }
            return View(model);
        }

        var result = await _requestService.SubmitVerificationAsync(
            model,
            User.GetUserId(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.ErrorMessage ?? "Không thể lưu kết quả xác minh.");
            var reloaded = await _requestService.BuildVerifyViewModelAsync(model.RequestId, cancellationToken);
            if (reloaded is not null)
            {
                model.Request = reloaded.Request;
            }
            return View(model);
        }

        TempData["SuccessMessage"] = "Đã ghi nhận kết quả xác minh yêu cầu cứu trợ.";
        return RedirectToAction(nameof(Index));
    }
}
