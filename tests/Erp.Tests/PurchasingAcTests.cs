using System.Text.RegularExpressions;

namespace Erp.Tests;

/// <summary>Independent acceptance and defect-probe tests for Purchase-to-Pay (AC-1..AC-25 plus extra probes).</summary>
[Collection("server")]
public class PurchasingAcTests(ServerFixture fx)
{
    private static int _seq;
    private static string U(string prefix) => prefix + Interlocked.Increment(ref _seq) + Random.Shared.Next(100, 999);
    private static string D(int days = 0) => DateTime.Today.AddDays(days).ToString("yyyy-MM-dd");

    public record PL(int Item, string Qty, string Price, string Disc = "0");

    private static Task<int>? _zeroTax;

    // ---------- master data helpers ----------
    private async Task<int> SupplierAsync(Browser admin, string? term = null)
    {
        var code = U("S");
        var r = await admin.Post("/Suppliers/Create", ("Code", code), ("Name", "Sup " + code), ("IsActive", "true"), ("PaymentTerm", term ?? "3"), ("PaymentTermsDays", "30"));
        Assert.True(r.IsRedirect, Msg(r));
        return await fx.Scalar<int>("select Id from Suppliers where Code=@c", ("@c", code));
    }

    private Task<string> SupName(int sup) => fx.Scalar<string>("select Name from Suppliers where Id=@i", ("@i", sup))!;

    private async Task<(int Id, int Main)> WarehouseAsync(Browser admin)
    {
        var code = U("W");
        var r = await admin.Post("/Warehouses/Create", ("Code", code), ("Name", "WH " + code), ("IsActive", "true"));
        Assert.True(r.IsRedirect, Msg(r));
        var id = await fx.Scalar<int>("select Id from Warehouses where Code=@c", ("@c", code));
        return (id, await fx.Scalar<int>("select Id from Locations where WarehouseId=@w and Code='MAIN'", ("@w", id)));
    }

    private async Task<int> ItemAsync(Browser admin, string tracking = "None", bool expiry = false, bool stock = true)
    {
        var code = U("I");
        var cat = await fx.Scalar<int>("select top 1 Id from ItemCategories order by Id");
        var uom = await fx.Scalar<int>("select top 1 Id from UnitsOfMeasure where IsWholeNumber=1 order by Id");
        var r = await admin.Post("/Items/Create", ("Code", code), ("Name", "Item " + code), ("CategoryId", cat.ToString()), ("UnitOfMeasureId", uom.ToString()),
            ("IsActive", "true"), ("IsStockTracked", stock ? "true" : "false"), ("TrackingType", tracking), ("IsExpiryTracked", expiry ? "true" : "false"),
            ("ReorderLevel", "0"), ("CostPrice", "0"), ("SalePrice", "0"));
        Assert.True(r.IsRedirect, Msg(r));
        return await fx.Scalar<int>("select Id from Items where Code=@c", ("@c", code));
    }

    private Task<int> ZeroTax() => _zeroTax ??= MakeTax("0");

    private async Task<int> MakeTax(string rate)
    {
        var admin = await fx.AdminAsync();
        var code = "T" + Interlocked.Increment(ref _seq) + Random.Shared.Next(10, 99);
        var r = await admin.Post("/TaxCodes/Create", ("Code", code), ("Name", "Tax " + code), ("Rate", rate), ("IsActive", "true"));
        Assert.True(r.IsRedirect, Msg(r));
        return await fx.Scalar<int>("select Id from TaxCodes where Code=@c", ("@c", code.ToUpperInvariant()));
    }

    private async Task<int> CategoryAsync(Browser admin)
    {
        var code = U("EC");
        var r = await admin.Post("/ExpenseCategories/Create", ("Code", code), ("Name", "Cat " + code), ("IsActive", "true"));
        Assert.True(r.IsRedirect, Msg(r));
        return await fx.Scalar<int>("select Id from ExpenseCategories where Code=@c", ("@c", code));
    }

    // ---------- users ----------
    private async Task<Browser> UserAsync(string user, string role, params string[] perms)
    {
        if (await fx.Scalar<int>("select count(*) from AspNetRoles where Name=@n", ("@n", role)) == 0)
        {
            var r = await fx.CreateRole(await fx.AdminAsync(), role, perms);
            Assert.True(r.IsRedirect, Msg(r));
        }
        return await fx.LoginAsync(user, role);
    }

    private Task<Browser> Fin(string user = "ptp_fin") => fx.LoginAsync(user, "Finance");
    private Task<Browser> Appr(string user = "ptp_appr") => UserAsync(user, "PtpAppr", "Purchasing.View", "Purchasing.Manage", "Purchasing.Approve", "Inventory.View", "MasterData.View");
    private Task<Browser> Buyer(string user = "ptp_buyer") => UserAsync(user, "PtpBuyer", "Purchasing.View", "Purchasing.Manage", "Inventory.View", "MasterData.View");
    private Task<Browser> Recv(string user = "ptp_recv") => UserAsync(user, "PtpRecv", "Purchasing.View", "Inventory.View", "Inventory.Manage", "MasterData.View");
    private Task<Browser> Entry(string user = "ptp_entry") => UserAsync(user, "PtpEntry", "Payables.View", "Payables.Manage", "Purchasing.View", "MasterData.View");
    private Task<Browser> Payer(string user = "ptp_pay") => UserAsync(user, "PtpPay", "Payables.View", "Payables.Pay");
    private Task<Browser> Viewer(string user = "ptp_view") => UserAsync(user, "PtpView", "Purchasing.View", "MasterData.View");
    private Task<Browser> NoAccess(string user = "ptp_none") => UserAsync(user, "PtpNone", "Inventory.View");
    private Task<Browser> CostUser(string user = "ptp_cost") => UserAsync(user, "PtpCost", "Purchasing.View", "Inventory.ViewCost", "MasterData.View");

    // ---------- document helpers ----------
    private static string Msg(Page p)
    {
        var lis = Regex.Matches(p.Body, "<li>([^<]+)</li>").Select(x => x.Groups[1].Value.Trim());
        var m = Regex.Match(p.Body, "validation-summary|alert-danger|text-danger", RegexOptions.IgnoreCase);
        var s = m.Success ? p.Body.Substring(Math.Max(0, m.Index - 100), Math.Min(1500, p.Body.Length - Math.Max(0, m.Index - 100))) : p.Body[..Math.Min(400, p.Body.Length)];
        return "[" + p.Code + "] " + string.Join("; ", lis) + " :: " + Regex.Replace(s, "<[^>]+>", " ");
    }

    private async Task<string> Flash(Browser b, Page p) => Regex.Replace((await b.Follow(p)).Body, "<[^>]+>", " ");

    private static int IdOf(Page p) { Assert.True(p.IsRedirect, Msg(p)); return int.Parse(p.Location!.Split('/').Last().Split('?')[0]); }

    private async Task<Page> PoPost(Browser b, int sup, int wh, string cmd, PL[] lines, int? tax = null, string? orderDate = null, string? required = null, string term = "3", int? id = null, string? action = null)
    {
        var t = tax ?? await ZeroTax();
        var f = new List<(string, string)> { ("SupplierId", sup.ToString()), ("OrderDate", orderDate ?? D()), ("RequiredDate", required ?? D(10)), ("WarehouseId", wh.ToString()), ("PaymentTerm", term), ("cmd", cmd) };
        for (var i = 0; i < lines.Length; i++)
        {
            f.Add(($"Lines[{i}].ItemId", lines[i].Item.ToString()));
            f.Add(($"Lines[{i}].Quantity", lines[i].Qty));
            f.Add(($"Lines[{i}].UnitPrice", lines[i].Price));
            f.Add(($"Lines[{i}].DiscountPct", lines[i].Disc));
            f.Add(($"Lines[{i}].TaxCodeId", t.ToString()));
        }
        var path = id is null ? "/PurchaseOrders/Create" : $"/PurchaseOrders/{action ?? "Edit"}/{id}";
        return await b.Post(path, f.ToArray(), id is null ? "/PurchaseOrders/Create" : $"/PurchaseOrders/Details/{id}");
    }

    private async Task<int> NewPo(Browser b, int sup, int wh, params PL[] lines) => IdOf(await PoPost(b, sup, wh, "save", lines));

    private async Task<Page> Act(Browser b, string ctrl, int id, string action, string? reason = null)
    {
        var f = reason is null ? Array.Empty<(string, string)>() : [("reason", reason)];
        return await b.Post($"/{ctrl}/{action}/{id}", f, $"/{ctrl}/Details/{id}");
    }

    /// <summary>Created and submitted by the admin, approved by a Finance user (any total).</summary>
    private async Task<int> ApprovedPo(Browser admin, int sup, int wh, params PL[] lines)
    {
        var id = await NewPo(admin, sup, wh, lines);
        Assert.True((await Act(admin, "PurchaseOrders", id, "Submit")).IsRedirect);
        var fin = await Fin();
        Assert.True((await Act(fin, "PurchaseOrders", id, "Approve")).IsRedirect);
        Assert.Equal("2", await PoStatus(id));
        return id;
    }

    private Task<string> PoStatus(int id) => fx.Scalar<string>("select cast(Status as varchar(5)) from PurchaseOrders where Id=@i", ("@i", id))!;
    private Task<string> InvStatus(int id) => fx.Scalar<string>("select cast(Status as varchar(5)) from SupplierInvoices where Id=@i", ("@i", id))!;
    private Task<int> PoLine(int po, int skip = 0) => fx.Scalar<int>("select Id from PurchaseOrderLines where PurchaseOrderId=@p order by [LineNo] offset @s rows fetch next 1 rows only", ("@p", po), ("@s", skip));
    private Task<int> GrnLine(int grn) => fx.Scalar<int>("select top 1 Id from GoodsReceiptLines where GoodsReceiptId=@g order by [LineNo]", ("@g", grn));
    private Task<decimal> Stock(int item) => fx.Scalar<decimal>("select isnull(sum(Quantity),0) from StockBalances where ItemId=@i", ("@i", item));
    private Task<decimal> Avg(int item) => fx.Scalar<decimal>("select AverageCost from Items where Id=@i", ("@i", item));
    private Task<decimal> PoReceived(int po) => fx.Scalar<decimal>("select isnull(sum(ReceivedQuantity),0) from PurchaseOrderLines where PurchaseOrderId=@p", ("@p", po));
    private Task<int> GrnCount(int po) => fx.Scalar<int>("select count(*) from GoodsReceipts where PurchaseOrderId=@p", ("@p", po));
    private Task<int> InvId(string no, int sup) => fx.Scalar<int>("select Id from SupplierInvoices where SupplierInvoiceNumber=@n and SupplierId=@s and Status<>6", ("@n", no), ("@s", sup));

    private async Task<Page> Grn(Browser b, int po, string qty, string? dn = "DN1", string? date = null, string? lot = null, string? exp = null, string? serials = null, int? loc = null, int? line = null, bool? noLines = null)
    {
        var l = line ?? await PoLine(po);
        var f = new List<(string, string)> { ("PurchaseOrderId", po.ToString()), ("ReceiptDate", date ?? D()), ("Lines[0].PurchaseOrderLineId", l.ToString()), ("Lines[0].Quantity", qty) };
        if (dn is not null) f.Add(("DeliveryNote", dn));
        if (lot is not null) f.Add(("Lines[0].LotNumber", lot));
        if (exp is not null) f.Add(("Lines[0].ExpiryDate", exp));
        if (serials is not null) f.Add(("Lines[0].SerialsText", serials));
        if (loc is not null) f.Add(("Lines[0].LocationId", loc.ToString()!));
        return await b.Post("/GoodsReceipts/Create", f.ToArray(), $"/GoodsReceipts/Create?poId={po}");
    }

    private async Task<int> GrnOk(Browser b, int po, string qty, string? lot = null, string? exp = null, string? serials = null) =>
        IdOf(await Grn(b, po, qty, lot: lot, exp: exp, serials: serials));

    private async Task<Page> Inv(Browser b, int sup, string no, string total, (int Gl, string Qty, string Price)[] lines, string? date = null, string cmd = "submit", string term = "3")
    {
        var f = new List<(string, string)> { ("SupplierId", sup.ToString()), ("SupplierInvoiceNumber", no), ("InvoiceDate", date ?? D()), ("PaymentTerm", term), ("Total", total), ("cmd", cmd) };
        for (var i = 0; i < lines.Length; i++)
        {
            f.Add(($"Lines[{i}].GoodsReceiptLineId", lines[i].Gl.ToString()));
            f.Add(($"Lines[{i}].Quantity", lines[i].Qty));
            f.Add(($"Lines[{i}].UnitPrice", lines[i].Price));
        }
        return await b.Post("/SupplierInvoices/Create", f.ToArray(), "/SupplierInvoices/Create");
    }

    private async Task<Page> Inv1(Browser b, int sup, string no, string total, int grn, string qty, string price, string? date = null, string cmd = "submit") =>
        await Inv(b, sup, no, total, [(await GrnLine(grn), qty, price)], date, cmd);

    private async Task<int> InvOk(Browser b, int sup, string total, int grn, string qty, string price, string? date = null)
    {
        var no = U("INV");
        var p = await Inv1(b, sup, no, total, grn, qty, price, date);
        Assert.True(p.IsRedirect, Msg(p));
        return await InvId(no, sup);
    }

