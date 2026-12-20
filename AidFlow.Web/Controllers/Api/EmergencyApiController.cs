using AidFlow.Web.Data;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Controllers.Api;

[ApiController]
[Route("api/emergency")]
[AllowAnonymous]
public class EmergencyApiController : ControllerBase
{
    private readonly IEmergencyDispatchService _dispatchService;
    private readonly AidFlowDbContext _context;
    private readonly IConfiguration _configuration;

    public EmergencyApiController(
        IEmergencyDispatchService dispatchService,
        AidFlowDbContext context,
        IConfiguration configuration)
    {
        _dispatchService = dispatchService;
        _context = context;
        _configuration = configuration;
    }

    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken cancellationToken)
    {
        var inv = await _context.VwAvailableInventoryByWarehouses
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return Ok(new
        {
            status = "ok",
            hotlineNumber = _configuration["Emergency:HotlineNumber"] ?? "112",
            totalWarehouses = await _context.Warehouses.CountAsync(w => w.IsActive, cancellationToken),
            totalAvailableUnits = inv.Sum(x => x.TotalAvailable ?? 0),
            totalSafetyReserveUnits = inv.Sum(x => x.TotalSafetyReserve ?? 0),
            totalRequests = await _context.ReliefRequests.CountAsync(cancellationToken),
            serverTimeUtc = DateTime.UtcNow
        });
    }

    [HttpGet("warehouses")]
    public async Task<IActionResult> Warehouses(decimal? lat, decimal? lng, CancellationToken cancellationToken)
    {
        var list = await _dispatchService.GetNearbyWarehousesAsync(lat, lng, cancellationToken);
        return Ok(list);
    }

    [HttpGet("resolve-location")]
    public async Task<IActionResult> ResolveLocation(decimal? lat, decimal? lng, CancellationToken cancellationToken)
    {
        var resolved = await _dispatchService.ResolveLocationAsync(lat, lng, cancellationToken);
        return Ok(resolved);
    }

    [HttpPost("sos")]
    public async Task<IActionResult> TriggerSos([FromBody] EmergencyTriggerRequest request, CancellationToken cancellationToken)
    {
        var normalized = request with { Channel = "APP_SOS" };
        var result = await _dispatchService.TriggerEmergencyAsync(
            normalized,
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);
        return Ok(result);
    }

    [HttpPost("hotline")]
    public async Task<IActionResult> TriggerHotline([FromBody] EmergencyTriggerRequest request, CancellationToken cancellationToken)
    {
        var channel = string.Equals(request.Channel, "HOTLINE_SMS", StringComparison.OrdinalIgnoreCase)
            ? "HOTLINE_SMS"
            : "HOTLINE_CALL";
        var normalized = request with { Channel = channel };
        var result = await _dispatchService.TriggerEmergencyAsync(
            normalized,
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);
        return Ok(result);
    }

    [HttpGet("requests")]
    public async Task<IActionResult> Requests(int take = 20, CancellationToken cancellationToken = default)
    {
        var list = await _dispatchService.GetRecentRequestsAsync(take, cancellationToken);
        return Ok(list);
    }

    [HttpGet("requests/{id:int}")]
    public async Task<IActionResult> RequestDetail(int id, CancellationToken cancellationToken)
    {
        var detail = await _dispatchService.GetRequestDispatchDetailAsync(id, cancellationToken);
        return detail is null ? NotFound() : Ok(detail);
    }
}
