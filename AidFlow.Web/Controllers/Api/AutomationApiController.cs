using System.Security.Claims;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AidFlow.Web.Controllers.Api;

[ApiController]
[Route("api/automation")]
[AllowAnonymous]
public class AutomationApiController : ControllerBase
{
    private readonly IAutomationService _automationService;

    public AutomationApiController(IAutomationService automationService)
    {
        _automationService = automationService;
    }

    [HttpGet("overview")]
    public async Task<IActionResult> Overview(CancellationToken cancellationToken)
    {
        var overview = await _automationService.GetOverviewAsync(cancellationToken);
        return Ok(overview);
    }

    [HttpPost("scan-now")]
    public async Task<IActionResult> ScanNow(CancellationToken cancellationToken)
    {
        var result = await _automationService.RunAutomationScanAsync(cancellationToken);
        return Ok(result);
    }

    [HttpPost("transfers/{id:int}/execute")]
    public async Task<IActionResult> ExecuteTransfer(int id, CancellationToken cancellationToken)
    {
        var actorId = TryGetUserId();
        var result = await _automationService.ExecuteTransferAsync(id, actorId, cancellationToken);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpPost("transfers/{id:int}/cancel")]
    public async Task<IActionResult> CancelTransfer(int id, CancellationToken cancellationToken)
    {
        var actorId = TryGetUserId();
        var result = await _automationService.CancelTransferAsync(id, actorId, cancellationToken);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    private int? TryGetUserId()
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(raw, out var id) ? id : null;
    }
}