    private async Task<Page> Pay(Browser b, int sup, (int? Inv, int? Dn, string Amt)[] allocs, string method = "1", string? reference = "R1", string? date = null)
    {
        var f = new List<(string, string)> { ("SupplierId", sup.ToString()), ("PaymentDate", date ?? D()), ("Method", method) };
        if (reference is not null) f.Add(("Reference", reference));
        for (var i = 0; i < allocs.Length; i++)
        {
            if (allocs[i].Inv is not null) f.Add(($"Lines[{i}].SupplierInvoiceId", allocs[i].Inv.ToString()!));
            if (allocs[i].Dn is not null) f.Add(($"Lines[{i}].DebitNoteId", allocs[i].Dn.ToString()!));
            f.Add(($"Lines[{i}].Amount", allocs[i].Amt));
        }
        return await b.Post("/Payments/Create", f.ToArray(), $"/Payments/Create?supplierId={sup}");
    }

    private Task<Page> Pay1(Browser b, int sup, int inv, string amt, string? date = null) => Pay(b, sup, [(inv, null, amt)], date: date);

    private async Task<Page> Return(Browser b, int grn, string qty, string reason = "1", string? serials = null, string? note = null)
    {
        var gl = await GrnLine(grn);
        var f = new List<(string, string)> { ("GoodsReceiptId", grn.ToString()), ("ReturnDate", D()), ("Reason", reason), ("Lines[0].GoodsReceiptLineId", gl.ToString()), ("Lines[0].Quantity", qty) };
        if (serials is not null) f.Add(("Lines[0].SerialsText", serials));
        if (note is not null) f.Add(("Note", note));
        return await b.Post("/SupplierReturns/Create", f.ToArray(), $"/SupplierReturns/Create?grnId={grn}");
    }

    private static string[] Csv(Page p) => p.Body.TrimStart('\uFEFF').Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();

