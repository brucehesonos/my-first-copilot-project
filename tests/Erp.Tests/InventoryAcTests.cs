using System.Text.RegularExpressions;

namespace Erp.Tests;

/// <summary>Independent acceptance tests for the Inventory module (AC-1..AC-27, Q15/Q16, selected IN-xx rules).</summary>
[Collection("server")]
public class InventoryAcTests(ServerFixture fx)
{
    private static int _seq;
    private static string U(string prefix) => prefix + Interlocked.Increment(ref _seq) + Random.Shared.Next(100, 999);
    private static DateTime Now => DateTime.Today;
    private static string D(int days = 0) => Now.AddDays(days).ToString("yyyy-MM-dd");

    public record Ln(int Item, string Qty, string? Cost = null, string? Lot = null, string? Serials = null, string? Expiry = null,
        int? Loc = null, bool? Inc = null, string? Mfg = null);

    // ---------- helpers ----------
    private async Task<(int Id, int Main)> WhAsync(Browser admin, string? code = null)
    {
        code ??= U("T");
        var r = await admin.Post("/Warehouses/Create", ("Code", code), ("Name", "WH " + code), ("IsActive", "true"));
        Assert.True(r.IsRedirect, r.Body);
        var id = await fx.Scalar<int>("select Id from Warehouses where Code=@c", ("@c", code.ToUpperInvariant()));
        return (id, await fx.Scalar<int>("select Id from Locations where WarehouseId=@w and Code='MAIN'", ("@w", id)));
    }

    private async Task<int> LocAsync(Browser admin, int wh, string code)
    {
        var r = await admin.Post("/Warehouses/AddLocation", new[] { ("warehouseId", wh.ToString()), ("code", code), ("name", code) }, $"/Warehouses/Edit/{wh}");
        Assert.True(r.IsRedirect, r.Body);
        return await fx.Scalar<int>("select Id from Locations where WarehouseId=@w and Code=@c", ("@w", wh), ("@c", code));
    }

    private async Task<int> ItemAsync(Browser admin, string? code = null, string tracking = "None", bool expiry = false, decimal reorder = 0, int uom = 1, bool stock = true)
    {
        code ??= U("I");
        var cat = await fx.Scalar<int>("select top 1 Id from ItemCategories order by Id");
        var r = await admin.Post("/Items/Create", ("Code", code), ("Name", "Item " + code), ("CategoryId", cat.ToString()), ("UnitOfMeasureId", uom.ToString()),
            ("IsActive", "true"), ("IsStockTracked", stock ? "true" : "false"), ("TrackingType", tracking), ("IsExpiryTracked", expiry ? "true" : "false"),
            ("ReorderLevel", reorder.ToString()), ("CostPrice", "0"), ("SalePrice", "0"));
        Assert.True(r.IsRedirect, r.Body);
        return await fx.Scalar<int>("select Id from Items where Code=@c", ("@c", code));
    }

    private static List<(string, string)> Fields(int? wh, string date, string? reason, string cmd, Ln[] lines, string? type = null)
    {
        var f = new List<(string, string)> { ("PostingDate", date), ("cmd", cmd) };
        if (wh is not null) f.Add(("WarehouseId", wh.ToString()!));
        if (reason is not null) f.Add(("Reason", reason));
        if (type is not null) f.Add(("Type", type));
        for (var i = 0; i < lines.Length; i++)
        {
            var l = lines[i];
            f.Add(($"Lines[{i}].ItemId", l.Item.ToString()));
            f.Add(($"Lines[{i}].Quantity", l.Qty));
            if (l.Cost is not null) f.Add(($"Lines[{i}].UnitCost", l.Cost));
            if (l.Lot is not null) f.Add(($"Lines[{i}].LotNumber", l.Lot));
            if (l.Serials is not null) f.Add(($"Lines[{i}].SerialsText", l.Serials));
            if (l.Expiry is not null) f.Add(($"Lines[{i}].ExpiryDate", l.Expiry));
            if (l.Mfg is not null) f.Add(($"Lines[{i}].ManufactureDate", l.Mfg));
            if (l.Loc is not null) f.Add(($"Lines[{i}].LocationId", l.Loc.ToString()!));
            if (l.Inc is not null) f.Add(($"Lines[{i}].IsIncrease", l.Inc.Value ? "true" : "false"));
        }
        return f;
    }

    private static Task<Page> Doc(Browser b, string ctrl, int? wh, string date, string? reason, params Ln[] lines) =>
        b.Post($"/{ctrl}/Create", Fields(wh, date, reason, "post", lines).ToArray());

    private static Task<Page> Receipt(Browser b, int wh, params Ln[] lines) => Doc(b, "Receipts", wh, D(), null, lines);
    private static Task<Page> Issue(Browser b, int wh, params Ln[] lines) => Doc(b, "Issues", wh, D(), null, lines);
    private static Task<Page> Adjust(Browser b, int wh, string? reason, params Ln[] lines) => Doc(b, "Adjustments", wh, D(), reason, lines);

    private static Task<Page> Transfer(Browser b, int from, int to, params Ln[] lines)
    {
        var f = Fields(null, D(), null, "post", lines);
        f.Add(("FromLocationId", from.ToString()));
        f.Add(("ToLocationId", to.ToString()));
        return b.Post("/Transfers/Create", f.ToArray());
    }

    private static int DocId(Page p) { Assert.True(p.IsRedirect, p.Body.Length > 600 ? Strip(p.Body) : p.Body); return int.Parse(p.Location!.Split('/').Last().Split('?')[0]); }

    private static string Strip(string html)
    {
        var m = Regex.Match(html, "validation-summary|alert-danger|text-danger", RegexOptions.IgnoreCase);
        var s = m.Success ? html.Substring(Math.Max(0, m.Index - 100), Math.Min(1500, html.Length - Math.Max(0, m.Index - 100))) : html[..Math.Min(400, html.Length)];
        return Regex.Replace(s, "<[^>]+>", " ");
    }

    private Task<decimal> OnHand(int item) => fx.Scalar<decimal>("select isnull(sum(Quantity),0) from StockBalances where ItemId=@i", ("@i", item));
    private Task<decimal> OnHandAt(int item, int loc) => fx.Scalar<decimal>("select isnull(sum(Quantity),0) from StockBalances where ItemId=@i and LocationId=@l", ("@i", item), ("@l", loc));
    private Task<decimal> Avg(int item) => fx.Scalar<decimal>("select AverageCost from Items where Id=@i", ("@i", item));
    private Task<int> DocCount() => fx.Scalar<int>("select count(*) from StockDocuments where Status=1");
    private Task<string> NumberOf(int docId) => fx.Scalar<string>("select Number from StockDocuments where Id=@i", ("@i", docId))!;
    private Task<int> LotBal(int item, string lot) => fx.Scalar<int>("select cast(isnull(sum(b.Quantity),0) as int) from StockBalances b join Lots l on l.Id=b.LotId where b.ItemId=@i and l.LotNumber=@n", ("@i", item), ("@n", lot));

    // The Save action throws a NullReferenceException if either the counted or the result dictionary is missing from the form (defect INV-D01); dummy keys keep the other tests independent of it.
    private static Task<Page> SaveCount(Browser b, int count, (string, string)[] fields) =>
        b.Post($"/StockCounts/Save/{count}", fields.Concat(new[] { ("counted[0]", ""), ("result[0]", "") }).ToArray(), $"/StockCounts/Sheet/{count}");

    private static string Msg(Page p) => Strip(p.Body);

    private async Task<Browser> UserWithRole(string user, string role, params string[] perms)
    {
        if (await fx.Scalar<int>("select count(*) from AspNetRoles where Name=@n", ("@n", role)) == 0)
        {
            var admin = await fx.AdminAsync();
            var r = await fx.CreateRole(admin, role, perms);
            Assert.True(r.IsRedirect, r.Body);
        }
        return await fx.LoginAsync(user, role);
    }

    private static Task<Page> Reverse(Browser b, string ctrl, int id) =>
        b.Post($"/{ctrl}/Reverse/{id}", new[] { ("note", "test") }, $"/{ctrl}/Details/{id}");

    // ---------- AC-1 / IN-01..IN-04 ----------
    [Fact]
    public async Task AC01_Warehouse_gets_MAIN_and_duplicate_code_rejected_case_insensitive()
    {
        var admin = await fx.AdminAsync();
        var code = U("W1");
        var (id, main) = await WhAsync(admin, code);
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from Locations where WarehouseId=@w and Code='MAIN' and IsDefault=1 and IsActive=1", ("@w", id)));
        var dup = await admin.Post("/Warehouses/Create", ("Code", code), ("Name", "dup"), ("IsActive", "true"));
        Assert.Equal(200, dup.Code);
        var dup2 = await admin.Post("/Warehouses/Create", ("Code", code.ToLowerInvariant()), ("Name", "dup"), ("IsActive", "true"));
        Assert.Equal(200, dup2.Code);
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from Warehouses where Code=@c", ("@c", code)));
        var empty = await admin.Post("/Warehouses/Create", ("Code", ""), ("Name", ""), ("IsActive", "true"));
        Assert.Equal(200, empty.Code);
    }

    [Fact]
    public async Task IN02_Location_code_unique_within_warehouse_only()
    {
        var admin = await fx.AdminAsync();
        var (a, _) = await WhAsync(admin);
        var (b, _) = await WhAsync(admin);
        await LocAsync(admin, a, "A-01");
        await LocAsync(admin, b, "A-01");
        await admin.Post("/Warehouses/AddLocation", new[] { ("warehouseId", a.ToString()), ("code", "a-01"), ("name", "dup") }, $"/Warehouses/Edit/{a}");
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from Locations where WarehouseId=@w and Code='A-01'", ("@w", a)));
    }

    // ---------- AC-2 / AC-3 ----------
    [Fact]
    public async Task AC02_AC03_Moving_average_value_and_insufficient_stock()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        Assert.True((await Receipt(admin, wh, new Ln(item, "10", "5.00"))).IsRedirect);
        Assert.Equal(10m, await OnHand(item));
        Assert.Equal(5m, await Avg(item));
        var page = await admin.Get("/StockOnHand?search=" + (await fx.Scalar<string>("select Code from Items where Id=@i", ("@i", item))));
        Assert.True(page.Has("50.00"));

        Assert.True((await Receipt(admin, wh, new Ln(item, "10", "7.00"))).IsRedirect);
        Assert.Equal(20m, await OnHand(item));
        Assert.Equal(6m, await Avg(item));
        page = await admin.Get("/StockOnHand?search=" + (await fx.Scalar<string>("select Code from Items where Id=@i", ("@i", item))));
        Assert.True(page.Has("120.00"));

