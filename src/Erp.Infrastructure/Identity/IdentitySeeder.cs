using System.Security.Claims;
using Erp.Domain.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace Erp.Infrastructure.Identity;

public static class IdentitySeeder
{
    public const string AdminUserName = "admin";
    private const string SeedClaimType = "erp-seed";
    private const string PurchasingMarker = "purchasing-v1";

    private static readonly (string Name, string Description, string[] Permissions)[] Roles =
    [
        (Permissions.AdministratorRole, "Full access, including user and role management.", [.. Permissions.All]),
        ("Purchasing", "Purchasing staff.", [Permissions.MasterDataView, Permissions.InventoryView, Permissions.PurchasingView, Permissions.PurchasingManage, Permissions.PurchasingApprove]),
        ("Sales", "Sales staff.", [Permissions.MasterDataView, Permissions.InventoryView, Permissions.SalesView, Permissions.SalesManage, Permissions.PurchasingView]),
        ("Warehouse", "Warehouse staff.", [Permissions.MasterDataView, Permissions.InventoryView, Permissions.InventoryManage, Permissions.InventoryViewCost, Permissions.PurchasingView]),
        ("Finance", "Finance staff.", [Permissions.MasterDataView, Permissions.FinanceView, Permissions.FinanceManage, Permissions.InventoryView, Permissions.InventoryViewCost, Permissions.PurchasingView, Permissions.PurchasingApprove, Permissions.PayablesView, Permissions.PayablesManage, Permissions.PayablesPay]),
        ("Viewer", "Read-only access to master data and stock.", [Permissions.MasterDataView, Permissions.InventoryView, Permissions.PurchasingView]),
    ];

    /// <summary>Idempotent: creates missing roles and the initial admin; keeps the Administrator role complete.</summary>
    public static async Task SeedAsync(UserManager<ApplicationUser> users, RoleManager<ApplicationRole> roles,
        string? adminPassword, ILogger logger)
    {
        foreach (var (name, description, permissions) in Roles)
        {
            var isAdmin = name == Permissions.AdministratorRole;
            var role = await roles.FindByNameAsync(name);
            if (role is null)
            {
                role = new ApplicationRole(name) { Description = description, IsSystem = isAdmin };
                Check(await roles.CreateAsync(role), $"role {name}");
                foreach (var p in permissions)
                    await roles.AddClaimAsync(role, new Claim(Permissions.ClaimType, p));
                await roles.AddClaimAsync(role, new Claim(SeedClaimType, PurchasingMarker));
            }
            else if (isAdmin)
            {
                var existing = (await roles.GetClaimsAsync(role)).Where(c => c.Type == Permissions.ClaimType).Select(c => c.Value).ToHashSet();
                foreach (var p in permissions.Where(p => !existing.Contains(p)))
                    await roles.AddClaimAsync(role, new Claim(Permissions.ClaimType, p));
            }
            else
            {
                // One-time sync of purchase-to-pay permissions into roles created before this module existed.
                var all = await roles.GetClaimsAsync(role);
                if (!all.Any(c => c.Type == SeedClaimType && c.Value == PurchasingMarker))
                {
                    var existing = all.Where(c => c.Type == Permissions.ClaimType).Select(c => c.Value).ToHashSet();
                    foreach (var p in permissions.Where(p => !existing.Contains(p) && (p.StartsWith("Purchasing.") || p.StartsWith("Payables."))))
                        await roles.AddClaimAsync(role, new Claim(Permissions.ClaimType, p));
                    await roles.AddClaimAsync(role, new Claim(SeedClaimType, PurchasingMarker));
                }
            }
        }

        if (await users.FindByNameAsync(AdminUserName) is not null) return;
        if (string.IsNullOrWhiteSpace(adminPassword))
        {
            logger.LogWarning("Seed:AdminPassword is not configured; the admin user was not created.");
            return;
        }

        var admin = new ApplicationUser
        {
            UserName = AdminUserName, Email = "admin@erp.local", FullName = "Administrator",
            MustChangePassword = true, CreatedBy = "system",
        };
        Check(await users.CreateAsync(admin, adminPassword), "admin user");
        Check(await users.AddToRoleAsync(admin, Permissions.AdministratorRole), "admin role assignment");
        logger.LogInformation("Seeded initial administrator '{UserName}' (must change password at first sign-in).", AdminUserName);
    }

    private static void Check(IdentityResult result, string what)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException($"Seeding {what} failed: {string.Join("; ", result.Errors.Select(e => e.Description))}");
    }
}

