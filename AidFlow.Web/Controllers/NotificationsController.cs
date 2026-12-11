using AidFlow.Web.Data;
using AidFlow.Web.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Controllers;

[Authorize]
public class NotificationsController : Controller
{
    private readonly AidFlowDbContext _context;

    public NotificationsController(AidFlowDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        var notifications = await _context.Notifications
            .AsNoTracking()
            .Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt)
            .Take(100)
            .ToListAsync(cancellationToken);
        return View(notifications);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkRead(long id, CancellationToken cancellationToken)
    {
        var notification = await _context.Notifications
            .SingleOrDefaultAsync(n => n.NotificationId == id && n.UserId == User.GetUserId(), cancellationToken);
        if (notification is null)
        {
            return NotFound();
        }

        notification.IsRead = true;
        await _context.SaveChangesAsync(cancellationToken);
        return RedirectToAction(nameof(Index));
    }
}
