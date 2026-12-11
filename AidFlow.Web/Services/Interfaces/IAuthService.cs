using AidFlow.Web.Models.Entities;

namespace AidFlow.Web.Services.Interfaces;

public record AuthResult(bool Succeeded, string? ErrorMessage, User? User, IReadOnlyList<string> Roles);

public interface IAuthService
{
    Task<AuthResult> ValidateCredentialsAsync(string username, string password, CancellationToken cancellationToken = default);
}
