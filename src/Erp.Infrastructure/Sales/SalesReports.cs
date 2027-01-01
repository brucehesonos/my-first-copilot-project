using Erp.Domain.Sales;
using Erp.Infrastructure.Inventory;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Purchasing;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Sales;

public class SalesReports(ErpDbContext db, ReservationService reservations)
{
    private static DateOnly Today => StockService.Today;
    private static decimal R2(decimal v) => SalesRules.R2(v);
    private static readonly CustomerInvoiceStatus[] OpenStatuses = [CustomerInvoiceStatus.Posted, CustomerInvoiceStatus.PartiallyPaid];
    private static readonly SalesOrderStatus[] OpenOrderStatuses = [SalesOrderStatus.Confirmed, SalesOrderStatus.PartiallyShipped, SalesOrderStatus.OnCreditHold];

    public async Task<ReportData> OpenOrdersAsync(int? customerId)
    {
        var lines = await db.SalesOrderLines.AsNoTracking()
            .Where(l => OpenOrderStatuses.Contains(l.SalesOrder!.Status) && (customerId == null || l.SalesOrder.CustomerId == customerId))
            .Select(l => new { l.SalesOrderId, l.SalesOrder!.Number, Customer = l.SalesOrder.Customer!.Name, l.SalesOrder.OrderDate, l.SalesOrder.RequestedDate, l.SalesOrder.Status, l.SalesOrder.Total, l.Quantity, l.CancelledQuantity, l.ShippedQuantity, l.UnitPrice, l.DiscountPct, l.TaxRate }).ToListAsync();
        var rows = lines.GroupBy(l => l.SalesOrderId).Select(g =>
        {
            var f = g.First();
            var value = g.Sum(l => Math.Max(0, l.Quantity - l.CancelledQuantity - l.ShippedQuantity) * l.UnitPrice * (1 - l.DiscountPct / 100m) * (1 + l.TaxRate / 100m));
            return (f.SalesOrderId, Row: new object?[] { f.Number, f.Customer, f.OrderDate, f.RequestedDate, f.Status == SalesOrderStatus.OnCreditHold ? "On credit hold" : f.Status.ToString(), f.Total, R2(value) });
        }).OrderBy(x => x.Row[2]).ToList();
        return new ReportData
        {
            Title = "Open sales orders", FileName = "open-sales-orders", Headers = ["Order", "Customer", "Order date", "Requested", "Status", "Order total", "Outstanding value"], AmountColumns = [5, 6],
            Rows = rows.Select(r => r.Row).ToList(), RowLinks = rows.Select(r => (string?)$"/SalesOrders/Details/{r.SalesOrderId}").ToList(),
        };
    }

    public async Task<ReportData> BackordersAsync()
    {
        await reservations.FillAllAsync();
        var lines = await db.SalesOrderLines.AsNoTracking()
            .Where(l => OpenOrderStatuses.Contains(l.SalesOrder!.Status) && l.SalesOrder.Status != SalesOrderStatus.OnCreditHold && l.Quantity - l.CancelledQuantity - l.ShippedQuantity - l.ReservedQuantity > 0)
            .Select(l => new { l.SalesOrderId, l.SalesOrder!.Number, Customer = l.SalesOrder.Customer!.Name, l.SalesOrder.OrderDate, Item = l.Item!.Code + " - " + l.Item.Name, l.ItemId, l.SalesOrder.WarehouseId, l.Quantity, l.CancelledQuantity, l.ShippedQuantity, l.ReservedQuantity }).ToListAsync();
        var snap = await reservations.SnapshotAsync(lines.Select(l => l.ItemId));
        var rows = lines.OrderBy(l => l.OrderDate).ThenBy(l => l.Number).Select(l =>
            new object?[] { l.Number, l.Customer, l.OrderDate, l.Item, l.Quantity - l.CancelledQuantity - l.ShippedQuantity, l.ReservedQuantity, l.Quantity - l.CancelledQuantity - l.ShippedQuantity - l.ReservedQuantity,
                snap.TryGetValue((l.ItemId, l.WarehouseId), out var s) ? s.Available : 0m }).ToList();
        return new ReportData
        {
            Title = "Backorders", FileName = "backorders", Headers = ["Order", "Customer", "Order date", "Item", "Outstanding", "Reserved", "Backordered", "Available now"],
            Rows = rows, RowLinks = lines.OrderBy(l => l.OrderDate).ThenBy(l => l.Number).Select(l => (string?)$"/SalesOrders/Details/{l.SalesOrderId}").ToList(),
            Footer = "Lines where the outstanding quantity is not fully reserved. Reservations are filled in order-date order as stock arrives.",
        };
    }

