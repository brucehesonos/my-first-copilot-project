using Erp.Domain.Security;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Purchasing;
using Erp.Web.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace Erp.Web.Controllers;

public abstract class PurchReportController(ErpDbContext db, IUserContext ctx, PurchasingReports reports) : PurchBaseController(db, ctx)
{
    protected PurchasingReports Reports => reports;

    protected static DateOnly? D(string? s) => DateOnly.TryParse(s, out var d) ? d : null;

    protected ReportFilter SupplierFilter(List<SelectListItem> options, int? value, bool required = false) =>
        new() { Name = "supplierId", Label = "Supplier", Options = options, Value = value?.ToString(), Required = required };
}

[HasPermission(Permissions.PurchasingView)]
public class OpenPosController(ErpDbContext db, IUserContext ctx, PurchasingReports reports) : PurchReportController(db, ctx, reports)
{
    public async Task<IActionResult> Index(int? supplierId) => ReportView(new ReportPageModel
    {
        Data = Visible(await Reports.OpenPosAsync(supplierId, false)), ControllerName = ControllerName,
        Filters = [SupplierFilter(await SupplierOptions(), supplierId)],
    });

    public async Task<IActionResult> Export(int? supplierId) => ExportCsv(await Reports.OpenPosAsync(supplierId, false));
}

[HasPermission(Permissions.PurchasingView)]
public class OverduePosController(ErpDbContext db, IUserContext ctx, PurchasingReports reports) : PurchReportController(db, ctx, reports)
{
    public async Task<IActionResult> Index(int? supplierId) => ReportView(new ReportPageModel
    {
        Data = Visible(await Reports.OpenPosAsync(supplierId, true)), ControllerName = ControllerName,
        Filters = [SupplierFilter(await SupplierOptions(), supplierId)],
    });

    public async Task<IActionResult> Export(int? supplierId) => ExportCsv(await Reports.OpenPosAsync(supplierId, true));
}

[HasPermission(Permissions.PurchasingView)]
public class ReceivedNotInvoicedController(ErpDbContext db, IUserContext ctx, PurchasingReports reports) : PurchReportController(db, ctx, reports)
{
    public async Task<IActionResult> Index(int? supplierId) => ReportView(new ReportPageModel
    {
        Data = Visible(await Reports.ReceivedNotInvoicedAsync(supplierId)), ControllerName = ControllerName,
        Filters = [SupplierFilter(await SupplierOptions(), supplierId)],
    });

    public async Task<IActionResult> Export(int? supplierId) => ExportCsv(await Reports.ReceivedNotInvoicedAsync(supplierId));
}

[HasPermission(Permissions.PurchasingView)]
public class PurchaseHistoryController(ErpDbContext db, IUserContext ctx, PurchasingReports reports) : PurchReportController(db, ctx, reports)
{
    public async Task<IActionResult> Index(int? supplierId, int? itemId, string? from, string? to) => ReportView(new ReportPageModel
    {
        Data = Visible(await Reports.PurchaseHistoryAsync(supplierId, itemId, D(from), D(to))), ControllerName = ControllerName,
        Filters =
        [
            SupplierFilter(await SupplierOptions(), supplierId),
            new ReportFilter { Name = "itemId", Label = "Item", Options = await ItemOptions(), Value = itemId?.ToString() },
            new ReportFilter { Name = "from", Label = "From", Type = "date", Value = from },
            new ReportFilter { Name = "to", Label = "To", Type = "date", Value = to },
        ],
    });

    public async Task<IActionResult> Export(int? supplierId, int? itemId, string? from, string? to) =>
        ExportCsv(await Reports.PurchaseHistoryAsync(supplierId, itemId, D(from), D(to)));
}

[HasPermission(Permissions.PayablesView)]
public class InvoicesOnHoldController(ErpDbContext db, IUserContext ctx, PurchasingReports reports) : PurchReportController(db, ctx, reports)
{
    public async Task<IActionResult> Index() => ReportView(new ReportPageModel { Data = Visible(await Reports.InvoicesOnHoldAsync()), ControllerName = ControllerName, Intro = null, PreTitle = "Payables" });

    public async Task<IActionResult> Export() => ExportCsv(await Reports.InvoicesOnHoldAsync());
}

[HasPermission(Permissions.PayablesView)]
public class ApAgingController(ErpDbContext db, IUserContext ctx, PurchasingReports reports) : PurchReportController(db, ctx, reports)
{
    public async Task<IActionResult> Index(string? asOf)
    {
        var date = D(asOf) ?? Today;
        return ReportView(new ReportPageModel
        {
            Data = Visible(await Reports.ApAgingAsync(date)), ControllerName = ControllerName, PreTitle = "Payables",
            Filters = [new ReportFilter { Name = "asOf", Label = "As of", Type = "date", Value = date.ToString("yyyy-MM-dd") }],
        });
    }

    public async Task<IActionResult> Export(string? asOf) => ExportCsv(await Reports.ApAgingAsync(D(asOf) ?? Today));

    public async Task<IActionResult> Detail(int supplierId, string? bucket, string? asOf)
    {
        var date = D(asOf) ?? Today;
        return ReportView(new ReportPageModel
        {
            Data = Visible(await Reports.ApAgingDetailAsync(supplierId, date, bucket)), ControllerName = ControllerName, PreTitle = "Payables", Action = "Detail", ExportAction = "ExportDetail",
            Query = new() { ["supplierId"] = supplierId.ToString(), ["bucket"] = bucket, ["asOf"] = date.ToString("yyyy-MM-dd") },
        });
    }

    public async Task<IActionResult> ExportDetail(int supplierId, string? bucket, string? asOf) => ExportCsv(await Reports.ApAgingDetailAsync(supplierId, D(asOf) ?? Today, bucket));
}

[HasPermission(Permissions.PayablesView)]
public class SupplierStatementController(ErpDbContext db, IUserContext ctx, PurchasingReports reports) : PurchReportController(db, ctx, reports)
{
    private static (DateOnly From, DateOnly To) Range(string? from, string? to) =>
        (D(from) ?? new DateOnly(Today.Year, 1, 1), D(to) ?? Today);

    public async Task<IActionResult> Index(int? supplierId, string? from, string? to)
    {
        var (f, t) = Range(from, to);
        return ReportView(new ReportPageModel
        {
            Data = supplierId is int s ? Visible(await Reports.SupplierStatementAsync(s, f, t)) : new ReportData { Title = "Supplier statement" },
            ControllerName = ControllerName, PreTitle = "Payables", Ready = supplierId != null, Intro = "Choose a supplier and press Show.",
            Filters =
            [
                SupplierFilter(await SupplierOptions(), supplierId, true),
                new ReportFilter { Name = "from", Label = "From", Type = "date", Value = f.ToString("yyyy-MM-dd") },
                new ReportFilter { Name = "to", Label = "To", Type = "date", Value = t.ToString("yyyy-MM-dd") },
            ],
        });
    }

    public async Task<IActionResult> Export(int? supplierId, string? from, string? to)
    {
        if (supplierId is not int s) { Flash("Error", "Export failed. Try again."); return RedirectToAction(nameof(Index)); }
        var (f, t) = Range(from, to);
        return ExportCsv(await Reports.SupplierStatementAsync(s, f, t));
    }
}
