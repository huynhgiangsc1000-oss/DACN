using System.Security.Claims;

namespace AidFlow.Web.Helpers;

public static class ClaimsPrincipalExtensions
{
    public static int GetUserId(this ClaimsPrincipal user)
    {
        var value = user.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(value, out var userId) ? userId : 0;
    }

    public static bool IsOnlyRequester(this ClaimsPrincipal user)
    {
        return user.IsInRole("REQUESTER")
            && !user.IsInRole("ADMIN")
            && !user.IsInRole("VERIFIER")
            && !user.IsInRole("COORDINATOR")
            && !user.IsInRole("WAREHOUSE")
            && !user.IsInRole("DELIVERY");
    }
}