    public async Task<ReportData> ShippedNotInvoicedAsync(int? customerId)
    {
        var list = await db.ShipmentLines.AsNoTracking()
            .Where(l => l.Shipment!.Status == ShipmentStatus.Posted && l.Quantity - l.ReturnedQuantity - l.InvoicedQuantity > 0 && (customerId == null || l.Shipment.CustomerId == customerId))
            .Select(l => new { l.ShipmentId, l.Shipment!.Number, So = l.Shipment.SalesOrder!.Number, Customer = l.Shipment.Customer!.Name, l.Shipment.ShipDate, Item = l.Item!.Code + " - " + l.Item.Name, l.Quantity, l.ReturnedQuantity, l.InvoicedQuantity, l.UnitPrice, l.TaxRate })
            .OrderBy(l => l.ShipDate).ToListAsync();
        return new ReportData
        {
            Title = "Shipped not invoiced", FileName = "shipped-not-invoiced", Headers = ["Shipment", "Order", "Customer", "Ship date", "Item", "Quantity not invoiced", "Net price", "Value"], AmountColumns = [6, 7],
            Rows = list.Select(r => { var q = r.Quantity - r.ReturnedQuantity - r.InvoicedQuantity; return new object?[] { r.Number, r.So, r.Customer, r.ShipDate, r.Item, q, r.UnitPrice, R2(q * r.UnitPrice) }; }).ToList(),
            RowLinks = list.Select(r => (string?)$"/Shipments/Details/{r.ShipmentId}").ToList(),
        };
    }

    public async Task<ReportData> ArAgingAsync(DateOnly asOf, int? customerId)
    {
        var inv = await db.CustomerInvoices.AsNoTracking().Where(i => OpenStatuses.Contains(i.Status) && (customerId == null || i.CustomerId == customerId))
            .Select(i => new { i.CustomerId, Customer = i.Customer!.Name, i.DueDate, Open = i.Total - i.PaidAmount - i.CreditedAmount }).ToListAsync();
        var cns = await db.CreditNotes.AsNoTracking().Where(c => customerId == null || c.CustomerId == customerId)
            .Select(c => new { c.CustomerId, Customer = c.Customer!.Name, Open = c.Total - c.AppliedAmount - c.RefundedAmount }).ToListAsync();
        var rows = new List<(int Id, object?[] Row)>();
        foreach (var g in inv.Select(i => (i.CustomerId, i.Customer)).Concat(cns.Where(c => c.Open > 0).Select(c => (c.CustomerId, c.Customer))).Distinct().OrderBy(x => x.Customer))
        {
            decimal cur = 0, b1 = 0, b2 = 0, b3 = 0, b4 = 0;
            foreach (var i in inv.Where(x => x.CustomerId == g.CustomerId && x.Open > 0))
            {
                var d = asOf.DayNumber - i.DueDate.DayNumber;
                if (d <= 0) cur += i.Open; else if (d <= 30) b1 += i.Open; else if (d <= 60) b2 += i.Open; else if (d <= 90) b3 += i.Open; else b4 += i.Open;
            }
            cur -= cns.Where(c => c.CustomerId == g.CustomerId && c.Open > 0).Sum(c => c.Open);
            var total = cur + b1 + b2 + b3 + b4;
            if (total == 0 && cur == 0) continue;
            rows.Add((g.CustomerId, [g.Customer, cur, b1, b2, b3, b4, total]));
        }
        return new ReportData
        {
            Title = "AR aging", FileName = "ar-aging", Headers = ["Customer", "Current", "1-30", "31-60", "61-90", "90+", "Total"], AmountColumns = [1, 2, 3, 4, 5, 6],
            Rows = rows.Select(r => r.Row).ToList(), RowLinks = rows.Select(r => (string?)$"/CustomerBalances/Details/{r.Id}").ToList(),
            Footer = "Open posted invoices less open credit notes (shown under Current). The as-of date only changes the age buckets.",
        };
    }

