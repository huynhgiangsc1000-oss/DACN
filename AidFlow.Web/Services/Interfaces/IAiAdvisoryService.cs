namespace AidFlow.Web.Services.Interfaces;

public interface IAiAdvisoryService
{
    Task<string> GetAdviceAsync(string advisoryType, string requestContext, CancellationToken cancellationToken);
}
