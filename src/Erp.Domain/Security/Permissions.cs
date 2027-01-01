namespace Erp.Domain.Security;

public static class Permissions
{
    public const string ClaimType = "permission";
    public const string AdministratorRole = "Administrator";

    public const string MasterDataView = "MasterData.View";
    public const string MasterDataManage = "MasterData.Manage";
    public const string PurchasingView = "Purchasing.View";
    public const string PurchasingManage = "Purchasing.Manage";
    public const string PurchasingApprove = "Purchasing.Approve";
    public const string PayablesView = "Payables.View";
    public const string PayablesManage = "Payables.Manage";
    public const string PayablesPay = "Payables.Pay";
    public const string SalesView = "Sales.View";
    public const string SalesManage = "Sales.Manage";
    public const string SalesApprove = "Sales.Approve";
    public const string SalesViewCost = "Sales.ViewCost";
    public const string ReceivablesView = "Receivables.View";
    public const string ReceivablesManage = "Receivables.Manage";
    public const string ReceivablesCollect = "Receivables.Collect";
    public const string InventoryView = "Inventory.View";
    public const string InventoryManage = "Inventory.Manage";
    public const string InventoryViewCost = "Inventory.ViewCost";
    public const string FinanceView = "Finance.View";
    public const string FinanceManage = "Finance.Manage";
    public const string SecurityManage = "Security.Manage";

    /// <summary>Modules in display order; Security has no View permission.</summary>
    public static readonly IReadOnlyList<(string Module, string Label, bool HasView)> Modules =
    [
        ("MasterData", "Master Data", true),
        ("Purchasing", "Purchasing", true),
        ("Payables", "Payables", true),
        ("Sales", "Sales", true),
        ("Receivables", "Receivables", true),
        ("Inventory", "Inventory", true),
        ("Finance", "Finance", true),
        ("Security", "Security", false),
    ];

    public static readonly IReadOnlyList<string> All = Modules
        .SelectMany(m => m.HasView ? new[] { $"{m.Module}.View", $"{m.Module}.Manage" } : [$"{m.Module}.Manage"])
        .Append(InventoryViewCost)
        .Append(PurchasingApprove)
        .Append(PayablesPay)
        .Append(SalesApprove)
        .Append(SalesViewCost)
        .Append(ReceivablesCollect)
        .ToList();

    /// <summary>Drops unknown names and adds View for every Manage permission (Manage implies View).</summary>
    public static HashSet<string> Normalize(IEnumerable<string> permissions)
    {
        var set = permissions.Where(All.Contains).ToHashSet();
        foreach (var manage in set.Where(p => p.EndsWith(".Manage")).ToList())
        {
            var view = manage[..^".Manage".Length] + ".View";
            if (All.Contains(view)) set.Add(view);
        }
        // Approve implies Purchasing.View, Pay implies Payables.View.
        if (set.Contains(PurchasingApprove)) set.Add(PurchasingView);
        if (set.Contains(PayablesPay)) set.Add(PayablesView);
        if (set.Contains(SalesApprove) || set.Contains(SalesViewCost)) set.Add(SalesView);
        if (set.Contains(ReceivablesCollect)) set.Add(ReceivablesView);
        return set;
    }
}