    public async Task<ReportData> StatementAsync(int customerId, DateOnly from, DateOnly to)
    {
        var name = await db.Customers.AsNoTracking().Where(c => c.Id == customerId).Select(c => c.Name).FirstOrDefaultAsync() ?? "";
        var ev = new List<(DateOnly Date, string Doc, string Desc, decimal Debit, decimal Credit)>();
        foreach (var i in await db.CustomerInvoices.AsNoTracking().Where(i => i.CustomerId == customerId && i.Status != CustomerInvoiceStatus.Draft && i.Status != CustomerInvoiceStatus.Cancelled).ToListAsync())
            ev.Add((i.InvoiceDate, i.Number, "Invoice" + (i.Reference is null ? "" : " " + i.Reference), i.Total, 0));
        foreach (var c in await db.CreditNotes.AsNoTracking().Where(c => c.CustomerId == customerId).ToListAsync())
            ev.Add((c.Date, c.Number, "Credit note", 0, c.Total));
        foreach (var r in await db.CustomerReceipts.AsNoTracking().Where(r => r.CustomerId == customerId && r.Status == ReceiptStatus.Posted).ToListAsync())
            ev.Add(r.Type == ReceiptType.Receipt ? (r.Date, r.Number, "Payment received", 0, r.Amount) : (r.Date, r.Number, "Refund paid", r.Amount, 0));
        var opening = ev.Where(e => e.Date < from).Sum(e => e.Debit - e.Credit);
        var rows = new List<object?[]> { new object?[] { from, "", "Opening balance", null, null, opening } };
        var bal = opening;
        foreach (var e in ev.Where(e => e.Date >= from && e.Date <= to).OrderBy(e => e.Date).ThenBy(e => e.Doc))
        {
            bal += e.Debit - e.Credit;
            rows.Add([e.Date, e.Doc, e.Desc, e.Debit == 0 ? null : e.Debit, e.Credit == 0 ? null : e.Credit, bal]);
        }
        return new ReportData { Title = "Customer statement - " + name, FileName = "customer-statement", Headers = ["Date", "Document", "Description", "Debit (charged)", "Credit (paid)", "Balance"], AmountColumns = [3, 4, 5], Rows = rows };
    }

    public async Task<ReportData> SalesHistoryAsync(DateOnly from, DateOnly to, int? customerId, int? itemId)
    {
        var list = await InvoiceLines(from, to, customerId, itemId);
        return new ReportData
        {
            Title = "Sales history", FileName = "sales-history", Headers = ["Invoice date", "Invoice", "Customer", "Item / service", "Quantity", "Net price", "Net value"], AmountColumns = [5, 6],
            Rows = list.Select(r => new object?[] { r.Date, r.Number, r.Customer, r.Item, r.Quantity, r.UnitPrice, R2(r.Quantity * r.UnitPrice) }).ToList(),
            RowLinks = list.Select(r => (string?)$"/CustomerInvoices/Details/{r.Id}").ToList(),
        };
    }

    public async Task<ReportData> MarginAsync(DateOnly from, DateOnly to, int? customerId, int? itemId)
    {
        var list = await InvoiceLines(from, to, customerId, itemId);
        var rows = list.GroupBy(r => r.Item).OrderBy(g => g.Key).Select(g =>
        {
            var rev = g.Sum(r => R2(r.Quantity * r.UnitPrice)); var cost = g.Sum(r => R2(r.Quantity * r.UnitCost));
            return new object?[] { g.Key, g.Sum(r => r.Quantity), rev, cost, rev - cost, rev == 0 ? 0m : Math.Round((rev - cost) / rev * 100m, 1) };
        }).ToList();
        return new ReportData
        {
            Title = "Margin report", FileName = "margin-report", Headers = ["Item / service", "Quantity", "Revenue", "Cost of goods sold", "Margin", "Margin %"], AmountColumns = [2, 3, 4, 5], Rows = rows,
            Footer = "Revenue is net of tax at invoice price. Cost is the moving-average cost at shipment. Returns are reflected through credit notes, not in this report.",
        };
    }

    private async Task<List<InvLineRow>> InvoiceLines(DateOnly from, DateOnly to, int? customerId, int? itemId) =>
        await db.CustomerInvoiceLines.AsNoTracking()
            .Where(l => l.CustomerInvoice!.Status != CustomerInvoiceStatus.Draft && l.CustomerInvoice.Status != CustomerInvoiceStatus.Cancelled
                && l.CustomerInvoice.InvoiceDate >= from && l.CustomerInvoice.InvoiceDate <= to && (customerId == null || l.CustomerInvoice.CustomerId == customerId) && (itemId == null || l.ItemId == itemId))
            .OrderBy(l => l.CustomerInvoice!.InvoiceDate).ThenBy(l => l.CustomerInvoiceId)
            .Select(l => new InvLineRow(l.CustomerInvoiceId, l.CustomerInvoice!.Number, l.CustomerInvoice.InvoiceDate, l.CustomerInvoice.Customer!.Name,
                l.Item != null ? l.Item.Code + " - " + l.Item.Name : (l.RevenueCategory != null ? l.RevenueCategory.Name : "Service"), l.Quantity, l.UnitPrice, l.UnitCost)).ToListAsync();

    private sealed record InvLineRow(int Id, string Number, DateOnly Date, string Customer, string Item, decimal Quantity, decimal UnitPrice, decimal UnitCost);
}
