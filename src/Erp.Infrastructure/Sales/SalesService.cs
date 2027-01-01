using System.Data;
using System.Globalization;
using Erp.Domain.Inventory;
using Erp.Domain.MasterData;
using Erp.Domain.Purchasing;
using Erp.Domain.Sales;
using Erp.Infrastructure.Inventory;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Purchasing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Erp.Infrastructure.Sales;

public class SalesPolicy(IConfiguration cfg)
{
    private static decimal Dec(IConfiguration c, string key, decimal def) =>
        decimal.TryParse(c[key], NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : def;

    public decimal DiscountLimit { get; } = Dec(cfg, "Sales:DiscountApprovalPct", 10m);
    public decimal ApprovalLimit { get; } = Dec(cfg, "Sales:ApprovalLimit", 10000m);
    public decimal HighLimit { get; } = Dec(cfg, "Sales:HighApprovalLimit", 50000m);
    public decimal ReleaseLimit { get; } = Dec(cfg, "Sales:CreditReleaseLimit", 10000m);
    public int OverdueDays { get; } = (int)Dec(cfg, "Sales:OverdueDaysForHold", 15m);
    public decimal Tolerance { get; } = Dec(cfg, "Sales:InvoiceRoundingTolerance", 0.05m);
    public string[] HighRoles { get; } = (cfg["Sales:HighApprovalRoles"] ?? "Administrator,Finance").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    public bool IsHigh(IEnumerable<string> roles) => roles.Any(r => HighRoles.Contains(r, StringComparer.OrdinalIgnoreCase));
}

/// <summary>What the signed-in user may do beyond the controller's permission attribute.</summary>
public record SalesActor(bool IsHigh, bool CanReleaseHigh);

public class SoLineInput
{
    public int? Id { get; set; }
    public int ItemId { get; set; }
    public decimal Quantity { get; set; }
    public decimal? UnitPrice { get; set; }
    public decimal DiscountPct { get; set; }
    public int? TaxCodeId { get; set; }
}

public class SoInput
{
    public int? Id { get; set; }
    public int CustomerId { get; set; }
    public DateOnly? OrderDate { get; set; }
    public DateOnly? RequestedDate { get; set; }
    public int WarehouseId { get; set; }
    public int? ShipToId { get; set; }
    public PaymentTerm? PaymentTerm { get; set; }
    public string? CustomerReference { get; set; }
    public string? Note { get; set; }
    public int? QuotationId { get; set; }
    public byte[]? RowVersion { get; set; }
    public List<SoLineInput> Lines { get; set; } = [];
}

public class QuoteInput
{
    public int? Id { get; set; }
    public int CustomerId { get; set; }
    public DateOnly? QuotationDate { get; set; }
    public DateOnly? ValidUntil { get; set; }
    public int? WarehouseId { get; set; }
    public string? Note { get; set; }
    public byte[]? RowVersion { get; set; }
    public List<SoLineInput> Lines { get; set; } = [];
}

public record PriceInfo(decimal Price, string Source);

public record CreditPosition(decimal Limit, decimal Balance, decimal OpenOrders, decimal ThisOrder, List<string> Reasons);

/// <summary>Shared rule helpers.</summary>
public static class SalesRules
{
    public static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
    public static string F(decimal v) => v.ToString("0.####", CultureInfo.InvariantCulture);
    public static string M(decimal v) => v.ToString("N2", CultureInfo.InvariantCulture);
    public static string? Trunc(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];

    public static decimal LineNet(decimal qty, decimal netUnit) => R2(qty * netUnit);

    public static (decimal Net, decimal Tax) Totals(IEnumerable<(decimal Qty, decimal NetUnit, decimal TaxRate)> lines)
    {
        decimal net = 0, tax = 0;
        foreach (var (q, p, r) in lines)
        {
            var n = LineNet(q, p);
            net += n;
            tax += R2(n * r / 100m);
        }
        return (net, tax);
    }

    public static void Recompute(SalesOrder so)
    {
        var (n, t) = Totals(so.Lines.Where(l => !l.IsDeleted).Select(l => (l.Quantity - l.CancelledQuantity, l.NetUnitPrice, l.TaxRate)));
        so.Net = n; so.Tax = t; so.Total = n + t;
    }

    public static SalesOrderStatus ActiveStatus(SalesOrder so)
    {
        var live = so.Lines.Where(l => !l.IsDeleted).ToList();
        if (live.All(l => l.Outstanding <= 0))
            return live.All(l => l.InvoicedQuantity - l.ReturnedQuantity >= l.ShippedQuantity - l.ReturnedQuantity && l.InvoicedQuantity + l.ReturnedQuantity >= l.ShippedQuantity)
                ? SalesOrderStatus.Invoiced : SalesOrderStatus.Shipped;
        return live.Any(l => l.ShippedQuantity > 0) ? SalesOrderStatus.PartiallyShipped : SalesOrderStatus.Confirmed;
    }

