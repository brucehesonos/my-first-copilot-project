using Erp.Domain.Security;
using Erp.Infrastructure.Identity;
using Erp.Infrastructure.Persistence;
using Erp.Web.Models.Identity;
using Erp.Web.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Erp.Web.Controllers;

[HasPermission(Permissions.SecurityManage)]
public class UsersController(UserManager<ApplicationUser> users, RoleManager<ApplicationRole> roles, ErpDbContext db,
    ILogger<UsersController> logger) : Controller
{
    private int PageSize => Paging.Size(Request);
    private const string LastAdminMessage = "The last active Administrator cannot be deactivated or lose the Administrator role.";

    public async Task<IActionResult> Index(string? search, int page = 1)
    {
        var query = users.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(u => u.UserName!.Contains(search) || u.FullName.Contains(search) || u.Email!.Contains(search));

        var total = await query.CountAsync();
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);
        var pageUsers = await query.OrderBy(u => u.UserName).Skip((page - 1) * PageSize).Take(PageSize).ToListAsync();

        var ids = pageUsers.Select(u => u.Id).ToList();
        var roleMap = (await (from ur in db.UserRoles.Where(x => ids.Contains(x.UserId))
                              join r in db.Roles on ur.RoleId equals r.Id
                              select new { ur.UserId, r.Name }).ToListAsync())
            .GroupBy(x => x.UserId).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.Name!).OrderBy(n => n).ToList());

        return View(new UsersIndexViewModel
        {
            Search = search, Page = page, TotalPages = totalPages,
            Users = pageUsers.Select(u => new UserListItem
            {
                Id = u.Id, UserName = u.UserName!, FullName = u.FullName, Email = u.Email,
                Roles = roleMap.GetValueOrDefault(u.Id) ?? [], IsActive = u.IsActive, LockoutEnd = u.LockoutEnd,
                MustChangePassword = u.MustChangePassword, LastSignInAt = u.LastSignInAt,
            }).ToList(),
        });
    }

    public async Task<IActionResult> Create() => View("Form", await NewFormAsync());

    [HttpPost]
    public async Task<IActionResult> Create(UserFormViewModel model)
    {
        model.UserName = model.UserName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(model.Password)) ModelState.AddModelError(nameof(model.Password), "Initial password is required.");
        if (string.IsNullOrEmpty(model.ConfirmPassword) && !string.IsNullOrEmpty(model.Password))
            ModelState.AddModelError(nameof(model.ConfirmPassword), "The passwords do not match.");
        if (model.SelectedRoleIds.Count == 0) ModelState.AddModelError(nameof(model.SelectedRoleIds), "Select at least one role.");

        if (ModelState.IsValid)
        {
            var selectedRoles = await roles.Roles.Where(r => model.SelectedRoleIds.Contains(r.Id)).Select(r => r.Name!).ToListAsync();
            var user = new ApplicationUser
            {
                UserName = model.UserName, Email = model.Email.Trim(), FullName = model.FullName.Trim(),
                IsActive = true, MustChangePassword = true, CreatedBy = User.Identity?.Name,
            };
            var result = await users.CreateAsync(user, model.Password!);
            if (result.Succeeded)
            {
                await users.AddToRolesAsync(user, selectedRoles);
                logger.LogInformation("User '{UserName}' created by '{Actor}' with roles {Roles}.", user.UserName, User.Identity?.Name, selectedRoles);
                TempData["Success"] = $"User '{user.UserName}' created. They must change the initial password at first sign-in.";
                return RedirectToAction(nameof(Index));
            }
            AddErrors(result);
        }
        await FillRolesAsync(model);
        return View("Form", model);
    }

    public async Task<IActionResult> Edit(int id)
    {
        var user = await users.FindByIdAsync(id.ToString());
        if (user is null) return NotFound();
        var model = await NewFormAsync();
        model.Id = user.Id;
        model.UserName = user.UserName!;
        model.FullName = user.FullName;
        model.Email = user.Email ?? string.Empty;
        model.IsActive = user.IsActive;
        model.ConcurrencyStamp = user.ConcurrencyStamp;
        model.SelectedRoleIds = await db.UserRoles.Where(x => x.UserId == id).Select(x => x.RoleId).ToListAsync();
        await DescribeAsync(model, user);
        return View("Form", model);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(int id, UserFormViewModel model)
    {
        var user = await users.FindByIdAsync(id.ToString());
        if (user is null) return NotFound();
        model.Id = id;
        model.UserName = user.UserName!;
        ModelState.Remove(nameof(model.UserName));
        if (model.SelectedRoleIds.Count == 0) ModelState.AddModelError(nameof(model.SelectedRoleIds), "Select at least one role.");

        if (ModelState.IsValid)
        {
            if (user.ConcurrencyStamp != model.ConcurrencyStamp)
                ModelState.AddModelError(string.Empty, "This user was changed by someone else. Reload and try again.");
            else if (await WouldRemoveLastAdminAsync(user, model.IsActive, model.SelectedRoleIds))
                ModelState.AddModelError(string.Empty, LastAdminMessage);
            else
            {
                user.FullName = model.FullName.Trim();
                user.Email = model.Email.Trim();
                user.IsActive = model.IsActive;
                user.UpdatedAt = DateTime.UtcNow;
                user.UpdatedBy = User.Identity?.Name;
                var result = await users.UpdateAsync(user);
                if (result.Succeeded)
                {
                    var wanted = await roles.Roles.Where(r => model.SelectedRoleIds.Contains(r.Id)).Select(r => r.Name!).ToListAsync();
                    var current = await users.GetRolesAsync(user);
                    await users.RemoveFromRolesAsync(user, current.Except(wanted));
                    await users.AddToRolesAsync(user, wanted.Except(current));
                    if (!user.IsActive) await users.UpdateSecurityStampAsync(user);
                    logger.LogInformation("User '{UserName}' updated by '{Actor}': active={Active}, roles={Roles}.", user.UserName, User.Identity?.Name, user.IsActive, wanted);
                    TempData["Success"] = $"User '{user.UserName}' updated.";
                    return RedirectToAction(nameof(Index));
                }
                AddErrors(result);
            }
        }
        await FillRolesAsync(model);
        await DescribeAsync(model, user);
        return View("Form", model);
    }

    public async Task<IActionResult> ResetPassword(int id)
    {
        var user = await users.FindByIdAsync(id.ToString());
        return user is null ? NotFound() : View(new ResetPasswordViewModel { Id = id, UserName = user.UserName!, FullName = user.FullName });
    }

    [HttpPost]
    public async Task<IActionResult> ResetPassword(int id, ResetPasswordViewModel model)
    {
        var user = await users.FindByIdAsync(id.ToString());
        if (user is null) return NotFound();
        model.Id = id;
        model.UserName = user.UserName!;
        model.FullName = user.FullName;

        if (ModelState.IsValid)
        {
            var result = await users.ResetPasswordAsync(user, await users.GeneratePasswordResetTokenAsync(user), model.NewPassword);
            if (result.Succeeded)
            {
                user.MustChangePassword = true;
                user.UpdatedAt = DateTime.UtcNow;
                user.UpdatedBy = User.Identity?.Name;
                await users.UpdateAsync(user);
                await users.SetLockoutEndDateAsync(user, null);
                await users.ResetAccessFailedCountAsync(user);
                logger.LogWarning("Password for '{UserName}' reset by '{Actor}'.", user.UserName, User.Identity?.Name);
                TempData["Success"] = $"Password for '{user.UserName}' has been reset. They must change it at next sign-in.";
                return RedirectToAction(nameof(Index));
            }
            foreach (var e in result.Errors) ModelState.AddModelError(nameof(model.NewPassword), e.Description);
        }
        return View(model);
    }

    [HttpPost]
    public async Task<IActionResult> Unlock(int id)
    {
        var user = await users.FindByIdAsync(id.ToString());
        if (user is null) return NotFound();
        await users.SetLockoutEndDateAsync(user, null);
        await users.ResetAccessFailedCountAsync(user);
        logger.LogWarning("User '{UserName}' unlocked by '{Actor}'.", user.UserName, User.Identity?.Name);
        TempData["Success"] = $"{user.UserName} has been unlocked.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<bool> WouldRemoveLastAdminAsync(ApplicationUser user, bool willBeActive, List<int> selectedRoleIds)
    {
        var admin = await roles.FindByNameAsync(Permissions.AdministratorRole);
        if (admin is null) return false;
        var isActiveAdmin = user.IsActive && await users.IsInRoleAsync(user, admin.Name!);
        if (!isActiveAdmin || (willBeActive && selectedRoleIds.Contains(admin.Id))) return false;
        return await ActiveAdminCountAsync() <= 1;
    }

    private async Task<int> ActiveAdminCountAsync() =>
        (await users.GetUsersInRoleAsync(Permissions.AdministratorRole)).Count(u => u.IsActive);

    private async Task<UserFormViewModel> NewFormAsync()
    {
        var model = new UserFormViewModel();
        await FillRolesAsync(model);
        return model;
    }

    private async Task FillRolesAsync(UserFormViewModel model)
    {
        model.Roles = await roles.Roles.AsNoTracking().OrderBy(r => r.Name)
            .Select(r => new RoleOption { Id = r.Id, Name = r.Name!, Description = r.Description }).ToListAsync();
        model.AdministratorRoleId = model.Roles.FirstOrDefault(r => r.Name == Permissions.AdministratorRole)?.Id ?? 0;
    }

    private async Task DescribeAsync(UserFormViewModel model, ApplicationUser user)
    {
        model.IsLocked = user.LockoutEnd > DateTimeOffset.UtcNow;
        model.MustChangePassword = user.MustChangePassword;
        model.IsLastActiveAdmin = user.IsActive && await users.IsInRoleAsync(user, Permissions.AdministratorRole)
            && await ActiveAdminCountAsync() <= 1;
        model.AuditLine = $"Created {user.CreatedAt:yyyy-MM-dd HH:mm} by {user.CreatedBy ?? "system"}"
            + (user.UpdatedAt is { } at ? $", updated {at:yyyy-MM-dd HH:mm} by {user.UpdatedBy ?? "system"}" : "") + ".";
    }

    private void AddErrors(IdentityResult result)
    {
        foreach (var e in result.Errors)
        {
            var field = e.Code switch
            {
                nameof(IdentityErrorDescriber.DuplicateUserName) or nameof(IdentityErrorDescriber.InvalidUserName) => nameof(UserFormViewModel.UserName),
                nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.InvalidEmail) => nameof(UserFormViewModel.Email),
                var c when c.StartsWith("Password") => nameof(UserFormViewModel.Password),
                _ => string.Empty,
            };
            ModelState.AddModelError(field, e.Description);
        }
    }
}
