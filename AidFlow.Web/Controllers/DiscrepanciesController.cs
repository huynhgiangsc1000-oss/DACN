using AidFlow.Web.Data;
using AidFlow.Web.Helpers;
using AidFlow.Web.Models.ViewModels;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Controllers;

[Authorize(Roles = "COORDINATOR,WAREHOUSE,ADMIN")]
public class DiscrepanciesController : Controller
{
    private readonly AidFlowDbContext _context;
    private readonly IAuditLogService _auditLogService;

    public DiscrepanciesController(AidFlowDbContext context, IAuditLogService auditLogService)
    {
        _context = context;
        _auditLogService = auditLogService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var model = new ResolveDiscrepancyViewModel
        {
            Reports = await _context.DiscrepancyReports
                .AsNoTracking()
                .Include(r => r.DeliveryOrder)
                    .ThenInclude(d => d.Request)
                .Include(r => r.SupplyItem)
                .Include(r => r.ReportedByNavigation)
                .Include(r => r.ResolvedByNavigation)
                .OrderBy(r => r.ResolutionStatus)
                .ThenByDescending(r => r.CreatedAt)
                .ToListAsync(cancellationToken)
        };
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Resolve(ResolveDiscrepancyViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return await Index(cancellationToken);
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, cancellationToken);
        var report = await _context.DiscrepancyReports
            .FromSqlInterpolated($"SELECT * FROM dbo.DiscrepancyReports WITH (UPDLOCK, ROWLOCK) WHERE DiscrepancyId = {model.DiscrepancyId}")
            .SingleOrDefaultAsync(r => r.DiscrepancyId == model.DiscrepancyId, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }
        if (report.ResolutionStatus != "OPEN")
        {
            TempData["ErrorMessage"] = "Biên bản này đã được xử lý trước đó.";
            return RedirectToAction(nameof(Index));
        }

        var oldStatus = report.ResolutionStatus;
        report.ResolutionStatus = "RESOLVED";
        report.ResolvedBy = User.GetUserId();
        report.ResolvedAt = DateTime.UtcNow;
        report.Reason = $"{report.Reason}{Environment.NewLine}Kết quả xử lý: {model.ResolutionNote.Trim()}";
        if (report.Reason.Length > 500)
        {
            report.Reason = report.Reason[..500];
        }
        await _context.SaveChangesAsync(cancellationToken);
        await _auditLogService.LogAsync(
            User.GetUserId(), "RESOLVE_DISCREPANCY", "DiscrepancyReports", report.DiscrepancyId.ToString(),
            oldData: new { ResolutionStatus = oldStatus },
            newData: new { report.ResolutionStatus, report.ResolvedBy, report.ResolvedAt },
            reason: model.ResolutionNote.Trim(),
            ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        TempData["SuccessMessage"] = "Đã xử lý biên bản đối soát.";
        return RedirectToAction(nameof(Index));
    }
}
