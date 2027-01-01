using Erp.Domain.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Erp.Web.Security;

/// <summary>Per-request view of the signed-in user, loaded from the database by <see cref="UserContextMiddleware"/>.</summary>
public interface IUserContext
{
    bool IsLoaded { get; }
    string FullName { get; }
    bool MustChangePassword { get; }
    bool Has(string permission);
    bool HasAny(params string[] permissions);
    IReadOnlyCollection<string> Roles { get; }
    /// <summary>Amounts on purchasing/payables screens and reports are hidden from users without any money-related permission.</summary>
    bool CanSeePurchaseAmounts { get; }
    /// <summary>Selling prices, discounts, totals and credit limits are hidden from users with only Sales.View.</summary>
    bool CanSeeSalesAmounts { get; }
    /// <summary>Unit cost and margin on sales screens (Sales.ViewCost or Administrator).</summary>
    bool CanSeeSalesCost { get; }
    void Load(string fullName, bool mustChangePassword, IEnumerable<string> permissions, IEnumerable<string>? roles = null);
}

public class UserContext : IUserContext
{
    private HashSet<string> _permissions = [];
    public IReadOnlyCollection<string> Roles { get; private set; } = [];
    public bool CanSeePurchaseAmounts => HasAny(Permissions.PurchasingManage, Permissions.PurchasingApprove, Permissions.PayablesView, Permissions.PayablesManage, Permissions.PayablesPay, Permissions.InventoryViewCost);

    public bool CanSeeSalesAmounts => HasAny(Permissions.SalesManage, Permissions.SalesApprove, Permissions.ReceivablesView, Permissions.ReceivablesManage, Permissions.ReceivablesCollect) || Roles.Contains(Permissions.AdministratorRole);
    public bool CanSeeSalesCost => Has(Permissions.SalesViewCost) || Roles.Contains(Permissions.AdministratorRole);

    public bool IsLoaded { get; private set; }
    public string FullName { get; private set; } = string.Empty;
    public bool MustChangePassword { get; private set; }

    public bool Has(string permission) => !MustChangePassword && _permissions.Contains(permission);
    public bool HasAny(params string[] permissions) => permissions.Any(Has);

    public void Load(string fullName, bool mustChangePassword, IEnumerable<string> permissions, IEnumerable<string>? roles = null)
    {
        Roles = (roles ?? []).ToArray();
        FullName = fullName;
        MustChangePassword = mustChangePassword;
        _permissions = Permissions.Normalize(permissions);
        IsLoaded = true;
    }
}

public class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}

public class PermissionHandler(IUserContext userContext) : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated == true && userContext.Has(requirement.Permission))
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

/// <summary>Builds a policy on demand for each permission name, so [HasPermission("X")] needs no registration.</summary>
public class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (Permissions.All.Contains(policyName))
            return new AuthorizationPolicyBuilder().RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(policyName)).Build();
        return await base.GetPolicyAsync(policyName);
    }
}

public class HasPermissionAttribute : AuthorizeAttribute
{
    public HasPermissionAttribute(string permission) : base(permission) { }
}