    /// <summary>Moves Confirmed/Shipped/Invoiced orders between those states after shipping, reversal or invoicing.</summary>
    public static void Refresh(SalesOrder so)
    {
        if (so.Status is SalesOrderStatus.Confirmed or SalesOrderStatus.PartiallyShipped or SalesOrderStatus.Shipped or SalesOrderStatus.Invoiced)
            so.Status = ActiveStatus(so);
    }
}

/// <summary>Quotations, sales orders, pricing, approval, credit control.</summary>
public class SalesService(ErpDbContext db, StockService stock, ReservationService reservations, ICurrentUser user, SalesPolicy policy)
{
    private static DateOnly Today => StockService.Today;
    private static decimal R2(decimal v) => SalesRules.R2(v);
    private static string F(decimal v) => SalesRules.F(v);
    private static string M(decimal v) => SalesRules.M(v);

    public const string LockedMsg = "Confirmed sales orders are locked. Use Revise to change them.";
    public const string ConcurrencyMsg = "This document changed while you were working (shipped, invoiced, reserved or paid by someone else). Nothing was saved; review and try again.";

    private bool SameUser(string? name) => name is not null && string.Equals(name, user.UserName, StringComparison.OrdinalIgnoreCase);

    public static string? ReasonError(string? reason) => PurchasingService.ReasonError(reason);

    private async Task EventAsync(string type, int id, string ev, string? note = null)
    {
        db.DocumentEvents.Add(new DocumentEvent { DocType = type, DocumentId = id, Event = SalesRules.Trunc(ev, 80)!, Note = SalesRules.Trunc(note?.Trim(), 500) });
        await db.SaveChangesAsync();
    }

    public Task<List<DocumentEvent>> HistoryAsync(string type, int id) =>
        db.DocumentEvents.AsNoTracking().Where(e => e.DocType == type && e.DocumentId == id).OrderBy(e => e.CreatedAt).ThenBy(e => e.Id).ToListAsync();

    // ------------------------------------------------------------------ pricing

    public async Task<PriceInfo> PriceForAsync(int customerId, int itemId, DateOnly date)
    {
        var cp = await db.CustomerPrices.AsNoTracking()
            .Where(p => p.CustomerId == customerId && p.ItemId == itemId && p.EffectiveFrom <= date && (p.EffectiveTo == null || p.EffectiveTo >= date))
            .OrderByDescending(p => p.EffectiveFrom).ThenByDescending(p => p.Id).FirstOrDefaultAsync();
        if (cp is not null) return new PriceInfo(cp.UnitPrice, "Customer price");
        var price = await db.Items.AsNoTracking().Where(i => i.Id == itemId).Select(i => i.SalePrice).FirstOrDefaultAsync();
        return new PriceInfo(price, "List price");
    }

    private async Task<int?> DefaultTaxAsync(Customer? c) =>
        c?.DefaultTaxCodeId ?? await db.TaxCodes.AsNoTracking().Where(t => t.IsActive).OrderByDescending(t => t.IsDefault).ThenBy(t => t.Id).Select(t => (int?)t.Id).FirstOrDefaultAsync();

    // ------------------------------------------------------------------ shared validation

    private static void QtyErrors(decimal qty, Item item, int n, List<string> errs)
    {
        if (qty <= 0) errs.Add($"Line {n}: Quantity must be greater than zero.");
        else if (decimal.Round(qty, 4) != qty) errs.Add($"Line {n}: Quantity allows at most 4 decimals.");
        else if ((item.TrackingType == TrackingType.Serial || item.UnitOfMeasure?.IsWholeNumber == true) && qty != decimal.Truncate(qty))
            errs.Add($"Line {n}: {(item.TrackingType == TrackingType.Serial ? "Serial items" : "This unit")} must be whole numbers.");
    }

    private sealed record LineCheck(int ItemId, decimal Quantity, decimal UnitPrice, decimal DiscountPct, int TaxCodeId, decimal TaxRate);

