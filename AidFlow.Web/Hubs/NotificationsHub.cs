using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace AidFlow.Web.Hubs;

[Authorize]
public class NotificationsHub : Hub
{
}
