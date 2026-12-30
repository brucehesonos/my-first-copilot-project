using Erp.Domain.Purchasing;
using Erp.Infrastructure.Inventory;
using Erp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Purchasing;

public class ReportData
{
    public string Title { get; set; } = "";
    public string[] Headers { get; set; } = [];
    public List<object?[]> Rows { get; set; } = [];

    /// <summary>Indexes of money columns; removed for users who may not see amounts.</summary>
    public int[] AmountColumns { get; set; } = [];
    public List<string?> RowLinks { get; set; } = [];
    public string? Footer { get; set; }
    public string FileName { get; set; } = "report";

    public ReportData WithoutAmounts()
    {
        var keep = Enumerable.Range(0, Headers.Length).Where(i => !AmountColumns.Contains(i)).ToArray();
        return new ReportData
        {
            Title = Title, FileName = FileName, Footer = null, RowLinks = RowLinks, AmountColumns = [],
            Headers = keep.Select(i => Headers[i]).ToArray(), Rows = Rows.Select(r => keep.Select(i => r[i]).ToArray()).ToList(),
        };
    }
}

public class PurchasingReports(ErpDbContext db)
{
    private static DateOnly Today => StockService.Today;
    private static readonly string[] Buckets = ["Current", "1-30", "31-60", "61-90", "90+"];
    public static string BucketOf(int daysPastDue) => daysPastDue <= 0 ? Buckets[0] : daysPastDue <= 30 ? Buckets[1] : daysPastDue <= 60 ? Buckets[2] : daysPastDue <= 90 ? Buckets[3] : Buckets[4];

    private static readonly PurchaseOrderStatus[] OpenStatuses = [PurchaseOrderStatus.Approved, PurchaseOrderStatus.Sent, PurchaseOrderStatus.PartiallyReceived];

    public async Task<ReportData> OpenPosAsync(int? supplierId, bool overdueOnly)
    {
        var today = Today;
        var q = db.PurchaseOrders.AsNoTracking().Where(p => OpenStatuses.Contains(p.Status));
        if (supplierId is int s) q = q.Where(p => p.SupplierId == s);
        var pos = await q.Select(p => new
        {
            p.Number, p.Revision, Supplier = p.Supplier!.Name, p.OrderDate, p.RequiredDate, p.Status, p.Total,
            Lines = p.Lines.Where(l => !l.IsDeleted).Select(l => new { l.Quantity, l.ReceivedQuantity, l.UnitPrice, l.DiscountPct, l.RequiredDate }).ToList(),
        }).ToListAsync();
        var rows = new List<object?[]>();
        foreach (var p in pos.OrderBy(p => p.RequiredDate).ThenBy(p => p.Number))
        {
            var open = p.Lines.Where(l => l.Quantity > l.ReceivedQuantity).ToList();
            if (open.Count == 0) continue;
            var value = open.Sum(l => Math.Round((l.Quantity - l.ReceivedQuantity) * l.UnitPrice * (1 - l.DiscountPct / 100m), 2));
            var oldest = open.Min(l => l.RequiredDate);
            if (overdueOnly)
            {
                if (oldest >= today) continue;
                rows.Add([p.Number, p.Supplier, p.OrderDate, oldest, today.DayNumber - oldest.DayNumber, p.Status.ToString(), value]);
            }
            else rows.Add([p.Number, p.Supplier, p.OrderDate, p.RequiredDate, p.Status.ToString(), p.Total, value]);
        }
        return overdueOnly
            ? new ReportData { Title = "Overdue purchase orders", FileName = "overdue-purchase-orders", Headers = ["PO", "Supplier", "Order date", "Oldest required date", "Days overdue", "Status", "Outstanding value"], AmountColumns = [6], Rows = rows }
            : new ReportData { Title = "Open purchase orders", FileName = "open-purchase-orders", Headers = ["PO", "Supplier", "Order date", "Required date", "Status", "PO total", "Outstanding value"], AmountColumns = [5, 6], Rows = rows };
    }

    public async Task<ReportData> ReceivedNotInvoicedAsync(int? supplierId)
    {
        var q = db.GoodsReceiptLines.AsNoTracking().Where(l => l.GoodsReceipt!.Status == GoodsReceiptStatus.Posted && l.Quantity - l.InvoicedQuantity - l.ReturnedQuantity > 0);
        if (supplierId is int s) q = q.Where(l => l.GoodsReceipt!.SupplierId == s);
        var rows = await q.OrderBy(l => l.GoodsReceipt!.ReceiptDate).ThenBy(l => l.GoodsReceipt!.Number).Select(l => new
        {
            Grn = l.GoodsReceipt!.Number, Po = l.PurchaseOrderLine!.PurchaseOrder!.Number, Supplier = l.GoodsReceipt.Supplier!.Name, l.GoodsReceipt.ReceiptDate,
            Item = l.Item!.Code + " - " + l.Item.Name, Qty = l.Quantity - l.InvoicedQuantity - l.ReturnedQuantity, l.UnitPrice,
        }).ToListAsync();
        return new ReportData
        {
            Title = "Received, not invoiced", FileName = "received-not-invoiced",
            Headers = ["Receipt", "PO", "Supplier", "Receipt date", "Item", "Quantity not invoiced", "PO net price", "Value"], AmountColumns = [6, 7],
            Rows = rows.Select(r => new object?[] { r.Grn, r.Po, r.Supplier, r.ReceiptDate, r.Item, r.Qty, r.UnitPrice, Math.Round(r.Qty * r.UnitPrice, 2) }).ToList(),
        };
    }