    private async Task<List<LineCheck>?> CheckLinesAsync(List<SoLineInput> inputs, Customer? customer, DateOnly priceDate, List<string> errs,
        Func<SoLineInput, int, (decimal? MinQty, bool PriceLocked, decimal LockedPrice)>? existing = null)
    {
        if (inputs.Count == 0) { errs.Add("Add at least one line."); return null; }
        var itemIds = inputs.Select(l => l.ItemId).ToList();
        var items = await db.Items.Include(i => i.UnitOfMeasure).Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var taxIds = inputs.Where(l => l.TaxCodeId != null).Select(l => l.TaxCodeId!.Value).ToList();
        var taxes = await db.TaxCodes.Where(t => taxIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id);
        var defTax = await DefaultTaxAsync(customer);
        var defTaxRate = defTax is int dt ? (await db.TaxCodes.Where(t => t.Id == dt).Select(t => (decimal?)t.Rate).FirstOrDefaultAsync()) ?? 0m : 0m;
        var result = new List<LineCheck>();
        var n = 0;
        foreach (var l in inputs)
        {
            n++;
            if (!items.TryGetValue(l.ItemId, out var item)) { errs.Add($"Line {n}: Select an item."); continue; }
            var lock_ = existing?.Invoke(l, n) ?? (null, false, 0m);
            var isExisting = lock_.MinQty != null;
            if (!item.IsActive && !isExisting) errs.Add($"Line {n}: Item {item.Code} is inactive.");
            else if (!item.IsStockTracked) errs.Add($"Line {n}: Item {item.Code} is not stock-tracked. Use a service invoice for services.");
            QtyErrors(l.Quantity, item, n, errs);
            if (lock_.MinQty is decimal min && l.Quantity < min) errs.Add($"Line {n}: quantity cannot be below the shipped quantity {F(min)}.");
            if (l.DiscountPct < 0 || l.DiscountPct > 100) errs.Add($"Line {n}: Discount must be between 0 and 100.");
            decimal price;
            if (lock_.PriceLocked)
            {
                price = lock_.LockedPrice;
                if (l.UnitPrice is decimal up && up != price || l.DiscountPct != 0 && false) errs.Add($"Line {n}: the price cannot change after goods were shipped or invoiced.");
            }
            else if (l.UnitPrice is decimal p)
            {
                price = p;
                if (p < 0) errs.Add($"Line {n}: Unit price cannot be negative.");
                else if (decimal.Round(p, 4) != p) errs.Add($"Line {n}: Unit price allows at most 4 decimals.");
            }
            else price = customer is null ? item.SalePrice : (await PriceForAsync(customer.Id, item.Id, priceDate)).Price;
            decimal rate; int taxId;
            if (l.TaxCodeId is int tid)
            {
                if (!taxes.TryGetValue(tid, out var tc)) { errs.Add($"Line {n}: Select a tax code."); continue; }
                if (!tc.IsActive && !isExisting) errs.Add($"Line {n}: Tax code {tc.Code} is inactive.");
                rate = tc.Rate; taxId = tid;
            }
            else if (defTax is int d) { rate = defTaxRate; taxId = d; }
            else { errs.Add($"Line {n}: Select a tax code."); continue; }
            result.Add(new LineCheck(l.ItemId, l.Quantity, price, l.DiscountPct, taxId, rate));
        }
        return errs.Count > 0 ? null : result;
    }

    // ------------------------------------------------------------------ quotations

    public async Task ExpireQuotationsAsync()
    {
        var t = Today;
        await db.Quotations.Where(q => (q.Status == QuotationStatus.Sent || q.Status == QuotationStatus.Draft) && q.ValidUntil < t)
            .ExecuteUpdateAsync(u => u.SetProperty(q => q.Status, QuotationStatus.Expired));
    }

