using System.Security.Claims;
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
public class RolesController(RoleManager<ApplicationRole> roles, ErpDbContext db, ILogger<RolesController> logger) : Controller
{
    public async Task<IActionResult> Index()
    {
        var all = await roles.Roles.AsNoTracking().OrderByDescending(r => r.IsSystem).ThenBy(r => r.Name).ToListAsync();
        var counts = await db.UserRoles.GroupBy(x => x.RoleId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
        var claims = (await db.RoleClaims.Where(c => c.ClaimType == Permissions.ClaimType).ToListAsync())
            .GroupBy(c => c.RoleId).ToDictionary(g => g.Key, g => g.Select(c => c.ClaimValue!).ToList());

        return View(all.Select(r => new RoleListItem
        {
            Id = r.Id, Name = r.Name!, Description = r.Description, IsSystem = r.IsSystem,
            UserCount = counts.GetValueOrDefault(r.Id),
            Permissions = Permissions.All.Where(p => claims.GetValueOrDefault(r.Id)?.Contains(p) == true).ToList(),
        }).ToList());
    }

    public IActionResult Create() => View("Form", new RoleFormViewModel());

    [HttpPost]
    public async Task<IActionResult> Create(RoleFormViewModel model)
    {
        model.Name = model.Name?.Trim() ?? string.Empty;
        if (ModelState.IsValid && await roles.RoleExistsAsync(model.Name))
            ModelState.AddModelError(nameof(model.Name), "A role with this name already exists.");
        if (!ModelState.IsValid) return View("Form", model);

        var role = new ApplicationRole(model.Name) { Description = model.Description?.Trim() };
        var result = await roles.CreateAsync(role);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) ModelState.AddModelError(nameof(model.Name), e.Description);
            return View("Form", model);
        }
        await SetPermissionsAsync(role, model.Permissions);
        logger.LogInformation("Role '{Role}' created by '{Actor}'.", role.Name, User.Identity?.Name);
        TempData["Success"] = $"Role '{role.Name}' created.";
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Edit(int id)
    {
        var role = await roles.FindByIdAsync(id.ToString());
        if (role is null) return NotFound();
        return View("Form", await ToFormAsync(role));
    }

    [HttpPost]
    public async Task<IActionResult> Edit(int id, RoleFormViewModel model)
    {
        var role = await roles.FindByIdAsync(id.ToString());
        if (role is null) return NotFound();
        if (role.IsSystem)
        {
            TempData["Error"] = "System roles cannot be modified.";
            return RedirectToAction(nameof(Index));
        }

        model.Id = id;
        model.Name = role.Name!;
        ModelState.Remove(nameof(model.Name));
        if (!ModelState.IsValid) return View("Form", model);

        role.Description = model.Description?.Trim();
        await roles.UpdateAsync(role);
        await SetPermissionsAsync(role, model.Permissions);
        logger.LogInformation("Role '{Role}' updated by '{Actor}'.", role.Name, User.Identity?.Name);
        TempData["Success"] = $"Role '{role.Name}' updated.";
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Delete(int id)
    {
        var role = await roles.FindByIdAsync(id.ToString());
        return role is null ? NotFound() : View(role);
    }

    [HttpPost, ActionName("Delete")]
    public async Task<IActionResult> DeleteConfirmed(int id)
    {
        var role = await roles.FindByIdAsync(id.ToString());
        if (role is null) return NotFound();

        var inUse = await db.UserRoles.CountAsync(x => x.RoleId == id);
        if (role.IsSystem) TempData["Error"] = "System roles cannot be deleted.";
        else if (inUse > 0) TempData["Error"] = $"Role '{role.Name}' cannot be deleted because it is assigned to {inUse} user(s).";
        else
        {
            await roles.DeleteAsync(role);
            logger.LogWarning("Role '{Role}' deleted by '{Actor}'.", role.Name, User.Identity?.Name);
            TempData["Success"] = $"Role '{role.Name}' deleted.";
        }
        return RedirectToAction(nameof(Index));
    }

    private async Task<RoleFormViewModel> ToFormAsync(ApplicationRole role) => new()
    {
        Id = role.Id, Name = role.Name!, Description = role.Description, IsSystem = role.IsSystem,
        Permissions = (await roles.GetClaimsAsync(role)).Where(c => c.Type == Permissions.ClaimType).Select(c => c.Value).ToList(),
    };

    private async Task SetPermissionsAsync(ApplicationRole role, IEnumerable<string> requested)
    {
        var wanted = Permissions.Normalize(requested);
        var existing = (await roles.GetClaimsAsync(role)).Where(c => c.Type == Permissions.ClaimType).ToList();
        foreach (var c in existing.Where(c => !wanted.Contains(c.Value))) await roles.RemoveClaimAsync(role, c);
        foreach (var p in wanted.Where(p => existing.All(c => c.Value != p))) await roles.AddClaimAsync(role, new Claim(Permissions.ClaimType, p));
    }
}
