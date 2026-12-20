using AidFlow.Web.Data;
using AidFlow.Web.Models.Entities;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Services.Implementations;

public class AuthService : IAuthService
{
    private readonly AidFlowDbContext _context;
    private readonly IPasswordHasher<User> _passwordHasher;
    private readonly IHostEnvironment _environment;

    public AuthService(
        AidFlowDbContext context,
        IPasswordHasher<User> passwordHasher,
        IHostEnvironment environment)
    {
        _context = context;
        _passwordHasher = passwordHasher;
        _environment = environment;
    }

    public async Task<AuthResult> ValidateCredentialsAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default)
    {
        var normalizedUsername = username.Trim();
        var user = await _context.Users
            .Include(u => u.UserRoles)
            .ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Username == normalizedUsername, cancellationToken);

        if (user is null)
        {
            return new AuthResult(false, "Tên đăng nhập hoặc mật khẩu không đúng.", null, Array.Empty<string>());
        }

        if (!user.IsActive)
        {
            return new AuthResult(false, "Tài khoản chưa được kích hoạt hoặc đã ngừng hoạt động.", null, Array.Empty<string>());
        }

        if (user.IsLocked)
        {
            var reason = string.IsNullOrWhiteSpace(user.LockedReason)
                ? "Tài khoản đã bị khóa."
                : $"Tài khoản đã bị khóa: {user.LockedReason}";
            return new AuthResult(false, reason, null, Array.Empty<string>());
        }

        var isPasswordValid = VerifyAndUpgradePassword(user, password);
        if (!isPasswordValid)
        {
            return new AuthResult(false, "Tên đăng nhập hoặc mật khẩu không đúng.", null, Array.Empty<string>());
        }

        if (_context.ChangeTracker.HasChanges())
        {
            await _context.SaveChangesAsync(cancellationToken);
        }

        var roles = user.UserRoles
            .Select(ur => ur.Role.RoleCode)
            .Distinct()
            .ToList();

        return new AuthResult(true, null, user, roles);
    }

    private bool VerifyAndUpgradePassword(User user, string password)
    {
        // Seed data in AidFlow_Schema.sql uses placeholder HASH_* values; upgrade on first dev login with "123456".
        if (user.PasswordHash.StartsWith("HASH_", StringComparison.Ordinal))
        {
            if (_environment.IsDevelopment() && password == "123456")
            {
                user.PasswordHash = _passwordHasher.HashPassword(user, password);
                user.UpdatedAt = DateTime.UtcNow;
                return true;
            }

            return false;
        }

        PasswordVerificationResult verifyResult;
        try
        {
            verifyResult = _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);
        }
        catch (FormatException)
        {
            return false;
        }

        if (verifyResult == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = _passwordHasher.HashPassword(user, password);
            user.UpdatedAt = DateTime.UtcNow;
            return true;
        }

        return verifyResult == PasswordVerificationResult.Success;
    }
}