    public async Task<ReportData> InvoicesOnHoldAsync()
    {
        var now = DateTime.UtcNow;
        var list = await db.SupplierInvoices.AsNoTracking().Where(i => i.Status == InvoiceStatus.OnHold).OrderBy(i => i.HeldAt)
            .Select(i => new { i.Id, i.Number, Supplier = i.Supplier!.Name, i.SupplierInvoiceNumber, i.HeldAt, i.Total, i.HoldReasons }).ToListAsync();
        return new ReportData
        {
            Title = "Invoices on hold", FileName = "invoices-on-hold",
            Headers = ["Invoice", "Supplier", "Supplier invoice no.", "On hold since", "Days on hold", "Total", "Reason"], AmountColumns = [5],
            Rows = list.Select(i => new object?[] { i.Number, i.Supplier, i.SupplierInvoiceNumber, i.HeldAt, i.HeldAt is { } h ? (int)(now - h).TotalDays : 0, i.Total, (i.HoldReasons ?? "").Replace("\n", " ") }).ToList(),
            RowLinks = list.Select(i => (string?)$"/SupplierInvoices/Details/{i.Id}").ToList(),
        };
    }

    private record Open(int SupplierId, string Supplier, string Ref, DateOnly Due, decimal Amount, string Kind, int Id);

    private async Task<List<Open>> OpenItemsAsync(int? supplierId)
    {
        var inv = db.SupplierInvoices.AsNoTracking().Where(i => i.Status == InvoiceStatus.OnHold || i.Status == InvoiceStatus.Approved || i.Status == InvoiceStatus.PartiallyPaid);
        var dn = db.DebitNotes.AsNoTracking().Where(d => d.Total - d.AppliedAmount > 0);
        if (supplierId is int s) { inv = inv.Where(i => i.SupplierId == s); dn = dn.Where(d => d.SupplierId == s); }
        var a = await inv.Select(i => new Open(i.SupplierId, i.Supplier!.Name, i.Number, i.DueDate, i.Total - i.PaidAmount, "API", i.Id)).ToListAsync();
        var b = await dn.Select(d => new Open(d.SupplierId, d.Supplier!.Name, d.Number, d.Date, -(d.Total - d.AppliedAmount), "DN", d.Id)).ToListAsync();
        return [.. a, .. b];
    }

    public async Task<ReportData> ApAgingAsync(DateOnly asOf)
    {
        var items = await OpenItemsAsync(null);
        int Days(Open o) => o.Kind == "DN" ? 0 : asOf.DayNumber - o.Due.DayNumber;
        var rows = new List<object?[]>(); var links = new List<string?>();
        foreach (var g in items.GroupBy(i => i.SupplierId).OrderBy(g => g.First().Supplier))
        {
            var r = new object?[7]; r[0] = g.First().Supplier;
            for (var b = 0; b < 5; b++) r[b + 1] = g.Where(i => BucketOf(Days(i)) == Buckets[b]).Sum(i => i.Amount);
            r[6] = g.Sum(i => i.Amount);
            rows.Add(r); links.Add($"/ApAging/Detail?supplierId={g.Key}&asOf={asOf:yyyy-MM-dd}");
        }
        var totals = new object?[7]; totals[0] = "Total";
        for (var c = 1; c < 7; c++) totals[c] = rows.Sum(r => (decimal)r[c]!);
        rows.Add(totals); links.Add(null);
        return new ReportData
        {
            Title = "AP aging", FileName = "ap-aging", Headers = ["Supplier", "Current", "1-30", "31-60", "61-90", "90+", "Total"], AmountColumns = [1, 2, 3, 4, 5, 6],
            Rows = rows, RowLinks = links, Footer = "Open invoices (including those on hold) less open debit notes. The as-of date only changes the age buckets.",
        };
    }

