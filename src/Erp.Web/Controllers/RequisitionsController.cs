using Erp.Domain.Purchasing;
using Erp.Domain.Security;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Purchasing;
using Erp.Web.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Erp.Web.Controllers;

public class ReqPage
{
    public required ReqInput Form { get; init; }
    public string? Number { get; init; }
    public List<string> Errors { get; init; } = [];
    public List<SelectListItem> Items { get; init; } = [];
}

public class ReqDetails
{
    public required Requisition Req { get; init; }
    public List<DocumentEvent> Events { get; init; } = [];
    public List<SelectListItem> Suppliers { get; init; } = [];
    public List<SelectListItem> Warehouses { get; init; } = [];
    public List<(int Id, string Number)> Orders { get; init; } = [];
}

[HasPermission(Permissions.PurchasingView)]
public class RequisitionsController(ErpDbContext db, IUserContext ctx, PurchasingService svc) : PurchBaseController(db, ctx)
{
    public async Task<IActionResult> Index(string? search, string? status, int page = 1)
    {
        var q = Db.Requisitions.AsNoTracking().AsQueryable();
        if (Enum.TryParse<RequisitionStatus>(status, out var st)) q = q.Where(r => r.Status == st);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(r => r.Number.Contains(search) || r.Requester.Contains(search) || (r.Department != null && r.Department.Contains(search)));
        var total = await q.CountAsync();
        var pages = TotalPagesFor(total);
        page = Math.Clamp(page, 1, pages);
        var list = await q.OrderByDescending(r => r.Id).Skip((page - 1) * PageSize).Take(PageSize).Select(r => new { r.Id, r.Number, r.Requester, r.Department, r.RequiredDate, r.Status, Lines = r.Lines.Count(l => !l.IsDeleted) }).ToListAsync();
        var data = new ReportData
        {
            Title = "Requisitions", FileName = "requisitions", Headers = ["Requisition", "Requester", "Department", "Required date", "Lines", "Status"],
            Rows = list.Select(r => new object?[] { r.Number, r.Requester, r.Department, r.RequiredDate, r.Lines, Pretty(r.Status) }).ToList(),
            RowLinks = list.Select(r => (string?)$"/Requisitions/Details/{r.Id}").ToList(),
        };
        return ListView(new DocListModel { Data = data, ControllerName = ControllerName, Search = search, Status = status, StatusNames = StatusNames<RequisitionStatus>(), Page = page, TotalPages = pages, CanCreate = Ctx.Has(Permissions.PurchasingManage), CreateText = "New requisition" });
    }

    public async Task<IActionResult> Export(string? search, string? status)
    {
        var q = Db.Requisitions.AsNoTracking().AsQueryable();
        if (Enum.TryParse<RequisitionStatus>(status, out var st)) q = q.Where(r => r.Status == st);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(r => r.Number.Contains(search) || r.Requester.Contains(search));
        var list = await q.OrderByDescending(r => r.Id).ToListAsync();
        return ExportCsv(new ReportData { FileName = "requisitions", Headers = ["Requisition", "Requester", "Department", "Required date", "Status"], Rows = list.Select(r => new object?[] { r.Number, r.Requester, r.Department, r.RequiredDate, Pretty(r.Status) }).ToList() });
    }

    public async Task<IActionResult> Details(int id)
    {
        var r = await Db.Requisitions.AsNoTracking().Include(x => x.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Item).FirstOrDefaultAsync(x => x.Id == id);
        if (r is null) return NotFound();
        var poIds = r.Lines.Where(l => l.PurchaseOrderId != null).Select(l => l.PurchaseOrderId!.Value).Distinct().ToList();
        return View(new ReqDetails
        {
            Req = r, Events = await svc.HistoryAsync("PR", id),
            Suppliers = await SupplierOptions(), Warehouses = await WarehouseOptions(),
            Orders = (await Db.PurchaseOrders.AsNoTracking().Where(p => poIds.Contains(p.Id)).Select(p => new { p.Id, p.Number }).ToListAsync()).Select(p => (p.Id, p.Number)).ToList(),
        });
    }

