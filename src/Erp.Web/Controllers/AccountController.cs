using Erp.Infrastructure.Identity;
using Erp.Web.Models.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Web.Controllers;

public class AccountController(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn,
    ILogger<AccountController> logger) : Controller
{
    private const string InvalidLogin = "Invalid username or password.";

    [AllowAnonymous]
    public IActionResult Login(string? returnUrl, bool expired = false)
    {
        if (User.Identity?.IsAuthenticated == true) return LocalRedirect(SafeUrl(returnUrl));
        if (expired) TempData["Error"] = "Your session has ended. Please sign in again.";
        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [AllowAnonymous, HttpPost]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        var password = model.Password;
        model.Password = string.Empty;
        if (!ModelState.IsValid) return Fail(model);

        var user = await users.FindByNameAsync(model.UserName.Trim());
        if (user is null || !user.IsActive)
        {
            logger.LogWarning("Sign-in failed for '{UserName}': unknown or inactive user.", model.UserName);
            return Fail(model, InvalidLogin);
        }

        var result = await signIn.PasswordSignInAsync(user, password, model.RememberMe, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            logger.LogWarning("Sign-in refused for '{UserName}': account is locked out.", user.UserName);
            return Fail(model, "This account is locked because of too many failed sign-in attempts. Try again in 15 minutes or contact an administrator.");
        }
        if (!result.Succeeded)
        {
            logger.LogWarning("Sign-in failed for '{UserName}': wrong password.", user.UserName);
            return Fail(model, InvalidLogin);
        }

        user.LastSignInAt = DateTime.UtcNow;
        await users.UpdateAsync(user);
        logger.LogInformation("User '{UserName}' signed in.", user.UserName);

        var returnUrl = SafeUrl(model.ReturnUrl);
        if (user.MustChangePassword)
            return RedirectToAction(nameof(ChangePassword), new { returnUrl = returnUrl == "/" ? null : returnUrl });
        return LocalRedirect(returnUrl);
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        logger.LogInformation("User '{UserName}' signed out.", User.Identity?.Name);
        await signIn.SignOutAsync();
        TempData["Success"] = "You have been signed out.";
        return RedirectToAction(nameof(Login));
    }

    public async Task<IActionResult> ChangePassword(string? returnUrl)
    {
        var user = await users.GetUserAsync(User);
        return View(new ChangePasswordViewModel { ReturnUrl = returnUrl, Forced = user?.MustChangePassword == true });
    }

    [HttpPost]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return RedirectToAction(nameof(Login));
        model.Forced = user.MustChangePassword;

        if (ModelState.IsValid && model.CurrentPassword == model.NewPassword)
            ModelState.AddModelError(nameof(model.NewPassword), "New password must be different from the current password.");
        if (!ModelState.IsValid) return View(model);

        var result = await users.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors)
                ModelState.AddModelError(e.Code == nameof(IdentityErrorDescriber.PasswordMismatch) ? nameof(model.CurrentPassword) : nameof(model.NewPassword), e.Description);
            logger.LogWarning("Password change failed for '{UserName}'.", user.UserName);
            return View(model);
        }

        user.MustChangePassword = false;
        user.UpdatedAt = DateTime.UtcNow;
        user.UpdatedBy = user.UserName;
        await users.UpdateAsync(user);
        await signIn.RefreshSignInAsync(user);
        logger.LogInformation("User '{UserName}' changed their password.", user.UserName);
        TempData["Success"] = "Your password has been changed.";
        return LocalRedirect(SafeUrl(model.ReturnUrl));
    }

    [AllowAnonymous]
    public IActionResult AccessDenied()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return View();
    }

    private IActionResult Fail(LoginViewModel model, string? error = null)
    {
        if (error is not null) ModelState.AddModelError(string.Empty, error);
        return View(model);
    }

    private string SafeUrl(string? returnUrl) => !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : "/";
}
