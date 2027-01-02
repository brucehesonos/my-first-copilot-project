using Erp.Domain.Purchasing;
using Erp.Infrastructure.Purchasing;
using Erp.Web.Security;
using Erp.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Erp.Infrastructure.Persistence;

namespace Erp.Web.Controllers;

public class DocListModel
{
    public required ReportData Data { get; init; }
    public required string ControllerName { get; init; }
    public string PreTitle { get; init; } = "Purchasing";
    public string? Search { get; init; }
    public string? Status { get; init; }
    public string[] StatusNames { get; init; } = [];
    public int Page { get; init; } = 1;
    public int TotalPages { get; init; } = 1;
    public bool CanCreate { get; init; }
    public string CreateText { get; init; } = "New";
    public string? CreateAction { get; init; }
    public string PartyParam { get; init; } = "supplierId";
    public string PartyLabel { get; init; } = "supplier";
    public int? SupplierId { get; init; }
    public List<SelectListItem>? Suppliers { get; init; }
    public Dictionary<string, string?> Query { get; init; } = [];
    public string ExportLabel { get; init; } = "Export CSV";
}

public class ReportFilter
{
    public required string Name { get; init; }
    public required string Label { get; init; }
    public string Type { get; init; } = "select";
    public string? Value { get; init; }
    public List<SelectListItem> Options { get; init; } = [];
    public bool Required { get; init; }
}

public class ReportPageModel
{
    public required ReportData Data { get; init; }
    public required string ControllerName { get; init; }
    public string PreTitle { get; init; } = "Purchasing";
    public List<ReportFilter> Filters { get; init; } = [];
    public string Action { get; init; } = "Index";
    public string ExportAction { get; init; } = "Export";
    public string? Intro { get; init; }
    public bool Ready { get; init; } = true;
    public bool? AmountsVisible { get; init; }
    public Dictionary<string, string?> Query { get; init; } = [];
}

public class HistoryModel
{
    public List<DocumentEvent> Events { get; init; } = [];
}

/// <summary>Shared helpers for the purchasing and payables controllers.</summary>
public abstract class PurchBaseController(ErpDbContext db, IUserContext ctx) : Controller
{
    protected int PageSize => Paging.Size(Request);
    protected ErpDbContext Db => db;
    protected IUserContext Ctx => ctx;
    protected bool Amounts => ctx.CanSeePurchaseAmounts;
    protected string ControllerName => (string)RouteData.Values["controller"]!;

    protected static DateOnly Today => Erp.Infrastructure.Inventory.StockService.Today;

    protected async Task<List<SelectListItem>> SupplierOptions(int? include = null) =>
        await db.Suppliers.AsNoTracking().Where(s => s.IsActive || s.Id == include).OrderBy(s => s.Name)
            .Select(s => new SelectListItem(s.Code + " - " + s.Name, s.Id.ToString())).ToListAsync();

    protected async Task<List<SelectListItem>> ItemOptions() =>
        await db.Items.AsNoTracking().Where(i => i.IsActive).OrderBy(i => i.Code)
            .Select(i => new SelectListItem(i.Code + " - " + i.Name, i.Id.ToString())).ToListAsync();

    protected async Task<List<SelectListItem>> WarehouseOptions() =>
        await db.Warehouses.AsNoTracking().Where(w => w.IsActive).OrderBy(w => w.Name)
            .Select(w => new SelectListItem(w.Code + " - " + w.Name, w.Id.ToString())).ToListAsync();

    protected async Task<List<SelectListItem>> TaxOptions() =>
        await db.TaxCodes.AsNoTracking().Where(t => t.IsActive).OrderByDescending(t => t.IsDefault).ThenBy(t => t.Code)
            .Select(t => new SelectListItem(t.Code + " - " + t.Name + " (" + t.Rate.ToString("0.##") + "%)", t.Id.ToString())).ToListAsync();

    protected void Flash(string key, string message) => TempData[key] = message;

    protected static string[] StatusNames<T>() where T : struct, Enum => Enum.GetNames<T>();

    protected IActionResult ListView(DocListModel m) => View("~/Views/Shared/Doc/List.cshtml", m);

    protected ReportData Visible(ReportData d) => Amounts ? d : d.WithoutAmounts();

    protected IActionResult ExportCsv(ReportData d)
    {
        d = Visible(d);
        return Csv.File(d.FileName, d.Headers, d.Rows);
    }

    protected IActionResult ReportView(ReportPageModel m) => View("~/Views/Shared/Doc/Report.cshtml", m);

    protected int TotalPagesFor(int total) => Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));

    protected static string Pretty(Enum e) =>
        e.GetType().GetField(e.ToString())?.GetCustomAttributes(typeof(System.ComponentModel.DataAnnotations.DisplayAttribute), false)
            .OfType<System.ComponentModel.DataAnnotations.DisplayAttribute>().FirstOrDefault()?.Name ?? e.ToString();

    protected static List<string> ModelErrors(Res r) => r.Errors;
}
