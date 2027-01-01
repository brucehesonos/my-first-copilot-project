using Erp.Domain.Security;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Sales;
using Erp.Web.Security;
using Erp.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Erp.Infrastructure.Purchasing;

namespace Erp.Web.Controllers;

/// <summary>Shared helpers for the sales and receivables controllers (selling amounts use CanSeeSalesAmounts).</summary>
public abstract class SalesBaseController(ErpDbContext db, IUserContext ctx, SalesPolicy policy) : PurchBaseController(db, ctx)
{
    protected SalesPolicy Policy => policy;
    protected new bool Amounts => Ctx.CanSeeSalesAmounts;
    protected bool IsAdmin => Ctx.Roles.Contains(Permissions.AdministratorRole);

    protected new ReportData Visible(ReportData d) => Amounts ? d : d.WithoutAmounts();

    protected new IActionResult ExportCsv(ReportData d)
    {
        d = Visible(d);
        return Csv.File(d.FileName, d.Headers, d.Rows);
    }

    protected SalesActor Actor() => new(policy.IsHigh(Ctx.Roles), Ctx.Has(Permissions.ReceivablesCollect) || IsAdmin);

    protected async Task<List<SelectListItem>> CustomerOptions(int? include = null) =>
        await Db.Customers.AsNoTracking().Where(c => c.IsActive || c.Id == include).OrderBy(c => c.Name)
            .Select(c => new SelectListItem(c.Code + " - " + c.Name, c.Id.ToString())).ToListAsync();

    protected IActionResult SalesList(DocListModel m) => ListView(m);

    protected static DateOnly? D(string? s) => DateOnly.TryParse(s, out var d) ? d : null;

    protected ReportFilter CustomerFilter(List<SelectListItem> options, int? value, bool required = false) =>
        new() { Name = "customerId", Label = "Customer", Options = options, Value = value?.ToString(), Required = required };

    protected IActionResult Page(ReportData data, List<ReportFilter> filters, string pre = "Sales", bool ready = true, string? intro = null, bool gate = true) =>
        ReportView(new ReportPageModel
        {
            Data = gate ? Visible(data) : data, ControllerName = ControllerName, Filters = filters, PreTitle = pre, Ready = ready, Intro = intro,
            AmountsVisible = gate ? Amounts : true,
        });
}

[HasPermission(Permissions.SalesView)]
public class OpenOrdersController(ErpDbContext db, IUserContext ctx, SalesPolicy policy, SalesReports reports) : SalesBaseController(db, ctx, policy)
{
    public async Task<IActionResult> Index(int? customerId) =>
        Page(await reports.OpenOrdersAsync(customerId), [CustomerFilter(await CustomerOptions(), customerId)]);

    public async Task<IActionResult> Export(int? customerId) => ExportCsv(await reports.OpenOrdersAsync(customerId));
}

[HasPermission(Permissions.SalesView)]
public class BackordersController(ErpDbContext db, IUserContext ctx, SalesPolicy policy, SalesReports reports) : SalesBaseController(db, ctx, policy)
{
    public async Task<IActionResult> Index() => Page(await reports.BackordersAsync(), []);

    public async Task<IActionResult> Export() => ExportCsv(await reports.BackordersAsync());
}

[HasPermission(Permissions.SalesView)]
public class ShippedNotInvoicedController(ErpDbContext db, IUserContext ctx, SalesPolicy policy, SalesReports reports) : SalesBaseController(db, ctx, policy)
{
    public async Task<IActionResult> Index(int? customerId)
    {
        if (!Amounts) return Forbid();
        return Page(await reports.ShippedNotInvoicedAsync(customerId), [CustomerFilter(await CustomerOptions(), customerId)]);
    }

    public async Task<IActionResult> Export(int? customerId)
    {
        if (!Amounts) return Forbid();
        return ExportCsv(await reports.ShippedNotInvoicedAsync(customerId));
    }
}

[HasPermission(Permissions.SalesView)]
public class SalesHistoryController(ErpDbContext db, IUserContext ctx, SalesPolicy policy, SalesReports reports) : SalesBaseController(db, ctx, policy)
{
    private static (DateOnly From, DateOnly To) Range(string? from, string? to) => (D(from) ?? Today.AddMonths(-1), D(to) ?? Today);