    [HasPermission(Permissions.PurchasingManage)]
    public async Task<IActionResult> Create() => View("Form", await PageAsync(new ReqInput { Lines = [new ReqLineInput()], RequiredDate = Today.AddDays(14) }, null, []));

    [HasPermission(Permissions.PurchasingManage)]
    public async Task<IActionResult> Edit(int id)
    {
        var r = await Db.Requisitions.AsNoTracking().Include(x => x.Lines.Where(l => !l.IsDeleted)).FirstOrDefaultAsync(x => x.Id == id);
        if (r is null) return NotFound();
        if (r.Status is not (RequisitionStatus.Draft or RequisitionStatus.Rejected)) { Flash("Error", "Only draft or rejected requisitions can be edited."); return RedirectToAction(nameof(Details), new { id }); }
        var inp = new ReqInput
        {
            Id = id, Department = r.Department, RequiredDate = r.RequiredDate, Note = r.Note,
            Lines = r.Lines.OrderBy(l => l.LineNo).Select(l => new ReqLineInput { ItemId = l.ItemId, Quantity = l.Quantity, EstimatedPrice = l.EstimatedPrice, Note = l.Note }).ToList(),
        };
        if (inp.Lines.Count == 0) inp.Lines.Add(new ReqLineInput());
        return View("Form", await PageAsync(inp, r.Number, []));
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingManage)]
    public Task<IActionResult> Create(ReqInput inp, string? cmd) => SaveAsync(inp, null, cmd);

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingManage)]
    public Task<IActionResult> Edit(int id, ReqInput inp, string? cmd) => SaveAsync(inp, id, cmd);

    private async Task<IActionResult> SaveAsync(ReqInput inp, int? id, string? cmd)
    {
        inp.Id = id;
        inp.Lines ??= [];
        if (cmd == "addline") { inp.Lines.Add(new ReqLineInput()); return View("Form", await PageAsync(inp, null, [])); }
        if (cmd is { } c && c.StartsWith("remove:") && int.TryParse(c[7..], out var i) && i >= 0 && i < inp.Lines.Count)
        {
            inp.Lines.RemoveAt(i);
            if (inp.Lines.Count == 0) inp.Lines.Add(new ReqLineInput());
            return View("Form", await PageAsync(inp, null, []));
        }
        var res = await svc.SaveRequisitionAsync(inp, cmd == "submit");
        if (!res.Ok) return View("Form", await PageAsync(inp, null, res.Errors));
        Flash("Success", cmd == "submit" ? $"Requisition {res.Number} submitted for approval." : $"Requisition {res.Number} saved.");
        return RedirectToAction(nameof(Details), new { id = res.Id });
    }

    private async Task<ReqPage> PageAsync(ReqInput inp, string? number, List<string> errs) =>
        new() { Form = inp, Number = number, Errors = errs, Items = await ItemOptions() };

    private async Task<IActionResult> Act(int id, string action, string? reason, string ok)
    {
        var res = await svc.RequisitionActionAsync(id, action, reason);
        Flash(res.Ok ? "Success" : "Error", res.Ok ? ok : string.Join(" ", res.Errors));
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingManage)]
    public Task<IActionResult> Submit(int id) => Act(id, "submit", null, "Requisition submitted for approval.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingManage)]
    public Task<IActionResult> Cancel(int id, string? reason) => Act(id, "cancel", reason, "Requisition cancelled.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingApprove)]
    public Task<IActionResult> Approve(int id) => Act(id, "approve", null, "Requisition approved.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingApprove)]
    public Task<IActionResult> Reject(int id, string? reason) => Act(id, "reject", reason, "Requisition rejected.");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.PurchasingManage)]
    public async Task<IActionResult> Convert(int id, int supplierId, int warehouseId)
    {
        var res = await svc.ConvertRequisitionAsync(id, supplierId, warehouseId);
        if (!res.Ok) { Flash("Error", string.Join(" ", res.Errors)); return RedirectToAction(nameof(Details), new { id }); }
        Flash("Success", $"Draft purchase order {res.Number} created. Check prices and tax, then submit it.");
        return RedirectToAction("Edit", "PurchaseOrders", new { id = res.Id });
    }
}