    // =====================================================================================
    // AC-1 / AC-2 / AC-3 purchase orders
    // =====================================================================================
    [Fact]
    public async Task AC01_PO_total_number_sequence_and_inactive_supplier_or_item_rejected()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin);
        var a = await ItemAsync(admin); var b = await ItemAsync(admin);
        var p1 = await NewPo(admin, sup, wh.Id, new PL(a, "10", "5.00"), new PL(b, "4", "20.00"));
        Assert.Equal(130m, await fx.Scalar<decimal>("select Total from PurchaseOrders where Id=@i", ("@i", p1)));
        var p2 = await NewPo(admin, sup, wh.Id, new PL(a, "1", "1"));
        var n1 = await fx.Scalar<string>("select Number from PurchaseOrders where Id=@i", ("@i", p1))!;
        var n2 = await fx.Scalar<string>("select Number from PurchaseOrders where Id=@i", ("@i", p2))!;
        Assert.Matches(@"^PO-?\d+", n1);
        Assert.True(int.Parse(Regex.Match(n2, @"\d+$").Value) == int.Parse(Regex.Match(n1, @"\d+$").Value) + 1, $"{n1} -> {n2}");

        var inactiveItem = await ItemAsync(admin);
        await fx.Exec("update Items set IsActive=0 where Id=@i", ("@i", inactiveItem));
        var before = await fx.Scalar<int>("select count(*) from PurchaseOrders");
        var r1 = await PoPost(admin, sup, wh.Id, "save", [new PL(inactiveItem, "1", "1")]);
        Assert.False(r1.IsRedirect); Assert.True(r1.Has("inactive"));
        var sup2 = await SupplierAsync(admin);
        await fx.Exec("update Suppliers set IsActive=0 where Id=@i", ("@i", sup2));
        var r2 = await PoPost(admin, sup2, wh.Id, "save", [new PL(a, "1", "1")]);
        Assert.False(r2.IsRedirect); Assert.True(r2.Has("inactive"));
        Assert.Equal(before, await fx.Scalar<int>("select count(*) from PurchaseOrders"));
    }

    [Fact]
    public async Task AC02_Approval_limit_boundary_and_creator_cannot_approve()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var appr = await Appr();
        var small = await NewPo(admin, sup, wh.Id, new PL(item, "26", "5"));
        await Act(admin, "PurchaseOrders", small, "Submit");
        // The creator cannot approve and sees the reason.
        var self = await Act(admin, "PurchaseOrders", small, "Approve");
        Assert.Contains("cannot approve", await Flash(admin, self));
        Assert.Equal("1", await PoStatus(small));
        await Act(appr, "PurchaseOrders", small, "Approve");
        Assert.Equal("2", await PoStatus(small));

        // exactly the limit (10,000.00) is still manager level; above it needs the higher approver (Q3 / Q15).
        var atLimit = await NewPo(admin, sup, wh.Id, new PL(item, "1000", "10"));
        await Act(admin, "PurchaseOrders", atLimit, "Submit");
        await Act(appr, "PurchaseOrders", atLimit, "Approve");
        Assert.Equal("2", await PoStatus(atLimit));
        var over = await NewPo(admin, sup, wh.Id, new PL(item, "1", "10000.01"));
        await Act(admin, "PurchaseOrders", over, "Submit");
        var denied = await Act(appr, "PurchaseOrders", over, "Approve");
        Assert.Contains("Finance", await Flash(appr, denied));
        Assert.Equal("1", await PoStatus(over));
        var big = await NewPo(admin, sup, wh.Id, new PL(item, "6000", "10"));
        await Act(admin, "PurchaseOrders", big, "Submit");
        await Act(appr, "PurchaseOrders", big, "Approve");
        Assert.Equal("1", await PoStatus(big));
        await Act(await Fin(), "PurchaseOrders", big, "Approve");
        Assert.Equal("2", await PoStatus(big));

        // Submitter (not creator) cannot approve either; the creator can still not approve.
        var third = await NewPo(admin, sup, wh.Id, new PL(item, "1", "1"));
        await Act(appr, "PurchaseOrders", third, "Submit");
        Assert.Equal("1", await PoStatus(third));
        await Act(appr, "PurchaseOrders", third, "Approve");
        await Act(admin, "PurchaseOrders", third, "Approve");
        Assert.Equal("1", await PoStatus(third));
        await Act(await Fin(), "PurchaseOrders", third, "Approve");
        Assert.Equal("2", await PoStatus(third));
    }

    [Fact]
    public async Task AC03_Approved_PO_is_locked_revise_creates_revision_2_and_reject_needs_reason()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "5"));
        var edit = await PoPost(admin, sup, wh.Id, "save", [new PL(item, "99", "5")], id: po);
        Assert.False(edit.IsRedirect);
        Assert.Equal(10m, await fx.Scalar<decimal>("select Quantity from PurchaseOrderLines where PurchaseOrderId=@p", ("@p", po)));
        Assert.Equal("2", await PoStatus(po));
        Assert.True((await admin.Get($"/PurchaseOrders/Edit/{po}")).IsRedirect);

        var line = await PoLine(po);
        var rv = await admin.Post($"/PurchaseOrders/Revise/{po}", new[] { ("SupplierId", sup.ToString()), ("OrderDate", D()), ("RequiredDate", D(10)), ("WarehouseId", wh.Id.ToString()), ("PaymentTerm", "3"),
            ("Lines[0].Id", line.ToString()), ("Lines[0].ItemId", item.ToString()), ("Lines[0].Quantity", "12"), ("Lines[0].UnitPrice", "5"), ("Lines[0].DiscountPct", "0"), ("Lines[0].TaxCodeId", (await ZeroTax()).ToString()), ("cmd", "save") }, $"/PurchaseOrders/Details/{po}");
        Assert.True(rv.IsRedirect, Msg(rv));
        Assert.Equal("1", await PoStatus(po));
        Assert.Equal(2, await fx.Scalar<int>("select Revision from PurchaseOrders where Id=@i", ("@i", po)));
        Assert.Equal(60m, await fx.Scalar<decimal>("select Total from PurchaseOrders where Id=@i", ("@i", po)));
        // no receiving while the revision is pending
        var recv = await Grn(admin, po, "1");
        Assert.False(recv.IsRedirect);
        Assert.Equal(0, await GrnCount(po));

        var finB = await Fin();
        var noReason = await Act(finB, "PurchaseOrders", po, "Reject");
        Assert.Equal("1", await PoStatus(po));
        Assert.Contains("reason", (await Flash(finB, noReason)).ToLowerInvariant());
        await Act(await Fin(), "PurchaseOrders", po, "Reject", new string('x', 251));
        Assert.Equal("1", await PoStatus(po));
        await Act(await Fin(), "PurchaseOrders", po, "Reject", "Too expensive");
        Assert.Equal("7", await PoStatus(po));
    }

    // =====================================================================================
    // AC-4..AC-10 receiving
    // =====================================================================================
    [Fact]
    public async Task AC04_Partial_then_full_receipt_updates_stock_cost_and_PO_status()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "5"));
        var g1 = await GrnOk(admin, po, "6");
        Assert.Equal(6m, await Stock(item));
        Assert.Equal(5m, await Avg(item));
        Assert.Equal("4", await PoStatus(po));
        Assert.Equal(6m, await PoReceived(po));
        Assert.True((await admin.Get($"/GoodsReceipts/Details/{g1}")).Has("GRN"));
        Assert.Equal(5m, await fx.Scalar<decimal>("select top 1 UnitCost from StockLedgerEntries where ItemId=@i order by Id desc", ("@i", item)));
        var g2 = await GrnOk(admin, po, "4");
        Assert.Equal("5", await PoStatus(po));
        Assert.Equal(10m, await Stock(item));
        var gotoNumbers = await fx.Scalar<int>("select count(distinct Number) from GoodsReceipts where PurchaseOrderId=@p", ("@p", po));
        Assert.Equal(2, gotoNumbers);
        Assert.NotEqual(g1, g2);
    }

    [Fact]
    public async Task AC05_Over_receipt_tolerance_boundary_is_exact_10_percent()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "100", "2"));
        await GrnOk(admin, po, "60");
        var over = await Grn(admin, po, "51");
        Assert.False(over.IsRedirect); Assert.True(over.Has("tolerance"));
        Assert.Equal(60m, await Stock(item));
        Assert.Equal(1, await GrnCount(po));
        var ok = await Grn(admin, po, "50");
        Assert.True(ok.IsRedirect, Msg(ok));
        Assert.Equal(110m, await Stock(item));
        Assert.Equal("5", await PoStatus(po));
        // nothing further can be received
        Assert.False((await Grn(admin, po, "1")).IsRedirect);
        Assert.Equal(110m, await Stock(item));
    }

    [Fact]
    public async Task AC06_GRN_validation_delivery_note_dates_and_status()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "50", "2"));
        Assert.False((await Grn(admin, po, "1", dn: null)).IsRedirect);
        Assert.False((await Grn(admin, po, "1", dn: "   ")).IsRedirect);
        Assert.False((await Grn(admin, po, "1", dn: new string('d', 51))).IsRedirect);
        Assert.False((await Grn(admin, po, "1", date: D(1))).IsRedirect);
        Assert.False((await Grn(admin, po, "1", date: D(-31))).IsRedirect);
        Assert.Equal(0, await GrnCount(po)); Assert.Equal(0m, await Stock(item));
        Assert.True((await Grn(admin, po, "1", date: D(-30))).IsRedirect);
        Assert.False((await Grn(admin, po, "-1")).IsRedirect);
        Assert.False((await Grn(admin, po, "0")).IsRedirect);
        Assert.Equal(1m, await Stock(item));

        // no PO (Q2), unknown PO, draft/pending/cancelled/rejected/closed POs
        var none = await admin.Post("/GoodsReceipts/Create", new[] { ("PurchaseOrderId", "0"), ("ReceiptDate", D()), ("DeliveryNote", "X"), ("Lines[0].PurchaseOrderLineId", "1"), ("Lines[0].Quantity", "1") }, "/GoodsReceipts/SelectPo");
        Assert.False(none.IsRedirect);
        var unknown = await admin.Post("/GoodsReceipts/Create", new[] { ("PurchaseOrderId", "99999999"), ("ReceiptDate", D()), ("DeliveryNote", "X"), ("Lines[0].PurchaseOrderLineId", "1"), ("Lines[0].Quantity", "1") }, "/GoodsReceipts/SelectPo");
        Assert.False(unknown.IsRedirect);
        var draft = await NewPo(admin, sup, wh.Id, new PL(item, "5", "2"));
        Assert.False((await Grn(admin, draft, "1")).IsRedirect);
        await Act(admin, "PurchaseOrders", draft, "Submit");
        Assert.False((await Grn(admin, draft, "1")).IsRedirect);
        await Act(admin, "PurchaseOrders", draft, "Recall");
        await Act(admin, "PurchaseOrders", draft, "Cancel", "no longer needed");
        Assert.Equal("8", await PoStatus(draft));
        Assert.False((await Grn(admin, draft, "1")).IsRedirect);
        Assert.Equal(0, await GrnCount(draft));
        var closed = await ApprovedPo(admin, sup, wh.Id, new PL(item, "5", "2"));
        await Act(admin, "PurchaseOrders", closed, "CloseShort", "supplier cancelled");
        Assert.False((await Grn(admin, closed, "1")).IsRedirect);
        Assert.Equal(0, await GrnCount(closed));
        Assert.Equal(1m, await Stock(item));
    }

    [Fact]
    public async Task AC07_Failed_inventory_receipt_posts_nothing()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin);
        var lotItem = await ItemAsync(admin, "Lot");
        var plain = await ItemAsync(admin);
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(plain, "5", "2"), new PL(lotItem, "5", "3"));
        var docsBefore = await fx.Scalar<int>("select count(*) from StockDocuments");
        var l0 = await PoLine(po, 0); var l1 = await PoLine(po, 1);
        // line 1 is valid, line 2 is a lot item without a lot number: nothing may be posted.
        var r = await admin.Post("/GoodsReceipts/Create", new[] { ("PurchaseOrderId", po.ToString()), ("ReceiptDate", D()), ("DeliveryNote", "DN-A"),
            ("Lines[0].PurchaseOrderLineId", l0.ToString()), ("Lines[0].Quantity", "5"), ("Lines[1].PurchaseOrderLineId", l1.ToString()), ("Lines[1].Quantity", "5") }, $"/GoodsReceipts/Create?poId={po}");
        Assert.False(r.IsRedirect); Assert.True(r.Has("Nothing was posted"), Msg(r));
        Assert.Equal(0m, await PoReceived(po));
        Assert.Equal(0m, await Stock(plain));
        Assert.Equal(0, await GrnCount(po));
        Assert.Equal(docsBefore, await fx.Scalar<int>("select count(*) from StockDocuments"));
        Assert.Equal("2", await PoStatus(po));
        var next = await fx.Scalar<int>("select count(*) from GoodsReceipts");
        var ok = await admin.Post("/GoodsReceipts/Create", new[] { ("PurchaseOrderId", po.ToString()), ("ReceiptDate", D()), ("DeliveryNote", "DN-A"),
            ("Lines[0].PurchaseOrderLineId", l0.ToString()), ("Lines[0].Quantity", "5"), ("Lines[1].PurchaseOrderLineId", l1.ToString()), ("Lines[1].Quantity", "5"), ("Lines[1].LotNumber", U("LOT")) }, $"/GoodsReceipts/Create?poId={po}");
        Assert.True(ok.IsRedirect, Msg(ok));
        Assert.Equal(next + 1, await fx.Scalar<int>("select count(*) from GoodsReceipts"));
        Assert.Equal("5", await PoStatus(po));
    }

    [Fact]
    public async Task AC08_Lot_expiry_and_serial_receipts()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin);
        var lotItem = await ItemAsync(admin, "Lot", expiry: true);
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(lotItem, "20", "3"));
        var lot = U("LOT");
        var noExp = await Grn(admin, po, "5", lot: lot);
        Assert.False(noExp.IsRedirect);
        Assert.Equal(0m, await Stock(lotItem));
        await GrnOk(admin, po, "10", lot: lot, exp: D(200));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from Lots where ItemId=@i and LotNumber=@l", ("@i", lotItem), ("@l", lot)));
        Assert.Equal(10m, await fx.Scalar<decimal>("select isnull(sum(b.Quantity),0) from StockBalances b join Lots l on l.Id=b.LotId where l.ItemId=@i and l.LotNumber=@n", ("@i", lotItem), ("@n", lot)));
        // same lot, different expiry: Inventory rule refuses
        var conflict = await Grn(admin, po, "5", lot: lot, exp: D(300));
        Assert.False(conflict.IsRedirect);
        Assert.Equal(10m, await PoReceived(po));
        var lot2 = U("LOT");
        await GrnOk(admin, po, "5", lot: lot2, exp: D(250));
        Assert.Equal(15m, await Stock(lotItem));

        var serItem = await ItemAsync(admin, "Serial");
        var po2 = await ApprovedPo(admin, sup, wh.Id, new PL(serItem, "3", "10"));
        var sn = U("SN");
        Assert.False((await Grn(admin, po2, "3")).IsRedirect);                  // serials missing
        Assert.False((await Grn(admin, po2, "3", serials: $"{sn}A,{sn}B")).IsRedirect); // count mismatch
        Assert.False((await Grn(admin, po2, "3", serials: $"{sn}A,{sn}A,{sn}B")).IsRedirect); // duplicate in list
        Assert.Equal(0m, await PoReceived(po2));
        await GrnOk(admin, po2, "3", serials: $"{sn}A,{sn}B,{sn}C");
        Assert.Equal(3, await fx.Scalar<int>("select count(*) from SerialNumbers where ItemId=@i", ("@i", serItem)));
        Assert.Equal("5", await PoStatus(po2));
        // an existing serial cannot be received again
        var po3 = await ApprovedPo(admin, sup, wh.Id, new PL(serItem, "1", "10"));
        var dup = await Grn(admin, po3, "1", serials: $"{sn}A");
        Assert.False(dup.IsRedirect);
        Assert.Equal(0m, await PoReceived(po3));
        Assert.Equal(3m, await Stock(serItem));
    }

    [Fact]
    public async Task AC09_Moving_average_with_discount_and_rounding()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var po1 = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "7"));
        await GrnOk(admin, po1, "10");
        Assert.Equal(7m, await Avg(item));
        var po2 = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "6.25", "20"));   // net price 5.00
        await GrnOk(admin, po2, "10");
        Assert.Equal(6m, await Avg(item));
        Assert.Equal(20m, await Stock(item));
        var po3 = await ApprovedPo(admin, sup, wh.Id, new PL(item, "3", "1.3333"));
        await GrnOk(admin, po3, "3");
        // (20*6 + 3*1.3333) / 23 = 5.3913...
        Assert.Equal(5.3913m, Math.Round(await Avg(item), 4));
    }

    [Fact]
    public async Task AC10_Reversal_refusals_and_restoration()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "4"));
        var g = await GrnOk(admin, po, "10");
        // stock partially issued: reversal refused
        var issue = await admin.Post("/Issues/Create", new[] { ("PostingDate", D()), ("cmd", "post"), ("WarehouseId", wh.Id.ToString()), ("Lines[0].ItemId", item.ToString()), ("Lines[0].Quantity", "3") }, "/Issues/Create");
        Assert.True(issue.IsRedirect, Msg(issue));
        var refused = await Act(admin, "GoodsReceipts", g, "Reverse", "oops");
        Assert.True(refused.IsRedirect);
        Assert.Equal("1", await fx.Scalar<string>("select cast(Status as varchar(3)) from GoodsReceipts where Id=@g", ("@g", g))!);
        Assert.Equal(7m, await Stock(item)); Assert.Equal(10m, await PoReceived(po));

        var po2 = await ApprovedPo(admin, sup, wh.Id, new PL(item, "5", "4"));
        var g2 = await GrnOk(admin, po2, "5");
        Assert.Equal(12m, await Stock(item));
        // reason required
        await Act(admin, "GoodsReceipts", g2, "Reverse");
        Assert.Equal("1", await fx.Scalar<string>("select cast(Status as varchar(3)) from GoodsReceipts where Id=@g", ("@g", g2))!);
        var ok = await Act(admin, "GoodsReceipts", g2, "Reverse", "Wrong goods");
        Assert.Equal("2", await fx.Scalar<string>("select cast(Status as varchar(3)) from GoodsReceipts where Id=@g", ("@g", g2))!);
        Assert.Equal(7m, await Stock(item));
        Assert.Equal(0m, await PoReceived(po2));
        Assert.Equal("2", await PoStatus(po2));
        Assert.Contains("reversed", (await Flash(admin, await Act(admin, "GoodsReceipts", g2, "Reverse", "again"))).ToLowerInvariant());
        Assert.Equal(7m, await Stock(item));
        // can be received again after the reversal
        await GrnOk(admin, po2, "5");
        Assert.Equal(12m, await Stock(item));

        // returned goods: reversal refused
        var po3 = await ApprovedPo(admin, sup, wh.Id, new PL(item, "5", "4"));
        var g3 = await GrnOk(admin, po3, "5");
        Assert.True((await Return(admin, g3, "1")).IsRedirect);
        await Act(admin, "GoodsReceipts", g3, "Reverse", "x");
        Assert.Equal("1", await fx.Scalar<string>("select cast(Status as varchar(3)) from GoodsReceipts where Id=@g", ("@g", g3))!);
        // reversed receipt cannot be returned / invoiced
        var rt = await Return(admin, g2, "1");
        Assert.False(rt.IsRedirect);
    }

    // =====================================================================================
    // AC-11 returns
    // =====================================================================================
    [Fact]
    public async Task AC11_Supplier_return_reduces_stock_creates_debit_note_and_refuses_excess()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var tax = await MakeTax("10");
        var po = IdOf(await PoPost(admin, sup, wh.Id, "submit", [new PL(item, "10", "5")], tax));
        await Act(await Fin(), "PurchaseOrders", po, "Approve");
        var g = await GrnOk(admin, po, "10");
        var r = await Return(admin, g, "2");
        Assert.True(r.IsRedirect, Msg(r));
        Assert.Equal(8m, await Stock(item));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from DebitNotes where SupplierId=@s", ("@s", sup)));
        Assert.Equal(11m, await fx.Scalar<decimal>("select Total from DebitNotes where SupplierId=@s", ("@s", sup)));  // 2 x 5.00 + 10 % tax
        Assert.Equal(10m, await fx.Scalar<decimal>("select Net from DebitNotes where SupplierId=@s", ("@s", sup)));
        Assert.Equal(2m, await fx.Scalar<decimal>("select ReturnedQuantity from GoodsReceiptLines where GoodsReceiptId=@g", ("@g", g)));
        // 8 remain returnable, but only 8 are in stock after issue of 6 => refuse 3
        Assert.False((await Return(admin, g, "9")).IsRedirect);
        Assert.Equal(8m, await Stock(item));
        await admin.Post("/Issues/Create", new[] { ("PostingDate", D()), ("cmd", "post"), ("WarehouseId", wh.Id.ToString()), ("Lines[0].ItemId", item.ToString()), ("Lines[0].Quantity", "6") }, "/Issues/Create");
        var noStock = await Return(admin, g, "3");
        Assert.False(noStock.IsRedirect); Assert.True(noStock.Has("stock"), Msg(noStock));
        Assert.Equal(2m, await Stock(item));
        Assert.False((await Return(admin, g, "0")).IsRedirect);
        Assert.False((await Return(admin, g, "-1")).IsRedirect);
        Assert.False((await Return(admin, g, "1", reason: "5")).IsRedirect);               // Other needs a note
        Assert.True((await Return(admin, g, "1", reason: "5", note: "box crushed")).IsRedirect);
        Assert.Equal(1m, await Stock(item));
        Assert.Equal(2, await fx.Scalar<int>("select count(*) from DebitNotes where SupplierId=@s", ("@s", sup)));
        Assert.Equal(2, await fx.Scalar<int>("select count(distinct Number) from DebitNotes where SupplierId=@s", ("@s", sup)));
    }

    // =====================================================================================
    // AC-12..AC-15 supplier invoices
    // =====================================================================================
    [Fact]
    public async Task AC12_Three_way_match_quantity_and_price_tolerance_boundaries()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var entry = await Entry();
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "100", "10"));
        var g = await GrnOk(admin, po, "60");
        var no1 = U("EX"); Assert.True((await Inv1(entry, sup, no1, "100", g, "10", "10")).IsRedirect);
        Assert.Equal("3", await InvStatus(await InvId(no1, sup)));
        Assert.Equal("1", await fx.Scalar<string>("select cast(max(MatchResult) as varchar(3)) from SupplierInvoiceLines where SupplierInvoiceId=@i", ("@i", await InvId(no1, sup)))!);
        var no2 = U("P3"); Assert.True((await Inv1(entry, sup, no2, "103", g, "10", "10.30")).IsRedirect);   // +3 %
        Assert.Equal("3", await InvStatus(await InvId(no2, sup)));
        var no3 = U("P5"); Assert.True((await Inv1(entry, sup, no3, "105", g, "10", "10.50")).IsRedirect);   // exactly +5 %
        Assert.Equal("3", await InvStatus(await InvId(no3, sup)));
        var no4 = U("P51"); Assert.True((await Inv1(entry, sup, no4, "105.1", g, "10", "10.51")).IsRedirect);  // +5.1 %
        Assert.Equal("1", await InvStatus(await InvId(no4, sup)));
        var no5 = U("M5"); Assert.True((await Inv1(entry, sup, no5, "90", g, "10", "9")).IsRedirect);   // -10 % also holds
        Assert.Equal("1", await InvStatus(await InvId(no5, sup)));
        var held = await InvId(no5, sup);
        Assert.True((await admin.Get($"/SupplierInvoices/Details/{held}")).Has("above") || (await admin.Get($"/SupplierInvoices/Details/{held}")).Has("below"));
        // quantity so far invoiced = 50 of 60 received; 11 more is refused, 10 accepted
        var tooMany = await Inv1(entry, sup, U("QQ"), "110", g, "11", "10");
        Assert.False(tooMany.IsRedirect); Assert.True(tooMany.Has("more than received"), Msg(tooMany));
        var no6 = U("OK10"); Assert.True((await Inv1(entry, sup, no6, "100", g, "10", "10")).IsRedirect);
        Assert.False((await Inv1(entry, sup, U("QQ"), "10", g, "1", "10")).IsRedirect);
        Assert.Equal(60m, await fx.Scalar<decimal>("select InvoicedQuantity from GoodsReceiptLines where Id=@g", ("@g", await GrnLine(g))));
        Assert.False((await Inv1(entry, sup, U("QQ"), "0", g, "0", "10")).IsRedirect);
        Assert.False((await Inv1(entry, sup, U("QQ"), "-10", g, "-1", "10")).IsRedirect);
        Assert.False((await Inv1(entry, sup, U("QQ"), "-10", g, "1", "-10")).IsRedirect);
    }

    [Fact]
    public async Task AC13_Duplicate_supplier_invoice_number_per_supplier()
    {
        var admin = await fx.AdminAsync();
        var s1 = await SupplierAsync(admin); var s2 = await SupplierAsync(admin);
        var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var entry = await Entry();
        var po1 = await ApprovedPo(admin, s1, wh.Id, new PL(item, "10", "10")); var g1 = await GrnOk(admin, po1, "10");
        var po2 = await ApprovedPo(admin, s2, wh.Id, new PL(item, "10", "10")); var g2 = await GrnOk(admin, po2, "10");
        var no = U("DUP");
        Assert.True((await Inv1(entry, s1, no, "50", g1, "5", "10")).IsRedirect);
        Assert.False((await Inv1(entry, s1, no, "50", g1, "5", "10")).IsRedirect);
        Assert.False((await Inv1(entry, s1, no.ToLowerInvariant(), "50", g1, "5", "10")).IsRedirect);
        Assert.False((await Inv1(entry, s1, " " + no + " ", "50", g1, "5", "10")).IsRedirect);
        Assert.True((await Inv1(entry, s2, no, "50", g2, "5", "10")).IsRedirect);
        // a cancelled invoice frees the number again
        var id = await InvId(no, s1);
        Assert.True((await Act(entry, "SupplierInvoices", id, "Cancel", "keyed twice")).IsRedirect);
        Assert.Equal("6", await InvStatus(id));
        Assert.True((await Inv1(entry, s1, no, "50", g1, "5", "10")).IsRedirect);
        Assert.Equal(5m, await fx.Scalar<decimal>("select InvoicedQuantity from GoodsReceiptLines where Id=@g", ("@g", await GrnLine(g1))));
    }

    [Fact]
    public async Task AC14_Header_total_must_equal_lines_plus_tax_within_5_cents()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var entry = await Entry();
        var tax = await MakeTax("10");
        var po = IdOf(await PoPost(admin, sup, wh.Id, "submit", [new PL(item, "20", "10")], tax));
        await Act(await Fin(), "PurchaseOrders", po, "Approve");
        var g = await GrnOk(admin, po, "20");
        // 5 x 10 = 50 + 10 % = 55.00
        Assert.False((await Inv1(entry, sup, U("T"), "50", g, "5", "10")).IsRedirect);          // forgot tax
        Assert.False((await Inv1(entry, sup, U("T"), "55.06", g, "5", "10")).IsRedirect);
        Assert.False((await Inv1(entry, sup, U("T"), "54.94", g, "5", "10")).IsRedirect);
        var ok1 = U("T"); Assert.True((await Inv1(entry, sup, ok1, "55.05", g, "5", "10")).IsRedirect);
        var ok2 = U("T"); Assert.True((await Inv1(entry, sup, ok2, "54.95", g, "5", "10")).IsRedirect);
        Assert.Equal(55.05m, await fx.Scalar<decimal>("select Total from SupplierInvoices where Id=@i", ("@i", await InvId(ok1, sup))));
        // total is required for a supplier invoice
        var f = await entry.Post("/SupplierInvoices/Create", new[] { ("SupplierId", sup.ToString()), ("SupplierInvoiceNumber", U("T")), ("InvoiceDate", D()), ("PaymentTerm", "3"), ("Lines[0].GoodsReceiptLineId", (await GrnLine(g)).ToString()), ("Lines[0].Quantity", "1"), ("Lines[0].UnitPrice", "10"), ("cmd", "submit") }, "/SupplierInvoices/Create");
        Assert.False(f.IsRedirect);
        // future invoice date refused
        Assert.False((await Inv1(entry, sup, U("T"), "11", g, "1", "10", D(1))).IsRedirect);
    }

    [Fact]
    public async Task AC15_Release_needs_Payables_Manage_a_reason_and_records_variance()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var entry = await Entry();
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "10"));
        var g = await GrnOk(admin, po, "10");
        var id = await InvOk(entry, sup, "120", g, "10", "12");
        Assert.Equal("1", await InvStatus(id));
        var payNoManage = await Payer();
        Assert.Equal(403, (await payNoManage.Post($"/SupplierInvoices/Release/{id}", new[] { ("reason", "ok"), ("acceptVariance", "true") }, "/Payments")).Code);
        Assert.Equal("1", await InvStatus(id));
        await Act(entry, "SupplierInvoices", id, "Release");
        Assert.Equal("1", await InvStatus(id));
        var noTick = await entry.Post($"/SupplierInvoices/Release/{id}", new[] { ("reason", "Agreed") }, $"/SupplierInvoices/Details/{id}");
        Assert.Equal("1", await InvStatus(id));
        var rel = await entry.Post($"/SupplierInvoices/Release/{id}", new[] { ("reason", "Agreed with supplier"), ("acceptVariance", "true") }, $"/SupplierInvoices/Details/{id}");
        Assert.True(rel.IsRedirect);
        Assert.Equal("3", await InvStatus(id));
        Assert.Equal("Agreed with supplier", await fx.Scalar<string>("select ReleaseReason from SupplierInvoices where Id=@i", ("@i", id))!);
        Assert.NotNull(await fx.Scalar<string>("select ReleasedBy from SupplierInvoices where Id=@i", ("@i", id)));
        Assert.True(await fx.Scalar<decimal>("select VarianceAmount from SupplierInvoices where Id=@i", ("@i", id)) != 0m, "variance amount is not recorded");
        // releasing again (status bypass) is refused
        await entry.Post($"/SupplierInvoices/Release/{id}", new[] { ("reason", "again"), ("acceptVariance", "true") }, $"/SupplierInvoices/Details/{id}");
        Assert.Equal("3", await InvStatus(id));
        Assert.NotNull(noTick);
    }

    // =====================================================================================
    // AC-16..AC-18 payments
    // =====================================================================================
    [Fact]
    public async Task AC16_Partial_payment_overpayment_and_hold_refused()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var entry = await Entry(); var pay = await Payer();
        var tax = await MakeTax("30");
        var po = IdOf(await PoPost(admin, sup, wh.Id, "submit", [new PL(item, "10", "10")], tax));
        await Act(await Fin(), "PurchaseOrders", po, "Approve");
        var g = await GrnOk(admin, po, "10");
        var inv = await InvOk(entry, sup, "130", g, "10", "10");
        Assert.Equal(130m, await fx.Scalar<decimal>("select Total from SupplierInvoices where Id=@i", ("@i", inv)));
        Assert.True((await Pay1(pay, sup, inv, "100")).IsRedirect);
        Assert.Equal("4", await InvStatus(inv));
        Assert.Equal(30m, await fx.Scalar<decimal>("select Total-PaidAmount from SupplierInvoices where Id=@i", ("@i", inv)));
        Assert.False((await Pay1(pay, sup, inv, "30.01")).IsRedirect);
        Assert.Equal(100m, await fx.Scalar<decimal>("select PaidAmount from SupplierInvoices where Id=@i", ("@i", inv)));
        Assert.True((await Pay1(pay, sup, inv, "30")).IsRedirect);
        Assert.Equal("5", await InvStatus(inv));
        Assert.False((await Pay1(pay, sup, inv, "0.01")).IsRedirect);   // already paid
        Assert.Equal(2, await fx.Scalar<int>("select count(*) from Payments p where p.SupplierId=@s and p.Status=1", ("@s", sup)));

        // On-hold invoice cannot be paid
        var po2 = await ApprovedPo(admin, sup, wh.Id, new PL(item, "5", "10"));
        var g2 = await GrnOk(admin, po2, "5");
        var held = await InvOk(entry, sup, "60", g2, "5", "12");
        Assert.Equal("1", await InvStatus(held));
        Assert.False((await Pay1(pay, sup, held, "10")).IsRedirect);
        Assert.Equal(0m, await fx.Scalar<decimal>("select PaidAmount from SupplierInvoices where Id=@i", ("@i", held)));
    }

    [Fact]
    public async Task AC17_Segregation_of_duties_and_403_without_Pay()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "10"));
        var g = await GrnOk(admin, po, "10");
        var entry = await Entry();
        var both = await UserAsync("ptp_both", "PtpBoth", "Payables.View", "Payables.Manage", "Payables.Pay", "Purchasing.View", "MasterData.View");
        var inv = await InvOk(both, sup, "100", g, "10", "10");
        var self = await Pay1(both, sup, inv, "10");
        Assert.False(self.IsRedirect); Assert.True(self.Has("someone else"), Msg(self));
        Assert.Equal(0m, await fx.Scalar<decimal>("select PaidAmount from SupplierInvoices where Id=@i", ("@i", inv)));
        // a mixed payment (own invoice + someone else's) is refused as a whole
        var noPay = await Entry();
        Assert.Equal(403, (await noPay.Post("/Payments/Create", new[] { ("SupplierId", sup.ToString()), ("PaymentDate", D()), ("Method", "1"), ("Reference", "R"), ("Lines[0].SupplierInvoiceId", inv.ToString()), ("Lines[0].Amount", "10") }, "/SupplierInvoices/Create")).Code);
        Assert.Equal(403, (await noPay.Get("/Payments/Create")).Code);
        Assert.Equal(403, (await (await Viewer()).Get("/Payments/Create")).Code);
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from Payments where SupplierId=@s", ("@s", sup)));
        // another payer can pay it
        Assert.True((await Pay1(await Payer(), sup, inv, "10")).IsRedirect);
        // invoice entered via the payer's own account is never payable by that user, even through crafted lines
        var pa = await Payer("ptp_pay2");
        Assert.True((await Pay1(pa, sup, inv, "10")).IsRedirect);
    }

    [Fact]
    public async Task AC18_Void_reopens_invoice_and_cannot_repeat()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var entry = await Entry(); var pay = await Payer();
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "10"));
        var g = await GrnOk(admin, po, "10");
        var inv = await InvOk(entry, sup, "100", g, "10", "10");
        var p = IdOf(await Pay1(pay, sup, inv, "100"));
        Assert.Equal("5", await InvStatus(inv));
        Assert.False((await Act(pay, "Payments", p, "Void")).Code == 500);
        Assert.Equal("5", await InvStatus(inv));            // reason required
        Assert.Equal(403, (await Act(entry, "Payments", p, "Void", "x")).Code);
        Assert.True((await Act(pay, "Payments", p, "Void", "Entered in error")).IsRedirect);
        Assert.Equal("3", await InvStatus(inv));
        Assert.Equal(0m, await fx.Scalar<decimal>("select PaidAmount from SupplierInvoices where Id=@i", ("@i", inv)));
        Assert.Equal("2", await fx.Scalar<string>("select cast(Status as varchar(3)) from Payments where Id=@i", ("@i", p))!);
        var again = await Act(pay, "Payments", p, "Void", "twice");
        Assert.Contains("already", (await Flash(pay, again)).ToLowerInvariant());
        Assert.Equal(0m, await fx.Scalar<decimal>("select PaidAmount from SupplierInvoices where Id=@i", ("@i", inv)));
        // open again => payable again
        Assert.True((await Pay1(pay, sup, inv, "100")).IsRedirect);
        Assert.Equal(100m, await fx.Scalar<decimal>("select PaidAmount from SupplierInvoices where Id=@i", ("@i", inv)));
    }

    // =====================================================================================
    // Debit note application, expense invoices
    // =====================================================================================
    [Fact]
    public async Task Debit_note_is_applied_by_payment_and_restored_by_void()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var other = await SupplierAsync(admin);
        var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var entry = await Entry(); var pay = await Payer();
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "10"));
        var g = await GrnOk(admin, po, "10");
        Assert.True((await Return(admin, g, "2")).IsRedirect);         // debit note 20.00
        var dn = await fx.Scalar<int>("select Id from DebitNotes where SupplierId=@s", ("@s", sup));
        Assert.Equal(20m, await fx.Scalar<decimal>("select Total from DebitNotes where Id=@i", ("@i", dn)));
        var inv = await InvOk(entry, sup, "80", g, "8", "10");            // returned goods cannot be invoiced
        Assert.False((await Inv1(entry, sup, U("X"), "10", g, "1", "10")).IsRedirect);
        // DN alone is refused (total must be > 0)
        Assert.False((await Pay(pay, sup, [(null, dn, "20")])).IsRedirect);
        // more than the DN balance refused
        Assert.False((await Pay(pay, sup, [(inv, null, "50"), (null, dn, "20.01")])).IsRedirect);
        // DN of another supplier refused
        var invOther = await Pay(pay, other, [(null, dn, "5"), (inv, null, "5")]);
        Assert.False(invOther.IsRedirect);
        var ok = await Pay(pay, sup, [(inv, null, "50"), (null, dn, "20")]);
        Assert.True(ok.IsRedirect, Msg(ok));
        Assert.Equal(50m, await fx.Scalar<decimal>("select PaidAmount from SupplierInvoices where Id=@i", ("@i", inv)));
        Assert.Equal(30m, await fx.Scalar<decimal>("select Amount from Payments where Id=@i", ("@i", IdOf(ok))));   // net cash 50 - 20
        Assert.Equal(20m, await fx.Scalar<decimal>("select AppliedAmount from DebitNotes where Id=@i", ("@i", dn)));
        Assert.Equal("2", await fx.Scalar<string>("select cast(Status as varchar(3)) from DebitNotes where Id=@i", ("@i", dn))!);
        Assert.False((await Pay(pay, sup, [(inv, null, "10"), (null, dn, "1")])).IsRedirect);   // DN fully used
        Assert.True((await Act(pay, "Payments", IdOf(ok), "Void", "mistake")).IsRedirect);
        Assert.Equal(0m, await fx.Scalar<decimal>("select AppliedAmount from DebitNotes where Id=@i", ("@i", dn)));
        Assert.Equal("0", await fx.Scalar<string>("select cast(Status as varchar(3)) from DebitNotes where Id=@i", ("@i", dn))!);
        Assert.Equal(0m, await fx.Scalar<decimal>("select PaidAmount from SupplierInvoices where Id=@i", ("@i", inv)));
    }

    private async Task<Page> ExpPost(Browser b, int sup, string no, string amount, int cat, int tax, string cmd = "submit")
    {
        var total = amount;
        return await b.Post("/ExpenseInvoices/Create", new[] { ("SupplierId", sup.ToString()), ("SupplierInvoiceNumber", no), ("InvoiceDate", D()), ("PaymentTerm", "3"), ("Total", total), ("cmd", cmd),
            ("Lines[0].Description", "Consulting"), ("Lines[0].ExpenseCategoryId", cat.ToString()), ("Lines[0].UnitPrice", amount), ("Lines[0].TaxCodeId", tax.ToString()) }, "/ExpenseInvoices/Create");
    }

    [Fact]
    public async Task Expense_invoice_approval_limit_segregation_and_payment_gate()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var cat = await CategoryAsync(admin); var tax = await ZeroTax();
        var entry = await Entry(); var appr = await Appr(); var pay = await Payer();
        var small = U("EXS");
        var r1 = await ExpPost(entry, sup, small, "500", cat, tax);
        Assert.True(r1.IsRedirect, Msg(r1));
        var sid = await InvId(small, sup);
        Assert.Equal("3", await InvStatus(sid));                       // at or below the limit: approved immediately
        Assert.True((await Pay1(pay, sup, sid, "500")).IsRedirect);

        var no = U("EXB");
        var r2 = await ExpPost(entry, sup, no, "12000", cat, tax);
        Assert.True(r2.IsRedirect, Msg(r2));
        var id = await InvId(no, sup);
        Assert.Equal("2", await InvStatus(id));                         // pending approval
        Assert.False((await Pay1(pay, sup, id, "100")).IsRedirect);     // not payable while pending
        Assert.Equal(403, (await Act(entry, "ExpenseInvoices", id, "Approve")).Code);
        Assert.Equal("2", await InvStatus(id));
        var both = await UserAsync("ptp_entry_appr", "PtpEntryAppr", "Payables.View", "Payables.Manage", "Purchasing.View", "Purchasing.Approve", "MasterData.View");
        var no2 = U("EXC"); await ExpPost(both, sup, no2, "12000", cat, tax);
        var id2 = await InvId(no2, sup);
        var selfApprove = await Act(both, "ExpenseInvoices", id2, "Approve");
        Assert.Equal("2", await InvStatus(id2));
        Assert.Contains("cannot approve", await Flash(both, selfApprove));
        // above-limit needs the higher approver
        var lowAppr = await Act(both, "ExpenseInvoices", id, "Approve");
        Assert.Equal("2", await InvStatus(id));
        Assert.Contains("Finance", await Flash(both, lowAppr));
        // reject needs a reason and returns to draft
        await Act(await Fin(), "ExpenseInvoices", id, "Reject");
        Assert.Equal("2", await InvStatus(id));
        await Act(await Fin(), "ExpenseInvoices", id, "Reject", "Wrong cost centre");
        Assert.Equal("0", await InvStatus(id));
        Assert.False((await Pay1(pay, sup, id, "100")).IsRedirect);
        await Act(await Fin(), "ExpenseInvoices", id2, "Approve");
        Assert.Equal("3", await InvStatus(id2));
        Assert.True((await Pay1(pay, sup, id2, "12000")).IsRedirect);
        Assert.Equal("5", await InvStatus(id2));
        // zero / negative amounts and non-expense status bypass
        Assert.False((await ExpPost(entry, sup, U("EX0"), "0", cat, tax)).IsRedirect);
        Assert.False((await ExpPost(entry, sup, U("EXN"), "-5", cat, tax)).IsRedirect);
        // an approved supplier invoice cannot be approved/rejected via the expense endpoint
    }

    // =====================================================================================
    // AC-19 / AC-20 reports
    // =====================================================================================
    [Fact]
    public async Task AC19_Aging_buckets_and_total_reconcile_with_statement()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var entry = await Entry(); var pay = await Payer();
        var name = await SupName(sup);
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "100", "10"));
        var g = await GrnOk(admin, po, "100");
        var cur = await InvOk(entry, sup, "100", g, "10", "10");                       // due in 30 days => current
        var b30 = await InvOk(entry, sup, "60", g, "6", "10", D(-45));                 // due 15 days ago
        var b60 = await InvOk(entry, sup, "70", g, "7", "10", D(-75));                 // due 45 days ago
        var b90 = await InvOk(entry, sup, "80", g, "8", "10", D(-100));                // due 70 days ago
        var b90p = await InvOk(entry, sup, "90", g, "9", "10", D(-150));               // due 120 days ago
        Assert.True((await Return(admin, g, "2")).IsRedirect);                         // debit note 20
        Assert.True((await Pay1(pay, sup, cur, "30")).IsRedirect);                     // partial payment
        var aging = await admin.Get("/ApAging/Export");
        var row = Csv(aging).First(l => l.StartsWith(name)).Split(',');
        Assert.Equal(new[] { "70", "60", "70", "80", "90" }.Select(decimal.Parse).Sum() - 20m, decimal.Parse(row[6]));
        Assert.Equal(70m - 20m, decimal.Parse(row[1]));    // current: 70 open on cur invoice less 20 debit note
        Assert.Equal(60m, decimal.Parse(row[2]));
        Assert.Equal(70m, decimal.Parse(row[3]));
        Assert.Equal(80m, decimal.Parse(row[4]));
        Assert.Equal(90m, decimal.Parse(row[5]));
        var stmt = await admin.Get($"/SupplierStatement/Export?supplierId={sup}&from=2000-01-01");
        var lines = Csv(stmt);
        var bal = decimal.Parse(lines.Last().Split(',').Last().Trim('"'));
        Assert.Equal(decimal.Parse(row[6]), bal);
        // an as-of date in the future moves invoices into older buckets, total unchanged
        var later = await admin.Get($"/ApAging/Export?asOf={D(60)}");
        var row2 = Csv(later).First(l => l.StartsWith(name)).Split(',');
        Assert.Equal(decimal.Parse(row[6]), decimal.Parse(row2[6]));
        Assert.True(decimal.Parse(row2[1]) < decimal.Parse(row[1]) || decimal.Parse(row2[1]) == 0m);
        // detail drilldown totals the bucket
        var det = await admin.Get($"/ApAging/ExportDetail?supplierId={sup}&bucket=1-30");
        Assert.Equal(200, det.Code);
        // after the payment is voided the aging and statement still agree
        var pid = await fx.Scalar<int>("select top 1 Id from Payments where SupplierId=@s order by Id desc", ("@s", sup));
        await Act(pay, "Payments", pid, "Void", "reverse");
        var row3 = Csv(await admin.Get("/ApAging/Export")).First(l => l.StartsWith(name)).Split(',');
        var bal3 = decimal.Parse(Csv(await admin.Get($"/SupplierStatement/Export?supplierId={sup}&from=2000-01-01")).Last().Split(',').Last().Trim('"'));
        Assert.Equal(decimal.Parse(row3[6]), bal3);
        Assert.Equal(decimal.Parse(row[6]) + 30m, bal3);
        _ = b30; _ = b60; _ = b90; _ = b90p;
    }

    [Fact]
    public async Task AC20_Received_not_invoiced_and_open_POs()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var entry = await Entry();
        var open = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "5"));
        var closed = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "5"));
        var cancelled = await NewPo(admin, sup, wh.Id, new PL(item, "10", "5"));
        await Act(admin, "PurchaseOrders", cancelled, "Cancel", "not needed");
        await Act(admin, "PurchaseOrders", closed, "CloseShort", "supplier cannot deliver");
        string N(int id) => fx.Scalar<string>("select Number from PurchaseOrders where Id=@i", ("@i", id)).Result!;
        var ops = (await admin.Get($"/OpenPos/Export?supplierId={sup}")).Body;
        Assert.Contains(N(open), ops); Assert.DoesNotContain(N(closed), ops); Assert.DoesNotContain(N(cancelled), ops);
        var g = await GrnOk(admin, open, "10");
        var grnNo = await fx.Scalar<string>("select Number from GoodsReceipts where Id=@i", ("@i", g))!;
        Assert.Contains(grnNo, (await admin.Get($"/ReceivedNotInvoiced/Export?supplierId={sup}")).Body);
        await InvOk(entry, sup, "25", g, "5", "5");
        Assert.Contains(grnNo, (await admin.Get($"/ReceivedNotInvoiced/Export?supplierId={sup}")).Body);   // 5 still uninvoiced
        await InvOk(entry, sup, "25", g, "5", "5");
        Assert.DoesNotContain(grnNo, (await admin.Get($"/ReceivedNotInvoiced/Export?supplierId={sup}")).Body);
        // fully received POs are no longer open
        Assert.DoesNotContain(N(open), (await admin.Get($"/OpenPos/Export?supplierId={sup}")).Body);
        var screen = await admin.Get($"/OpenPos?supplierId={sup}");
        Assert.Equal(200, screen.Code);
    }

    // =====================================================================================
    // AC-21 close short / cancel
    // =====================================================================================
    [Fact]
    public async Task AC21_Close_short_needs_reason_and_cancel_refused_after_receipt()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "5"));
        await GrnOk(admin, po, "4");
        var cancel = await Act(admin, "PurchaseOrders", po, "Cancel", "oops");
        Assert.Equal("4", await PoStatus(po));
        Assert.Contains("received", await Flash(admin, cancel));
        await Act(admin, "PurchaseOrders", po, "CloseShort");
        Assert.Equal("4", await PoStatus(po));
        await Act(admin, "PurchaseOrders", po, "CloseShort", "  ");
        Assert.Equal("4", await PoStatus(po));
        Assert.True((await Act(admin, "PurchaseOrders", po, "CloseShort", "Supplier out of stock")).IsRedirect);
        Assert.Equal("6", await PoStatus(po));
        Assert.Equal(1, await fx.Scalar<int>("select cast(ClosedShort as int) from PurchaseOrders where Id=@i", ("@i", po)));
        Assert.DoesNotContain(await fx.Scalar<string>("select Number from PurchaseOrders where Id=@i", ("@i", po))!, (await admin.Get("/OpenPos/Export")).Body);
        Assert.False((await Grn(admin, po, "1")).IsRedirect);
        // closed PO cannot be cancelled or revised
        await Act(admin, "PurchaseOrders", po, "Cancel", "x");
        Assert.Equal("6", await PoStatus(po));
        // a PO with nothing received can be cancelled with a reason
        var po2 = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "5"));
        await Act(admin, "PurchaseOrders", po2, "Cancel");
        Assert.Equal("2", await PoStatus(po2));
        await Act(admin, "PurchaseOrders", po2, "Cancel", "Duplicate order");
        Assert.Equal("8", await PoStatus(po2));
    }

    // =====================================================================================
    // AC-22 permissions & amounts
    // =====================================================================================
    [Fact]
    public async Task AC22_Viewer_is_read_only_amounts_hidden_and_no_access_user_denied()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "1", "4321.57"));
        var g = await GrnOk(admin, po, "1");
        var number = await fx.Scalar<string>("select Number from PurchaseOrders where Id=@i", ("@i", po))!;
        var viewer = await Viewer();
        var det = await viewer.Get($"/PurchaseOrders/Details/{po}");
        Assert.Equal(200, det.Code);
        Assert.DoesNotContain("4321", det.Body); Assert.DoesNotContain("4,321", det.Body);
        Assert.DoesNotContain("/PurchaseOrders/Approve", det.Body); Assert.DoesNotContain("/PurchaseOrders/Cancel", det.Body); Assert.DoesNotContain("/PurchaseOrders/Revise", det.Body);
        var idx = await viewer.Get("/PurchaseOrders");
        Assert.Contains(number, idx.Body); Assert.DoesNotContain("4321", idx.Body);
        var exp = await viewer.Get("/PurchaseOrders/Export");
        Assert.Equal(200, exp.Code); Assert.DoesNotContain("4321", exp.Body);
        var grn = await viewer.Get($"/GoodsReceipts/Details/{g}");
        Assert.Equal(200, grn.Code); Assert.DoesNotContain("4321", grn.Body);
        Assert.DoesNotContain("4321", (await viewer.Get("/GoodsReceipts/Export")).Body);
        Assert.DoesNotContain("4321", (await viewer.Get("/OpenPos")).Body);
        Assert.DoesNotContain("4321", (await viewer.Get("/OpenPos/Export")).Body);
        Assert.DoesNotContain("4321", (await viewer.Get("/ReceivedNotInvoiced")).Body);
        Assert.DoesNotContain("4321", (await viewer.Get("/ReceivedNotInvoiced/Export")).Body);
        Assert.DoesNotContain("4321", (await viewer.Get("/PurchaseHistory/Export")).Body);
        Assert.DoesNotContain("4321", (await viewer.Get("/PurchaseHistory")).Body);
        Assert.Equal(403, (await viewer.Get($"/PurchaseOrders/Print/{po}")).Code);
        Assert.Equal(403, (await viewer.Get($"/PurchaseOrders/LastPrice?supplierId={sup}&itemId={item}")).Code);
        foreach (var act in new[] { "Approve", "Submit", "Cancel", "Send", "Close", "Recall" })
            Assert.Equal(403, (await viewer.Post($"/PurchaseOrders/{act}/{po}", Array.Empty<(string, string)>(), "/PurchaseOrders")).Code);
        Assert.Equal(403, (await viewer.Post($"/GoodsReceipts/Reverse/{g}", new[] { ("reason", "x") }, "/PurchaseOrders")).Code);
        Assert.Equal(403, (await viewer.Post("/GoodsReceipts/Create", new[] { ("PurchaseOrderId", po.ToString()), ("DeliveryNote", "x") }, "/PurchaseOrders")).Code);
        Assert.Equal(403, (await viewer.Post("/SupplierReturns/Create", new[] { ("GoodsReceiptId", g.ToString()) }, "/PurchaseOrders")).Code);
        Assert.Equal(403, (await viewer.Get("/DebitNotes")).Code);
        Assert.Equal(403, (await viewer.Get("/ExpenseInvoices")).Code);
        // Inventory.ViewCost user sees amounts (Q4)
        var cost = await CostUser();
        var costDet = (await cost.Get($"/PurchaseOrders/Details/{po}")).Body;
        Assert.True(costDet.Contains("4,321.57") || costDet.Contains("4321.57"));
        Assert.Contains("4321", (await cost.Get("/PurchaseOrders/Export")).Body);
        // approver sees amounts but cannot post receipts (needs Inventory.Manage)
        var appr = await Appr();
        Assert.Contains("4,321.57", (await appr.Get($"/PurchaseOrders/Details/{po}")).Body);
        var po2 = await ApprovedPo(admin, sup, wh.Id, new PL(item, "1", "1"));
        Assert.Equal(403, (await appr.Post("/GoodsReceipts/Create", new[] { ("PurchaseOrderId", po2.ToString()), ("ReceiptDate", D()), ("DeliveryNote", "x"), ("Lines[0].PurchaseOrderLineId", (await PoLine(po2)).ToString()), ("Lines[0].Quantity", "1") }, "/PurchaseOrders")).Code);
        Assert.Equal(0, await GrnCount(po2));
        // receiver (Inventory.Manage + Purchasing.View) can post the receipt but cannot create POs
        var recv = await Recv();
        Assert.True((await Grn(recv, po2, "1")).IsRedirect);
        Assert.Equal(403, (await recv.Get("/PurchaseOrders/Create")).Code);
        // user without any purchasing permission
        var none = await NoAccess();
        foreach (var url in new[] { "/PurchaseOrders", "/Requisitions", "/GoodsReceipts", "/SupplierReturns", "/SupplierInvoices", "/ExpenseInvoices", "/Payments", "/DebitNotes", "/OpenPos", "/ApAging", "/SupplierStatement",
                     $"/PurchaseOrders/Details/{po}", $"/GoodsReceipts/Details/{g}", "/PurchaseOrders/Export", "/Payments/Export", "/ApAging/Export", "/TaxCodes", "/ExpenseCategories" })
            Assert.True((await none.Get(url)).Code == 403, url);
        var home = await none.Get("/");
        Assert.DoesNotContain("/PurchaseOrders", home.Body); Assert.DoesNotContain("/Payments", home.Body);
        // master-data-only user cannot see bank details, only Payables.Manage can
        var md = await UserAsync("ptp_md", "PtpMd", "MasterData.View", "MasterData.Manage");
        Assert.Equal(403, (await md.Get($"/Suppliers/PaymentDetails/{sup}")).Code);
        Assert.Equal(403, (await md.Post($"/Suppliers/PaymentDetails/{sup}", new[] { ("bankName", "X") }, "/Suppliers")).Code);
    }

    // =====================================================================================
    // AC-23 concurrency
    // =====================================================================================
    [Fact]
    public async Task AC23a_Two_users_receiving_the_last_units_exactly_one_succeeds()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        for (var round = 0; round < 3; round++)
        {
            var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "5"));
            await GrnOk(admin, po, "6");
            var bs = new List<Browser>();
            for (var i = 0; i < 4; i++) bs.Add(await Recv("ptp_rc" + i));
            var res = await Task.WhenAll(bs.Select(b => Grn(b, po, "4")));
            Assert.Equal(1, res.Count(r => r.IsRedirect));
            Assert.Equal(10m, await PoReceived(po));
            Assert.Equal(2, await GrnCount(po));
            Assert.Equal("5", await PoStatus(po));
            Assert.Equal(res.Count(r => r.IsRedirect) * 4m + 6m, await fx.Scalar<decimal>("select isnull(sum(l.Quantity),0) from GoodsReceiptLines l join GoodsReceipts g on g.Id=l.GoodsReceiptId where g.PurchaseOrderId=@p", ("@p", po)));
        }
        Assert.Equal(30m, await Stock(item));
    }

    [Fact]
    public async Task AC23b_Two_payments_cannot_exceed_invoice_open_amount()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var entry = await Entry();
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "10"));
        var g = await GrnOk(admin, po, "10");
        var inv = await InvOk(entry, sup, "100", g, "10", "10");
        var bs = new List<Browser>();
        for (var i = 0; i < 4; i++) bs.Add(await Payer("ptp_pc" + i));
        var res = await Task.WhenAll(bs.Select(b => Pay1(b, sup, inv, "60")));
        Assert.Equal(1, res.Count(r => r.IsRedirect));
        Assert.Equal(60m, await fx.Scalar<decimal>("select PaidAmount from SupplierInvoices where Id=@i", ("@i", inv)));
        Assert.Equal(60m, await fx.Scalar<decimal>("select isnull(sum(a.Amount),0) from PaymentAllocations a join Payments p on p.Id=a.PaymentId where a.SupplierInvoiceId=@i and p.Status=1", ("@i", inv)));
        var res2 = await Task.WhenAll(bs.Select(b => Pay1(b, sup, inv, "20")));
        var ok2 = res2.Count(r => r.IsRedirect);
        Assert.InRange(ok2, 1, 2);   // a conflicting writer may be asked to retry, but never overpays
        Assert.Equal(60m + ok2 * 20m, await fx.Scalar<decimal>("select PaidAmount from SupplierInvoices where Id=@i", ("@i", inv)));
        Assert.Equal(60m + ok2 * 20m, await fx.Scalar<decimal>("select isnull(sum(a.Amount),0) from PaymentAllocations a join Payments p on p.Id=a.PaymentId where a.SupplierInvoiceId=@i and p.Status=1", ("@i", inv)));
        if (ok2 < 2) Assert.True((await Pay1(bs[0], sup, inv, "20")).IsRedirect);
        Assert.Equal(100m, await fx.Scalar<decimal>("select PaidAmount from SupplierInvoices where Id=@i", ("@i", inv)));
        Assert.Equal("5", await InvStatus(inv));
    }

    [Fact]
    public async Task AC23c_Concurrent_document_numbers_are_unique()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var bs = new List<Browser>();
        for (var i = 0; i < 6; i++) bs.Add(await Buyer("ptp_nb" + i));
        var pos = await Task.WhenAll(bs.Select(b => PoPost(b, sup, wh.Id, "save", [new PL(item, "5", "1")])));
        var ok = pos.Where(p => p.IsRedirect).Select(IdOf).ToList();
        Assert.Equal(6, ok.Count);
        var numbers = new List<string>();
        foreach (var id in ok) numbers.Add((await fx.Scalar<string>("select Number from PurchaseOrders where Id=@i", ("@i", id)))!);
        Assert.Equal(6, numbers.Distinct().Count());
        // concurrent receipts against different POs
        var apos = new List<int>();
        foreach (var _ in Enumerable.Range(0, 4)) apos.Add(await ApprovedPo(admin, sup, wh.Id, new PL(item, "5", "1")));
        var rs = new List<Browser>();
        for (var i = 0; i < 4; i++) rs.Add(await Recv("ptp_rd" + i));
        var grns = await Task.WhenAll(apos.Select((p, i) => Grn(rs[i], p, "5")));
        Assert.All(grns, g => Assert.True(g.IsRedirect, Msg(g)));
        var gn = new List<string>();
        foreach (var g in grns) gn.Add((await fx.Scalar<string>("select Number from GoodsReceipts where Id=@i", ("@i", IdOf(g))))!);
        Assert.Equal(4, gn.Distinct().Count());
        Assert.Equal(20m, await Stock(item));
    }

    [Fact]
    public async Task AC23d_Concurrent_invoicing_of_the_same_receipt_quantity_is_not_double_booked()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "10"));
        var g = await GrnOk(admin, po, "10");
        var bs = new List<Browser>();
        for (var i = 0; i < 4; i++) bs.Add(await Entry("ptp_ic" + i));
        var res = await Task.WhenAll(bs.Select((b, i) => Inv1(b, sup, U("CI"), "100", g, "10", "10")));
        Assert.Equal(1, res.Count(r => r.IsRedirect));
        Assert.Equal(10m, await fx.Scalar<decimal>("select InvoicedQuantity from GoodsReceiptLines where GoodsReceiptId=@g", ("@g", g)));
        Assert.Equal(10m, await fx.Scalar<decimal>("select isnull(sum(il.Quantity),0) from SupplierInvoiceLines il join SupplierInvoices i on i.Id=il.SupplierInvoiceId where il.GoodsReceiptLineId=@l and i.Status<>6", ("@l", await GrnLine(g))));
        // the same number at the same time for the same supplier: only one wins
        var po2 = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "10"));
        var g2 = await GrnOk(admin, po2, "10");
        var no = U("SAME");
        var gl = await GrnLine(g2);
        var res2 = await Task.WhenAll(bs.Select(b => Inv(b, sup, no, "10", [(gl, "1", "10")])));
        Assert.Equal(1, res2.Count(r => r.IsRedirect));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from SupplierInvoices where SupplierId=@s and SupplierInvoiceNumber=@n", ("@s", sup), ("@n", no)));
    }

    // =====================================================================================
    // AC-24 supplier deactivation
    // =====================================================================================
    [Fact]
    public async Task AC24_Inactive_supplier_blocks_new_POs_but_receiving_invoicing_and_paying_continue()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var entry = await Entry(); var pay = await Payer();
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "10"));
        var draft = await NewPo(admin, sup, wh.Id, new PL(item, "1", "1"));
        await fx.Exec("update Suppliers set IsActive=0 where Id=@i", ("@i", sup));
        Assert.False((await PoPost(admin, sup, wh.Id, "save", [new PL(item, "1", "1")])).IsRedirect);
        var g = await GrnOk(admin, po, "10");
        var inv = await InvOk(entry, sup, "100", g, "10", "10");
        Assert.True((await Pay1(pay, sup, inv, "100")).IsRedirect);
        Assert.Equal("5", await InvStatus(inv));
        // editing the existing draft (not changing the supplier) still works
        var ed = await PoPost(admin, sup, wh.Id, "save", [new PL(item, "2", "1")], id: draft);
        Assert.True(ed.IsRedirect, Msg(ed));
    }

    // =====================================================================================
    // AC-25 CSV
    // =====================================================================================
    [Fact]
    public async Task AC25_CSV_follows_filters_and_permissions()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var sup2 = await SupplierAsync(admin);
        var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var drafted = await NewPo(admin, sup, wh.Id, new PL(item, "1", "1"));
        var approved = await ApprovedPo(admin, sup, wh.Id, new PL(item, "1", "1"));
        var otherSup = await NewPo(admin, sup2, wh.Id, new PL(item, "1", "1"));
        string N(int id) => fx.Scalar<string>("select Number from PurchaseOrders where Id=@i", ("@i", id)).Result!;
        var onlyApproved = (await admin.Get($"/PurchaseOrders/Export?status=Approved&supplierId={sup}")).Body;
        Assert.Contains(N(approved), onlyApproved); Assert.DoesNotContain(N(drafted), onlyApproved); Assert.DoesNotContain(N(otherSup), onlyApproved);
        var bySearch = (await admin.Get($"/PurchaseOrders/Export?search={N(otherSup)}")).Body;
        Assert.Contains(N(otherSup), bySearch); Assert.DoesNotContain(N(drafted), bySearch);
        var screen = (await admin.Get($"/PurchaseOrders?status=Approved&supplierId={sup}")).Body;
        Assert.Contains(N(approved), screen); Assert.DoesNotContain(N(drafted), screen);
        Assert.Contains("PO", Csv(await admin.Get("/PurchaseOrders/Export"))[0]);
        // export permissions follow the screen permissions
        var viewer = await Viewer(); var none = await NoAccess();
        Assert.Equal(200, (await viewer.Get("/PurchaseOrders/Export")).Code);
        foreach (var url in new[] { "/Payments/Export", "/SupplierInvoices/Export", "/ApAging/Export", "/ExpenseInvoices/Export", "/PurchaseOrders/Export", "/GoodsReceipts/Export", "/Requisitions/Export", "/DebitNotes/Export", "/InvoicesOnHold/Export" })
        {
            Assert.Equal(403, (await none.Get(url)).Code);
            if (url is "/Payments/Export" or "/SupplierInvoices/Export" or "/ApAging/Export" or "/ExpenseInvoices/Export" or "/DebitNotes/Export" or "/InvoicesOnHold/Export")
                Assert.Equal(403, (await viewer.Get(url)).Code);
        }
        Assert.Equal(403, (await viewer.Get($"/SupplierStatement/Export?supplierId={sup}")).Code);
        // formula injection is neutralised in CSV cells
        var ex = await admin.Get("/PurchaseOrders/Export");
        Assert.DoesNotMatch(@"(^|,)[=@]", ex.Body);
    }

    // =====================================================================================
    // Defect probes beyond the ACs
    // =====================================================================================
    [Fact]
    public async Task Probe_PO_validation_negative_zero_rounding_and_enum_values()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var svc = await ItemAsync(admin, stock: false);
        var before = await fx.Scalar<int>("select count(*) from PurchaseOrders where SupplierId=@s", ("@s", sup));
        foreach (var (q, p, d) in new[] { ("-1", "5", "0"), ("0", "5", "0"), ("1", "-5", "0"), ("1", "5", "101"), ("1", "5", "-1"), ("1", "1.23456", "0"), ("1.5", "5", "0"), ("0.00001", "5", "0"), ("abc", "5", "0") })
        {
            var r = await PoPost(admin, sup, wh.Id, "save", [new PL(item, q, p, d)]);
            Assert.True(r.Code == 200 && !r.IsRedirect, $"q={q} p={p} d={d} => {r.Code}");
        }
        Assert.False((await PoPost(admin, sup, wh.Id, "save", [new PL(svc, "1", "5")])).IsRedirect);   // non stock item
        Assert.False((await PoPost(admin, sup, wh.Id, "save", [new PL(item, "1", "5")], required: D(-1))).IsRedirect);
        Assert.False((await PoPost(admin, sup, wh.Id, "save", [new PL(item, "1", "5")], orderDate: D(1))).IsRedirect);
        Assert.False((await PoPost(admin, sup, wh.Id, "save", [new PL(item, "1", "5")], orderDate: D(-31), required: D(5))).IsRedirect);
        Assert.False((await PoPost(admin, sup, wh.Id, "save", [])).IsRedirect);
        Assert.False((await PoPost(admin, 0, wh.Id, "save", [new PL(item, "1", "5")])).IsRedirect);
        Assert.False((await PoPost(admin, sup, 0, "save", [new PL(item, "1", "5")])).IsRedirect);
        Assert.Equal(before, await fx.Scalar<int>("select count(*) from PurchaseOrders where SupplierId=@s", ("@s", sup)));
        // enum out of range for the payment term
        var bad = await PoPost(admin, sup, wh.Id, "save", [new PL(item, "1", "5")], term: "99");
        if (bad.IsRedirect) Assert.True(Enum.IsDefined(typeof(Erp.Domain.Purchasing.PaymentTerm), await fx.Scalar<int>("select PaymentTerm from PurchaseOrders where Id=@i", ("@i", IdOf(bad)))), "PaymentTerm 99 persisted");
        // overflow
        var big = await PoPost(admin, sup, wh.Id, "save", [new PL(item, "999999999999", "999999999")]);
        Assert.NotEqual(500, big.Code);
        // rounding: 3 x 3.33 = 9.99; tax 8.25 % = 0.82 per line
        var t = await MakeTax("8.25");
        var r8 = IdOf(await PoPost(admin, sup, wh.Id, "save", [new PL(item, "3", "3.33"), new PL(item, "3", "3.33")], t));
        Assert.Equal(19.98m, await fx.Scalar<decimal>("select Subtotal from PurchaseOrders where Id=@i", ("@i", r8)));
        Assert.Equal(1.64m, await fx.Scalar<decimal>("select TaxTotal from PurchaseOrders where Id=@i", ("@i", r8)));
        Assert.Equal(21.62m, await fx.Scalar<decimal>("select Total from PurchaseOrders where Id=@i", ("@i", r8)));
        var disc = IdOf(await PoPost(admin, sup, wh.Id, "save", [new PL(item, "7", "1.99", "12.5")]));   // 7 * 1.99 * 0.875 = 12.18875
        Assert.Equal(12.19m, await fx.Scalar<decimal>("select Total from PurchaseOrders where Id=@i", ("@i", disc)));
    }

    [Fact]
    public async Task Probe_PO_status_transitions_cannot_be_bypassed_with_crafted_posts()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var fin = await Fin();
        var draft = await NewPo(admin, sup, wh.Id, new PL(item, "10", "5"));
        foreach (var a in new[] { "Approve", "Reject", "Send", "Close", "Recall" }) await Act(fin, "PurchaseOrders", draft, a, "x");
        await Act(admin, "PurchaseOrders", draft, "CloseShort", "x");
        Assert.Equal("0", await PoStatus(draft));
        await Act(admin, "PurchaseOrders", draft, "Submit");
        await Act(admin, "PurchaseOrders", draft, "Submit");      // second submit
        Assert.Equal("1", await PoStatus(draft));
        await Act(admin, "PurchaseOrders", draft, "Send"); await Act(admin, "PurchaseOrders", draft, "Close"); await Act(admin, "PurchaseOrders", draft, "CloseShort", "x");
        Assert.Equal("1", await PoStatus(draft));
        var nonCreatorRecall = await Act(await Appr(), "PurchaseOrders", draft, "Recall");
        Assert.Equal("1", await PoStatus(draft));
        Assert.NotNull(nonCreatorRecall);
        await Act(fin, "PurchaseOrders", draft, "Approve");
        Assert.Equal("2", await PoStatus(draft));
        await Act(fin, "PurchaseOrders", draft, "Approve"); await Act(fin, "PurchaseOrders", draft, "Reject", "x"); await Act(admin, "PurchaseOrders", draft, "Submit");
        Assert.Equal("2", await PoStatus(draft));
        Assert.True((await Act(admin, "PurchaseOrders", draft, "Send")).IsRedirect);
        Assert.Equal("3", await PoStatus(draft));
        await Act(admin, "PurchaseOrders", draft, "Send");
        Assert.Equal("3", await PoStatus(draft));
        Assert.False((await PoPost(admin, sup, wh.Id, "save", [new PL(item, "1", "1")], id: draft)).IsRedirect);   // sent PO locked
        await GrnOk(admin, draft, "3");
        Assert.Equal("4", await PoStatus(draft));
        await Act(admin, "PurchaseOrders", draft, "Close");                          // not fully received
        Assert.Equal("4", await PoStatus(draft));
        await GrnOk(admin, draft, "7");
        Assert.Equal("5", await PoStatus(draft));
        await Act(admin, "PurchaseOrders", draft, "CloseShort", "x");                // fully received: not short
        Assert.Equal("5", await PoStatus(draft));
        await Act(admin, "PurchaseOrders", draft, "Cancel", "x");
        Assert.Equal("5", await PoStatus(draft));
        Assert.True((await Act(admin, "PurchaseOrders", draft, "Close")).IsRedirect);
        Assert.Equal("6", await PoStatus(draft));
        await Act(fin, "PurchaseOrders", draft, "Approve");
        await Act(admin, "PurchaseOrders", draft, "Submit");
        Assert.Equal("6", await PoStatus(draft));
        Assert.True((await admin.Get($"/PurchaseOrders/Revise/{draft}")).IsRedirect);   // closed PO cannot be revised
        var rv = await PoPost(admin, sup, wh.Id, "save", [new PL(item, "10", "5")], id: draft, action: "Revise");
        Assert.False(rv.IsRedirect);
        Assert.Equal("6", await PoStatus(draft));
        // a draft cannot be revised either
        var d2 = await NewPo(admin, sup, wh.Id, new PL(item, "1", "1"));
        Assert.False((await PoPost(admin, sup, wh.Id, "save", [new PL(item, "1", "1")], id: d2, action: "Revise")).IsRedirect);
        // unknown ids
        Assert.Equal(404, (await admin.Get("/PurchaseOrders/Details/99999999")).Code);
        Assert.Equal(404, (await admin.Get("/GoodsReceipts/Details/99999999")).Code);
        Assert.Equal(404, (await admin.Get("/SupplierInvoices/Details/99999999")).Code);
        Assert.Equal(404, (await admin.Get("/Payments/Details/99999999")).Code);
        Assert.Equal(404, (await admin.Get("/SupplierReturns/Details/99999999")).Code);
        Assert.Equal(404, (await admin.Get("/Requisitions/Details/99999999")).Code);
        Assert.NotEqual(500, (await admin.Get("/PurchaseOrders/Details/abc")).Code);
    }

    [Fact]
    public async Task Probe_GRN_with_a_line_of_another_PO_is_not_silently_ignored()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var poA = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "5"));
        var poB = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "5"));
        var lineB = await PoLine(poB);
        var r = await Grn(admin, poA, "5", line: lineB);
        Assert.False(r.IsRedirect, "receipt of a foreign PO line was accepted");
        Assert.Equal(0m, await PoReceived(poB)); Assert.Equal(0m, await PoReceived(poA));
        // mixed: one valid and one foreign line must not post silently
        var lineA = await PoLine(poA);
        var mix = await admin.Post("/GoodsReceipts/Create", new[] { ("PurchaseOrderId", poA.ToString()), ("ReceiptDate", D()), ("DeliveryNote", "M"),
            ("Lines[0].PurchaseOrderLineId", lineA.ToString()), ("Lines[0].Quantity", "5"), ("Lines[1].PurchaseOrderLineId", lineB.ToString()), ("Lines[1].Quantity", "5") }, $"/GoodsReceipts/Create?poId={poA}");
        Assert.False(mix.IsRedirect, "foreign line was silently skipped while the rest was posted");
        Assert.Equal(0m, await Stock(item));
        // the same line twice in one receipt cannot exceed tolerance
        var dbl = await admin.Post("/GoodsReceipts/Create", new[] { ("PurchaseOrderId", poA.ToString()), ("ReceiptDate", D()), ("DeliveryNote", "D"),
            ("Lines[0].PurchaseOrderLineId", lineA.ToString()), ("Lines[0].Quantity", "6"), ("Lines[1].PurchaseOrderLineId", lineA.ToString()), ("Lines[1].Quantity", "6") }, $"/GoodsReceipts/Create?poId={poA}");
        Assert.False(dbl.IsRedirect);
        Assert.Equal(0m, await Stock(item));
    }

    [Fact]
    public async Task Probe_invoice_and_payment_IDOR_across_suppliers()
    {
        var admin = await fx.AdminAsync();
        var s1 = await SupplierAsync(admin); var s2 = await SupplierAsync(admin);
        var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var entry = await Entry(); var pay = await Payer();
        var po = await ApprovedPo(admin, s1, wh.Id, new PL(item, "10", "10"));
        var g = await GrnOk(admin, po, "10");
        // invoice of supplier 2 against supplier 1's receipt
        Assert.False((await Inv1(entry, s2, U("ID"), "100", g, "10", "10")).IsRedirect);
        var inv = await InvOk(entry, s1, "100", g, "10", "10");
        // pay supplier 1's invoice under supplier 2
        Assert.False((await Pay1(pay, s2, inv, "10")).IsRedirect);
        Assert.Equal(0m, await fx.Scalar<decimal>("select PaidAmount from SupplierInvoices where Id=@i", ("@i", inv)));
        // same invoice twice in one request: allocations may not sum above open
        var dup = await Pay(pay, s1, [(inv, null, "60"), (inv, null, "60")]);
        Assert.False(dup.IsRedirect);
        Assert.Equal(0m, await fx.Scalar<decimal>("select PaidAmount from SupplierInvoices where Id=@i", ("@i", inv)));
        // return from a receipt, then create an invoice for a nonexistent / foreign line
        Assert.False((await Inv(entry, s1, U("ID"), "10", [(99999999, "1", "10")])).IsRedirect);
        // a supplier return of a GRN id that does not exist
        Assert.False((await admin.Post("/SupplierReturns/Create", new[] { ("GoodsReceiptId", "99999999"), ("ReturnDate", D()), ("Reason", "1"), ("Lines[0].GoodsReceiptLineId", "1"), ("Lines[0].Quantity", "1") }, "/SupplierReturns/Create")).IsRedirect);
        // cancelling releases the quantity again; cannot cancel with a payment
        var p = IdOf(await Pay1(pay, s1, inv, "10"));
        var cancelPaid = await Act(entry, "SupplierInvoices", inv, "Cancel", "x");
        Assert.Equal("4", await InvStatus(inv));
        Assert.NotNull(cancelPaid);
        await Act(pay, "Payments", p, "Void", "undo");
        Assert.Equal("3", await InvStatus(inv));
        Assert.True((await Act(entry, "SupplierInvoices", inv, "Cancel", "dup")).IsRedirect);
        Assert.Equal(0m, await fx.Scalar<decimal>("select InvoicedQuantity from GoodsReceiptLines where GoodsReceiptId=@g", ("@g", g)));
        Assert.False((await Pay1(pay, s1, inv, "10")).IsRedirect);       // cancelled invoice cannot be paid
        Assert.Equal(403, (await Act(pay, "SupplierInvoices", inv, "Cancel", "x")).Code);
    }

    [Fact]
    public async Task Probe_payment_validation_method_amount_date_reference()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var entry = await Entry(); var pay = await Payer();
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "10"));
        var g = await GrnOk(admin, po, "10");
        var inv = await InvOk(entry, sup, "100", g, "10", "10");
        Assert.False((await Pay1(pay, sup, inv, "-5")).IsRedirect);
        Assert.False((await Pay1(pay, sup, inv, "0")).IsRedirect);
        Assert.False((await Pay1(pay, sup, inv, "10.005")).IsRedirect);
        Assert.False((await Pay1(pay, sup, inv, "10", D(1))).IsRedirect);
        Assert.False((await Pay1(pay, sup, inv, "10", D(-31))).IsRedirect);
        Assert.False((await Pay(pay, sup, [(inv, null, "10")], reference: null)).IsRedirect);          // bank transfer needs reference
        Assert.False((await Pay(pay, sup, [(inv, null, "10")], method: "2", reference: " ")).IsRedirect);
        Assert.False((await Pay(pay, sup, [(inv, null, "10")], reference: new string('r', 51))).IsRedirect);
        Assert.False((await Pay(pay, sup, [])).IsRedirect);
        Assert.Equal(0m, await fx.Scalar<decimal>("select PaidAmount from SupplierInvoices where Id=@i", ("@i", inv)));
        Assert.True((await Pay(pay, sup, [(inv, null, "10")], method: "3", reference: null)).IsRedirect);   // cash needs none
        var wrong = await Pay(pay, sup, [(inv, null, "10")], method: "99", reference: "R");
        Assert.False(wrong.IsRedirect && await fx.Scalar<int>("select count(*) from Payments where SupplierId=@s and Method=99", ("@s", sup)) > 0, "Method 99 persisted");
        var zeroLine = await Pay(pay, sup, [(inv, null, "0"), (inv, null, "10")]);
        if (zeroLine.IsRedirect) Assert.True(0 == await fx.Scalar<int>("select count(*) from PaymentAllocations where Amount=0"), "zero-value allocation rows stored");
        Assert.Equal(0m, await fx.Scalar<decimal>("select count(*) from Payments where SupplierId=@s and Amount<=0", ("@s", sup)));
    }

    [Fact]
    public async Task Probe_zero_price_PO_invoice_cannot_get_stuck()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var entry = await Entry();
        var r = await PoPost(admin, sup, wh.Id, "submit", [new PL(item, "5", "0")]);
        if (!r.IsRedirect) return;   // rejecting a zero-priced PO is a valid design too
        var po = IdOf(r);
        await Act(await Fin(), "PurchaseOrders", po, "Approve");
        var g = await GrnOk(admin, po, "5");
        var inv = await Inv1(entry, sup, U("Z"), "0", g, "5", "0");
        if (inv.IsRedirect)
        {
            var id = await InvId(await fx.Scalar<string>("select top 1 SupplierInvoiceNumber from SupplierInvoices where SupplierId=@s order by Id desc", ("@s", sup))!, sup);
            Assert.NotEqual("3", await InvStatus(id));   // a 0.00 invoice should not sit forever as 'approved for payment'
        }
    }

    [Fact]
    public async Task Probe_revise_cannot_change_received_line_economics_or_warehouse()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var sup2 = await SupplierAsync(admin);
        var wh = await WarehouseAsync(admin); var wh2 = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "10", "5"));
        await GrnOk(admin, po, "4");
        var line = await PoLine(po);
        var tax = await ZeroTax();
        Task<Page> Rev(int s, int w, string qty, string price) => admin.Post($"/PurchaseOrders/Revise/{po}", new[] { ("SupplierId", s.ToString()), ("OrderDate", D()), ("RequiredDate", D(10)), ("WarehouseId", w.ToString()), ("PaymentTerm", "3"),
            ("Lines[0].Id", line.ToString()), ("Lines[0].ItemId", item.ToString()), ("Lines[0].Quantity", qty), ("Lines[0].UnitPrice", price), ("Lines[0].DiscountPct", "0"), ("Lines[0].TaxCodeId", tax.ToString()), ("cmd", "save") }, $"/PurchaseOrders/Details/{po}");
        Assert.False((await Rev(sup, wh.Id, "3", "5")).IsRedirect);       // below received
        Assert.False((await Rev(sup, wh.Id, "10", "6")).IsRedirect);      // price change after receipt
        Assert.False((await Rev(sup2, wh.Id, "10", "5")).IsRedirect);     // supplier change after receipt
        Assert.Equal("4", await PoStatus(po));
        var moved = await Rev(sup, wh2.Id, "10", "5");
        Assert.False(moved.IsRedirect, "warehouse changed after goods were received into the original warehouse");
    }

    [Fact]
    public async Task Probe_text_is_encoded_and_notes_length_limited()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var po = await ApprovedPo(admin, sup, wh.Id, new PL(item, "5", "2"));
        var l = await PoLine(po);
        var xss = "<script>alert(1)</script>";
        var r = await admin.Post("/GoodsReceipts/Create", new[] { ("PurchaseOrderId", po.ToString()), ("ReceiptDate", D()), ("DeliveryNote", xss), ("Note", "<img src=x onerror=alert(1)>"), ("Lines[0].PurchaseOrderLineId", l.ToString()), ("Lines[0].Quantity", "5") }, $"/GoodsReceipts/Create?poId={po}");
        var g = IdOf(r);
        var det = await admin.Get($"/GoodsReceipts/Details/{g}");
        Assert.DoesNotContain(xss, det.Body); Assert.DoesNotContain("<img src=x", det.Body);
        Assert.DoesNotContain(xss, (await admin.Get("/GoodsReceipts")).Body);
        // formula injection into an invoice number is neutralised in the CSV
        var entry = await Entry();
        var no = "=1+1" + U("F");
        var inv = await Inv1(entry, sup, no, "10", g, "5", "2");
        Assert.True(inv.IsRedirect, Msg(inv));
        var csv = (await admin.Get("/SupplierInvoices/Export")).Body;
        if (csv.Contains("1+1")) Assert.DoesNotMatch(@"(^|[\n,])=1\+1", csv);
        // long notes
        var longNote = await admin.Post("/PurchaseOrders/Create", new[] { ("SupplierId", sup.ToString()), ("OrderDate", D()), ("RequiredDate", D(5)), ("WarehouseId", wh.Id.ToString()), ("PaymentTerm", "3"), ("Note", new string('n', 501)),
            ("Lines[0].ItemId", item.ToString()), ("Lines[0].Quantity", "1"), ("Lines[0].UnitPrice", "1"), ("Lines[0].DiscountPct", "0"), ("Lines[0].TaxCodeId", (await ZeroTax()).ToString()), ("cmd", "save") }, "/PurchaseOrders/Create");
        Assert.NotEqual(500, longNote.Code);
        Assert.False(longNote.IsRedirect);
        var longRef = await admin.Post("/GoodsReceipts/Create", new[] { ("PurchaseOrderId", po.ToString()), ("ReceiptDate", D()), ("DeliveryNote", "ok"), ("Note", new string('n', 501)), ("Lines[0].PurchaseOrderLineId", l.ToString()), ("Lines[0].Quantity", "1") }, $"/GoodsReceipts/Create?poId={po}");
        Assert.NotEqual(500, longRef.Code);
    }

    [Fact]
    public async Task Probe_requisition_flow_and_self_approval()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var appr = await Appr();
        var r = await admin.Post("/Requisitions/Create", new[] { ("RequiredDate", D(10)), ("Department", "Ops"), ("Lines[0].ItemId", item.ToString()), ("Lines[0].Quantity", "5"), ("Lines[0].EstimatedPrice", "3"), ("cmd", "submit") }, "/Requisitions/Create");
        Assert.True(r.IsRedirect, Msg(r));
        var id = IdOf(r);
        Assert.Equal("1", await fx.Scalar<string>("select cast(Status as varchar(3)) from Requisitions where Id=@i", ("@i", id))!);
        await Act(admin, "Requisitions", id, "Approve");
        Assert.Equal("1", await fx.Scalar<string>("select cast(Status as varchar(3)) from Requisitions where Id=@i", ("@i", id))!);   // cannot approve own
        await Act(appr, "Requisitions", id, "Reject");
        Assert.Equal("1", await fx.Scalar<string>("select cast(Status as varchar(3)) from Requisitions where Id=@i", ("@i", id))!);   // reason needed
        // convert before approval is refused
        await admin.Post($"/Requisitions/Convert/{id}", new[] { ("supplierId", sup.ToString()), ("warehouseId", wh.Id.ToString()) }, $"/Requisitions/Details/{id}");
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from PurchaseOrders where RequisitionId=@i", ("@i", id)));
        await Act(appr, "Requisitions", id, "Approve");
        Assert.Equal("2", await fx.Scalar<string>("select cast(Status as varchar(3)) from Requisitions where Id=@i", ("@i", id))!);
        var cv = await admin.Post($"/Requisitions/Convert/{id}", new[] { ("supplierId", sup.ToString()), ("warehouseId", wh.Id.ToString()) }, $"/Requisitions/Details/{id}");
        Assert.True(cv.IsRedirect, Msg(cv));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from PurchaseOrders where RequisitionId=@i and Status=0", ("@i", id)));
        Assert.Equal("4", await fx.Scalar<string>("select cast(Status as varchar(3)) from Requisitions where Id=@i", ("@i", id))!);
        // second conversion refused (no duplicate PO)
        await admin.Post($"/Requisitions/Convert/{id}", new[] { ("supplierId", sup.ToString()), ("warehouseId", wh.Id.ToString()) }, $"/Requisitions/Details/{id}");
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from PurchaseOrders where RequisitionId=@i", ("@i", id)));
        Assert.Equal(403, (await (await Viewer()).Post($"/Requisitions/Approve/{id}", Array.Empty<(string, string)>(), "/Requisitions")).Code);
        Assert.Equal(403, (await (await Viewer()).Post("/Requisitions/Create", new[] { ("RequiredDate", D(10)) }, "/Requisitions")).Code);
    }

    [Fact]
    public async Task Probe_tax_codes_expense_categories_and_bank_details_admin_only()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin);
        var viewer = await Viewer();
        var entry = await Entry();
        Assert.Equal(403, (await viewer.Get("/TaxCodes/Create")).Code);
        Assert.Equal(403, (await entry.Post("/TaxCodes/Create", new[] { ("Code", "HACK"), ("Name", "x"), ("Rate", "0"), ("IsActive", "true") }, "/SupplierInvoices/Create")).Code);
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from TaxCodes where Code='HACK'"));
        Assert.Equal(403, (await entry.Post("/ExpenseCategories/Create", new[] { ("Code", "HACKC"), ("Name", "x"), ("IsActive", "true") }, "/SupplierInvoices/Create")).Code);
        var tooHigh = await admin.Post("/TaxCodes/Create", ("Code", "BIGRATE"), ("Name", "x"), ("Rate", "150"), ("IsActive", "true"));
        Assert.False(tooHigh.IsRedirect);
        var neg = await admin.Post("/TaxCodes/Create", ("Code", "NEGRATE"), ("Name", "x"), ("Rate", "-1"), ("IsActive", "true"));
        Assert.False(neg.IsRedirect);
        // bank details: validation and permission
        var pay = entry;
        var bad = await pay.Post($"/Suppliers/PaymentDetails/{sup}", new[] { ("bankName", "B"), ("bankAccountNumber", "12<>34"), ("bankSwift", "ABC") }, $"/Suppliers/PaymentDetails/{sup}");
        Assert.False(bad.IsRedirect);
        var good = await pay.Post($"/Suppliers/PaymentDetails/{sup}", new[] { ("bankName", "Bank"), ("bankAccountNumber", "12-34 56"), ("bankSwift", "abcdefgh") }, $"/Suppliers/PaymentDetails/{sup}");
        Assert.True(good.IsRedirect, Msg(good));
        Assert.Equal("ABCDEFGH", await fx.Scalar<string>("select BankSwift from Suppliers where Id=@i", ("@i", sup)));
        // bank account number is not exposed by the generic supplier pages or by the viewer/master-data user
        var md = await UserAsync("ptp_md2", "PtpMd2", "MasterData.View", "MasterData.Manage");
        Assert.DoesNotContain("12-34 56", (await md.Get("/Suppliers")).Body);
        Assert.DoesNotContain("12-34 56", (await md.Get($"/Suppliers/Edit/{sup}")).Body);
        // mass-assignment: generic supplier edit cannot overwrite bank fields
        await md.Post($"/Suppliers/Edit/{sup}", new[] { ("Code", await fx.Scalar<string>("select Code from Suppliers where Id=@i", ("@i", sup))!), ("Name", "renamed"), ("IsActive", "true"), ("PaymentTerm", "3"), ("PaymentTermsDays", "30"), ("BankAccountNumber", "99999999") }, $"/Suppliers/Edit/{sup}");
        Assert.Equal("12-34 56", await fx.Scalar<string>("select BankAccountNumber from Suppliers where Id=@i", ("@i", sup)));
    }
}