    public async Task<IActionResult> Index(int? customerId, int? itemId, string? from, string? to)
    {
        var (f, t) = Range(from, to);
        return Page(await reports.SalesHistoryAsync(f, t, customerId, itemId),
        [
            CustomerFilter(await CustomerOptions(), customerId),
            new ReportFilter { Name = "itemId", Label = "Item", Options = await ItemOptions(), Value = itemId?.ToString() },
            new ReportFilter { Name = "from", Label = "From", Type = "date", Value = f.ToString("yyyy-MM-dd") },
            new ReportFilter { Name = "to", Label = "To", Type = "date", Value = t.ToString("yyyy-MM-dd") },
        ]);
    }

    public async Task<IActionResult> Export(int? customerId, int? itemId, string? from, string? to)
    {
        var (f, t) = Range(from, to);
        return ExportCsv(await reports.SalesHistoryAsync(f, t, customerId, itemId));
    }
}

[HasPermission(Permissions.SalesViewCost)]
public class MarginReportController(ErpDbContext db, IUserContext ctx, SalesPolicy policy, SalesReports reports) : SalesBaseController(db, ctx, policy)
{
    private static (DateOnly From, DateOnly To) Range(string? from, string? to) => (D(from) ?? Today.AddMonths(-1), D(to) ?? Today);

    public async Task<IActionResult> Index(int? customerId, int? itemId, string? from, string? to)
    {
        var (f, t) = Range(from, to);
        return Page(await reports.MarginAsync(f, t, customerId, itemId),
        [
            CustomerFilter(await CustomerOptions(), customerId),
            new ReportFilter { Name = "itemId", Label = "Item", Options = await ItemOptions(), Value = itemId?.ToString() },
            new ReportFilter { Name = "from", Label = "From", Type = "date", Value = f.ToString("yyyy-MM-dd") },
            new ReportFilter { Name = "to", Label = "To", Type = "date", Value = t.ToString("yyyy-MM-dd") },
        ], gate: false);
    }

    public async Task<IActionResult> Export(int? customerId, int? itemId, string? from, string? to)
    {
        var (f, t) = Range(from, to);
        var d = await reports.MarginAsync(f, t, customerId, itemId);
        return Csv.File(d.FileName, d.Headers, d.Rows);
    }
}

[HasPermission(Permissions.ReceivablesView)]
public class ArAgingController(ErpDbContext db, IUserContext ctx, SalesPolicy policy, SalesReports reports) : SalesBaseController(db, ctx, policy)
{
    public async Task<IActionResult> Index(int? customerId, string? asOf) =>
        Page(await reports.ArAgingAsync(D(asOf) ?? Today, customerId),
        [
            CustomerFilter(await CustomerOptions(), customerId),
            new ReportFilter { Name = "asOf", Label = "As of", Type = "date", Value = (D(asOf) ?? Today).ToString("yyyy-MM-dd") },
        ], "Receivables", gate: false);

    public async Task<IActionResult> Export(int? customerId, string? asOf)
    {
        var d = await reports.ArAgingAsync(D(asOf) ?? Today, customerId);
        return Csv.File(d.FileName, d.Headers, d.Rows);
    }
}

[HasPermission(Permissions.ReceivablesView)]
public class CustomerStatementController(ErpDbContext db, IUserContext ctx, SalesPolicy policy, SalesReports reports) : SalesBaseController(db, ctx, policy)
{
    public async Task<IActionResult> Index(int? customerId, string? from, string? to)
    {
        var f = D(from) ?? Today.AddMonths(-3); var t = D(to) ?? Today;
        var filters = new List<ReportFilter>
        {
            CustomerFilter(await CustomerOptions(), customerId, true),
            new() { Name = "from", Label = "From", Type = "date", Value = f.ToString("yyyy-MM-dd") },
            new() { Name = "to", Label = "To", Type = "date", Value = t.ToString("yyyy-MM-dd") },
        };
        if (customerId is not int c) return Page(new ReportData { Title = "Customer statement", FileName = "customer-statement" }, filters, "Receivables", false, "Choose a customer and press Show.", false);
        return Page(await reports.StatementAsync(c, f, t), filters, "Receivables", gate: false);
    }

    public async Task<IActionResult> Export(int? customerId, string? from, string? to)
    {
        if (customerId is not int c) return BadRequest();
        var d = await reports.StatementAsync(c, D(from) ?? Today.AddMonths(-3), D(to) ?? Today);
        return Csv.File(d.FileName, d.Headers, d.Rows);
    }
}
