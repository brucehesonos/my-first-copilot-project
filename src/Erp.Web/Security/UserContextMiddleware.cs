using Erp.Domain.Security;
using Erp.Infrastructure.Identity;
using Erp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using System.Data.Common;

namespace Erp.Web.Security;

/// <summary>
/// Runs on every authenticated request: rejects deactivated users (AC-9), loads their permissions
/// (so role changes apply immediately) and confines users who must change their password.
/// </summary>
public class UserContextMiddleware(RequestDelegate next)
{
    private static readonly TimeSpan StaleLimit = TimeSpan.FromMinutes(10);
    private static readonly HashSet<string> AllowedWhileForced = ["Account.ChangePassword", "Account.Logout", "Account.AccessDenied", "Home.Error", "Home.StatusPage"];

    public async Task InvokeAsync(HttpContext context, UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn,
        ErpDbContext db, IUserContext userContext, IMemoryCache cache, ILogger<UserContextMiddleware> logger)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var userId = users.GetUserId(context.User);
            UserSnapshot? snapshot;
            try
            {
                snapshot = await LoadSnapshotAsync(db, userId, context.RequestAborted);
                if (snapshot is not null)
                    cache.Set(CacheKey(userId), snapshot, StaleLimit);
            }
            catch (Exception ex) when (ex is DbException or TimeoutException
                or InvalidOperationException { InnerException: DbException } && !context.RequestAborted.IsCancellationRequested)
            {
                // The database is slow or unavailable: keep serving with the last known user state rather than failing every page.
                if (!cache.TryGetValue(CacheKey(userId), out snapshot) || snapshot is null)
                {
                    logger.LogError(ex, "User lookup failed for user id {UserId} and no cached state is available.", userId);
                    context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                    context.Response.Headers.RetryAfter = "5";
                    context.Response.ContentType = "text/html; charset=utf-8";
                    await context.Response.WriteAsync("<!doctype html><title>Temporarily unavailable</title>" +
                        "<h1>Temporarily unavailable</h1><p>The system is busy. Please wait a few seconds and <a href=\"" +
                        System.Net.WebUtility.HtmlEncode(context.Request.Path + context.Request.QueryString) + "\">try again</a>.</p>");
                    return;
                }
                logger.LogWarning(ex, "User lookup failed for user id {UserId}; using cached state.", userId);
            }

            if (snapshot is null)
            {
                logger.LogWarning("Session rejected for user id {UserId}: account missing or deactivated.", userId);
                cache.Remove(CacheKey(userId));
                await signIn.SignOutAsync();
                context.Response.Redirect("/Account/Login?expired=1");
                return;
            }

            userContext.Load(snapshot.DisplayName, snapshot.MustChangePassword, snapshot.Permissions, snapshot.Roles);

            if (snapshot.MustChangePassword && context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>() is { } action
                && !AllowedWhileForced.Contains($"{action.ControllerName}.{action.ActionName}"))
            {
                var returnUrl = context.Request.Method == HttpMethods.Get ? context.Request.Path + context.Request.QueryString : "";
                context.Response.Redirect("/Account/ChangePassword" + (returnUrl.Length > 1 ? "?returnUrl=" + Uri.EscapeDataString(returnUrl) : ""));
                return;
            }
        }
        await next(context);
    }

    private static string CacheKey(string? userId) => "userctx:" + userId;

    private static async Task<UserSnapshot?> LoadSnapshotAsync(ErpDbContext db, string? userId, CancellationToken ct)
    {
        var user = int.TryParse(userId, out var id) ? await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct) : null;
        if (user is null || !user.IsActive) return null;

        var permissions = await (
            from ur in db.UserRoles.Where(x => x.UserId == user.Id)
            join rc in db.RoleClaims.Where(c => c.ClaimType == Permissions.ClaimType) on ur.RoleId equals rc.RoleId
            select rc.ClaimValue).Distinct().ToListAsync(ct);
        var roleNames = await (from ur in db.UserRoles.Where(x => x.UserId == user.Id) join r in db.Roles on ur.RoleId equals r.Id select r.Name).ToListAsync(ct);
        return new UserSnapshot(string.IsNullOrWhiteSpace(user.FullName) ? user.UserName! : user.FullName, user.MustChangePassword,
            permissions.OfType<string>().ToArray(), roleNames.OfType<string>().ToArray());
    }

    private sealed record UserSnapshot(string DisplayName, bool MustChangePassword, string[] Permissions, string[] Roles);
}

/// <summary>Customises Identity messages to the exact texts from the UI design.</summary>
public class AppIdentityErrorDescriber : IdentityErrorDescriber
{
    public override IdentityError PasswordTooShort(int length) => new() { Code = nameof(PasswordTooShort), Description = $"Password must be at least {length} characters." };
    public override IdentityError PasswordRequiresUpper() => new() { Code = nameof(PasswordRequiresUpper), Description = "Password must contain an uppercase letter." };
    public override IdentityError PasswordRequiresLower() => new() { Code = nameof(PasswordRequiresLower), Description = "Password must contain a lowercase letter." };
    public override IdentityError PasswordRequiresDigit() => new() { Code = nameof(PasswordRequiresDigit), Description = "Password must contain a digit." };
    public override IdentityError PasswordMismatch() => new() { Code = nameof(PasswordMismatch), Description = "Current password is incorrect." };
    public override IdentityError DuplicateUserName(string userName) => new() { Code = nameof(DuplicateUserName), Description = "This username is already taken." };
    public override IdentityError DuplicateEmail(string email) => new() { Code = nameof(DuplicateEmail), Description = "This email is already in use." };
    public override IdentityError InvalidUserName(string? userName) => new() { Code = nameof(InvalidUserName), Description = "Username may contain letters, digits, '.', '_' and '-' only." };
    public override IdentityError InvalidEmail(string? email) => new() { Code = nameof(InvalidEmail), Description = "Enter a valid email address." };
}