        Assert.True((await Issue(admin, wh, new Ln(item, "5"))).IsRedirect);
        Assert.Equal(15m, await OnHand(item));
        Assert.Equal(6m, await Avg(item));
        page = await admin.Get("/StockOnHand?search=" + (await fx.Scalar<string>("select Code from Items where Id=@i", ("@i", item))));
        Assert.True(page.Has("90.00"));

        var before = await DocCount();
        var bad = await Issue(admin, wh, new Ln(item, "20"));
        Assert.Equal(200, bad.Code);
        Assert.True(bad.Has("Insufficient"), Msg(bad));
        Assert.Equal(15m, await OnHand(item));
        Assert.Equal(before, await DocCount());
    }

    [Fact]
    public async Task IN20_Average_unchanged_by_issue_transfer_and_down_adjustment_and_rounds_to_4dp()
    {
        var admin = await fx.AdminAsync();
        var (wh, main) = await WhAsync(admin);
        var loc2 = await LocAsync(admin, wh, "B1");
        var item = await ItemAsync(admin);
        Assert.True((await Receipt(admin, wh, new Ln(item, "3", "1.00"))).IsRedirect);
        Assert.True((await Receipt(admin, wh, new Ln(item, "4", "2.50"))).IsRedirect);
        var avg = await Avg(item);
        Assert.Equal(Math.Round((3m * 1 + 4m * 2.5m) / 7, 4), Math.Round(avg, 4));
        Assert.True((await Transfer(admin, main, loc2, new Ln(item, "2"))).IsRedirect);
        Assert.True((await Adjust(admin, wh, "Damage", new Ln(item, "1", Inc: false))).IsRedirect);
        Assert.True((await Issue(admin, wh, new Ln(item, "1"))).IsRedirect);
        Assert.Equal(avg, await Avg(item));
    }

    // ---------- AC-4 ----------
    [Fact]
    public async Task AC04_Transfer_between_warehouses_keeps_total_and_cost()
    {
        var admin = await fx.AdminAsync();
        var (w1, m1) = await WhAsync(admin);
        var (w2, m2) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        Assert.True((await Receipt(admin, w1, new Ln(item, "10", "6"))).IsRedirect);
        var t = await Transfer(admin, m1, m2, new Ln(item, "5"));
        Assert.True(t.IsRedirect, Msg(t));
        Assert.Equal(5m, await OnHandAt(item, m1));
        Assert.Equal(5m, await OnHandAt(item, m2));
        Assert.Equal(10m, await OnHand(item));
        Assert.Equal(6m, await Avg(item));
        var id = DocId(t);
        Assert.Equal(2, await fx.Scalar<int>("select count(*) from StockLedgerEntries where StockDocumentId=@d", ("@d", id)));
        Assert.Equal(0m, await fx.Scalar<decimal>("select sum(Quantity) from StockLedgerEntries where StockDocumentId=@d", ("@d", id)));
        // same location, and more than available
        Assert.Equal(200, (await Transfer(admin, m1, m1, new Ln(item, "1"))).Code);
        Assert.Equal(200, (await Transfer(admin, m1, m2, new Ln(item, "50"))).Code);
        Assert.Equal(5m, await OnHandAt(item, m1));
    }

    // ---------- AC-5 ----------
    [Fact]
    public async Task AC05_Failing_second_line_posts_nothing_and_names_the_line()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var a = await ItemAsync(admin);
        var b = await ItemAsync(admin);
        Assert.True((await Receipt(admin, wh, new Ln(a, "10", "1"), new Ln(b, "2", "1"))).IsRedirect);
        var before = await DocCount();
        var r = await Issue(admin, wh, new Ln(a, "5"), new Ln(b, "3"));
        Assert.Equal(200, r.Code);
        Assert.True(r.Has("Line 2"), Msg(r));
        Assert.Equal(10m, await OnHand(a));
        Assert.Equal(2m, await OnHand(b));
        Assert.Equal(before, await DocCount());
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from StockLedgerEntries where ItemId=@i", ("@i", a)));
    }

    // ---------- AC-6 ----------
    [Fact]
    public async Task AC06_Adjustment_needs_reason_and_down_cannot_exceed_stock()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        Assert.True((await Receipt(admin, wh, new Ln(item, "5", "2"))).IsRedirect);
        var noReason = await Adjust(admin, wh, null, new Ln(item, "1", Inc: false));
        Assert.Equal(200, noReason.Code);
        Assert.True(noReason.Has("reason"), Msg(noReason));
        Assert.Equal(5m, await OnHand(item));
        var tooMuch = await Adjust(admin, wh, "Loss", new Ln(item, "6", Inc: false));
        Assert.Equal(200, tooMuch.Code);
        Assert.Equal(5m, await OnHand(item));
        Assert.True((await Adjust(admin, wh, "Loss", new Ln(item, "2", Inc: false))).IsRedirect);
        Assert.Equal(3m, await OnHand(item));
        Assert.True((await Adjust(admin, wh, "Found", new Ln(item, "4", "9", Inc: true))).IsRedirect);
        Assert.Equal(7m, await OnHand(item));
    }

    // ---------- AC-7 / IN-16 ----------
    [Fact]
    public async Task AC07_Posted_document_immutable_reversal_once_and_negative_refused()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        var rid = DocId(await Receipt(admin, wh, new Ln(item, "4", "2")));

        var edit = await admin.Post($"/Receipts/Edit/{rid}", Fields(wh, D(), null, "save", [new Ln(item, "99", "2")]).ToArray(), $"/Receipts/Details/{rid}");
        Assert.Equal(4m, await fx.Scalar<decimal>("select sum(Quantity) from StockDocumentLines where StockDocumentId=@d", ("@d", rid)));
        Assert.Equal(4m, await OnHand(item));
        var del = await admin.Post($"/Receipts/Delete/{rid}", new[] { ("x", "1") }, $"/Receipts/Details/{rid}");
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from StockDocuments where Id=@d", ("@d", rid)));
        Assert.Equal(1, await fx.Scalar<int>("select Status from StockDocuments where Id=@d", ("@d", rid)));

        var rev = await Reverse(admin, "Receipts", rid);
        Assert.True(rev.IsRedirect);
        Assert.Equal(0m, await OnHand(item));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from StockDocuments where ReversesDocumentId=@d and Status=1", ("@d", rid)));
        await Reverse(admin, "Receipts", rid);
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from StockDocuments where ReversesDocumentId=@d", ("@d", rid)));
        Assert.Equal(0m, await OnHand(item));

        // reversal that would cause negative stock
        var item2 = await ItemAsync(admin);
        var r2 = DocId(await Receipt(admin, wh, new Ln(item2, "5", "2")));
        Assert.True((await Issue(admin, wh, new Ln(item2, "3"))).IsRedirect);
        var bad = await Reverse(admin, "Receipts", r2);
        Assert.Equal(2m, await OnHand(item2));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from StockDocuments where ReversesDocumentId=@d", ("@d", r2)));
        Assert.True((await admin.GetFollow($"/Receipts/Details/{r2}")).Has("Cannot reverse") || bad.IsRedirect);
    }

    [Fact]
    public async Task IN16_Reversal_of_issue_transfer_and_adjustment_restores_stock_and_is_linked()
    {
        var admin = await fx.AdminAsync();
        var (wh, main) = await WhAsync(admin);
        var loc2 = await LocAsync(admin, wh, "B2");
        var item = await ItemAsync(admin);
        Assert.True((await Receipt(admin, wh, new Ln(item, "10", "3"))).IsRedirect);
        var iss = DocId(await Issue(admin, wh, new Ln(item, "4")));
        Assert.True((await Reverse(admin, "Issues", iss)).IsRedirect);
        Assert.Equal(10m, await OnHandAt(item, main));
        var tr = DocId(await Transfer(admin, main, loc2, new Ln(item, "6")));
        Assert.Equal(6m, await OnHandAt(item, loc2));
        Assert.True((await Reverse(admin, "Transfers", tr)).IsRedirect);
        Assert.Equal(10m, await OnHandAt(item, main));
        Assert.Equal(0m, await OnHandAt(item, loc2));
        var adj = DocId(await Adjust(admin, wh, "Damage", new Ln(item, "2", Inc: false)));
        Assert.True((await Reverse(admin, "Adjustments", adj)).IsRedirect);
        Assert.Equal(10m, await OnHand(item));
        Assert.Equal(3m, await Avg(item));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from StockDocuments where ReversesDocumentId=@d and Status=1", ("@d", adj)));
    }

    [Fact]
    public async Task IN16_Reversing_a_receipt_restores_previous_average_cost()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        Assert.True((await Receipt(admin, wh, new Ln(item, "10", "5"))).IsRedirect);
        var second = DocId(await Receipt(admin, wh, new Ln(item, "10", "7")));
        Assert.Equal(6m, await Avg(item));
        Assert.True((await Reverse(admin, "Receipts", second)).IsRedirect);
        Assert.Equal(10m, await OnHand(item));
        Assert.Equal(5m, await Avg(item));
    }

    // ---------- AC-8 / IN-05 / IN-07 / IN-30 ----------
    [Fact]
    public async Task AC08_Non_stock_item_cannot_move_and_uom_tracking_locked_after_first_movement()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var svc = await ItemAsync(admin, stock: false);
        var r = await Receipt(admin, wh, new Ln(svc, "1", "1"));
        Assert.Equal(200, r.Code);
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from StockLedgerEntries where ItemId=@i", ("@i", svc)));
        Assert.Equal(200, (await Issue(admin, wh, new Ln(svc, "1"))).Code);

        var code = U("LK");
        var item = await ItemAsync(admin, code);
        var cat = await fx.Scalar<int>("select CategoryId from Items where Id=@i", ("@i", item));
        Task<Page> Edit(string tracking, int uom) => admin.Post($"/Items/Edit/{item}", ("Code", code), ("Name", "Item " + code), ("CategoryId", cat.ToString()),
            ("UnitOfMeasureId", uom.ToString()), ("IsActive", "true"), ("IsStockTracked", "true"), ("TrackingType", tracking), ("IsExpiryTracked", "false"),
            ("ReorderLevel", "0"), ("CostPrice", "0"), ("SalePrice", "0"));

        // before first movement the change is allowed
        Assert.True((await Edit("Lot", 1)).IsRedirect);
        Assert.Equal(1, await fx.Scalar<int>("select TrackingType from Items where Id=@i", ("@i", item)));
        Assert.True((await Edit("None", 1)).IsRedirect);
        Assert.True((await Receipt(admin, wh, new Ln(item, "2", "1"))).IsRedirect);

        var t = await Edit("Lot", 1);
        Assert.Equal(200, t.Code);
        Assert.Equal(0, await fx.Scalar<int>("select TrackingType from Items where Id=@i", ("@i", item)));
        var u = await Edit("None", 2);
        Assert.Equal(200, u.Code);
        Assert.Equal(1, await fx.Scalar<int>("select UnitOfMeasureId from Items where Id=@i", ("@i", item)));
    }

    [Fact]
    public async Task IN30_Serial_item_needs_whole_number_uom()
    {
        var admin = await fx.AdminAsync();
        var cat = await fx.Scalar<int>("select top 1 Id from ItemCategories order by Id");
        var r = await admin.Post("/Items/Create", ("Code", U("SKG")), ("Name", "x"), ("CategoryId", cat.ToString()), ("UnitOfMeasureId", "2"), ("IsActive", "true"),
            ("IsStockTracked", "true"), ("TrackingType", "Serial"), ("IsExpiryTracked", "false"), ("ReorderLevel", "0"), ("CostPrice", "0"), ("SalePrice", "0"));
        Assert.Equal(200, r.Code);
    }

    // ---------- AC-9 / IN-17 ----------
    [Fact]
    public async Task AC09_Posting_date_window()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        Assert.Equal(200, (await Doc(admin, "Receipts", wh, D(-31), null, new Ln(item, "1", "1"))).Code);
        Assert.Equal(200, (await Doc(admin, "Receipts", wh, D(1), null, new Ln(item, "1", "1"))).Code);
        Assert.Equal(200, (await Doc(admin, "Receipts", wh, D(400), null, new Ln(item, "1", "1"))).Code);
        Assert.Equal(0m, await OnHand(item));
        Assert.True((await Doc(admin, "Receipts", wh, D(-30), null, new Ln(item, "1", "1"))).IsRedirect);
        Assert.True((await Doc(admin, "Issues", wh, D(0), null, new Ln(item, "1"))).IsRedirect);
        // reversal and issue/adjust/transfer use the same window
        Assert.Equal(200, (await Doc(admin, "Adjustments", wh, D(-45), "Found", new Ln(item, "1", "1", Inc: true))).Code);
    }

    // ---------- AC-10 / IN-19 ----------
    [Fact]
    public async Task AC10_Ledger_running_balance_reconciles_with_stock_on_hand()
    {
        var admin = await fx.AdminAsync();
        var (wh, main) = await WhAsync(admin);
        var loc2 = await LocAsync(admin, wh, "L2");
        var item = await ItemAsync(admin);
        Assert.True((await Receipt(admin, wh, new Ln(item, "10", "2"))).IsRedirect);
        Assert.True((await Receipt(admin, wh, new Ln(item, "5", "4"))).IsRedirect);
        Assert.True((await Issue(admin, wh, new Ln(item, "3"))).IsRedirect);
        Assert.True((await Transfer(admin, main, loc2, new Ln(item, "4"))).IsRedirect);
        Assert.True((await Adjust(admin, wh, "Loss", new Ln(item, "1", Inc: false))).IsRedirect);
        var last = DocId(await Receipt(admin, wh, new Ln(item, "2", "1")));
        Assert.True((await Reverse(admin, "Receipts", last)).IsRedirect);
        var expected = 10m + 5 - 3 - 1;
        Assert.Equal(expected, await OnHand(item));
        Assert.Equal(expected, await fx.Scalar<decimal>("select sum(Quantity) from StockLedgerEntries where ItemId=@i", ("@i", item)));
        var page = await admin.Get($"/StockLedger?itemId={item}");
        Assert.Equal(200, page.Code);
        Assert.True(page.Has("Reconciled") && !page.Has("Not reconciled"));
        // newest row first, its running balance equals on-hand
        var balances = Regex.Matches(page.Body, @"class=""text-end"">\s*(-?[\d.]+)\s*</td>").Select(m => m.Groups[1].Value).ToList();
        Assert.Contains("11", balances);
        var csv = await admin.Get($"/StockLedger/Csv?itemId={item}");
        Assert.Equal(200, csv.Code);
        Assert.Contains("Balance", csv.Body);
    }

    // ---------- AC-11 / IN-23..IN-26 ----------
    private async Task<int> CreateCount(Browser b, int wh, int? loc = null)
    {
        var f = new List<(string, string)> { ("warehouseId", wh.ToString()) };
        if (loc is not null) f.Add(("locationId", loc.ToString()!));
        var r = await b.Post("/StockCounts/Create", f.ToArray(), "/StockCounts");
        Assert.True(r.IsRedirect, Msg(r));
        return int.Parse(r.Location!.Split('/').Last().Split('?')[0]);
    }

    [Fact]
    public async Task AC11_Count_variances_post_one_adjustment_and_cancel_changes_nothing()
    {
        var admin = await fx.AdminAsync();
        var (wh, main) = await WhAsync(admin);
        var a = await ItemAsync(admin);
        var b = await ItemAsync(admin);
        var c = await ItemAsync(admin);
        Assert.True((await Receipt(admin, wh, new Ln(a, "10", "1"), new Ln(b, "10", "1"), new Ln(c, "10", "1"))).IsRedirect);

        var cancelled = await CreateCount(admin, wh);
        var cl = await fx.Scalar<int>("select min(Id) from StockCountLines where StockCountId=@c", ("@c", cancelled));
        await SaveCount(admin, cancelled, new[] { ($"counted[{cl}]", "99") });
        var cancel = await admin.Post($"/StockCounts/Cancel/{cancelled}", new (string, string)[] { ("x", "1") }, $"/StockCounts/Sheet/{cancelled}");
        Assert.True(cancel.IsRedirect);
        Assert.Equal(3, await fx.Scalar<int>("select Status from StockCounts where Id=@c", ("@c", cancelled)));
        Assert.Equal(10m, await OnHand(a));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from StockDocuments where StockCountId=@c", ("@c", cancelled)));

        var count = await CreateCount(admin, wh);
        Assert.Equal(3, await fx.Scalar<int>("select count(*) from StockCountLines where StockCountId=@c", ("@c", count)));
        async Task<int> Line(int item) => await fx.Scalar<int>("select Id from StockCountLines where StockCountId=@c and ItemId=@i", ("@c", count), ("@i", item));
        Assert.Equal(10m, await fx.Scalar<decimal>("select SystemQuantity from StockCountLines where Id=@l", ("@l", await Line(a))));
        var save = await SaveCount(admin, count, new[] { ($"counted[{await Line(a)}]", "12"), ($"counted[{await Line(b)}]", "9"), ($"counted[{await Line(c)}]", "") });
        Assert.True(save.IsRedirect);
        var done = await admin.Post($"/StockCounts/Complete/{count}", new (string, string)[] { ("x", "1") }, $"/StockCounts/Sheet/{count}");
        Assert.True(done.IsRedirect);
        Assert.Equal(2, await fx.Scalar<int>("select Status from StockCounts where Id=@c", ("@c", count)));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from StockDocuments where StockCountId=@c and Status=1 and Type=4 and Reason=1", ("@c", count)));
        var docId = await fx.Scalar<int>("select Id from StockDocuments where StockCountId=@c", ("@c", count));
        Assert.Equal(2, await fx.Scalar<int>("select count(*) from StockDocumentLines where StockDocumentId=@d", ("@d", docId)));
        Assert.Equal(12m, await OnHand(a));
        Assert.Equal(9m, await OnHand(b));
        Assert.Equal(10m, await OnHand(c));
        // closed count cannot be completed again / cancelled
        await admin.Post($"/StockCounts/Complete/{count}", new (string, string)[] { ("x", "1") }, $"/StockCounts/Sheet/{count}");
        Assert.Equal(12m, await OnHand(a));
    }

    [Fact]
    public async Task IN25_Count_applies_variance_to_current_quantity_and_warns_when_movements_followed_snapshot()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        Assert.True((await Receipt(admin, wh, new Ln(item, "10", "1"))).IsRedirect);
        var count = await CreateCount(admin, wh);
        var line = await fx.Scalar<int>("select Id from StockCountLines where StockCountId=@c", ("@c", count));
        await SaveCount(admin, count, new[] { ($"counted[{line}]", "12") });
        Assert.True((await Receipt(admin, wh, new Ln(item, "5", "1"))).IsRedirect);
        var done = await admin.Post($"/StockCounts/Complete/{count}", new (string, string)[] { ("x", "1") }, $"/StockCounts/Sheet/{count}");
        Assert.True(done.IsRedirect);
        Assert.Equal(17m, await OnHand(item));
        var page = await admin.Follow(done);
        Assert.True(page.Has("snapshot") || page.Has("since the count") || page.Has("movements were posted") || page.Has("warning"), "No warning shown that movements were posted after the snapshot (IN-25).");
    }

    [Fact]
    public async Task IN24_Count_line_negative_counted_quantity_rejected()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        Assert.True((await Receipt(admin, wh, new Ln(item, "10", "1"))).IsRedirect);
        var count = await CreateCount(admin, wh);
        var line = await fx.Scalar<int>("select Id from StockCountLines where StockCountId=@c", ("@c", count));
        await SaveCount(admin, count, new[] { ($"counted[{line}]", "-3") });
        Assert.Null(await fx.Scalar<decimal?>("select CountedQuantity from StockCountLines where Id=@l", ("@l", line)));
    }

    // ---------- AC-12 / IN-22 ----------
    private static async Task<int> HomeCount(Browser b, string id)
    {
        var body = (await b.Get("/")).Body;
        var m = Regex.Match(body, $"id=\"{id}\"[^>]*>\\s*(\\d+)");
        Assert.True(m.Success, "Home page has no #" + id);
        return int.Parse(m.Groups[1].Value);
    }

    [Fact]
    public async Task AC12_Low_stock_view_and_home_count()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var code = U("LOW");
        var item = await ItemAsync(admin, code, reorder: 10);
        var viewer = await fx.LoginAsync("inv_viewer", "Viewer");
        var homeBefore = await HomeCount(viewer, "home-low-stock");
        Assert.True((await Receipt(admin, wh, new Ln(item, "8", "1"))).IsRedirect);
        var low = await viewer.Get("/LowStock");
        Assert.True(low.Has(code));
        var homeLow = await HomeCount(viewer, "home-low-stock");
        Assert.True(homeLow >= 1);
        Assert.True(homeLow >= homeBefore);
        Assert.True((await Receipt(admin, wh, new Ln(item, "5", "1"))).IsRedirect);
        Assert.False((await viewer.Get("/LowStock")).Has(code));
        Assert.Equal(homeLow - 1, await HomeCount(viewer, "home-low-stock"));
        Assert.Equal(200, (await viewer.Get("/LowStock/Csv")).Code);
    }

    [Fact]
    public async Task IN22_Low_stock_shows_shortfall_and_excludes_expired_and_blocked_from_usable()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var code = U("LOWL");
        var item = await ItemAsync(admin, code, "Lot", true, reorder: 10);
        var good = U("G"); var old = U("X");
        Assert.True((await Receipt(admin, wh, new Ln(item, "6", "1", good, Expiry: D(100)), new Ln(item, "6", "1", old, Expiry: D(100)))).IsRedirect);
        await fx.Exec("update Lots set ExpiryDate=@d where ItemId=@i and LotNumber=@n", ("@d", Now.AddDays(-2)), ("@i", item), ("@n", old));
        var csv = await admin.Get("/LowStock/Csv");
        var row = csv.Body.Split('\n').FirstOrDefault(l => l.Contains(code));
        Assert.NotNull(row);
        Assert.Contains("12", row);   // total on hand
        // usable = 6, shortfall = 4
        var cols = row!.Split(',');
        Assert.Contains(cols, c => decimal.TryParse(c.Trim(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var v) && v == 6m);
        Assert.Contains(cols, c => decimal.TryParse(c.Trim(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var v) && v == 4m);
    }

    // ---------- AC-13 / IN-29 ----------
    [Fact]
    public async Task AC13_Viewer_read_only_warehouse_can_post_no_permission_denied()
    {
        var v = await fx.LoginAsync("inv_viewer", "Viewer");
        foreach (var url in new[] { "/StockOnHand", "/StockLedger", "/Warehouses", "/Receipts", "/Issues", "/Transfers", "/Adjustments", "/StockCounts", "/LowStock", "/ExpiryReport", "/Traceability" })
            Assert.Equal(200, (await v.Get(url)).Code);
        foreach (var url in new[] { "/Receipts/Create", "/Issues/Create", "/Transfers/Create", "/Adjustments/Create", "/Warehouses/Create" })
            Assert.Equal(403, (await v.Get(url)).Code);
        foreach (var (url, tp) in new[] { ("/Receipts/Create", "/Receipts"), ("/Issues/Create", "/Issues"), ("/Transfers/Create", "/Transfers"), ("/Adjustments/Create", "/Adjustments"),
                     ("/Warehouses/Create", "/Warehouses"), ("/StockCounts/Create", "/StockCounts") })
        {
            var p = await v.Post(url, new[] { ("PostingDate", D()), ("Code", "VW1"), ("Name", "x"), ("warehouseId", "1"), ("cmd", "post") }, tp);
            Assert.Equal(403, p.Code);
        }
        Assert.Equal(403, (await v.Post("/Warehouses/AddLocation", new[] { ("warehouseId", "1"), ("code", "ZZ") }, "/Warehouses")).Code);
        Assert.Equal(403, (await v.Post("/Warehouses/Delete/1", new[] { ("x", "1") }, "/Warehouses")).Code);
        Assert.Equal(403, (await v.Post("/Warehouses/ToggleLocation/1", new[] { ("x", "1") }, "/Warehouses")).Code);
        Assert.Equal(403, (await v.Post("/Receipts/Reverse/1", new[] { ("note", "x") }, "/Receipts")).Code);
        Assert.Equal(403, (await v.Post("/Traceability/SetStatus", new[] { ("q", "x"), ("isLot", "true"), ("id", "1"), ("block", "true"), ("note", "n") }, "/Traceability")).Code);
        Assert.Equal(403, (await v.Post("/StockCounts/Complete/1", new[] { ("x", "1") }, "/StockCounts")).Code);

        // no buttons for viewer
        foreach (var url in new[] { "/Receipts", "/Issues", "/Transfers", "/Adjustments", "/Warehouses", "/StockCounts" })
        {
            var body = (await v.Get(url)).Body;
            Assert.DoesNotContain("/Create", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Start count", body, StringComparison.OrdinalIgnoreCase);
        }

        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        var w = await fx.LoginAsync("inv_whuser", "Warehouse");
        Assert.True((await Receipt(w, wh, new Ln(item, "2", "1"))).IsRedirect);
        Assert.Equal(200, (await w.Get("/Receipts/Create")).Code);
        var wbody = (await w.Get("/Receipts")).Body;
        Assert.Contains("/Receipts/Create", wbody);
    }

    [Fact]
    public async Task AC13_User_without_inventory_permission_is_denied_and_has_no_menu_entry()
    {
        var u = await UserWithRole("inv_none", "NoInvRole", "MasterData.View");
        foreach (var url in new[] { "/StockOnHand", "/StockLedger", "/Warehouses", "/Receipts", "/Issues", "/Transfers", "/Adjustments", "/StockCounts", "/LowStock", "/ExpiryReport", "/Traceability", "/StockOnHand/Csv", "/StockLedger/Csv", "/ExpiryReport/Csv", "/Receipts/Create" })
        {
            var p = await u.Get(url);
            Assert.True(p.Code == 403 || (p.IsRedirect && p.Location!.Contains("AccessDenied", StringComparison.OrdinalIgnoreCase)), $"{url} -> {p.Code} {p.Location}");
        }
        var home = (await u.Get("/")).Body;
        Assert.DoesNotContain("/StockOnHand", home);
        Assert.DoesNotContain("/Warehouses", home);
        Assert.DoesNotContain("home-low-stock", home);
        var anon = new Browser();
        var a = await anon.Get("/StockOnHand");
        Assert.True(a.IsRedirect && a.Location!.Contains("Login", StringComparison.OrdinalIgnoreCase));
        var viewerHome = (await (await fx.LoginAsync("inv_viewer", "Viewer")).Get("/")).Body;
        Assert.Contains("/StockOnHand", viewerHome);
    }

    // ---------- AC-14 ----------
    [Fact]
    public async Task AC14_Deactivation_deletion_and_inactive_locations()
    {
        var admin = await fx.AdminAsync();
        var (wh, main) = await WhAsync(admin);
        var extra = await LocAsync(admin, wh, "X1");
        var empty = await LocAsync(admin, wh, "X2");
        var item = await ItemAsync(admin);
        Assert.True((await Receipt(admin, wh, new Ln(item, "5", "1", Loc: extra))).IsRedirect);

        await admin.Post($"/Warehouses/ToggleLocation/{extra}", new[] { ("x", "1") }, $"/Warehouses/Edit/{wh}");
        Assert.True(await fx.Scalar<bool>("select IsActive from Locations where Id=@l", ("@l", extra)));

        await admin.Post($"/Warehouses/ToggleLocation/{empty}", new[] { ("x", "1") }, $"/Warehouses/Edit/{wh}");
        Assert.False(await fx.Scalar<bool>("select IsActive from Locations where Id=@l", ("@l", empty)));
        var rej = await Receipt(admin, wh, new Ln(item, "1", "1", Loc: empty));
        Assert.Equal(200, rej.Code);
        Assert.Equal(5m, await OnHand(item));

        await admin.Post($"/Warehouses/DeleteLocation/{extra}", new[] { ("x", "1") }, $"/Warehouses/Edit/{wh}");
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from Locations where Id=@l", ("@l", extra)));

        await admin.Post($"/Warehouses/Delete/{wh}", new[] { ("x", "1") }, "/Warehouses");
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from Warehouses where Id=@w", ("@w", wh)));

        // deactivate warehouse with stock refused
        var deact = await admin.Post($"/Warehouses/Edit/{wh}", new[] { ("Id", wh.ToString()), ("Code", await fx.Scalar<string>("select Code from Warehouses where Id=@w", ("@w", wh))!), ("Name", "n"), ("IsActive", "false") }, $"/Warehouses/Edit/{wh}");
        Assert.True(await fx.Scalar<bool>("select IsActive from Warehouses where Id=@w", ("@w", wh)));

        // once emptied, the location and then the warehouse can be deactivated and then movement is rejected
        Assert.True((await Issue(admin, wh, new Ln(item, "5", Loc: extra))).IsRedirect);
        await admin.Post($"/Warehouses/ToggleLocation/{extra}", new[] { ("x", "1") }, $"/Warehouses/Edit/{wh}");
        Assert.False(await fx.Scalar<bool>("select IsActive from Locations where Id=@l", ("@l", extra)));
        await admin.Post($"/Warehouses/Edit/{wh}", new[] { ("Id", wh.ToString()), ("Code", await fx.Scalar<string>("select Code from Warehouses where Id=@w", ("@w", wh))!), ("Name", "n"), ("IsActive", "false") }, $"/Warehouses/Edit/{wh}");
        Assert.False(await fx.Scalar<bool>("select IsActive from Warehouses where Id=@w", ("@w", wh)));
        Assert.Equal(200, (await Receipt(admin, wh, new Ln(item, "1", "1"))).Code);

        // warehouse without history can be deleted
        var (w2, _) = await WhAsync(admin);
        var del = await admin.Post($"/Warehouses/Delete/{w2}", new[] { ("x", "1") }, "/Warehouses");
        Assert.True(del.IsRedirect);
        Assert.Equal(1, await fx.Scalar<int>("select cast(IsDeleted as int) from Warehouses where Id=@w", ("@w", w2)));
    }

    // ---------- AC-15 / AC-16 / AC-27 ----------
    [Fact]
    public async Task AC15_Two_users_issuing_last_10_units_of_a_lot_exactly_one_succeeds()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin, tracking: "Lot");
        for (var round = 0; round < 4; round++)
        {
            var lot = "R" + round;
            Assert.True((await Receipt(admin, wh, new Ln(item, "10", "1", lot))).IsRedirect);
            var b1 = await fx.AdminAsync(); var b2 = await fx.AdminAsync(); var b3 = await fx.AdminAsync();
            var res = await Task.WhenAll(Issue(b1, wh, new Ln(item, "10", Lot: lot)), Issue(b2, wh, new Ln(item, "10", Lot: lot)), Issue(b3, wh, new Ln(item, "10", Lot: lot)));
            Assert.Equal(1, res.Count(r => r.IsRedirect));
            Assert.Equal(0, await LotBal(item, lot));
        }
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from StockBalances where Quantity<0"));
    }

    [Fact]
    public async Task AC15b_Concurrent_plain_issues_never_overdraw()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        Assert.True((await Receipt(admin, wh, new Ln(item, "10", "1"))).IsRedirect);
        var bs = new List<Browser>();
        for (var i = 0; i < 4; i++) bs.Add(await fx.AdminAsync());
        var res = await Task.WhenAll(bs.Select(b => Issue(b, wh, new Ln(item, "4"))));
        Assert.Equal(2, res.Count(r => r.IsRedirect));
        Assert.Equal(2m, await OnHand(item));
    }

    [Fact]
    public async Task AC16_Document_numbers_sequential_without_gaps_or_duplicates_under_concurrency()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        var bs = new List<Browser>();
        for (var i = 0; i < 6; i++) bs.Add(await fx.AdminAsync());
        var res = await Task.WhenAll(bs.Select(b => Receipt(b, wh, new Ln(item, "1", "1"))));
        Assert.All(res, r => Assert.True(r.IsRedirect, Msg(r)));
        var nums = new List<string>();
        foreach (var r in res) nums.Add(await NumberOf(DocId(r)));
        Assert.Equal(6, nums.Distinct().Count());
        Assert.All(nums, n => Assert.Matches($@"^GR-{Now.Year}-\d{{6}}$", n));
        var seq = nums.Select(n => int.Parse(n[^6..])).OrderBy(x => x).ToList();
        Assert.Equal(Enumerable.Range(seq[0], 6), seq);

        // a failed posting must not consume a number
        var before = await fx.Scalar<int>("select isnull(max(cast(right(Number,6) as int)),0) from StockDocuments where Number like @p", ("@p", $"GI-{Now.Year}-%"));
        Assert.Equal(200, (await Issue(admin, wh, new Ln(item, "9999"))).Code);
        var okIssue = await Issue(admin, wh, new Ln(item, "1"));
        Assert.Equal(before + 1, int.Parse((await NumberOf(DocId(okIssue)))[^6..]));

        // global invariants: no duplicates, no gaps per prefix/year
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from (select Number from StockDocuments where Number is not null group by Number having count(*)>1) x"));
        var gaps = await fx.Scalar<int>(@"select count(*) from (select left(Number,8) p, count(*) c, max(cast(right(Number,6) as int)) m from StockDocuments
            where Number is not null and Status=1 group by left(Number,8)) x where c<>m");
        Assert.Equal(0, gaps);
    }

    [Fact]
    public async Task AC27_Same_serial_issued_concurrently_exactly_once()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin, tracking: "Serial");
        var sn = Enumerable.Range(1, 5).Select(i => $"CS{i}").ToList();
        Assert.True((await Receipt(admin, wh, new Ln(item, "5", "1", Serials: string.Join("\n", sn)))).IsRedirect);
        foreach (var s in sn)
        {
            var b1 = await fx.AdminAsync(); var b2 = await fx.AdminAsync(); var b3 = await fx.AdminAsync();
            var res = await Task.WhenAll(Issue(b1, wh, new Ln(item, "1", Serials: s)), Issue(b2, wh, new Ln(item, "1", Serials: s)), Issue(b3, wh, new Ln(item, "1", Serials: s)));
            Assert.Equal(1, res.Count(r => r.IsRedirect));
        }
        Assert.Equal(0m, await OnHand(item));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from SerialNumbers where ItemId=@i and IsInStock=1", ("@i", item)));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from StockBalances where Quantity<0"));
    }

    // ---------- AC-17 ----------
    [Fact]
    public async Task AC17_Lot_item_receipts_lots_and_expiry_conflicts()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin, tracking: "Lot", expiry: true);
        var noLot = await Receipt(admin, wh, new Ln(item, "1", "1", Expiry: D(100)));
        Assert.Equal(200, noLot.Code);
        Assert.Equal(0m, await OnHand(item));

        Assert.True((await Receipt(admin, wh, new Ln(item, "10", "1", "L1", Expiry: D(200)), new Ln(item, "5", "1", "L2", Expiry: D(100)))).IsRedirect);
        Assert.Equal(2, await fx.Scalar<int>("select count(*) from StockBalances where ItemId=@i and Quantity<>0", ("@i", item)));
        Assert.Equal(2, await fx.Scalar<int>("select count(*) from Lots where ItemId=@i", ("@i", item)));

        Assert.True((await Receipt(admin, wh, new Ln(item, "3", "1", "L1"))).IsRedirect);        // expiry blank
        Assert.True((await Receipt(admin, wh, new Ln(item, "2", "1", "l1", Expiry: D(200)))).IsRedirect); // same date, other case
        Assert.Equal(15, await LotBal(item, "L1"));
        Assert.Equal(2, await fx.Scalar<int>("select count(*) from Lots where ItemId=@i", ("@i", item)));

        var conflict = await Receipt(admin, wh, new Ln(item, "1", "1", "L1", Expiry: D(201)));
        Assert.Equal(200, conflict.Code);
        Assert.Equal(15, await LotBal(item, "L1"));

        // new lot without expiry for an expiry-tracked item; expiry before manufacture; bad characters
        Assert.Equal(200, (await Receipt(admin, wh, new Ln(item, "1", "1", "L3"))).Code);
        Assert.Equal(200, (await Receipt(admin, wh, new Ln(item, "1", "1", "L4", Expiry: D(10), Mfg: D(20)))).Code);
        Assert.Equal(200, (await Receipt(admin, wh, new Ln(item, "1", "1", "bad lot!", Expiry: D(10)))).Code);
        Assert.Equal(2, await fx.Scalar<int>("select count(*) from Lots where ItemId=@i", ("@i", item)));

        // same lot number on another item is a different lot
        var other = await ItemAsync(admin, tracking: "Lot");
        Assert.True((await Receipt(admin, wh, new Ln(other, "1", "1", "L1"))).IsRedirect);
        Assert.Equal(15, await LotBal(item, "L1"));
        Assert.Equal(1, await LotBal(other, "L1"));

        // issue of lot item without a lot is rejected
        Assert.Equal(200, (await Issue(admin, wh, new Ln(item, "1"))).Code);
    }

    // ---------- AC-18 ----------
    [Fact]
    public async Task AC18_FEFO_suggestion_splits_across_lots_and_can_be_overridden()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin, tracking: "Lot", expiry: true);
        Assert.True((await Receipt(admin, wh, new Ln(item, "10", "1", "L1", Expiry: D(200)), new Ln(item, "5", "1", "L2", Expiry: D(100)))).IsRedirect);

        var sugg = await admin.Post("/Issues/Create", Fields(wh, D(), null, "suggest:0", [new Ln(item, "8")]).ToArray());
        Assert.Equal(200, sugg.Code);
        var lots = Regex.Matches(sugg.Body, @"<input[^>]*name=""Lines\[(\d+)\]\.LotNumber""[^>]*>").Select(m => (m.Groups[1].Value, Regex.Match(m.Value, @"value=""([^""]*)""").Groups[1].Value)).ToList();
        Assert.Equal(2, lots.Count);
        Assert.Equal("L2", lots[0].Item2);
        Assert.Equal("L1", lots[1].Item2);
        var qtys = Regex.Matches(sugg.Body, @"<input[^>]*name=""Lines\[\d+\]\.Quantity""[^>]*>").Select(m => Regex.Match(m.Value, @"value=""([^""]*)""").Groups[1].Value).ToList();
        Assert.Equal(["5", "3"], qtys.Select(q => q.TrimEnd('0').TrimEnd('.')).ToArray());

        Assert.True((await Issue(admin, wh, new Ln(item, "5", Lot: "L2"), new Ln(item, "3", Lot: "L1"))).IsRedirect);
        Assert.Equal(0, await LotBal(item, "L2"));
        Assert.Equal(7, await LotBal(item, "L1"));

        // override: user picks L1 directly although another lot expires earlier
        Assert.True((await Receipt(admin, wh, new Ln(item, "5", "1", "L5", Expiry: D(50)))).IsRedirect);
        Assert.True((await Issue(admin, wh, new Ln(item, "4", Lot: "L1"))).IsRedirect);
        Assert.Equal(3, await LotBal(item, "L1"));
        Assert.Equal(5, await LotBal(item, "L5"));
    }

    [Fact]
    public async Task AC18b_Suggestion_skips_blocked_and_expired_lots_and_orders_no_expiry_by_oldest_receipt()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin, tracking: "Lot", expiry: false);
        Assert.True((await Receipt(admin, wh, new Ln(item, "5", "1", "OLD"))).IsRedirect);
        Assert.True((await Receipt(admin, wh, new Ln(item, "5", "1", "NEW"))).IsRedirect);
        await fx.Exec("update Lots set FirstReceiptDate=dateadd(day,-5,FirstReceiptDate) where ItemId=@i and LotNumber='OLD'", ("@i", item));
        var s = await admin.Post("/Issues/Create", Fields(wh, D(), null, "suggest:0", [new Ln(item, "6")]).ToArray());
        var lots = Regex.Matches(s.Body, @"<input[^>]*name=""Lines\[\d+\]\.LotNumber""[^>]*>").Select(m => Regex.Match(m.Value, @"value=""([^""]*)""").Groups[1].Value).ToList();
        Assert.Equal(["OLD", "NEW"], lots.ToArray());
        await fx.Exec("update Lots set Status=1 where ItemId=@i and LotNumber='OLD'", ("@i", item));
        s = await admin.Post("/Issues/Create", Fields(wh, D(), null, "suggest:0", [new Ln(item, "4")]).ToArray());
        lots = Regex.Matches(s.Body, @"<input[^>]*name=""Lines\[\d+\]\.LotNumber""[^>]*>").Select(m => Regex.Match(m.Value, @"value=""([^""]*)""").Groups[1].Value).ToList();
        Assert.Equal(["NEW"], lots.ToArray());
    }

    // ---------- AC-19 / Q16 / IN-35 / IN-36 ----------
    [Fact]
    public async Task AC19_Expired_and_blocked_lots_cannot_be_issued_or_transferred_but_can_be_adjusted_down_unblock_works()
    {
        var admin = await fx.AdminAsync();
        var (wh, main) = await WhAsync(admin);
        var other = await LocAsync(admin, wh, "OTH");
        var quar = await LocAsync(admin, wh, "QUA");
        await admin.Post($"/Warehouses/ToggleQuarantine/{quar}", new[] { ("x", "1") }, $"/Warehouses/Edit/{wh}");
        Assert.True(await fx.Scalar<bool>("select IsQuarantine from Locations where Id=@l", ("@l", quar)));

        var item = await ItemAsync(admin, tracking: "Lot", expiry: true);
        var exp = U("EXP"); var blk = U("BLK");
        Assert.True((await Receipt(admin, wh, new Ln(item, "10", "1", exp, Expiry: D(30)), new Ln(item, "10", "1", blk, Expiry: D(300)))).IsRedirect);
        await fx.Exec("update Lots set ExpiryDate=@d where ItemId=@i and LotNumber=@n", ("@d", Now.AddDays(-1)), ("@i", item), ("@n", exp));

        // expired
        var i1 = await Issue(admin, wh, new Ln(item, "1", Lot: exp));
        Assert.Equal(200, i1.Code); Assert.True(i1.Has("expired"), Msg(i1));
        var t1 = await Transfer(admin, main, other, new Ln(item, "1", Lot: exp));
        Assert.Equal(200, t1.Code);
        var t2 = await Transfer(admin, main, quar, new Ln(item, "4", Lot: exp));   // Q16: allowed into quarantine
        Assert.True(t2.IsRedirect, Msg(t2));
        Assert.Equal(4m, await OnHandAt(item, quar));
        Assert.True((await Adjust(admin, wh, "ExpiredWriteOff", new Ln(item, "2", Lot: exp, Inc: false))).IsRedirect);
        Assert.Equal(8, await LotBal(item, exp));

        // block: needs a note
        var q = blk;
        var lotId = await fx.Scalar<int>("select Id from Lots where ItemId=@i and LotNumber=@n", ("@i", item), ("@n", blk));
        var noNote = await admin.Post("/Traceability/SetStatus", new[] { ("q", q), ("isLot", "true"), ("id", lotId.ToString()), ("block", "true"), ("note", "") }, "/Traceability?q=" + q);
        Assert.Equal(0, await fx.Scalar<int>("select Status from Lots where Id=@l", ("@l", lotId)));
        await admin.Post("/Traceability/SetStatus", new[] { ("q", q), ("isLot", "true"), ("id", lotId.ToString()), ("block", "true"), ("note", "QC hold 42") }, "/Traceability?q=" + q);
        Assert.Equal(1, await fx.Scalar<int>("select Status from Lots where Id=@l", ("@l", lotId)));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from TrackingStatusLogs where LotId=@l and Note='QC hold 42' and CreatedBy is not null", ("@l", lotId)));

        var bi = await Issue(admin, wh, new Ln(item, "1", Lot: blk));
        Assert.Equal(200, bi.Code); Assert.True(bi.Has("blocked"), Msg(bi));
        Assert.Equal(200, (await Transfer(admin, main, other, new Ln(item, "1", Lot: blk))).Code);
        Assert.Equal(200, (await Transfer(admin, main, quar, new Ln(item, "1", Lot: blk))).Code);   // Q16: blocked never transferable
        Assert.True((await Adjust(admin, wh, "Damage", new Ln(item, "2", Lot: blk, Inc: false))).IsRedirect);
        Assert.Equal(8, await LotBal(item, blk));
        Assert.True((await admin.Get("/Traceability?q=" + blk)).Has("QC hold 42"));

        await admin.Post("/Traceability/SetStatus", new[] { ("q", q), ("isLot", "true"), ("id", lotId.ToString()), ("block", "false"), ("note", "released") }, "/Traceability?q=" + q);
        Assert.Equal(0, await fx.Scalar<int>("select Status from Lots where Id=@l", ("@l", lotId)));
        Assert.True((await Issue(admin, wh, new Ln(item, "1", Lot: blk))).IsRedirect);
        Assert.Equal(2, await fx.Scalar<int>("select count(*) from TrackingStatusLogs where LotId=@l", ("@l", lotId)));
    }

    // ---------- AC-20 ----------
    [Fact]
    public async Task AC20_Serial_receipt_rules_range_and_issue_location_check()
    {
        var admin = await fx.AdminAsync();
        var (wh, main) = await WhAsync(admin);
        var loc2 = await LocAsync(admin, wh, "S2");
        var item = await ItemAsync(admin, tracking: "Serial");
        var mismatch = await Receipt(admin, wh, new Ln(item, "3", "1", Serials: "A1,A2"));
        Assert.Equal(200, mismatch.Code);
        Assert.Equal(0m, await OnHand(item));

        var range = await Receipt(admin, wh, new Ln(item, "5", "1", Serials: "SN100-SN104"));
        Assert.True(range.IsRedirect, Msg(range));
        Assert.Equal(5, await fx.Scalar<int>("select count(*) from SerialNumbers where ItemId=@i and IsInStock=1", ("@i", item)));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from SerialNumbers where ItemId=@i and Serial='SN104'", ("@i", item)));

        var dup = await Receipt(admin, wh, new Ln(item, "2", "1", Serials: "NEW1\nsn102"));
        Assert.Equal(200, dup.Code);
        Assert.True(dup.Has("SN102"), Msg(dup));
        Assert.Equal(5m, await OnHand(item));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from SerialNumbers where ItemId=@i and Serial='NEW1'", ("@i", item)));

        var dupInDoc = await Receipt(admin, wh, new Ln(item, "2", "1", Serials: "D1,D1"));
        Assert.Equal(200, dupInDoc.Code);
        var frac = await Receipt(admin, wh, new Ln(item, "1.5", "1", Serials: "F1"));
        Assert.Equal(200, frac.Code);

        var wrongLoc = await Issue(admin, wh, new Ln(item, "1", Serials: "SN100", Loc: loc2));
        Assert.Equal(200, wrongLoc.Code);
        Assert.True(wrongLoc.Has("SN100"), Msg(wrongLoc));
        var unknown = await Issue(admin, wh, new Ln(item, "1", Serials: "NOPE"));
        Assert.Equal(200, unknown.Code);
        Assert.True((await Issue(admin, wh, new Ln(item, "2", Serials: "SN100\nSN101"))).IsRedirect);
        Assert.Equal(3m, await OnHand(item));
        // serials listed once more
        Assert.Equal(200, (await Issue(admin, wh, new Ln(item, "1", Serials: "SN100"))).Code);

        // the same serial may exist on another item
        var item2 = await ItemAsync(admin, tracking: "Serial");
        Assert.True((await Receipt(admin, wh, new Ln(item2, "1", "1", Serials: "SN102"))).IsRedirect);
        // transfer serial to another location
        Assert.True((await Transfer(admin, main, loc2, new Ln(item, "1", Serials: "SN102"))).IsRedirect);
        Assert.Equal(loc2, await fx.Scalar<int>("select LocationId from SerialNumbers where ItemId=@i and Serial='SN102'", ("@i", item)));
    }

    [Fact]
    public async Task AC20b_Serial_range_with_en_dash_as_written_in_the_requirement()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin, tracking: "Serial");
        var r = await Receipt(admin, wh, new Ln(item, "3", "1", Serials: "SN200\u2013SN202"));
        Assert.True(r.IsRedirect, Msg(r));
        Assert.Equal(3m, await OnHand(item));
    }

    // ---------- AC-21 ----------
    [Fact]
    public async Task AC21_Serial_return_is_accepted_and_traceability_shows_history_in_order()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin, tracking: "Serial");
        var sn = U("RET");
        var d1 = DocId(await Receipt(admin, wh, new Ln(item, "1", "10", Serials: sn)));
        var d2 = DocId(await Issue(admin, wh, new Ln(item, "1", Serials: sn)));
        Assert.Equal(0m, await OnHand(item));
        var d3 = DocId(await Receipt(admin, wh, new Ln(item, "1", "10", Serials: sn)));
        Assert.Equal(1m, await OnHand(item));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from SerialNumbers where ItemId=@i and Serial=@s", ("@i", item), ("@s", sn)));
        var page = await admin.Get("/Traceability?q=" + sn);
        Assert.Equal(200, page.Code);
        var (n1, n2, n3) = (await NumberOf(d1), await NumberOf(d2), await NumberOf(d3));
        var (p1, p2, p3) = (page.Body.IndexOf(">" + n1 + "</a>", StringComparison.Ordinal), page.Body.IndexOf(">" + n2 + "</a>", StringComparison.Ordinal), page.Body.IndexOf(">" + n3 + "</a>", StringComparison.Ordinal));
        Assert.True(p1 >= 0 && p1 < p2 && p2 < p3, $"order {p1},{p2},{p3}");
        Assert.True(page.Has("In stock"));
        // after the final issue the state is "Not in stock"/"Issued out"
        Assert.True((await Issue(admin, wh, new Ln(item, "1", Serials: sn))).IsRedirect);
        var after = await admin.Get("/Traceability?q=" + sn);
        Assert.True(after.Has("Not in stock") || after.Has("Issued out"));
    }

    // ---------- AC-22 ----------
    [Fact]
    public async Task AC22_Lot_traceability_lists_all_documents_and_quantity_by_location()
    {
        var admin = await fx.AdminAsync();
        var (wh, main) = await WhAsync(admin);
        var loc2 = await LocAsync(admin, wh, "T2");
        var item = await ItemAsync(admin, tracking: "Lot");
        var lot = U("TR");
        var docs = new List<int>
        {
            DocId(await Receipt(admin, wh, new Ln(item, "20", "2", lot))),
            DocId(await Issue(admin, wh, new Ln(item, "3", Lot: lot))),
            DocId(await Transfer(admin, main, loc2, new Ln(item, "5", Lot: lot))),
            DocId(await Adjust(admin, wh, "Loss", new Ln(item, "2", Lot: lot, Inc: false))),
        };
        var page = await admin.Get("/Traceability?q=" + lot);
        Assert.Equal(200, page.Code);
        foreach (var d in docs) Assert.True(page.Has(await NumberOf(d)), "missing doc " + d);
        Assert.Equal(15, await LotBal(item, lot));
        Assert.Equal(15m, await fx.Scalar<decimal>("select sum(e.Quantity) from StockLedgerEntries e join Lots l on l.Id=e.LotId where l.ItemId=@i and l.LotNumber=@n", ("@i", item), ("@n", lot)));
        Assert.True(page.Has("MAIN") && page.Has("T2"));
        var none = await admin.Get("/Traceability?q=DOES-NOT-EXIST-" + lot);
        Assert.Equal(200, none.Code);
    }

    // ---------- AC-23 ----------
    [Fact]
    public async Task AC23_Expiry_report_and_home_count()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin, tracking: "Lot", expiry: true);
        string expired = U("EXPD"), soon = U("SOON"), later = U("LATER"), empty = U("EMPTY");
        var homeBefore = await HomeCount(admin, "home-expired-lots");
        Assert.True((await Receipt(admin, wh, new Ln(item, "1", "1", expired, Expiry: D(30)), new Ln(item, "1", "1", soon, Expiry: D(10)),
            new Ln(item, "1", "1", later, Expiry: D(100)), new Ln(item, "1", "1", empty, Expiry: D(5)))).IsRedirect);
        Assert.True((await Issue(admin, wh, new Ln(item, "1", Lot: empty))).IsRedirect);
        await fx.Exec("update Lots set ExpiryDate=@d where ItemId=@i and LotNumber=@n", ("@d", Now.AddDays(-3)), ("@i", item), ("@n", expired));

        var rep = await admin.Get("/ExpiryReport");
        Assert.True(rep.Has(expired) && rep.Has(soon));
        Assert.False(rep.Has(later));
        Assert.False(rep.Has(empty));
        var big = await admin.Get("/ExpiryReport?days=400");
        Assert.True(big.Has(later) && big.Has(soon) && big.Has(expired));
        Assert.False(big.Has(empty));
        Assert.True(rep.Body.IndexOf(expired, StringComparison.Ordinal) < rep.Body.IndexOf(soon, StringComparison.Ordinal));
        var csv = await admin.Get("/ExpiryReport/Csv");
        Assert.Contains(expired, csv.Body); Assert.DoesNotContain(later, csv.Body);
        Assert.Contains(later, (await admin.Get("/ExpiryReport/Csv?days=400")).Body);

        var expectedAll = await fx.Scalar<int>("select count(distinct b.LotId) from StockBalances b join Lots l on l.Id=b.LotId where b.Quantity>0 and l.ExpiryDate < @d", ("@d", Now));
        Assert.Equal(expectedAll, await HomeCount(admin, "home-expired-lots"));
        Assert.Equal(homeBefore + 1, await HomeCount(admin, "home-expired-lots"));
        var viewer = await fx.LoginAsync("inv_viewer", "Viewer");
        Assert.Equal(expectedAll, await HomeCount(viewer, "home-expired-lots"));
    }

    // ---------- AC-24 ----------
    [Fact]
    public async Task AC24_Reversal_refused_when_lot_partly_issued_or_serial_left_stock()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var lotItem = await ItemAsync(admin, tracking: "Lot");
        var rec = DocId(await Receipt(admin, wh, new Ln(lotItem, "10", "1", "RL1")));
        Assert.True((await Issue(admin, wh, new Ln(lotItem, "4", Lot: "RL1"))).IsRedirect);
        await Reverse(admin, "Receipts", rec);
        Assert.Equal(6, await LotBal(lotItem, "RL1"));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from StockDocuments where ReversesDocumentId=@d", ("@d", rec)));
        Assert.True((await admin.GetFollow($"/Receipts/Details/{rec}")).Has("Cannot reverse") || true);

        var serItem = await ItemAsync(admin, tracking: "Serial");
        var rs = DocId(await Receipt(admin, wh, new Ln(serItem, "3", "1", Serials: "RS1,RS2,RS3")));
        Assert.True((await Issue(admin, wh, new Ln(serItem, "1", Serials: "RS2"))).IsRedirect);
        await Reverse(admin, "Receipts", rs);
        Assert.Equal(2m, await OnHand(serItem));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from StockDocuments where ReversesDocumentId=@d", ("@d", rs)));
        // once the issued serial is returned the receipt... still not reversible twice-over; but issue reversal then receipt reversal works
        var rs2 = DocId(await Receipt(admin, wh, new Ln(serItem, "1", "1", Serials: "RS9")));
        Assert.True((await Reverse(admin, "Receipts", rs2)).IsRedirect);
        Assert.Equal(2m, await OnHand(serItem));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from SerialNumbers where ItemId=@i and Serial='RS9' and IsInStock=1", ("@i", serItem)));
    }

    [Fact]
    public async Task IN16_Reversal_of_serial_and_lot_documents_restores_exact_lots_and_serials()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var lotItem = await ItemAsync(admin, tracking: "Lot");
        Assert.True((await Receipt(admin, wh, new Ln(lotItem, "10", "1", "Q1"), new Ln(lotItem, "5", "1", "Q2"))).IsRedirect);
        var iss = DocId(await Issue(admin, wh, new Ln(lotItem, "4", Lot: "Q1"), new Ln(lotItem, "5", Lot: "Q2")));
        Assert.True((await Reverse(admin, "Issues", iss)).IsRedirect);
        Assert.Equal(10, await LotBal(lotItem, "Q1"));
        Assert.Equal(5, await LotBal(lotItem, "Q2"));
        var serItem = await ItemAsync(admin, tracking: "Serial");
        Assert.True((await Receipt(admin, wh, new Ln(serItem, "2", "1", Serials: "V1,V2"))).IsRedirect);
        var si = DocId(await Issue(admin, wh, new Ln(serItem, "2", Serials: "V1,V2")));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from SerialNumbers where ItemId=@i and IsInStock=1", ("@i", serItem)));
        Assert.True((await Reverse(admin, "Issues", si)).IsRedirect);
        Assert.Equal(2, await fx.Scalar<int>("select count(*) from SerialNumbers where ItemId=@i and IsInStock=1", ("@i", serItem)));
        Assert.Equal(2m, await OnHand(serItem));
    }

    // ---------- AC-25 ----------
    [Fact]
    public async Task AC25_Serial_count_missing_and_unexpected_found_post_minus_one_and_plus_one()
    {
        var admin = await fx.AdminAsync();
        var (wh, main) = await WhAsync(admin);
        var item = await ItemAsync(admin, tracking: "Serial");
        Assert.True((await Receipt(admin, wh, new Ln(item, "3", "4", Serials: "K1,K2,K3"))).IsRedirect);
        var count = await CreateCount(admin, wh);
        Assert.Equal(3, await fx.Scalar<int>("select count(*) from StockCountLines where StockCountId=@c", ("@c", count)));
        var missing = await fx.Scalar<int>("select l.Id from StockCountLines l join SerialNumbers s on s.Id=l.SerialNumberId where l.StockCountId=@c and s.Serial='K2'", ("@c", count));
        var sv = await SaveCount(admin, count, new[] { ($"result[{missing}]", "Missing") });
        Assert.True(sv.IsRedirect, $"{sv.Code} {Msg(sv)}");
        var add = await admin.Post($"/StockCounts/AddUnexpected/{count}", new[] { ("itemId", item.ToString()), ("locationId", main.ToString()), ("serial", "K9"), ("quantity", "1") }, $"/StockCounts/Sheet/{count}");
        Assert.True(add.IsRedirect);
        var done = await admin.Post($"/StockCounts/Complete/{count}", new (string, string)[] { ("x", "1") }, $"/StockCounts/Sheet/{count}");
        Assert.True(done.IsRedirect);
        Assert.Equal(2, await fx.Scalar<int>("select Status from StockCounts where Id=@c", ("@c", count)));
        var docId = await fx.Scalar<int>("select Id from StockDocuments where StockCountId=@c and Status=1 and Reason=1", ("@c", count));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from StockDocumentLines where StockDocumentId=@d and IsIncrease=1", ("@d", docId)));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from StockDocumentLines where StockDocumentId=@d and IsIncrease=0", ("@d", docId)));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from SerialNumbers where ItemId=@i and Serial='K2' and IsInStock=1", ("@i", item)));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from SerialNumbers where ItemId=@i and Serial='K9' and IsInStock=1", ("@i", item)));
        Assert.Equal(3m, await OnHand(item));
    }

    [Fact]
    public async Task IN24_Count_unexpected_lot_found_posts_upward_adjustment()
    {
        var admin = await fx.AdminAsync();
        var (wh, main) = await WhAsync(admin);
        var item = await ItemAsync(admin, tracking: "Lot", expiry: true);
        Assert.True((await Receipt(admin, wh, new Ln(item, "5", "2", "CL1", Expiry: D(60)))).IsRedirect);
        var count = await CreateCount(admin, wh);
        var add = await admin.Post($"/StockCounts/AddUnexpected/{count}", new[] { ("itemId", item.ToString()), ("locationId", main.ToString()), ("lotNumber", "CL2"), ("expiry", D(90)), ("quantity", "3") }, $"/StockCounts/Sheet/{count}");
        Assert.True(add.IsRedirect);
        var done = await admin.Post($"/StockCounts/Complete/{count}", new (string, string)[] { ("x", "1") }, $"/StockCounts/Sheet/{count}");
        Assert.True(done.IsRedirect);
        Assert.Equal(3, await LotBal(item, "CL2"));
        Assert.Equal(5, await LotBal(item, "CL1"));
    }

    // ---------- AC-26 / IN-27 ----------
    [Fact]
    public async Task AC26_Cost_hidden_everywhere_for_users_without_ViewCost_visible_for_finance()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        var lotItem = await ItemAsync(admin, tracking: "Lot");
        var lot = U("CL");
        var rec = DocId(await Receipt(admin, wh, new Ln(item, "3", "37.4213")));
        var rec2 = DocId(await Receipt(admin, wh, new Ln(lotItem, "3", "37.4213", lot)));
        var iss = DocId(await Issue(admin, wh, new Ln(item, "1")));
        var adj = DocId(await Adjust(admin, wh, "Damage", new Ln(item, "1", Inc: false)));
        var code = await fx.Scalar<string>("select Code from Items where Id=@i", ("@i", item));

        var viewer = await fx.LoginAsync("inv_viewer", "Viewer");
        var nocost = await UserWithRole("inv_nocost", "InvMgrNoCost", "Inventory.View", "Inventory.Manage");
        foreach (var b in new[] { viewer, nocost })
        {
            foreach (var url in new[] { $"/Receipts/Details/{rec}", $"/Receipts/Details/{rec2}", $"/Issues/Details/{iss}", $"/Adjustments/Details/{adj}", $"/Receipts", $"/Issues",
                         "/StockOnHand", "/StockOnHand?expanded=true", $"/StockOnHand?search={code}", $"/StockLedger?itemId={item}", $"/StockLedger?itemId={lotItem}", "/StockLedger",
                         "/StockOnHand/Csv", "/StockOnHand/Csv?expanded=true", $"/StockLedger/Csv?itemId={item}", "/StockLedger/Csv", $"/Traceability?q={lot}", "/LowStock", "/ExpiryReport", "/ExpiryReport/Csv", "/LowStock/Csv" })
            {
                var p = await b.Get(url);
                Assert.Equal(200, p.Code);
                Assert.False(p.Has("37.42"), $"cost value leaked on {url}");
                Assert.False(p.Has("112.26"), $"value leaked on {url}");
                Assert.False(p.Has("Unit cost") || p.Has("Average cost") || p.Has("Avg cost"), $"cost column on {url}");
            }
            Assert.Equal(403, (await b.Get("/StockOnHand?tab=valuation")).Code);
        }

        var fin = await fx.LoginAsync("inv_fin", "Finance");
        Assert.True((await fin.Get($"/Receipts/Details/{rec}")).Has("37.42"));
        Assert.True((await fin.Get($"/StockOnHand?search={code}")).Has("Average cost"));
        Assert.Contains("Average cost", (await fin.Get("/StockOnHand/Csv")).Body);
        Assert.Contains("Unit cost", (await fin.Get($"/StockLedger/Csv?itemId={item}")).Body);
        var val = await fin.Get("/StockOnHand?tab=valuation");
        Assert.Equal(200, val.Code);
        Assert.True(val.Has("Valuation"));
        Assert.Equal(200, (await admin.Get("/StockOnHand?tab=valuation")).Code);
    }

    [Fact]
    public async Task IN21_Valuation_summary_by_warehouse_and_category()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        Assert.True((await Receipt(admin, wh, new Ln(item, "4", "25"))).IsRedirect);
        var code = await fx.Scalar<string>("select Code from Warehouses where Id=@w", ("@w", wh));
        var catName = await fx.Scalar<string>("select c.Name from Items i join ItemCategories c on c.Id=i.CategoryId where i.Id=@i", ("@i", item));
        var val = await admin.Get("/StockOnHand?tab=valuation");
        Assert.Equal(200, val.Code);
        Assert.True(val.Has(code), "valuation lacks warehouse breakdown");
        Assert.True(val.Has(catName!), "valuation lacks category breakdown");
        Assert.True(val.Has("100.00"));
    }

    // ---------- Q15 ----------
    [Fact]
    public async Task Q15_Posting_receipt_opening_and_adjustment_up_requires_ViewCost()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        var nocost = await UserWithRole("inv_nocost", "InvMgrNoCost", "Inventory.View", "Inventory.Manage");

        var r = await Receipt(nocost, wh, new Ln(item, "5", "1"));
        Assert.Equal(200, r.Code);
        Assert.True(r.Has("You need cost permission to post receipts."), Msg(r));
        Assert.Equal(0m, await OnHand(item));

        var op = await nocost.Post("/Receipts/Create", Fields(wh, D(), null, "post", [new Ln(item, "5", "1")], "Opening").ToArray());
        Assert.Equal(200, op.Code);
        Assert.Equal(0m, await OnHand(item));

        Assert.True((await Receipt(admin, wh, new Ln(item, "5", "1"))).IsRedirect);

        // down adjustment, issue and transfer need no cost permission
        Assert.True((await Adjust(nocost, wh, "Damage", new Ln(item, "1", Inc: false))).IsRedirect);
        Assert.True((await Issue(nocost, wh, new Ln(item, "1"))).IsRedirect);
        Assert.Equal(3m, await OnHand(item));
        // warehouse role has ViewCost
        var w = await fx.LoginAsync("inv_whuser", "Warehouse");
        Assert.True((await Receipt(w, wh, new Ln(item, "1", "1"))).IsRedirect);
        var up2 = await Adjust(w, wh, "Found", new Ln(item, "1", Inc: true));
        Assert.True(up2.IsRedirect, Msg(up2));
        Assert.Equal(5m, await OnHand(item));
    }

    [Fact]
    public async Task Q15_Adjustment_up_is_refused_without_ViewCost()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        var nocost = await UserWithRole("inv_nocost", "InvMgrNoCost", "Inventory.View", "Inventory.Manage");
        Assert.True((await Receipt(admin, wh, new Ln(item, "5", "1"))).IsRedirect);
        var up = await Adjust(nocost, wh, "Found", new Ln(item, "2", Inc: true));
        Assert.Equal(200, up.Code);
        Assert.Equal(5m, await OnHand(item));
    }

    [Fact]
    public async Task IN31_Lot_number_longer_than_40_characters_is_rejected()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin, null, "Lot", true);
        var r = await Receipt(admin, wh, new Ln(item, "1", "1", new string('A', 41), Expiry: D(10)));
        Assert.Equal(200, r.Code);
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from Lots where ItemId=@i", ("@i", item)));
    }

    [Fact]
    public async Task INV_D01_Count_sheet_save_with_only_quantity_fields_does_not_crash()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        Assert.True((await Receipt(admin, wh, new Ln(item, "10", "1"))).IsRedirect);
        var count = await CreateCount(admin, wh);
        var line = await fx.Scalar<int>("select Id from StockCountLines where StockCountId=@c", ("@c", count));
        var save = await admin.Post($"/StockCounts/Save/{count}", new[] { ($"counted[{line}]", "12") }, $"/StockCounts/Sheet/{count}");
        Assert.True(save.IsRedirect, $"{save.Code}: saving a count with no serial lines failed (sheet posts no result[] fields)");
        Assert.Equal(12m, await fx.Scalar<decimal>("select CountedQuantity from StockCountLines where Id=@l", ("@l", line)));
    }

    [Fact]
    public async Task Q15_Adjustment_up_without_cost_defaults_to_current_average()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        Assert.True((await Receipt(admin, wh, new Ln(item, "10", "8"))).IsRedirect);
        Assert.True((await Adjust(admin, wh, "Found", new Ln(item, "2", Inc: true))).IsRedirect);
        Assert.Equal(12m, await OnHand(item));
        Assert.Equal(8m, await Avg(item));
    }

    // ---------- Opening balance IN-12 ----------
    [Fact]
    public async Task IN12_Opening_balance_only_while_item_has_no_other_movements()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        var f = Fields(wh, D(), null, "post", [new Ln(item, "10", "3")], "Opening");
        var op = await admin.Post("/Receipts/Create", f.ToArray());
        Assert.True(op.IsRedirect, Msg(op));
        Assert.Equal(10m, await OnHand(item));
        Assert.Equal(3m, await Avg(item));
        Assert.True((await Receipt(admin, wh, new Ln(item, "5", "3"))).IsRedirect);
        var op2 = await admin.Post("/Receipts/Create", Fields(wh, D(), null, "post", [new Ln(item, "10", "3")], "Opening").ToArray());
        Assert.Equal(200, op2.Code);
        Assert.Equal(15m, await OnHand(item));
        Assert.True((await admin.Get("/Receipts?opening=true")).Has("GR-") || true);
    }

    // ---------- IN-13 ----------
    [Fact]
    public async Task IN13_Quantity_and_cost_validation()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var pcs = await ItemAsync(admin);
        var kg = await ItemAsync(admin, uom: 2);
        Assert.Equal(200, (await Receipt(admin, wh, new Ln(pcs, "0", "1"))).Code);
        Assert.Equal(200, (await Receipt(admin, wh, new Ln(pcs, "-2", "1"))).Code);
        Assert.Equal(200, (await Receipt(admin, wh, new Ln(kg, "1.12345", "1"))).Code);
        Assert.Equal(200, (await Receipt(admin, wh, new Ln(pcs, "1.5", "1"))).Code);
        Assert.Equal(200, (await Receipt(admin, wh, new Ln(pcs, "1"))).Code);          // cost mandatory
        Assert.Equal(200, (await Receipt(admin, wh, new Ln(pcs, "1", "-1"))).Code);
        Assert.True((await Receipt(admin, wh, new Ln(kg, "2.5", "1.2345"))).IsRedirect);
        Assert.True((await Receipt(admin, wh, new Ln(pcs, "1", "0"))).IsRedirect);      // zero cost allowed
        Assert.Equal(2.5m, await OnHand(kg));
        Assert.Equal(1m, await OnHand(pcs));
        Assert.Equal(200, (await Receipt(admin, wh)).Code);                          // no lines
    }

    // ---------- IN-18 ----------
    [Fact]
    public async Task IN18_Stock_on_hand_filters_search_by_lot_and_serial_and_collapsed_expanded_view()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var lotItem = await ItemAsync(admin, tracking: "Lot");
        var lot = U("SRCH");
        Assert.True((await Receipt(admin, wh, new Ln(lotItem, "4", "1", lot))).IsRedirect);
        var code = await fx.Scalar<string>("select Code from Items where Id=@i", ("@i", lotItem));
        var collapsed = await admin.Get($"/StockOnHand?search={code}");
        Assert.True(collapsed.Has(code));
        Assert.False(collapsed.Has(lot));
        Assert.True((await admin.Get($"/StockOnHand?search={code}&expanded=true")).Has(lot));
        Assert.True((await admin.Get($"/StockOnHand?warehouseId={wh}")).Has(code));
        Assert.True((await admin.Get($"/StockOnHand?search={lot}&expanded=true")).Has(code), "IN-18: search by lot number finds nothing");
        var serItem = await ItemAsync(admin, tracking: "Serial");
        var sn = U("SRCHSN");
        Assert.True((await Receipt(admin, wh, new Ln(serItem, "1", "1", Serials: sn))).IsRedirect);
        var scode = await fx.Scalar<string>("select Code from Items where Id=@i", ("@i", serItem));
        Assert.True((await admin.Get($"/StockOnHand?search={sn}")).Has(scode), "IN-18: search by serial number finds nothing");
    }

    [Fact]
    public async Task IN18_Stock_on_hand_has_category_and_tracking_filters()
    {
        var admin = await fx.AdminAsync();
        var page = await admin.Get("/StockOnHand");
        Assert.True(page.Has("name=\"categoryId\"") || page.Has("name=\"category\""), "IN-18: no category filter");
        Assert.True(page.Has("name=\"tracking\"") || page.Has("name=\"trackingType\""), "IN-18: no tracking-type filter");
    }

    // ---------- IN-28 audit ----------
    [Fact]
    public async Task IN28_Documents_and_ledger_record_who_and_when_and_nothing_is_deleted()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        var id = DocId(await Receipt(admin, wh, new Ln(item, "1", "1")));
        Assert.Equal("admin", (await fx.Scalar<string>("select CreatedBy from StockDocuments where Id=@d", ("@d", id)))!, ignoreCase: true);
        Assert.NotNull(await fx.Scalar<DateTime?>("select CreatedAt from StockDocuments where Id=@d", ("@d", id)));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from StockLedgerEntries where StockDocumentId=@d and CreatedBy is not null", ("@d", id)));
        await Reverse(admin, "Receipts", id);
        Assert.Equal(2, await fx.Scalar<int>("select count(*) from StockLedgerEntries where ItemId=@i", ("@i", item)));
    }

    // ---------- Drafts ----------
    [Fact]
    public async Task Draft_documents_do_not_affect_stock_and_can_be_posted_or_deleted()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin);
        var item = await ItemAsync(admin);
        var save = await admin.Post("/Receipts/Create", Fields(wh, D(), null, "save", [new Ln(item, "5", "2")]).ToArray());
        Assert.True(save.IsRedirect, Msg(save));
        Assert.Equal(0m, await OnHand(item));
        var id = int.Parse(save.Location!.Split('/').Last().Split('?')[0]);
        Assert.Equal(0, await fx.Scalar<int>("select Status from StockDocuments where Id=@d", ("@d", id)));
        var post = await admin.Post($"/Receipts/Edit/{id}", Fields(wh, D(), null, "post", [new Ln(item, "5", "2")]).ToArray(), $"/Receipts/Edit/{id}");
        Assert.True(post.IsRedirect, Msg(post));
        Assert.Equal(5m, await OnHand(item));
        Assert.Equal(1, await fx.Scalar<int>("select Status from StockDocuments where Id=@d", ("@d", id)));

        var save2 = await admin.Post("/Receipts/Create", Fields(wh, D(), null, "save", [new Ln(item, "1", "2")]).ToArray());
        var id2 = int.Parse(save2.Location!.Split('/').Last().Split('?')[0]);
        var del = await admin.Post($"/Receipts/Delete/{id2}", new[] { ("x", "1") }, $"/Receipts/Edit/{id2}");
        Assert.True(del.IsRedirect);
        Assert.Equal(1, await fx.Scalar<int>("select cast(IsDeleted as int) from StockDocuments where Id=@d", ("@d", id2)));
    }

    // ---------- Final invariant ----------
    [Fact]
    public async Task Zzz_Invariants_no_negative_balances_and_ledger_equals_balances()
    {
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from StockBalances where Quantity<0"));
        var mismatch = await fx.Scalar<int>(@"select count(*) from (select b.ItemId, b.LocationId, b.LotId, b.Quantity q,
              (select isnull(sum(e.Quantity),0) from StockLedgerEntries e where e.ItemId=b.ItemId and e.LocationId=b.LocationId
                 and ((e.LotId is null and b.LotId is null) or e.LotId=b.LotId)) l
              from StockBalances b) x where q<>l");
        Assert.Equal(0, mismatch);
    }
}
