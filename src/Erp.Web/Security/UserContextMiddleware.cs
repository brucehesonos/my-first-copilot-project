using Erp.Domain.Security;
using Erp.Infrastructure.Identity;
using Erp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.EntityFrameworkCore;

namespace Erp.Web.Security;

/// <summary>
/// Runs on every authenticated request: rejects deactivated users (AC-9), loads their permissions
/// (so role changes apply immediately) and confines users who must change their password.
/// </summary>
public class UserContextMiddleware(RequestDelegate next)
{
    private static readonly HashSet<string> AllowedWhileForced = ["Account.ChangePassword", "Account.Logout", "Account.AccessDenied", "Home.Error", "Home.StatusPage"];

    public async Task InvokeAsync(HttpContext context, UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn,
        ErpDbContext db, IUserContext userContext, ILogger<UserContextMiddleware> logger)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var userId = users.GetUserId(context.User);
            var user = int.TryParse(userId, out var id) ? await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id) : null;
            if (user is null || !user.IsActive)
            {
                logger.LogWarning("Session rejected for user id {UserId}: account missing or deactivated.", userId);
                await signIn.SignOutAsync();
                context.Response.Redirect("/Account/Login?expired=1");
                return;
            }

            var permissions = await (
                from ur in db.UserRoles.Where(x => x.UserId == user.Id)
                join rc in db.RoleClaims.Where(c => c.ClaimType == Permissions.ClaimType) on ur.RoleId equals rc.RoleId
                select rc.ClaimValue).Distinct().ToListAsync();
            userContext.Load(string.IsNullOrWhiteSpace(user.FullName) ? user.UserName! : user.FullName, user.MustChangePassword,
                permissions.OfType<string>());

            if (user.MustChangePassword && context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>() is { } action
                && !AllowedWhileForced.Contains($"{action.ControllerName}.{action.ActionName}"))
            {
                var returnUrl = context.Request.Method == HttpMethods.Get ? context.Request.Path + context.Request.QueryString : "";
                context.Response.Redirect("/Account/ChangePassword" + (returnUrl.Length > 1 ? "?returnUrl=" + Uri.EscapeDataString(returnUrl) : ""));
                return;
            }
        }
        await next(context);
    }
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