    public async Task<Res> SaveQuotationAsync(QuoteInput inp)
    {
        var errs = new List<string>();
        Quotation? q = null;
        if (inp.Id is int id)
        {
            q = await db.Quotations.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id);
            if (q is null) return Res.Fail("Quotation not found.");
            if (q.Status != QuotationStatus.Draft) return Res.Fail("Only draft quotations can be edited.");
        }
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == inp.CustomerId);
        if (customer is null) errs.Add("Select a customer.");
        else if (!customer.IsActive && q is null) errs.Add($"Customer {customer.Name} is inactive and cannot receive new quotations or orders.");
        var date = inp.QuotationDate ?? Today;
        if (inp.WarehouseId is not int qw || !await db.Warehouses.AnyAsync(w => w.Id == qw && w.IsActive)) errs.Add("Select an active delivery warehouse.");
        if (inp.ValidUntil is null) errs.Add("Enter the valid-until date.");
        else if (inp.ValidUntil < date) errs.Add("Valid-until date cannot be before the quotation date.");
        var lines = await CheckLinesAsync(inp.Lines, customer, date, errs);
        if (errs.Count > 0 || lines is null) return Res.Fail(errs);

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            if (q is null) { q = new Quotation { Status = QuotationStatus.Draft }; db.Quotations.Add(q); }
            else
            {
                if (inp.RowVersion is { Length: > 0 }) db.Entry(q).Property(x => x.RowVersion).OriginalValue = inp.RowVersion;
                foreach (var old in q.Lines.ToList()) db.QuotationLines.Remove(old);
            }
            q.CustomerId = inp.CustomerId; q.QuotationDate = date; q.ValidUntil = inp.ValidUntil!.Value; q.WarehouseId = inp.WarehouseId; q.Note = inp.Note?.Trim();
            var no = 0;
            foreach (var l in lines)
                q.Lines.Add(new QuotationLine { LineNo = ++no, ItemId = l.ItemId, Quantity = l.Quantity, UnitPrice = l.UnitPrice, DiscountPct = l.DiscountPct, TaxCodeId = l.TaxCodeId, TaxRate = l.TaxRate });
            var (net, tax) = SalesRules.Totals(q.Lines.Select(l => (l.Quantity, l.NetUnitPrice, l.TaxRate)));
            q.Net = net; q.Tax = tax; q.Total = net + tax;
            var isNew = string.IsNullOrEmpty(q.Number);
            if (isNew) q.Number = await stock.NextNumberAsync("QT");
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            await EventAsync("QT", q.Id, isNew ? "Created" : "Saved");
            return Res.Success(q.Id, q.Number);
        }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); return Res.Fail(ConcurrencyMsg); }
    }

    public async Task<Res> QuotationActionAsync(int id, string action, string? reason)
    {
        var q = await db.Quotations.Include(x => x.Lines).Include(x => x.Customer).FirstOrDefaultAsync(x => x.Id == id);
        if (q is null) return Res.Fail("Quotation not found.");
        if (q.Status is QuotationStatus.Sent or QuotationStatus.Draft && q.ValidUntil < Today) { q.Status = QuotationStatus.Expired; await db.SaveChangesAsync(); }
        switch (action)
        {
            case "send":
                if (q.Status != QuotationStatus.Draft) return Res.Fail("Only draft quotations can be sent.");
                q.Status = QuotationStatus.Sent; await EventAsync("QT", id, "Quotation sent"); break;
            case "accept":
                if (q.Status != QuotationStatus.Sent) return Res.Fail("Only sent quotations can be accepted.");
                q.Status = QuotationStatus.Accepted; await EventAsync("QT", id, "Quotation accepted"); break;
            case "reject":
                if (q.Status is not (QuotationStatus.Sent or QuotationStatus.Draft)) return Res.Fail("Only draft or sent quotations can be rejected.");
                if (ReasonError(reason) is { } e) return Res.Fail(e);
                q.Status = QuotationStatus.Rejected; q.StatusReason = reason!.Trim(); await EventAsync("QT", id, "Quotation rejected", reason); break;
            case "convert":
                if (q.Status != QuotationStatus.Accepted) return Res.Fail(q.Status == QuotationStatus.Expired ? "The quotation has expired." : "Only accepted quotations can be converted to an order.");
                if (q.WarehouseId is null) return Res.Fail("Edit the quotation and select a delivery warehouse before converting it.");
                var inp = new SoInput
                {
                    CustomerId = q.CustomerId, OrderDate = Today, QuotationId = q.Id, CustomerReference = q.Number,
                    WarehouseId = q.WarehouseId ?? 0,
                    Lines = q.Lines.OrderBy(l => l.LineNo).Select(l => new SoLineInput { ItemId = l.ItemId, Quantity = l.Quantity, UnitPrice = l.UnitPrice, DiscountPct = l.DiscountPct, TaxCodeId = l.TaxCodeId }).ToList(),
                };
                var qid = q.Id; var qn = q.Number;
                db.ChangeTracker.Clear();
                var res = await SaveOrderAsync(inp, false, null);
                if (!res.Ok) return res;
                var fresh = await db.Quotations.FirstAsync(x => x.Id == qid);
                fresh.Status = QuotationStatus.Converted; fresh.SalesOrderId = res.Id;
                await EventAsync("QT", qid, $"Converted to {res.Number}");
                return res;
            default: return Res.Fail("Unknown action.");
        }
        return Res.Success(id, q.Number);
    }

    // ------------------------------------------------------------------ sales orders

    private static readonly SalesOrderStatus[] Editable = [SalesOrderStatus.Draft];

    public async Task<Res> SaveOrderAsync(SoInput inp, bool submit, string? revisionReason, SalesActor? actor = null)
    {
        var errs = new List<string>();
        SalesOrder? so = null;
        if (inp.Id is int id)
        {
            so = await db.SalesOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id);
            if (so is null) return Res.Fail("Sales order not found.");
            if (so.Status != SalesOrderStatus.Draft) return Res.Fail(LockedMsg);
        }
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == inp.CustomerId);
        if (customer is null) errs.Add("Select a customer.");
        else if (!customer.IsActive && so is null) errs.Add($"Customer {customer.Name} is inactive and cannot receive new quotations or orders.");
        var date = inp.OrderDate ?? Today;
        if (date > Today) errs.Add("Order date cannot be in the future.");
        if (inp.RequestedDate is DateOnly rd && rd < date) errs.Add("Requested date cannot be before the order date.");
        var shipped = so?.Lines.Where(l => !l.IsDeleted).Any(l => l.ShippedQuantity > 0) == true;
        if (inp.WarehouseId == 0 || !await db.Warehouses.AnyAsync(w => w.Id == inp.WarehouseId && (w.IsActive || so != null && w.Id == so.WarehouseId))) errs.Add("Select a warehouse.");
        else if (shipped && so!.WarehouseId != inp.WarehouseId) errs.Add("The warehouse cannot be changed after goods were shipped.");
        if (inp.ShipToId is int st && !await db.CustomerShipTos.AnyAsync(s => s.Id == st && s.CustomerId == inp.CustomerId)) errs.Add("Select a ship-to address of this customer.");

        // Lines that belong to another order are rejected, never skipped.
        var ownLines = so?.Lines.Where(l => !l.IsDeleted).ToDictionary(l => l.Id) ?? [];
        var n0 = 0;
        foreach (var l in inp.Lines)
        {
            n0++;
            if (l.Id is int lid && !ownLines.ContainsKey(lid)) errs.Add($"Line {n0}: This line does not belong to sales order {so?.Number}.");
        }
        if (so is not null)
        {
            var kept = inp.Lines.Where(l => l.Id != null).Select(l => l.Id!.Value).ToHashSet();
            foreach (var ol in ownLines.Values.Where(l => !kept.Contains(l.Id) && (l.ShippedQuantity > 0 || l.InvoicedQuantity > 0)))
                errs.Add($"Line {ol.LineNo}: this line has shipped or invoiced goods and cannot be removed.");
        }
        var lines = await CheckLinesAsync(inp.Lines, customer, date, errs, (l, n) =>
        {
            if (l.Id is int lid && ownLines.TryGetValue(lid, out var ol))
                return (ol.ShippedQuantity + ol.CancelledQuantity, ol.ShippedQuantity > 0 || ol.InvoicedQuantity > 0, ol.UnitPrice);
            return (null, false, 0m);
        });
        if (so is not null && so.Revision > 1 && string.IsNullOrWhiteSpace(revisionReason) && false) errs.Add("Enter a reason.");
        if (errs.Count > 0 || lines is null) return Res.Fail(errs);

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            if (so is null) { so = new SalesOrder { Status = SalesOrderStatus.Draft }; db.SalesOrders.Add(so); }
            else if (inp.RowVersion is { Length: > 0 }) db.Entry(so).Property(x => x.RowVersion).OriginalValue = inp.RowVersion;
            so.CustomerId = inp.CustomerId; so.OrderDate = date; so.RequestedDate = inp.RequestedDate; so.WarehouseId = inp.WarehouseId; so.ShipToId = inp.ShipToId;
            so.PaymentTerm = inp.PaymentTerm ?? customer!.PaymentTerm; so.CustomerReference = SalesRules.Trunc(inp.CustomerReference?.Trim(), 60);
            so.Note = inp.Note?.Trim(); so.QuotationId ??= inp.QuotationId;
            var kept2 = inp.Lines.Where(l => l.Id != null).Select(l => l.Id!.Value).ToHashSet();
            foreach (var old in so.Lines.Where(l => !l.IsDeleted && !kept2.Contains(l.Id)).ToList()) db.SalesOrderLines.Remove(old);
            var no = 0;
            for (var i = 0; i < inp.Lines.Count; i++)
            {
                var src = inp.Lines[i]; var chk = lines[i];
                var line = src.Id is int lid ? ownLines[lid] : new SalesOrderLine();
                if (src.Id is null) so.Lines.Add(line);
                line.LineNo = ++no; line.ItemId = chk.ItemId; line.Quantity = chk.Quantity; line.UnitPrice = chk.UnitPrice; line.DiscountPct = chk.DiscountPct;
                line.TaxCodeId = chk.TaxCodeId; line.TaxRate = chk.TaxRate;
            }
            SalesRules.Recompute(so);
            var isNew = string.IsNullOrEmpty(so.Number);
            if (isNew) so.Number = await stock.NextNumberAsync("SO");
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            await EventAsync("SO", so.Id, isNew ? "Created" : "Saved");
        }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); return Res.Fail(ConcurrencyMsg); }

        if (!submit) return Res.Success(so.Id, so.Number);
        return await SubmitAsync(so.Id);
    }

    /// <summary>Why this order needs approval (empty = it can be confirmed directly).</summary>
    public List<string> ApprovalReasons(SalesOrder so)
    {
        var r = new List<string>();
        foreach (var l in so.Lines.Where(l => !l.IsDeleted).OrderBy(l => l.LineNo))
            if (l.DiscountPct > policy.DiscountLimit) r.Add($"line {l.LineNo} discount {l.DiscountPct:0.##}% is above {policy.DiscountLimit:0.##}%");
        if (so.Total > policy.ApprovalLimit) r.Add($"the total ({M(so.Total)}) is above {M(policy.ApprovalLimit)}");
        return r;
    }

    public async Task<Res> SubmitAsync(int id)
    {
        var so = await db.SalesOrders.Include(x => x.Lines).Include(x => x.Customer).FirstOrDefaultAsync(x => x.Id == id);
        if (so is null) return Res.Fail("Sales order not found.");
        if (so.Status is not (SalesOrderStatus.Draft or SalesOrderStatus.Rejected)) return Res.Fail("Only draft orders can be submitted.");
        var reasons = ApprovalReasons(so);
        if (reasons.Count > 0)
        {
            so.Status = SalesOrderStatus.PendingApproval;
            so.ApprovalReason = SalesRules.Trunc("This order needs approval because " + string.Join("; ", reasons) + ".", 250);
            so.SubmittedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await EventAsync("SO", id, "Submitted for approval", so.ApprovalReason);
            return Res.Success(id, so.Number);
        }
        so.ApprovalReason = null;
        await EventAsync("SO", id, "Submitted");
        return await ConfirmAsync(id);
    }

    public async Task<Res> ApproveAsync(int id, SalesActor actor)
    {
        var so = await db.SalesOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id);
        if (so is null) return Res.Fail("Sales order not found.");
        if (so.Status != SalesOrderStatus.PendingApproval) return Res.Fail("This order is not waiting for approval.");
        if (SameUser(so.CreatedBy)) return Res.Fail("You created this order, so you cannot approve it. Ask another approver.");
        if (so.Total > policy.HighLimit && !actor.IsHigh)
            return Res.Fail($"This total ({M(so.Total)}) is above {M(policy.HighLimit)}. It needs approval by an Administrator or Finance approver.");
        await EventAsync("SO", id, "Approved");
        return await ConfirmAsync(id);
    }

    public async Task<Res> RejectAsync(int id, string? reason)
    {
        var so = await db.SalesOrders.FirstOrDefaultAsync(x => x.Id == id);
        if (so is null) return Res.Fail("Sales order not found.");
        if (so.Status != SalesOrderStatus.PendingApproval) return Res.Fail("This order is not waiting for approval.");
        if (ReasonError(reason) is { } e) return Res.Fail(e);
        so.Status = SalesOrderStatus.Rejected; so.StatusReason = reason!.Trim();
        await db.SaveChangesAsync();
        await EventAsync("SO", id, "Rejected", reason);
        return Res.Success(id, so.Number);
    }

    public async Task<Res> RecallAsync(int id)
    {
        var so = await db.SalesOrders.FirstOrDefaultAsync(x => x.Id == id);
        if (so is null) return Res.Fail("Sales order not found.");
        if (so.Status != SalesOrderStatus.PendingApproval) return Res.Fail("Only orders pending approval can be recalled.");
        if (!SameUser(so.CreatedBy)) return Res.Fail("Only the person who created this order can recall it.");
        so.Status = SalesOrderStatus.Draft;
        await db.SaveChangesAsync();
        await EventAsync("SO", id, "Recalled to draft");
        return Res.Success(id, so.Number);
    }

    // ------------------------------------------------------------------ credit control

    /// <summary>Uninvoiced value of an order (shipped-not-invoiced plus not yet shipped), incl. tax.</summary>
    private static decimal OpenValue(IEnumerable<SalesOrderLine> lines) =>
        lines.Where(l => !l.IsDeleted).Sum(l => Math.Max(0, l.Quantity - l.CancelledQuantity - l.InvoicedQuantity - l.ReturnedQuantity) * l.NetUnitPrice * (1 + l.TaxRate / 100m));

    public async Task<decimal> BalanceAsync(int customerId)
    {
        var inv = await db.CustomerInvoices.AsNoTracking().Where(i => i.CustomerId == customerId && (i.Status == CustomerInvoiceStatus.Posted || i.Status == CustomerInvoiceStatus.PartiallyPaid))
            .Select(i => i.Total - i.PaidAmount - i.CreditedAmount).ToListAsync();
        var cn = await db.CreditNotes.AsNoTracking().Where(c => c.CustomerId == customerId).Select(c => c.Total - c.AppliedAmount - c.RefundedAmount).ToListAsync();
        return inv.Sum() - cn.Sum();
    }

    public async Task<CreditPosition> CreditPositionAsync(SalesOrder so)
    {
        var c = await db.Customers.AsNoTracking().FirstAsync(x => x.Id == so.CustomerId);
        var balance = await BalanceAsync(c.Id);
        var others = await db.SalesOrderLines.AsNoTracking()
            .Where(l => l.SalesOrder!.CustomerId == c.Id && l.SalesOrderId != so.Id && ReservationService.Reserving.Contains(l.SalesOrder.Status) || l.SalesOrder!.CustomerId == c.Id && l.SalesOrderId != so.Id && l.SalesOrder.Status == SalesOrderStatus.Shipped)
            .ToListAsync();
        var open = OpenValue(others);
        var mine = OpenValue(so.Lines);
        var reasons = new List<string>();
        if (c.CreditLimit <= 0) reasons.Add("Customer has no credit (limit 0): payment is required before shipment.");
        else if (balance + open + mine > c.CreditLimit)
            reasons.Add($"Order total plus open balance ({M(balance + open + mine)}) exceeds the credit limit {M(c.CreditLimit)} by {M(balance + open + mine - c.CreditLimit)}.");
        var cutoff = Today.AddDays(-policy.OverdueDays);
        var overdue = await db.CustomerInvoices.AsNoTracking()
            .Where(i => i.CustomerId == c.Id && (i.Status == CustomerInvoiceStatus.Posted || i.Status == CustomerInvoiceStatus.PartiallyPaid) && i.DueDate < cutoff && i.Total - i.PaidAmount - i.CreditedAmount > 0)
            .OrderBy(i => i.DueDate).Select(i => new { i.Number, i.DueDate }).ToListAsync();
        if (overdue.Count > 0)
            reasons.Add($"Customer has invoices overdue by more than {policy.OverdueDays} days ({string.Join(", ", overdue.Select(o => $"{o.Number}, {Today.DayNumber - o.DueDate.DayNumber} days"))}).");
        if (c.IsOnCreditHold) reasons.Add("Customer is marked Credit hold.");
        return new CreditPosition(c.CreditLimit, balance, open, mine, reasons);
    }

    /// <summary>Credit check and reservation after submit/approval (also after a revision).</summary>
    private async Task<Res> ConfirmAsync(int id)
    {
        var so = await db.SalesOrders.Include(x => x.Lines).FirstAsync(x => x.Id == id);
        CreditPosition pos;
        var itemIds = so.Lines.Where(l => !l.IsDeleted).Select(l => l.ItemId).Distinct().OrderBy(i => i).ToList();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            // Serialise per customer so concurrent confirmations cannot both pass the credit limit.
            await stock.LockAsync("erp-ar-" + so.CustomerId);
            foreach (var i in itemIds) await stock.LockAsync("erp-item-" + i);
            pos = await CreditPositionAsync(so);
            so.ReleaseReason = null;
            if (pos.Reasons.Count > 0)
            {
                so.Status = SalesOrderStatus.OnCreditHold;
                so.CreditHoldReasons = SalesRules.Trunc(string.Join("\n", pos.Reasons), 1000);
            }
            else
            {
                so.CreditHoldReasons = null;
                so.Status = SalesOrderStatus.Confirmed;
                so.Status = SalesRules.ActiveStatus(so);
            }
            await db.SaveChangesAsync();
            await reservations.FillCoreAsync(itemIds);
            await tx.CommitAsync();
        }
        catch (Exception ex) when (ex is DbUpdateException or StockService.StockBusyException)
        {
            db.ChangeTracker.Clear();
            return Res.Fail(ConcurrencyMsg);
        }
        if (pos.Reasons.Count > 0) await EventAsync("SO", id, "Put on credit hold", string.Join(" ", pos.Reasons));
        else await EventAsync("SO", id, "Confirmed");
        var res = Res.Success(id, so.Number);
        if (pos.Reasons.Count > 0) res.Warnings = pos.Reasons;
        return res;
    }

    public async Task<Res> ReleaseHoldAsync(int id, string? reason, SalesActor actor)
    {
        var so = await db.SalesOrders.Include(x => x.Lines).Include(x => x.Customer).FirstOrDefaultAsync(x => x.Id == id);
        if (so is null) return Res.Fail("Sales order not found.");
        if (so.Status != SalesOrderStatus.OnCreditHold) return Res.Fail("This order is not on credit hold.");
        if (ReasonError(reason) is not null) return Res.Fail("Enter a reason to release this credit hold.");
        if (SameUser(so.CreatedBy)) return Res.Fail("You created this order, so someone else must release the credit hold.");
        if (so.Customer!.IsOnCreditHold) return Res.Fail("Customer is marked Credit hold. Remove the flag on the customer first (Receivables.Manage or MasterData.Manage).");
        if (so.Total > policy.ReleaseLimit && !actor.CanReleaseHigh)
            return Res.Fail($"You can release holds up to {M(policy.ReleaseLimit)}. Above that, a Receivables collector or Administrator must release it.");
        so.Status = SalesRules.ActiveStatus(so);
        so.ReleaseReason = reason!.Trim();
        await db.SaveChangesAsync();
        await EventAsync("SO", id, "Credit hold released", reason);
        return Res.Success(id, so.Number);
    }

    public async Task<Res> SetCustomerHoldAsync(int customerId, bool on, string? reason)
    {
        var c = await db.Customers.FirstOrDefaultAsync(x => x.Id == customerId);
        if (c is null) return Res.Fail("Customer not found.");
        if (on && ReasonError(reason) is { } e) return Res.Fail(e);
        c.IsOnCreditHold = on; c.CreditHoldReason = on ? reason!.Trim() : null;
        await db.SaveChangesAsync();
        return Res.Success(c.Id);
    }

    public async Task<Res> SaveCreditTermsAsync(int customerId, decimal limit, PaymentTerm term, int? taxCodeId)
    {
        var c = await db.Customers.FirstOrDefaultAsync(x => x.Id == customerId);
        if (c is null) return Res.Fail("Customer not found.");
        if (limit < 0) return Res.Fail("Credit limit cannot be negative.");
        if (taxCodeId is int t && !await db.TaxCodes.AnyAsync(x => x.Id == t)) return Res.Fail("Select a tax code.");
        c.CreditLimit = limit; c.PaymentTerm = term; c.PaymentTermsDays = PaymentTerms.Days(term); c.DefaultTaxCodeId = taxCodeId;
        await db.SaveChangesAsync();
        return Res.Success(c.Id);
    }

    // ------------------------------------------------------------------ lifecycle actions

    private async Task ReleaseReservationsAsync(SalesOrder so)
    {
        var itemIds = so.Lines.Where(l => !l.IsDeleted).Select(l => l.ItemId).Distinct().OrderBy(i => i).ToList();
        foreach (var l in so.Lines) l.ReservedQuantity = 0;
        await db.SaveChangesAsync();
        await reservations.FillAsync(itemIds);
    }

    public async Task<Res> CancelAsync(int id, string? reason)
    {
        var so = await db.SalesOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id);
        if (so is null) return Res.Fail("Sales order not found.");
        if (so.Status is SalesOrderStatus.Cancelled or SalesOrderStatus.Closed or SalesOrderStatus.Invoiced or SalesOrderStatus.Shipped) return Res.Fail("This order can no longer be cancelled.");
        if (so.Lines.Any(l => !l.IsDeleted && l.ShippedQuantity > 0)) return Res.Fail("Cannot cancel: goods have already been shipped. Close the order short instead.");
        if (ReasonError(reason) is { } e) return Res.Fail(e);
        so.Status = SalesOrderStatus.Cancelled; so.StatusReason = reason!.Trim();
        try { await ReleaseReservationsAsync(so); }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); return Res.Fail(ConcurrencyMsg); }
        await EventAsync("SO", id, "Cancelled", reason);
        return Res.Success(id, so.Number);
    }

    public async Task<Res> CloseShortAsync(int id, string? reason)
    {
        var so = await db.SalesOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id);
        if (so is null) return Res.Fail("Sales order not found.");
        if (so.Status is not (SalesOrderStatus.PartiallyShipped or SalesOrderStatus.Confirmed or SalesOrderStatus.OnCreditHold)) return Res.Fail("Only orders with outstanding quantities can be closed short.");
        if (!so.Lines.Any(l => !l.IsDeleted && l.ShippedQuantity > 0)) return Res.Fail("Nothing was shipped yet. Cancel the order instead.");
        if (ReasonError(reason) is { } e) return Res.Fail(e);
        foreach (var l in so.Lines.Where(l => !l.IsDeleted)) l.CancelledQuantity += l.Outstanding;
        so.ClosedShort = true; so.Status = SalesOrderStatus.Closed; so.StatusReason = reason!.Trim();
        SalesRules.Recompute(so);
        try { await ReleaseReservationsAsync(so); }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); return Res.Fail(ConcurrencyMsg); }
        await EventAsync("SO", id, "Closed short", reason);
        return Res.Success(id, so.Number);
    }

    public async Task<Res> CloseAsync(int id)
    {
        var so = await db.SalesOrders.FirstOrDefaultAsync(x => x.Id == id);
        if (so is null) return Res.Fail("Sales order not found.");
        if (so.Status is not (SalesOrderStatus.Shipped or SalesOrderStatus.Invoiced)) return Res.Fail("Only shipped or invoiced orders can be closed.");
        so.Status = SalesOrderStatus.Closed;
        await db.SaveChangesAsync();
        await EventAsync("SO", id, "Closed");
        return Res.Success(id, so.Number);
    }

    public async Task<Res> ReviseAsync(int id, string? reason)
    {
        var so = await db.SalesOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id);
        if (so is null) return Res.Fail("Sales order not found.");
        if (so.Status is not (SalesOrderStatus.Confirmed or SalesOrderStatus.OnCreditHold or SalesOrderStatus.PartiallyShipped or SalesOrderStatus.Rejected)) return Res.Fail("Only confirmed orders can be revised.");
        if (ReasonError(reason) is { } e) return Res.Fail(e);
        so.Status = SalesOrderStatus.Draft; so.Revision++; so.CreditHoldReasons = null;
        try { await ReleaseReservationsAsync(so); }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); return Res.Fail(ConcurrencyMsg); }
        await EventAsync("SO", id, $"Revised to rev {so.Revision}", reason);
        return Res.Success(id, so.Number);
    }

    public async Task<Res> DeleteDraftAsync(int id)
    {
        var so = await db.SalesOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id);
        if (so is null) return Res.Fail("Sales order not found.");
        if (so.Status != SalesOrderStatus.Draft || so.Revision > 1 || so.Lines.Any(l => l.ShippedQuantity > 0)) return Res.Fail("Only unrevised draft orders can be deleted.");
        so.Status = SalesOrderStatus.Cancelled; so.StatusReason = "Draft deleted";
        await db.SaveChangesAsync();
        await EventAsync("SO", id, "Draft deleted");
        return Res.Success(id, so.Number);
    }
}