    public async Task<ReportData> ApAgingDetailAsync(int supplierId, DateOnly asOf, string? bucket)
    {
        var items = (await OpenItemsAsync(supplierId)).Where(i => bucket is null || BucketOf(i.Kind == "DN" ? 0 : asOf.DayNumber - i.Due.DayNumber) == bucket).OrderBy(i => i.Due).ToList();
        return new ReportData
        {
            Title = "AP aging detail" + (bucket is null ? "" : " - " + bucket), FileName = "ap-aging-detail", Headers = ["Document", "Supplier", "Due date", "Days past due", "Open amount"], AmountColumns = [4],
            Rows = items.Select(i => new object?[] { i.Ref, i.Supplier, i.Due, i.Kind == "DN" ? 0 : Math.Max(0, asOf.DayNumber - i.Due.DayNumber), i.Amount }).ToList(),
            RowLinks = items.Select(i => (string?)(i.Kind == "API" ? $"/SupplierInvoices/Details/{i.Id}" : $"/DebitNotes/Details/{i.Id}")).ToList(),
        };
    }

    public async Task<ReportData> SupplierStatementAsync(int supplierId, DateOnly from, DateOnly to)
    {
        var entries = new List<(DateOnly Date, string Doc, string Text, decimal Amount)>();
        foreach (var i in await db.SupplierInvoices.AsNoTracking().Where(i => i.SupplierId == supplierId && (i.Status == InvoiceStatus.OnHold || i.Status == InvoiceStatus.Approved || i.Status == InvoiceStatus.PartiallyPaid || i.Status == InvoiceStatus.Paid)).ToListAsync())
            entries.Add((i.InvoiceDate, i.Number, "Invoice " + i.SupplierInvoiceNumber, i.Total));
        foreach (var d in await db.DebitNotes.AsNoTracking().Where(d => d.SupplierId == supplierId).ToListAsync())
            entries.Add((d.Date, d.Number, "Debit note", -d.Total));
        foreach (var p in await db.Payments.AsNoTracking().Where(p => p.SupplierId == supplierId).ToListAsync())
        {
            entries.Add((p.PaymentDate, p.Number, "Payment", -p.Amount));
            if (p.Status == PaymentStatus.Voided) entries.Add((DateOnly.FromDateTime(p.VoidedAt ?? DateTime.UtcNow), p.Number, "Payment voided", p.Amount));
        }
        var opening = entries.Where(e => e.Date < from).Sum(e => e.Amount);
        var inRange = entries.Where(e => e.Date >= from && e.Date <= to).OrderBy(e => e.Date).ThenBy(e => e.Doc).ToList();
        var run = opening;
        var rows = new List<object?[]> { new object?[] { from, "", "Opening balance", null, null, opening } };
        foreach (var e in inRange)
        {
            run += e.Amount;
            rows.Add([e.Date, e.Doc, e.Text, e.Amount > 0 ? e.Amount : null, e.Amount < 0 ? -e.Amount : null, run]);
        }
        rows.Add([to, "", "Closing balance", null, null, run]);
        return new ReportData
        {
            Title = "Supplier statement", FileName = "supplier-statement", Headers = ["Date", "Document", "Description", "Debit (owed)", "Credit (paid)", "Balance"], AmountColumns = [3, 4, 5], Rows = rows,
        };
    }

    public async Task<ReportData> PurchaseHistoryAsync(int? supplierId, int? itemId, DateOnly? from, DateOnly? to)
    {
        var q = db.GoodsReceiptLines.AsNoTracking().Where(l => l.GoodsReceipt!.Status == GoodsReceiptStatus.Posted);
        if (supplierId is int s) q = q.Where(l => l.GoodsReceipt!.SupplierId == s);
        if (itemId is int i) q = q.Where(l => l.ItemId == i);
        if (from is { } f) q = q.Where(l => l.GoodsReceipt!.ReceiptDate >= f);
        if (to is { } t) q = q.Where(l => l.GoodsReceipt!.ReceiptDate <= t);
        var rows = await q.OrderByDescending(l => l.GoodsReceipt!.ReceiptDate).ThenBy(l => l.GoodsReceipt!.Number).Select(l => new
        {
            l.GoodsReceipt!.ReceiptDate, Grn = l.GoodsReceipt.Number, Po = l.PurchaseOrderLine!.PurchaseOrder!.Number, Supplier = l.GoodsReceipt.Supplier!.Name,
            Item = l.Item!.Code + " - " + l.Item.Name, l.Quantity, l.ReturnedQuantity, l.UnitPrice,
        }).ToListAsync();
        return new ReportData
        {
            Title = "Purchase history", FileName = "purchase-history", Headers = ["Receipt date", "Receipt", "PO", "Supplier", "Item", "Quantity", "Returned", "Net price", "Value"], AmountColumns = [7, 8],
            Rows = rows.Select(r => new object?[] { r.ReceiptDate, r.Grn, r.Po, r.Supplier, r.Item, r.Quantity, r.ReturnedQuantity, r.UnitPrice, Math.Round((r.Quantity - r.ReturnedQuantity) * r.UnitPrice, 2) }).ToList(),
        };
    }
}
