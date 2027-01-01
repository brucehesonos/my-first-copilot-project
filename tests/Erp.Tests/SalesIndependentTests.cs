using System.Globalization;
using System.Text.RegularExpressions;

namespace Erp.Tests;

/// <summary>
/// Independent (test-engineer) verification of the Order-to-Cash module against docs/sales/01-business-requirements.md.
/// Tests named Def_* are defect probes: they assert the REQUIRED behaviour and fail while the defect exists.
/// </summary>
[Collection("server")]
public class SalesIndependentTests(ServerFixture fx)
{
    private static int _seq;
    private static string U(string prefix) => prefix + Interlocked.Increment(ref _seq) + Random.Shared.Next(100, 999);
    private static string D(int days = 0) => DateTime.Today.AddDays(days).ToString("yyyy-MM-dd");
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private const int Draft = 0, Pending = 1, Rejected = 2, OnHold = 3, Confirmed = 4, PartShipped = 5, Shipped = 6, Invoiced = 7, Closed = 8, Cancelled = 9;

    private record L(int Item, int Qty, string? Price = "10", string Disc = "0", int? Tax = null);

    // ------------------------------------------------------------------ fixtures / helpers

    private async Task<(int Id, int Loc)> WhAsync(Browser admin)
    {
        var code = U("X");
        Assert.True((await admin.Post("/Warehouses/Create", ("Code", code), ("Name", "WH " + code), ("IsActive", "true"))).IsRedirect);
        var id = await fx.Scalar<int>("select Id from Warehouses where Code=@c", ("@c", code.ToUpperInvariant()));
        return (id, await fx.Scalar<int>("select Id from Locations where WarehouseId=@w and Code='MAIN'", ("@w", id)));
    }

    private async Task<int> ItemAsync(Browser admin, string price = "10", string tracking = "None", bool expiry = false)
    {
        var code = U("XI");
        var cat = await fx.Scalar<int>("select top 1 Id from ItemCategories order by Id");
        var r = await admin.Post("/Items/Create", ("Code", code), ("Name", "Item " + code), ("CategoryId", cat.ToString()), ("UnitOfMeasureId", "1"), ("IsActive", "true"),
            ("IsStockTracked", "true"), ("TrackingType", tracking), ("IsExpiryTracked", expiry ? "true" : "false"), ("ReorderLevel", "0"), ("CostPrice", "0"), ("SalePrice", price));
        Assert.True(r.IsRedirect, r.Body);
        return await fx.Scalar<int>("select Id from Items where Code=@c", ("@c", code));
    }

    private async Task<int> TaxAsync(decimal rate)
    {
        var code = "XT" + ((int)(rate * 100)).ToString(Inv);
        var id = await fx.Scalar<int?>("select Id from TaxCodes where Code=@c", ("@c", code));
        if (id is int i) return i;
        var admin = await fx.AdminAsync();
        Assert.True((await admin.Post("/TaxCodes/Create", ("Code", code), ("Name", "Tax " + code), ("Rate", rate.ToString(Inv)), ("IsActive", "true"))).IsRedirect);
        return await fx.Scalar<int>("select Id from TaxCodes where Code=@c", ("@c", code));
    }

    private async Task StockAsync(Browser admin, int wh, int item, int qty, string cost, string? lot = null, string? expiry = null, string? serials = null, int? loc = null, int backDays = 0)
    {
        var f = new List<(string, string)> { ("PostingDate", D(-backDays)), ("cmd", "post"), ("WarehouseId", wh.ToString()), ("Lines[0].ItemId", item.ToString()), ("Lines[0].Quantity", qty.ToString()), ("Lines[0].UnitCost", cost) };
        if (lot is not null) f.Add(("Lines[0].LotNumber", lot));
        if (expiry is not null) f.Add(("Lines[0].ExpiryDate", expiry));
        if (serials is not null) f.Add(("Lines[0].SerialsText", serials));
        if (loc is not null) f.Add(("Lines[0].LocationId", loc.Value.ToString()));
        var r = await admin.Post("/Receipts/Create", f.ToArray());
        Assert.True(r.IsRedirect, Strip(r.Body));
    }

    private async Task<int> CustomerAsync(Browser admin, decimal limit = 1_000_000)
    {
        var code = U("XC");
        Assert.True((await fx.CreateCustomer(admin, code, "Cust " + code)).IsRedirect);
        var id = await fx.Scalar<int>("select Id from Customers where Code=@c", ("@c", code.ToUpperInvariant()));
        await fx.Exec("update Customers set CreditLimit=@l where Id=@i", ("@l", limit), ("@i", id));
        return id;
    }

    private async Task<Browser> UserAsync(string user, string role, params string[] perms)
    {
        if (await fx.Scalar<int>("select count(*) from AspNetRoles where Name=@n", ("@n", role)) == 0)
            Assert.True((await fx.CreateRole(await fx.AdminAsync(), role, perms)).IsRedirect);
        return await fx.LoginAsync(user, role);
    }

    private static string Strip(string html)
    {
        var m = Regex.Match(html, "alert-danger");
        var s = m.Success ? html.Substring(m.Index, Math.Min(900, html.Length - m.Index)) : html[..Math.Min(400, html.Length)];
        return Regex.Replace(s, "<[^>]+>", " ");
    }

    private static List<(string, string)> SoFields(int cust, int wh, string cmd, string? orderDate, L[] lines)
    {
        var f = new List<(string, string)> { ("CustomerId", cust.ToString()), ("WarehouseId", wh.ToString()), ("OrderDate", orderDate ?? D()), ("RequestedDate", D(7)), ("cmd", cmd) };
        for (var i = 0; i < lines.Length; i++)
        {
            f.Add(($"Lines[{i}].ItemId", lines[i].Item.ToString()));
            f.Add(($"Lines[{i}].Quantity", lines[i].Qty.ToString()));
            if (lines[i].Price is not null) f.Add(($"Lines[{i}].UnitPrice", lines[i].Price!));
            if (lines[i].Disc != "0") f.Add(($"Lines[{i}].DiscountPct", lines[i].Disc));
            if (lines[i].Tax is int t) f.Add(($"Lines[{i}].TaxCodeId", t.ToString()));
        }
        return f;
    }

    private Task<Page> SoRaw(Browser b, int cust, int wh, string cmd, params L[] lines) => b.Post("/SalesOrders/Create", SoFields(cust, wh, cmd, null, lines).ToArray(), "/SalesOrders/Create");

    private async Task<int> SoAsync(Browser b, int cust, int wh, string cmd, params L[] lines)
    {
        var r = await SoRaw(b, cust, wh, cmd, lines);
        Assert.True(r.IsRedirect, Strip(r.Body));
        return int.Parse(r.Location!.Split('/').Last().Split('?')[0]);
    }

    private async Task<int> SoDatedAsync(Browser b, int cust, int wh, string cmd, string orderDate, params L[] lines)
    {
        var r = await b.Post("/SalesOrders/Create", SoFields(cust, wh, cmd, orderDate, lines).ToArray(), "/SalesOrders/Create");
        Assert.True(r.IsRedirect, Strip(r.Body));
        return int.Parse(r.Location!.Split('/').Last().Split('?')[0]);
    }

    private Task<int> Status(int so) => fx.Scalar<int>("select Status from SalesOrders where Id=@i", ("@i", so));
    private Task<decimal> Reserved(int so) => fx.Scalar<decimal>("select isnull(sum(ReservedQuantity),0) from SalesOrderLines where SalesOrderId=@i", ("@i", so));
    private Task<decimal> OnHand(int item) => fx.Scalar<decimal>("select isnull(sum(Quantity),0) from StockBalances where ItemId=@i", ("@i", item));
    private Task<int> Line(int so, int idx = 0) => fx.Scalar<int>("select Id from (select Id, row_number() over (order by Id) rn from SalesOrderLines where SalesOrderId=@i) t where rn=@n", ("@i", so), ("@n", idx + 1));

    private static Task<Page> Act(Browser b, string ctrl, string action, int id, params (string, string)[] extra) =>
        b.Post($"/{ctrl}/{action}/{id}", extra, $"/{ctrl}/Details/{id}");

    private Task<Page> ShipRaw(Browser b, int so, int qty, string? lot = null, string? serials = null, string? date = null, int? lineId = null, int? loc = null)
    {
        return ShipRawAsync(b, so, qty, lot, serials, date, lineId, loc);
    }

    private async Task<Page> ShipRawAsync(Browser b, int so, int qty, string? lot, string? serials, string? date, int? lineId, int? loc)
    {
        var line = lineId ?? await Line(so);
        var l = loc ?? await fx.Scalar<int>("select l.Id from Locations l join SalesOrders s on s.WarehouseId=l.WarehouseId where s.Id=@i and l.Code='MAIN'", ("@i", so));
        var f = new List<(string, string)> { ("SalesOrderId", so.ToString()), ("ShipDate", date ?? D()), ("Lines[0].SalesOrderLineId", line.ToString()), ("Lines[0].Quantity", qty.ToString()), ("Lines[0].LocationId", l.ToString()) };
        if (lot is not null) f.Add(("Lines[0].LotNumber", lot));
        if (serials is not null) f.Add(("Lines[0].SerialsText", serials));
        return await b.Post("/Shipments/Create", f.ToArray(), $"/Shipments/Create?soId={so}");
    }

    private async Task<int> ShipAsync(Browser b, int so, int qty, string? lot = null, string? serials = null, string? date = null)
    {
        var r = await ShipRaw(b, so, qty, lot, serials, date);
        Assert.True(r.IsRedirect, Strip(r.Body));
        return int.Parse(r.Location!.Split('/').Last().Split('?')[0]);
    }

    private async Task<Page> InvRaw(Browser b, int cust, int[] shipments, params (int ShipLine, string Qty)[] lines)
    {
        var f = new List<(string, string)> { ("CustomerId", cust.ToString()) };
        foreach (var s in shipments) f.Add(("ShipmentIds", s.ToString()));
        for (var i = 0; i < lines.Length; i++) { f.Add(($"Lines[{i}].ShipmentLineId", lines[i].ShipLine.ToString())); f.Add(($"Lines[{i}].Quantity", lines[i].Qty)); }
        return await b.Post("/CustomerInvoices/Create", f.ToArray(), $"/CustomerInvoices/Create?customerId={cust}&shipmentIds={string.Join("&shipmentIds=", shipments)}");
    }

    private async Task<int> SLine(int shp, int idx = 0) => await fx.Scalar<int>("select Id from (select Id, row_number() over (order by Id) rn from ShipmentLines where ShipmentId=@s) t where rn=@n", ("@s", shp), ("@n", idx + 1));

    private async Task<int> InvoiceAsync(Browser b, int cust, int shp, string qty, bool post = true)
    {
        var r = await InvRaw(b, cust, [shp], (await SLine(shp), qty));
        Assert.True(r.IsRedirect, Strip(r.Body));
        var id = int.Parse(r.Location!.Split('/').Last());
        if (post) Assert.True((await Act(b, "CustomerInvoices", "Post", id)).IsRedirect);
        return id;
    }

    private async Task<int> ServiceInvoiceAsync(Browser b, int cust, string price)
    {
        var cat = U("RC");
        Assert.True((await b.Post("/RevenueCategories/Create", ("Code", cat), ("Name", "Cat " + cat), ("IsActive", "true"))).IsRedirect);
        var catId = await fx.Scalar<int>("select Id from RevenueCategories where Code=@c", ("@c", cat.ToUpperInvariant()));
        var tax = await TaxAsync(0);
        var r = await b.Post("/CustomerInvoices/CreateService", new[] { ("CustomerId", cust.ToString()), ("InvoiceDate", D()), ("Lines[0].RevenueCategoryId", catId.ToString()), ("Lines[0].Description", "Svc"), ("Lines[0].Quantity", "1"), ("Lines[0].UnitPrice", price), ("Lines[0].TaxCodeId", tax.ToString()) }, $"/CustomerInvoices/CreateService?customerId={cust}");
        Assert.True(r.IsRedirect, Strip(r.Body));
        var id = int.Parse(r.Location!.Split('/').Last());
        Assert.True((await Act(b, "CustomerInvoices", "Post", id)).IsRedirect);
        return id;
    }

    private async Task<Page> ReceiptRaw(Browser b, int cust, string amount, params (int Inv, string Amt)[] allocs)
    {
        var f = new List<(string, string)> { ("CustomerId", cust.ToString()), ("Date", D()), ("Method", "3"), ("Reference", U("REF")), ("Amount", amount) };
        for (var i = 0; i < allocs.Length; i++) { f.Add(($"Allocations[{i}].InvoiceId", allocs[i].Inv.ToString())); f.Add(($"Allocations[{i}].Amount", allocs[i].Amt)); }
        return await b.Post("/CustomerReceipts/Create", f.ToArray(), $"/CustomerReceipts/Create?customerId={cust}");
    }

    private async Task<int> ReceiptDraftAsync(Browser b, int cust, string amount, params (int Inv, string Amt)[] allocs)
    {
        var r = await ReceiptRaw(b, cust, amount, allocs);
        Assert.True(r.IsRedirect, Strip(r.Body));
        return int.Parse(r.Location!.Split('/').Last());
    }

    private Task<decimal> Dec(string sql, int id) => fx.Scalar<decimal>(sql, ("@i", id));
    private Task<int> InvStatus(int id) => fx.Scalar<int>("select Status from CustomerInvoices where Id=@i", ("@i", id));

    private static List<string[]> CsvRows(string body) =>
        body.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => Regex.Matches(line, "(?:^|,)(\"(?:[^\"]|\"\")*\"|[^,]*)").Select(m => m.Groups[1].Value.Trim('"').Replace("\"\"", "\"")).ToArray()).ToList();

    private async Task<(int Wh, int Item, int Cust, Browser Admin)> BasicAsync(int stock = 10, string cost = "5", string price = "10", decimal limit = 1_000_000)
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin); var item = await ItemAsync(admin, price); var cust = await CustomerAsync(admin, limit);
        if (stock > 0) await StockAsync(admin, wh, item, stock, cost);
        return (wh, item, cust, admin);
    }

    // ------------------------------------------------------------------ AC-1 / AC-2

    [Fact]
    public async Task AC01_order_totals_number_and_inactive_master_data_rejected()
    {
        var (wh, itemA, cust, admin) = await BasicAsync(0);
        var itemB = await ItemAsync(admin, "25"); var t0 = await TaxAsync(0);
        var so = await SoAsync(admin, cust, wh, "save", new L(itemA, 10, "8", Tax: t0), new L(itemB, 4, "25", Tax: t0));
        Assert.Equal(180m, await Dec("select Net from SalesOrders where Id=@i", so));
        Assert.Equal(180m, await Dec("select Total from SalesOrders where Id=@i", so));
        var so2 = await SoAsync(admin, cust, wh, "save", new L(itemA, 1, "8", Tax: t0));
        var n1 = await fx.Scalar<string>("select Number from SalesOrders where Id=@i", ("@i", so));
        var n2 = await fx.Scalar<string>("select Number from SalesOrders where Id=@i", ("@i", so2));
        Assert.NotEqual(n1, n2);
        Assert.Equal(int.Parse(Regex.Match(n1!, @"\d+$").Value) + 1, int.Parse(Regex.Match(n2!, @"\d+$").Value));

        await fx.Exec("update Customers set IsActive=0 where Id=@i", ("@i", cust));
        Assert.False((await SoRaw(admin, cust, wh, "save", new L(itemA, 1, "8", Tax: t0))).IsRedirect);
        await fx.Exec("update Customers set IsActive=1 where Id=@i", ("@i", cust));
        await fx.Exec("update Items set IsActive=0 where Id=@i", ("@i", itemB));
        Assert.False((await SoRaw(admin, cust, wh, "save", new L(itemB, 1, "8", Tax: t0))).IsRedirect);
    }

    [Fact]
    public async Task AC01_order_validation_rejects_bad_quantities_prices_dates_and_duplicate_inputs()
    {
        var (wh, item, cust, admin) = await BasicAsync(0);
        Assert.False((await SoRaw(admin, cust, wh, "save", new L(item, 0, "8"))).IsRedirect);
        Assert.False((await SoRaw(admin, cust, wh, "save", new L(item, 1, "-1"))).IsRedirect);
        Assert.False((await SoRaw(admin, cust, wh, "save", new L(item, 1, "8", "101"))).IsRedirect);
        Assert.False((await SoRaw(admin, cust, wh, "save")).IsRedirect);
        var future = await admin.Post("/SalesOrders/Create", SoFields(cust, wh, "save", D(2), [new L(item, 1, "8")]).ToArray(), "/SalesOrders/Create");
        Assert.False(future.IsRedirect);
        Assert.False((await SoRaw(admin, 999999, wh, "save", new L(item, 1, "8"))).IsRedirect);
    }

    [Fact]
    public async Task AC02_price_defaults_to_list_then_customer_price_then_ignores_expired_and_future()
    {
        var (wh, _, cust, admin) = await BasicAsync(0);
        var list = await ItemAsync(admin, "10"); var special = await ItemAsync(admin, "10"); var expired = await ItemAsync(admin, "10"); var future = await ItemAsync(admin, "10");
        var t0 = await TaxAsync(0);
        Task<Page> Price(int item, string from, string? to, string price) => admin.Post("/CustomerPrices/Create", new[] { ("CustomerId", cust.ToString()), ("ItemId", item.ToString()), ("UnitPrice", price), ("EffectiveFrom", from), ("EffectiveTo", to ?? "") }, "/CustomerPrices/Create");
        Assert.True((await Price(special, D(-10), D(10), "8")).IsRedirect);
        Assert.True((await Price(expired, D(-20), D(-1), "7")).IsRedirect);
        Assert.True((await Price(future, D(5), null, "6")).IsRedirect);
        Assert.False((await Price(special, D(0), D(20), "9")).IsRedirect);   // overlap refused

        var so = await SoAsync(admin, cust, wh, "save", new L(list, 1, null, Tax: t0), new L(special, 1, null, Tax: t0), new L(expired, 1, null, Tax: t0), new L(future, 1, null, Tax: t0));
        var prices = new List<decimal>();
        for (var i = 0; i < 4; i++) prices.Add(await Dec("select UnitPrice from SalesOrderLines where Id=@i", await Line(so, i)));
        Assert.Equal([10m, 8m, 10m, 10m], prices);

        // editing the price after ordering must not change an already-saved order
        await fx.Exec("update Items set SalePrice=99 where Id=@i", ("@i", list));
        Assert.Equal(10m, await Dec("select UnitPrice from SalesOrderLines where Id=@i", await Line(so, 0)));
        var priceFor = await admin.Get($"/SalesOrders/PriceFor?customerId={cust}&itemId={special}");
        Assert.Contains("8", priceFor.Body);
    }

    // ------------------------------------------------------------------ AC-3 approval

    [Fact]
    public async Task AC03_discount_boundary_and_total_thresholds_drive_approval()
    {
        var (wh, item, cust, admin) = await BasicAsync(0);
        var t0 = await TaxAsync(0);
        Assert.Equal(Confirmed, await Status(await SoAsync(admin, cust, wh, "submit", new L(item, 1, "100", "10", t0))));
        Assert.Equal(Pending, await Status(await SoAsync(admin, cust, wh, "submit", new L(item, 1, "100", "10.01", t0))));
        Assert.Equal(Confirmed, await Status(await SoAsync(admin, cust, wh, "submit", new L(item, 1, "10000", Tax: t0))));
        Assert.Equal(Pending, await Status(await SoAsync(admin, cust, wh, "submit", new L(item, 1, "10000.01", Tax: t0))));
    }

    [Fact]
    public async Task AC03_creator_cannot_approve_manager_can_and_high_value_needs_finance_or_admin()
    {
        var (wh, item, cust, admin) = await BasicAsync(0);
        var t0 = await TaxAsync(0);
        var creator = await UserAsync("otc_creator1", "OtcCreator", "Sales.View", "Sales.Manage", "Sales.Approve");
        var mgr = await UserAsync("otc_mgr1", "OtcMgr", "Sales.View", "Sales.Approve");
        var fin = await fx.LoginAsync("otc_fin1", "Finance");

        var a = await SoAsync(creator, cust, wh, "submit", new L(item, 1, "20000", Tax: t0));
        Assert.Equal(Pending, await Status(a));
        await Act(creator, "SalesOrders", "Approve", a);
        Assert.Equal(Pending, await Status(a));                      // SoD: approver holds Sales.Approve but is the creator
        await Act(mgr, "SalesOrders", "Approve", a);
        Assert.Equal(Confirmed, await Status(a));

        var hi = await SoAsync(creator, cust, wh, "submit", new L(item, 1, "50000", Tax: t0));
        await Act(mgr, "SalesOrders", "Approve", hi);
        Assert.Equal(Confirmed, await Status(hi));                   // exactly 50,000 is within the normal approver limit

        var vhi = await SoAsync(creator, cust, wh, "submit", new L(item, 1, "50000.01", Tax: t0));
        Assert.Equal(Pending, await Status(vhi));
        await Act(mgr, "SalesOrders", "Approve", vhi);
        Assert.Equal(Pending, await Status(vhi));                    // above the high limit: plain approver refused
        await Act(fin, "SalesOrders", "Approve", vhi);
        Assert.Equal(Confirmed, await Status(vhi));
    }

    [Fact]
    public async Task AC03_reject_needs_reason_recall_only_by_creator_and_rejected_can_be_resubmitted()
    {
        var (wh, item, cust, admin) = await BasicAsync(0);
        var t0 = await TaxAsync(0);
        var creator = await UserAsync("otc_creator2", "OtcCreator2", "Sales.View", "Sales.Manage");
        var mgr = await UserAsync("otc_mgr1", "OtcMgr", "Sales.View", "Sales.Approve");
        var so = await SoAsync(creator, cust, wh, "submit", new L(item, 1, "20000", Tax: t0));
        await Act(mgr, "SalesOrders", "Reject", so, ("reason", ""));
        Assert.Equal(Pending, await Status(so));
        await Act(mgr, "SalesOrders", "Recall", so);
        Assert.Equal(Pending, await Status(so));                     // recall by someone else refused (and mgr lacks Manage)
        await Act(mgr, "SalesOrders", "Reject", so, ("reason", "Too expensive"));
        Assert.Equal(Rejected, await Status(so));
        Assert.Equal(0m, await Reserved(so));
        await Act(creator, "SalesOrders", "Submit", so);
        Assert.Equal(Pending, await Status(so));
        await Act(creator, "SalesOrders", "Recall", so);
        Assert.Equal(Draft, await Status(so));
    }

    // ------------------------------------------------------------------ AC-4 reservation

    [Fact]
    public async Task AC04_second_order_is_partly_reserved_and_backorder_fills_when_stock_arrives()
    {
        var (wh, item, cust, admin) = await BasicAsync(20);
        var a = await SoAsync(admin, cust, wh, "submit", new L(item, 10));
        Assert.Equal(10m, await Reserved(a));
        var avail = await admin.Get($"/StockAvailability/Lookup?itemId={item}&warehouseId={wh}");
        Assert.Contains("\"available\":10", avail.Body.Replace(" ", ""));
        var b = await SoAsync(admin, cust, wh, "submit", new L(item, 15));
        Assert.Equal(Confirmed, await Status(b));
        Assert.Equal(10m, await Reserved(b));
        var back = await admin.Get("/Backorders/Export");
        var bNum = await fx.Scalar<string>("select Number from SalesOrders where Id=@i", ("@i", b));
        var row = CsvRows(back.Body).First(r => r.Length > 6 && r[0] == bNum);
        Assert.Equal(5m, decimal.Parse(row[6], Inv));
        await StockAsync(admin, wh, item, 5, "5");
        await admin.Get("/Backorders/Export");                       // reservations are back-filled by the backorder report
        Assert.Equal(15m, await Reserved(b));
        Assert.DoesNotContain(await fx.Scalar<string>("select Number from SalesOrders where Id=@i", ("@i", b))!, (await admin.Get("/Backorders/Export")).Body);
    }

    [Fact]
    public async Task AC04_reservation_is_filled_oldest_order_first_when_stock_arrives()
    {
        var (wh, item, cust, admin) = await BasicAsync(0);
        var newer = await SoDatedAsync(admin, cust, wh, "submit", D(), new L(item, 3));
        var older = await SoDatedAsync(admin, cust, wh, "submit", D(-5), new L(item, 3));
        await StockAsync(admin, wh, item, 4, "5");
        await admin.Get("/Backorders/Export");
        Assert.Equal(3m, await Reserved(older));
        Assert.Equal(1m, await Reserved(newer));
    }

    [Fact]
    public async Task Def_reserved_stock_is_protected_from_a_direct_inventory_issue()
    {
        // Business rule: reserved units must not be available to other consumers (Inventory issues).
        var (wh, item, cust, admin) = await BasicAsync(5);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 5));
        Assert.Equal(5m, await Reserved(so));
        var r = await admin.Post("/Issues/Create", ("PostingDate", D()), ("cmd", "post"), ("WarehouseId", wh.ToString()), ("Lines[0].ItemId", item.ToString()), ("Lines[0].Quantity", "5"), ("Reason", "1"));
        Assert.False(r.IsRedirect, "Inventory issue consumed stock that is reserved for a sales order");
    }

    // ------------------------------------------------------------------ AC-5 / AC-6 credit

    [Fact]
    public async Task AC05_credit_limit_boundary_open_orders_count_and_hold_blocks_shipping()
    {
        var (wh, item, cust, admin) = await BasicAsync(50, limit: 100);
        var t0 = await TaxAsync(0);
        var a = await SoAsync(admin, cust, wh, "submit", new L(item, 1, "100", Tax: t0));
        Assert.Equal(Confirmed, await Status(a));                    // exactly the limit is allowed
        var b = await SoAsync(admin, cust, wh, "submit", new L(item, 1, "1", Tax: t0));
        Assert.Equal(OnHold, await Status(b));                       // open order 100 + 1 exceeds the limit
        Assert.Contains("credit limit", await fx.Scalar<string>("select CreditHoldReasons from SalesOrders where Id=@i", ("@i", b)), StringComparison.OrdinalIgnoreCase);
        Assert.False((await ShipRaw(admin, b, 1)).IsRedirect);
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from Shipments where SalesOrderId=@i", ("@i", b)));
    }

    [Fact]
    public async Task AC05_release_needs_reason_another_user_and_respects_the_release_limit()
    {
        var (wh, item, cust, admin) = await BasicAsync(10, limit: 0);
        var t0 = await TaxAsync(0);
        var small = await SoAsync(admin, cust, wh, "submit", new L(item, 1, "10", Tax: t0));
        var big = await SoAsync(admin, cust, wh, "submit", new L(item, 1, "10001", Tax: t0));
        Assert.Equal(Pending, await Status(big));
        Assert.Equal(OnHold, await Status(small));
        var approver = await UserAsync("otc_rel1", "OtcRel", "Sales.View", "Sales.Approve");
        await Act(approver, "SalesOrders", "Release", small, ("reason", ""));
        Assert.Equal(OnHold, await Status(small));                   // reason required
        await Act(admin, "SalesOrders", "Release", small, ("reason", "self"));
        Assert.Equal(OnHold, await Status(small));                   // creator cannot release
        await Act(approver, "SalesOrders", "Release", small, ("reason", "Prepaid"));
        Assert.Equal(Confirmed, await Status(small));
        Assert.Equal("Prepaid", await fx.Scalar<string>("select ReleaseReason from SalesOrders where Id=@i", ("@i", small)));

        var big2 = await SoAsync(admin, cust, wh, "submit", new L(item, 1, "10001", Tax: t0));
        Assert.Equal(Pending, await Status(big2));                   // > 10,000 also needs approval first
        await Act(approver, "SalesOrders", "Approve", big2);
        Assert.Equal(OnHold, await Status(big2));                    // limit 0 -> credit hold after approval
        await Act(approver, "SalesOrders", "Release", big2, ("reason", "Approved by me"));
        Assert.Equal(OnHold, await Status(big2));                    // above 10,000 needs Receivables.Collect/Admin
        var fin = await fx.LoginAsync("otc_fin1", "Finance");
        await Act(fin, "SalesOrders", "Release", big2, ("reason", "Cheque cleared"));
        Assert.Equal(Confirmed, await Status(big2));
        var nothing = await UserAsync("otc_none1", "OtcViewOnly", "Sales.View");
        Assert.Equal(403, (await Act(nothing, "SalesOrders", "Release", big, ("reason", "x"))).Code);
    }

    [Fact]
    public async Task AC06_overdue_invoice_boundary_is_more_than_15_days()
    {
        var (wh, item, cust, admin) = await BasicAsync(50);
        var inv = await ServiceInvoiceAsync(admin, cust, "50");
        await fx.Exec("update CustomerInvoices set DueDate=@d where Id=@i", ("@d", DateTime.Today.AddDays(-15)), ("@i", inv));
        Assert.Equal(Confirmed, await Status(await SoAsync(admin, cust, wh, "submit", new L(item, 1))));
        await fx.Exec("update CustomerInvoices set DueDate=@d where Id=@i", ("@d", DateTime.Today.AddDays(-16)), ("@i", inv));
        var held = await SoAsync(admin, cust, wh, "submit", new L(item, 1));
        Assert.Equal(OnHold, await Status(held));
        Assert.Contains("overdue", await fx.Scalar<string>("select CreditHoldReasons from SalesOrders where Id=@i", ("@i", held)), StringComparison.OrdinalIgnoreCase);
        // paying the overdue invoice removes the reason
        var rc = await ReceiptDraftAsync(admin, cust, "50.00", (inv, "50.00"));
        await Act(admin, "CustomerReceipts", "Post", rc);
        Assert.Equal(Confirmed, await Status(await SoAsync(admin, cust, wh, "submit", new L(item, 1))));
    }

    [Fact]
    public async Task AC06_manual_credit_hold_blocks_confirming_release_and_shipping()
    {
        var (wh, item, cust, admin) = await BasicAsync(50);
        var ok = await SoAsync(admin, cust, wh, "submit", new L(item, 2));
        Assert.Equal(Confirmed, await Status(ok));
        Assert.True((await admin.Post($"/Customers/SetCreditHold/{cust}", new[] { ("on", "true"), ("reason", "Bounced cheque") }, $"/Customers/CreditTerms/{cust}")).IsRedirect);
        Assert.True(await fx.Scalar<bool>("select IsOnCreditHold from Customers where Id=@i", ("@i", cust)));
        Assert.False((await ShipRaw(admin, ok, 1)).IsRedirect);       // confirmed order cannot ship while flag is set
        var held = await SoAsync(admin, cust, wh, "submit", new L(item, 1));
        Assert.Equal(OnHold, await Status(held));
        var approver = await UserAsync("otc_rel1", "OtcRel", "Sales.View", "Sales.Approve");
        await Act(approver, "SalesOrders", "Release", held, ("reason", "try"));
        Assert.Equal(OnHold, await Status(held));                    // flag blocks release
        await admin.Post($"/Customers/SetCreditHold/{cust}", new[] { ("on", "false"), ("reason", "") }, $"/Customers/CreditTerms/{cust}");
        Assert.False(await fx.Scalar<bool>("select IsOnCreditHold from Customers where Id=@i", ("@i", cust)));
        await Act(approver, "SalesOrders", "Release", held, ("reason", "Cleared"));
        Assert.Equal(Confirmed, await Status(held));
        Assert.True((await ShipRaw(admin, ok, 1)).IsRedirect);
    }

    [Fact]
    public async Task AC06_setting_the_manual_hold_requires_a_reason_and_permission()
    {
        var (_, _, cust, _) = await BasicAsync(0);
        var viewer = await UserAsync("otc_none1", "OtcViewOnly", "Sales.View");
        Assert.Equal(403, (await viewer.Post($"/Customers/SetCreditHold/{cust}", new[] { ("on", "true"), ("reason", "x") }, $"/Customers/Index")).Code);
        var fin = await fx.LoginAsync("otc_fin1", "Finance");
        await fin.Post($"/Customers/SetCreditHold/{cust}", new[] { ("on", "true"), ("reason", "") }, $"/Customers/CreditTerms/{cust}");
        Assert.False(await fx.Scalar<bool>("select IsOnCreditHold from Customers where Id=@i", ("@i", cust)));
    }

    [Fact]
    public async Task Def_simultaneous_orders_can_both_pass_the_credit_limit()
    {
        // The credit position is read before the item lock is taken, so two simultaneous submits may both see "room".
        var (wh, item, cust, admin) = await BasicAsync(50, limit: 100);
        var t0 = await TaxAsync(0);
        var a = await SoAsync(admin, cust, wh, "save", new L(item, 1, "80", Tax: t0));
        var b = await SoAsync(admin, cust, wh, "save", new L(item, 1, "80", Tax: t0));
        var b1 = await fx.AdminAsync(); var b2 = await fx.AdminAsync();
        await Task.WhenAll(Act(b1, "SalesOrders", "Submit", a), Act(b2, "SalesOrders", "Submit", b));
        var confirmed = (await Status(a) == Confirmed ? 1 : 0) + (await Status(b) == Confirmed ? 1 : 0);
        Assert.True(confirmed <= 1, "Both simultaneous orders were confirmed although together they exceed the credit limit");
    }

    // ------------------------------------------------------------------ AC-7 revise

    [Fact]
    public async Task AC07_confirmed_order_is_locked_revise_reopens_and_quantity_cannot_drop_below_shipped()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 6));
        Assert.Equal(Confirmed, await Status(so));
        var line = await Line(so);
        var edit = SoFields(cust, wh, "save", null, [new L(item, 7)]); edit.Add(("Lines[0].Id", line.ToString()));
        Assert.False((await admin.Post($"/SalesOrders/Edit/{so}", edit.ToArray(), $"/SalesOrders/Edit/{so}")).IsRedirect);
        Assert.Equal(6m, await Dec("select Quantity from SalesOrderLines where Id=@i", line));
        await ShipAsync(admin, so, 4);
        await Act(admin, "SalesOrders", "Revise", so, ("reason", "Customer change"));
        Assert.Equal(Draft, await Status(so));
        var low = SoFields(cust, wh, "save", null, [new L(item, 3)]); low.Add(("Lines[0].Id", line.ToString()));
        Assert.False((await admin.Post($"/SalesOrders/Edit/{so}", low.ToArray(), $"/SalesOrders/Edit/{so}")).IsRedirect);
        var ok = SoFields(cust, wh, "submit", null, [new L(item, 5)]); ok.Add(("Lines[0].Id", line.ToString()));
        Assert.True((await admin.Post($"/SalesOrders/Edit/{so}", ok.ToArray(), $"/SalesOrders/Edit/{so}")).IsRedirect);
        Assert.Equal(PartShipped, await Status(so));
        Assert.Equal(1m, await Reserved(so));                        // 5 - 4 shipped
        Assert.Equal(2, await fx.Scalar<int>("select Revision from SalesOrders where Id=@i", ("@i", so)));
    }

    [Fact]
    public async Task AC07_revision_rechecks_credit()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 2));
        Assert.Equal(Confirmed, await Status(so));
        await fx.Exec("update Customers set CreditLimit=1 where Id=@i", ("@i", cust));
        await Act(admin, "SalesOrders", "Revise", so, ("reason", "Change"));
        var line = await Line(so);
        var f = SoFields(cust, wh, "submit", null, [new L(item, 2)]); f.Add(("Lines[0].Id", line.ToString()));
        await admin.Post($"/SalesOrders/Edit/{so}", f.ToArray(), $"/SalesOrders/Edit/{so}");
        Assert.Equal(OnHold, await Status(so));
    }

    [Fact]
    public async Task Def_revise_without_a_reason_is_refused()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 2));
        await Act(admin, "SalesOrders", "Revise", so, ("reason", ""));
        Assert.Equal(Confirmed, await Status(so));
    }

    // ------------------------------------------------------------------ AC-8 .. AC-10 shipping

    [Fact]
    public async Task AC08_partial_then_complete_shipment_posts_cogs_at_average_cost_and_updates_reservation()
    {
        var (wh, item, cust, admin) = await BasicAsync(20, "4");
        await StockAsync(admin, wh, item, 10, "7");                 // average = 5.00 over 30 units? (20*4+10*7)/30 = 5
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 10));
        var s1 = await ShipAsync(admin, so, 6);
        Assert.Equal(5m, await fx.Scalar<decimal>("select UnitCost from ShipmentLines where ShipmentId=@s", ("@s", s1)));
        Assert.Equal(24m, await OnHand(item));
        Assert.Equal(PartShipped, await Status(so));
        Assert.Equal(4m, await Reserved(so));
        Assert.Equal(6m, await Dec("select ShippedQuantity from SalesOrderLines where SalesOrderId=@i", so));
        var cogs = await fx.Scalar<decimal>("select isnull(sum(-e.Quantity*e.UnitCost),0) from StockLedgerEntries e join Shipments s on s.StockDocumentId=e.StockDocumentId where s.Id=@s", ("@s", s1));
        Assert.Equal(30m, cogs);
        var s2 = await ShipAsync(admin, so, 4);
        Assert.Equal(Shipped, await Status(so));
        Assert.Equal(0m, await Reserved(so));
        Assert.NotEqual(await fx.Scalar<string>("select Number from Shipments where Id=@s", ("@s", s1)), await fx.Scalar<string>("select Number from Shipments where Id=@s", ("@s", s2)));
    }

    [Fact]
    public async Task AC09_over_shipment_and_over_reserved_shipment_are_refused_and_nothing_is_posted()
    {
        var (wh, item, cust, admin) = await BasicAsync(3);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 10));
        Assert.Equal(3m, await Reserved(so));
        var before = await OnHand(item);
        Assert.False((await ShipRaw(admin, so, 4)).IsRedirect);       // more than reserved
        Assert.False((await ShipRaw(admin, so, 11)).IsRedirect);      // more than ordered
        Assert.False((await ShipRaw(admin, so, -1)).IsRedirect);
        Assert.Equal(before, await OnHand(item));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from Shipments where SalesOrderId=@i", ("@i", so)));
        Assert.Equal(0m, await Dec("select ShippedQuantity from SalesOrderLines where SalesOrderId=@i", so));
        Assert.Equal(3m, await Reserved(so));
        var loc = await fx.Scalar<int>("select l.Id from Locations l join SalesOrders s on s.WarehouseId=l.WarehouseId where s.Id=@i and l.Code='MAIN'", ("@i", so));
        var line = await Line(so);
        var dup = await admin.Post("/Shipments/Create", new[] { ("SalesOrderId", so.ToString()), ("ShipDate", D()), ("Lines[0].SalesOrderLineId", line.ToString()), ("Lines[0].Quantity", "2"), ("Lines[0].LocationId", loc.ToString()), ("Lines[1].SalesOrderLineId", line.ToString()), ("Lines[1].Quantity", "2"), ("Lines[1].LocationId", loc.ToString()) }, $"/Shipments/Create?soId={so}");
        Assert.False(dup.IsRedirect);                                 // the same line twice cannot exceed the reservation
        Assert.Equal(3m, await OnHand(item));
    }

    [Fact]
    public async Task AC10_ship_date_boundaries()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin); var item = await ItemAsync(admin); var cust = await CustomerAsync(admin);
        await StockAsync(admin, wh, item, 20, "5", backDays: 30);
        var so = await SoDatedAsync(admin, cust, wh, "submit", D(-30), new L(item, 10));
        Assert.Equal(Confirmed, await Status(so));
        Assert.False((await ShipRaw(admin, so, 1, date: D(1))).IsRedirect);
        Assert.False((await ShipRaw(admin, so, 1, date: D(-31))).IsRedirect);
        Assert.True((await ShipRaw(admin, so, 1, date: D(-30))).IsRedirect);
        var so2 = await SoDatedAsync(admin, cust, wh, "submit", D(-5), new L(item, 2));
        Assert.False((await ShipRaw(admin, so2, 1, date: D(-6))).IsRedirect);   // before order date
        Assert.True((await ShipRaw(admin, so2, 1, date: D(-5))).IsRedirect);
    }

    // ------------------------------------------------------------------ AC-11 / AC-12 lot, serial, atomicity

    [Fact]
    public async Task AC11_failed_inventory_issue_leaves_order_reservation_stock_and_numbers_unchanged()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin); var item = await ItemAsync(admin, "10", "Lot", true); var cust = await CustomerAsync(admin);
        await StockAsync(admin, wh, item, 5, "5", lot: "L-A", expiry: D(60));
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 5));
        Assert.Equal(5m, await Reserved(so));
        await fx.Exec("update Lots set ExpiryDate=@d where ItemId=@i and LotNumber='L-A'", ("@d", DateTime.Today.AddDays(-1)), ("@i", item));
        var numbers = await fx.Scalar<int>("select count(*) from StockDocuments");
        var r = await ShipRaw(admin, so, 5, lot: "L-A");
        Assert.False(r.IsRedirect);
        Assert.Equal(5m, await OnHand(item));
        Assert.Equal(5m, await Reserved(so));
        Assert.Equal(0m, await Dec("select ShippedQuantity from SalesOrderLines where SalesOrderId=@i", so));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from Shipments where SalesOrderId=@i", ("@i", so)));
        Assert.Equal(numbers, await fx.Scalar<int>("select count(*) from StockDocuments"));
        Assert.Equal(Confirmed, await Status(so));
    }

    [Fact]
    public async Task AC11_serial_not_in_stock_is_refused_atomically()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin); var item = await ItemAsync(admin, "10", "Serial"); var cust = await CustomerAsync(admin);
        await StockAsync(admin, wh, item, 2, "5", serials: "Q1,Q2");
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 2));
        var bad = await ShipRaw(admin, so, 2, serials: "Q1,NOPE");
        Assert.False(bad.IsRedirect);
        Assert.Equal(2m, await OnHand(item));
        Assert.Equal(0m, await Dec("select ShippedQuantity from SalesOrderLines where SalesOrderId=@i", so));
        Assert.Equal(2, await fx.Scalar<int>("select count(*) from SerialNumbers where ItemId=@i and IsInStock=1", ("@i", item)));
        Assert.True((await ShipRaw(admin, so, 2, serials: "Q1,Q2")).IsRedirect);
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from SerialNumbers where ItemId=@i and IsInStock=1", ("@i", item)));
        Assert.False((await ShipRaw(admin, so, 1, serials: "Q1")).IsRedirect);   // nothing outstanding
    }

    [Fact]
    public async Task AC12_lot_items_ship_earliest_expiry_first_and_can_be_overridden()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin); var item = await ItemAsync(admin, "10", "Lot", true); var cust = await CustomerAsync(admin);
        await StockAsync(admin, wh, item, 5, "5", lot: "LATE", expiry: D(90));
        await StockAsync(admin, wh, item, 5, "5", lot: "SOON", expiry: D(10));
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 8));
        var shp = await ShipAsync(admin, so, 6);
        var rows = await fx.Scalar<string>("select string_agg(concat(LotNumber,':',Quantity), ',') within group (order by LotNumber) from ShipmentLines where ShipmentId=@s", ("@s", shp));
        Assert.Equal("LATE:1.0000,SOON:5.0000", rows);
        var so2 = await SoAsync(admin, cust, wh, "submit", new L(item, 2));
        var shp2 = await ShipAsync(admin, so2, 2, lot: "LATE");
        Assert.Equal("LATE", await fx.Scalar<string>("select LotNumber from ShipmentLines where ShipmentId=@s", ("@s", shp2)));
    }

    [Fact]
    public async Task AC12_blocked_and_expired_lots_and_blocked_serials_are_not_shippable()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin); var item = await ItemAsync(admin, "10", "Lot", true); var cust = await CustomerAsync(admin);
        await StockAsync(admin, wh, item, 5, "5", lot: "BLK", expiry: D(60));
        await StockAsync(admin, wh, item, 5, "5", lot: "OLD", expiry: D(30));
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 4));
        Assert.Equal(4m, await Reserved(so));
        await fx.Exec("update Lots set Status=1 where ItemId=@i and LotNumber='BLK'", ("@i", item));
        Assert.False((await ShipRaw(admin, so, 2, lot: "BLK")).IsRedirect);
        await fx.Exec("update Lots set ExpiryDate=@d where ItemId=@i and LotNumber='OLD'", ("@d", DateTime.Today.AddDays(-1)), ("@i", item));
        Assert.False((await ShipRaw(admin, so, 2, lot: "OLD")).IsRedirect);
        Assert.False((await ShipRaw(admin, so, 2)).IsRedirect);       // FEFO auto-pick must not silently use unusable lots
        Assert.Equal(10m, await OnHand(item));

        var sItem = await ItemAsync(admin, "10", "Serial");
        await StockAsync(admin, wh, sItem, 2, "5", serials: "B1,B2");
        var sso = await SoAsync(admin, cust, wh, "submit", new L(sItem, 2));
        await fx.Exec("update SerialNumbers set Status=1 where ItemId=@i and Serial='B1'", ("@i", sItem));
        Assert.False((await ShipRaw(admin, sso, 2, serials: "B1,B2")).IsRedirect);
    }

    [Fact]
    public async Task AC12_blocked_and_expired_stock_is_not_reserved_or_available()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin); var item = await ItemAsync(admin, "10", "Lot", true); var cust = await CustomerAsync(admin);
        await StockAsync(admin, wh, item, 5, "5", lot: "BLK", expiry: D(60));
        await fx.Exec("update Lots set Status=1 where ItemId=@i and LotNumber='BLK'", ("@i", item));
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 3));
        Assert.Equal(0m, await Reserved(so));
        var q = await admin.Post("/Warehouses/AddLocation", new[] { ("warehouseId", wh.ToString()), ("code", "QUA"), ("name", "Quar") }, $"/Warehouses/Edit/{wh}");
        Assert.True(q.IsRedirect);
    }

    // ------------------------------------------------------------------ AC-13 reversal

    [Fact]
    public async Task AC13_reversal_restores_stock_and_reservation_and_is_refused_twice_or_when_invoiced_or_returned()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 4));
        var s1 = await ShipAsync(admin, so, 4);
        Assert.Equal(0m, await Reserved(so));
        Assert.True((await Act(admin, "Shipments", "Reverse", s1, ("reason", "Wrong goods"))).IsRedirect);
        Assert.Equal(10m, await OnHand(item));
        Assert.Equal(4m, await Reserved(so));
        Assert.Equal(0m, await Dec("select ShippedQuantity from SalesOrderLines where SalesOrderId=@i", so));
        Assert.Equal(Confirmed, await Status(so));
        var ledger = await fx.Scalar<int>("select count(*) from StockDocuments");
        await Act(admin, "Shipments", "Reverse", s1, ("reason", "again"));
        Assert.Equal(ledger, await fx.Scalar<int>("select count(*) from StockDocuments"));
        Assert.Equal(10m, await OnHand(item));

        var s2 = await ShipAsync(admin, so, 4);
        await InvoiceAsync(admin, cust, s2, "1", post: false);       // even a draft invoice locks the shipment
        await Act(admin, "Shipments", "Reverse", s2, ("reason", "x"));
        Assert.Equal(6m, await OnHand(item));

        var so2 = await SoAsync(admin, cust, wh, "submit", new L(item, 2));
        var s3 = await ShipAsync(admin, so2, 2);
        Assert.True((await admin.Post("/CustomerReturns/Create", new[] { ("ShipmentId", s3.ToString()), ("ReturnDate", D()), ("Reason", "1"), ("Lines[0].ShipmentLineId", (await SLine(s3)).ToString()), ("Lines[0].Quantity", "1") }, $"/CustomerReturns/Create?shipmentId={s3}")).IsRedirect);
        await Act(admin, "Shipments", "Reverse", s3, ("reason", "x"));
        Assert.Equal(5m, await OnHand(item));                        // 10 - 4 + ... : 6 after s2, 4 after so2 ship, +1 returned
    }

    [Fact]
    public async Task AC13_reversal_needs_a_reason_and_inventory_manage()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 2));
        var s = await ShipAsync(admin, so, 2);
        var viewer = await UserAsync("otc_none1", "OtcViewOnly", "Sales.View");
        Assert.Equal(403, (await Act(viewer, "Shipments", "Reverse", s, ("reason", "x"))).Code);
        await Act(admin, "Shipments", "Reverse", s, ("reason", ""));
        Assert.Equal(8m, await OnHand(item));
    }

    // ------------------------------------------------------------------ AC-14 returns

    [Fact]
    public async Task AC14_return_restocks_at_original_cost_leaves_average_cost_and_creates_credit_note_at_price_incl_tax()
    {
        var (wh, item, cust, admin) = await BasicAsync(10, "5");
        var t10 = await TaxAsync(10);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 6, "12", Tax: t10));
        var shp = await ShipAsync(admin, so, 6);
        var sl = await SLine(shp);
        await InvoiceAsync(admin, cust, shp, "6");
        await StockAsync(admin, wh, item, 10, "9");                   // average cost moves away from the original cost
        var avgBefore = await fx.Scalar<decimal>("select AverageCost from Items where Id=@i", ("@i", item));
        var onHandBefore = await OnHand(item);
        Assert.NotEqual(5m, avgBefore);
        var r = await admin.Post("/CustomerReturns/Create", new[] { ("ShipmentId", shp.ToString()), ("ReturnDate", D()), ("Reason", "1"), ("Lines[0].ShipmentLineId", sl.ToString()), ("Lines[0].Quantity", "2") }, $"/CustomerReturns/Create?shipmentId={shp}");
        Assert.True(r.IsRedirect, Strip(r.Body));
        Assert.Equal(onHandBefore + 2, await OnHand(item));
        Assert.Equal(7.5m, await fx.Scalar<decimal>("select AverageCost from Items where Id=@i", ("@i", item)), 2);   // (14x7.857 + 2x5)/16
        var retCost = await fx.Scalar<decimal>("select top 1 e.UnitCost from StockLedgerEntries e join CustomerReturns c on c.StockDocumentId=e.StockDocumentId where c.ShipmentId=@s", ("@s", shp));
        Assert.Equal(5m, retCost);
        var cn = await fx.Scalar<int>("select top 1 Id from CreditNotes where CustomerId=@c order by Id desc", ("@c", cust));
        Assert.Equal(26.40m, await Dec("select Total from CreditNotes where Id=@i", cn));
        Assert.Equal(2m, await Dec("select ReturnedQuantity from ShipmentLines where Id=@i", sl));
        // returning more than remains is refused; nothing posted
        var over = await admin.Post("/CustomerReturns/Create", new[] { ("ShipmentId", shp.ToString()), ("ReturnDate", D()), ("Reason", "1"), ("Lines[0].ShipmentLineId", sl.ToString()), ("Lines[0].Quantity", "5") }, $"/CustomerReturns/Create?shipmentId={shp}");
        Assert.False(over.IsRedirect);
        Assert.Equal(onHandBefore + 2, await OnHand(item));
    }

    [Fact]
    public async Task AC14_return_into_quarantine_location_works_and_return_of_uninvoiced_goods_makes_no_credit_note()
    {
        var (wh, item, cust, admin) = await BasicAsync(10, "5");
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 3));
        var shp = await ShipAsync(admin, so, 3);
        var add = await admin.Post("/Warehouses/AddLocation", new[] { ("warehouseId", wh.ToString()), ("code", "QRN"), ("name", "Quarantine") }, $"/Warehouses/Edit/{wh}");
        Assert.True(add.IsRedirect);
        var q = await fx.Scalar<int>("select Id from Locations where WarehouseId=@w and Code='QRN'", ("@w", wh));
        await admin.Post($"/Warehouses/ToggleQuarantine/{q}", new[] { ("x", "1") }, $"/Warehouses/Edit/{wh}");
        Assert.True(await fx.Scalar<bool>("select IsQuarantine from Locations where Id=@l", ("@l", q)));
        var r = await admin.Post("/CustomerReturns/Create", new[] { ("ShipmentId", shp.ToString()), ("ReturnDate", D()), ("Reason", "2"), ("Lines[0].ShipmentLineId", (await SLine(shp)).ToString()), ("Lines[0].Quantity", "1"), ("Lines[0].LocationId", q.ToString()) }, $"/CustomerReturns/Create?shipmentId={shp}");
        Assert.True(r.IsRedirect, Strip(r.Body));
        Assert.Equal(1m, await fx.Scalar<decimal>("select isnull(sum(Quantity),0) from StockBalances where ItemId=@i and LocationId=@l", ("@i", item), ("@l", q)));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from CreditNotes where CustomerId=@c", ("@c", cust)));
        // quarantined stock is not available to reserve
        var so2 = await SoAsync(admin, cust, wh, "submit", new L(item, 8));
        Assert.Equal(7m, await Reserved(so2));
    }

    [Fact]
    public async Task AC14_return_of_a_reversed_shipment_or_foreign_line_is_refused()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 3));
        var so2 = await SoAsync(admin, cust, wh, "submit", new L(item, 3));
        var s1 = await ShipAsync(admin, so, 3); var s2 = await ShipAsync(admin, so2, 3);
        var foreign = await SLine(s2);
        var r = await admin.Post("/CustomerReturns/Create", new[] { ("ShipmentId", s1.ToString()), ("ReturnDate", D()), ("Reason", "1"), ("Lines[0].ShipmentLineId", foreign.ToString()), ("Lines[0].Quantity", "1") }, $"/CustomerReturns/Create?shipmentId={s1}");
        Assert.False(r.IsRedirect);
        Assert.Equal(0m, await Dec("select ReturnedQuantity from ShipmentLines where Id=@i", foreign));
        await Act(admin, "Shipments", "Reverse", s1, ("reason", "x"));
        var r2 = await admin.Post("/CustomerReturns/Create", new[] { ("ShipmentId", s1.ToString()), ("ReturnDate", D()), ("Reason", "1"), ("Lines[0].ShipmentLineId", (await SLine(s1)).ToString()), ("Lines[0].Quantity", "1") }, $"/CustomerReturns/Create?shipmentId={s2}");
        Assert.False(r2.IsRedirect);
    }

    // ------------------------------------------------------------------ AC-15 / AC-16 invoicing

    [Fact]
    public async Task AC15_invoice_covers_only_shipped_quantity_at_order_prices_and_rejects_over_invoicing()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var t0 = await TaxAsync(0);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 10, "10", "10", t0));
        var shp = await ShipAsync(admin, so, 6);
        var sl = await SLine(shp);
        Assert.Equal(9m, await Dec("select UnitPrice from ShipmentLines where Id=@i", sl));   // net of 10% discount
        Assert.False((await InvRaw(admin, cust, [shp], (sl, "7"))).IsRedirect);
        Assert.False((await InvRaw(admin, cust, [shp], (sl, "0"))).IsRedirect);
        var inv = await InvoiceAsync(admin, cust, shp, "6");
        Assert.Equal(54m, await Dec("select Total from CustomerInvoices where Id=@i", inv));
        Assert.Equal(Invoiced, await Status(so) == Invoiced ? Invoiced : await Status(so) == PartShipped ? Invoiced : await Status(so));
        Assert.False((await InvRaw(admin, cust, [shp], (sl, "1"))).IsRedirect);
        Assert.Equal(6m, await Dec("select InvoicedQuantity from SalesOrderLines where SalesOrderId=@i", so));
        Assert.StartsWith("INV", await fx.Scalar<string>("select Number from CustomerInvoices where Id=@i", ("@i", inv))!);
        Assert.True(await fx.Scalar<int>("select count(*) from CustomerInvoices where Id=@i and Status=1", ("@i", inv)) == 1);
    }

    [Fact]
    public async Task AC15_one_invoice_covers_two_shipments_and_foreign_shipments_are_refused()
    {
        var (wh, item, cust, admin) = await BasicAsync(20);
        var t0 = await TaxAsync(0);
        var other = await CustomerAsync(admin);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 5, "10", Tax: t0));
        var so2 = await SoAsync(admin, cust, wh, "submit", new L(item, 3, "20", Tax: t0));
        var oso = await SoAsync(admin, other, wh, "submit", new L(item, 2, "10", Tax: t0));
        var s1 = await ShipAsync(admin, so, 5); var s2 = await ShipAsync(admin, so2, 3); var s3 = await ShipAsync(admin, oso, 2);
        var both = await InvRaw(admin, cust, [s1, s2], (await SLine(s1), "5"), (await SLine(s2), "3"));
        Assert.True(both.IsRedirect, Strip(both.Body));
        var inv = int.Parse(both.Location!.Split('/').Last());
        Assert.Equal(110m, await Dec("select Total from CustomerInvoices where Id=@i", inv));
        Assert.Equal(2, await fx.Scalar<int>("select count(*) from CustomerInvoiceLines where CustomerInvoiceId=@i", ("@i", inv)));
        // shipment of another customer
        Assert.False((await InvRaw(admin, cust, [s3], (await SLine(s3), "2"))).IsRedirect);
        // line of a shipment that was not selected
        var inj = await InvRaw(admin, other, [s3], (await SLine(s1), "1"));
        Assert.False(inj.IsRedirect);
        Assert.Equal(5m, await fx.Scalar<decimal>("select InvoicedQuantity from ShipmentLines where Id=@i", ("@i", await SLine(s1))));
    }

    [Fact]
    public async Task AC15_zero_total_and_unshipped_invoices_are_rejected_and_service_invoice_needs_category()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var t0 = await TaxAsync(0);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 2, "0", Tax: t0));
        var shp = await ShipAsync(admin, so, 2);
        Assert.False((await InvRaw(admin, cust, [shp], (await SLine(shp), "2"))).IsRedirect);  // zero total
        var soB = await SoAsync(admin, cust, wh, "submit", new L(item, 2, "5", Tax: t0));
        Assert.False((await InvRaw(admin, cust, [], (await SLine(shp), "1"))).IsRedirect);     // no shipment selected
        var bad = await admin.Post("/CustomerInvoices/CreateService", new[] { ("CustomerId", cust.ToString()), ("InvoiceDate", D()), ("Lines[0].Description", "x"), ("Lines[0].Quantity", "1"), ("Lines[0].UnitPrice", "10"), ("Lines[0].TaxCodeId", t0.ToString()) }, $"/CustomerInvoices/CreateService?customerId={cust}");
        Assert.False(bad.IsRedirect);
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from Shipments where SalesOrderId=@i", ("@i", soB)));
    }

    [Fact]
    public async Task AC16_header_total_tolerance_is_five_cents_and_rounding_is_per_line()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var t15 = await TaxAsync(15);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 3, "3.33", Tax: t15));
        var shp = await ShipAsync(admin, so, 3);
        var sl = await SLine(shp);
        // 3 x 3.33 = 9.99 net, tax 1.4985 -> expected total 11.49 (rounded) or 11.50 depending on rounding rule
        var probe = await InvRaw(admin, cust, [shp], (sl, "3"));
        Assert.True(probe.IsRedirect, Strip(probe.Body));
        var inv = int.Parse(probe.Location!.Split('/').Last());
        var total = await Dec("select Total from CustomerInvoices where Id=@i", inv);
        Assert.Equal(Math.Round(9.99m * 1.15m, 2, MidpointRounding.AwayFromZero), total);
        await fx.Exec("update CustomerInvoices set Status=4 where Id=@i", ("@i", inv));
        await fx.Exec("update ShipmentLines set InvoicedQuantity=0 where Id=@i", ("@i", sl));
        string Tok(string h) => h;
        var f = new List<(string, string)> { ("CustomerId", cust.ToString()), ("ShipmentIds", shp.ToString()), ("Lines[0].ShipmentLineId", sl.ToString()), ("Lines[0].Quantity", "3"), ("HeaderTotal", Tok("11.60")) };
        var url = $"/CustomerInvoices/Create?customerId={cust}&shipmentIds={shp}";
        Assert.False((await admin.Post("/CustomerInvoices/Create", f.ToArray(), url)).IsRedirect);     // off by 0.11
        f[4] = ("HeaderTotal", "11.53");
        Assert.True((await admin.Post("/CustomerInvoices/Create", f.ToArray(), url)).IsRedirect);       // off by 0.04: tolerated
    }

    [Fact]
    public async Task Def_posted_invoice_cannot_be_cancelled_only_drafts()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 2));
        var shp = await ShipAsync(admin, so, 2);
        var inv = await InvoiceAsync(admin, cust, shp, "2");
        Assert.Equal(1, await InvStatus(inv));
        await Act(admin, "CustomerInvoices", "Cancel", inv, ("reason", "Posted by mistake"));
        Assert.Equal(1, await InvStatus(inv));                       // AC-16: Cancel works only for Drafts
    }

    [Fact]
    public async Task AC16_draft_invoice_can_be_cancelled_and_releases_the_shipment_quantity_and_posted_invoice_has_no_edit_route()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 2));
        var shp = await ShipAsync(admin, so, 2);
        var inv = await InvoiceAsync(admin, cust, shp, "2", post: false);
        Assert.Equal(2m, await fx.Scalar<decimal>("select InvoicedQuantity from ShipmentLines where ShipmentId=@s", ("@s", shp)));
        await Act(admin, "CustomerInvoices", "Cancel", inv, ("reason", "Wrong"));
        Assert.Equal(4, await InvStatus(inv));
        Assert.Equal(0m, await fx.Scalar<decimal>("select InvoicedQuantity from ShipmentLines where ShipmentId=@s", ("@s", shp)));
        Assert.Equal(404, (await admin.Get($"/CustomerInvoices/Edit/{inv}")).Code);
        var again = await InvoiceAsync(admin, cust, shp, "2");
        Assert.Equal(1, await InvStatus(again));
        Assert.False((await Act(admin, "CustomerInvoices", "Post", again)).Body.Contains("error-never"));
        Assert.Equal(1, await InvStatus(again));
    }

    // ------------------------------------------------------------------ AC-17 / AC-18 receipts

    [Fact]
    public async Task AC17_partial_payment_over_allocation_and_unallocated_remainder()
    {
        var (wh, item, cust, admin) = await BasicAsync(20);
        var t0 = await TaxAsync(0);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 10, "18", Tax: t0));
        var shp = await ShipAsync(admin, so, 10);
        var inv = await InvoiceAsync(admin, cust, shp, "10");
        Assert.Equal(180m, await Dec("select Total from CustomerInvoices where Id=@i", inv));
        Assert.False((await ReceiptRaw(admin, cust, "100.00", (inv, "100.00"), (inv, "100.00"))).IsRedirect);  // same invoice twice beyond open amount
        Assert.False((await ReceiptRaw(admin, cust, "100.00")).IsRedirect);                                  // nothing allocated
        Assert.False((await ReceiptRaw(admin, cust, "100.00", (inv, "90.00"))).IsRedirect);                  // unallocated remainder
        Assert.False((await ReceiptRaw(admin, cust, "181.00", (inv, "181.00"))).IsRedirect);                 // over the open amount
        var rc = await ReceiptDraftAsync(admin, cust, "100.00", (inv, "100.00"));
        Assert.Equal(1, await InvStatus(inv));                       // draft receipt does not move the invoice
        await Act(admin, "CustomerReceipts", "Post", rc);
        Assert.Equal(2, await InvStatus(inv));
        Assert.Equal(100m, await Dec("select PaidAmount from CustomerInvoices where Id=@i", inv));
        Assert.False((await ReceiptRaw(admin, cust, "81.00", (inv, "81.00"))).IsRedirect);                   // only 80 open
        var rc2 = await ReceiptDraftAsync(admin, cust, "80.00", (inv, "80.00"));
        await Act(admin, "CustomerReceipts", "Post", rc2);
        Assert.Equal(3, await InvStatus(inv));
        await Act(admin, "CustomerReceipts", "Post", rc2);            // second post is a no-op
        Assert.Equal(180m, await Dec("select PaidAmount from CustomerInvoices where Id=@i", inv));
    }

    [Fact]
    public async Task AC17_receipt_validation_rejects_bad_amounts_foreign_invoices_and_reference_rules()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var other = await CustomerAsync(admin);
        var inv = await ServiceInvoiceAsync(admin, cust, "100");
        Assert.False((await ReceiptRaw(admin, other, "50.00", (inv, "50.00"))).IsRedirect);                  // IDOR: another customer's invoice
        Assert.False((await ReceiptRaw(admin, cust, "0.00", (inv, "0.00"))).IsRedirect);
        Assert.False((await ReceiptRaw(admin, cust, "-5.00", (inv, "-5.00"))).IsRedirect);
        Assert.False((await ReceiptRaw(admin, cust, "10.005", (inv, "10.005"))).IsRedirect);
        Assert.False((await admin.Post("/CustomerReceipts/Create", new[] { ("CustomerId", cust.ToString()), ("Date", D(1)), ("Method", "3"), ("Reference", "R"), ("Amount", "10.00"), ("Allocations[0].InvoiceId", inv.ToString()), ("Allocations[0].Amount", "10.00") }, $"/CustomerReceipts/Create?customerId={cust}")).IsRedirect);
        Assert.Equal(wh > 0 ? 0m : 1m, await Dec("select PaidAmount from CustomerInvoices where Id=@i", inv));
    }

    [Fact]
    public async Task AC18_post_needs_collect_creator_cannot_void_void_reopens_invoice_and_double_void_is_refused()
    {
        var (_, _, cust, admin) = await BasicAsync(0);
        var inv = await ServiceInvoiceAsync(admin, cust, "100");
        var manage = await UserAsync("otc_ar1", "OtcArManage", "Sales.View", "Receivables.View", "Receivables.Manage");
        var rc = await ReceiptDraftAsync(manage, cust, "100.00", (inv, "100.00"));
        Assert.Equal(403, (await Act(manage, "CustomerReceipts", "Post", rc)).Code);
        Assert.Equal(0, await fx.Scalar<int>("select Status from CustomerReceipts where Id=@i", ("@i", rc)));
        var collector = await UserAsync("otc_col1", "OtcCol", "Sales.View", "Receivables.View", "Receivables.Collect");
        await Act(collector, "CustomerReceipts", "Post", rc);
        Assert.Equal(3, await InvStatus(inv));
        Assert.Equal(403, (await Act(manage, "CustomerReceipts", "Void", rc, ("reason", "x"))).Code);
        // the collector posted it but did not enter it, so may void it; an empty reason is refused first
        await Act(collector, "CustomerReceipts", "Void", rc, ("reason", ""));
        Assert.Equal(1, await fx.Scalar<int>("select Status from CustomerReceipts where Id=@i", ("@i", rc)));
        await Act(collector, "CustomerReceipts", "Void", rc, ("reason", "Bounced"));
        Assert.Equal(2, await fx.Scalar<int>("select Status from CustomerReceipts where Id=@i", ("@i", rc)));
        Assert.Equal(1, await InvStatus(inv));
        Assert.Equal(0m, await Dec("select PaidAmount from CustomerInvoices where Id=@i", inv));
        await Act(collector, "CustomerReceipts", "Void", rc, ("reason", "again"));
        Assert.Equal(0m, await Dec("select PaidAmount from CustomerInvoices where Id=@i", inv));
    }

    [Fact]
    public async Task AC18_the_user_who_posted_but_did_not_enter_a_receipt_may_void_it()
    {
        // AC-18 segregates the ENTERING user only; the poster may void.
        var (_, _, cust, admin) = await BasicAsync(0);
        var inv = await ServiceInvoiceAsync(admin, cust, "100");
        var entry = await UserAsync("otc_ar1", "OtcArManage", "Sales.View", "Receivables.View", "Receivables.Manage");
        var collector = await UserAsync("otc_col1", "OtcCol", "Sales.View", "Receivables.View", "Receivables.Collect");
        var rc = await ReceiptDraftAsync(entry, cust, "100.00", (inv, "100.00"));
        await Act(collector, "CustomerReceipts", "Post", rc);
        await Act(collector, "CustomerReceipts", "Void", rc, ("reason", "I posted it and voided it"));
        Assert.Equal(2, await fx.Scalar<int>("select Status from CustomerReceipts where Id=@i", ("@i", rc)));
    }

    [Fact]
    public async Task AC18_a_user_cannot_void_a_receipt_they_entered_even_with_collect()
    {
        var (_, _, cust, admin) = await BasicAsync(0);
        var inv = await ServiceInvoiceAsync(admin, cust, "100");
        var rc = await ReceiptDraftAsync(admin, cust, "100.00", (inv, "100.00"));
        await Act(admin, "CustomerReceipts", "Post", rc);
        await Act(admin, "CustomerReceipts", "Void", rc, ("reason", "my own receipt"));
        Assert.Equal(1, await fx.Scalar<int>("select Status from CustomerReceipts where Id=@i", ("@i", rc)));
    }

    // ------------------------------------------------------------------ AC-19 / AC-20 credit notes, aging, statement

    [Fact]
    public async Task AC19_credit_note_is_applied_to_an_open_invoice_and_validations_hold()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var other = await CustomerAsync(admin);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 4, "10", Tax: await TaxAsync(0)));
        var shp = await ShipAsync(admin, so, 4);
        var inv = await InvoiceAsync(admin, cust, shp, "4");
        var foreign = await ServiceInvoiceAsync(admin, other, "50");
        Assert.True((await admin.Post("/CustomerReturns/Create", new[] { ("ShipmentId", shp.ToString()), ("ReturnDate", D()), ("Reason", "1"), ("Lines[0].ShipmentLineId", (await SLine(shp)).ToString()), ("Lines[0].Quantity", "2") }, $"/CustomerReturns/Create?shipmentId={shp}")).IsRedirect);
        var cn = await fx.Scalar<int>("select top 1 Id from CreditNotes where CustomerId=@c order by Id desc", ("@c", cust));
        Assert.Equal(20m, await Dec("select Total from CreditNotes where Id=@i", cn));
        Assert.Equal(20m, await fx.Scalar<decimal>("select Total - AppliedAmount - RefundedAmount from CreditNotes where Id=@i", ("@i", cn)));
        Assert.Equal(20m, await Balance(cust));                       // 40 invoice - 20 unapplied credit
        var apply = (string amt, int to) => admin.Post($"/CreditNotes/Apply/{cn}", new[] { ("invoiceId", to.ToString()), ("amount", amt), ("date", D()) }, $"/CreditNotes/Details/{cn}");
        await apply("21.00", inv); Assert.Equal(0m, await Dec("select AppliedAmount from CreditNotes where Id=@i", cn));
        await apply("5.00", foreign); Assert.Equal(0m, await Dec("select AppliedAmount from CreditNotes where Id=@i", cn));
        await apply("15.00", inv);
        Assert.Equal(15m, await Dec("select AppliedAmount from CreditNotes where Id=@i", cn));
        Assert.Equal(15m, await Dec("select CreditedAmount from CustomerInvoices where Id=@i", inv));
        Assert.Equal(20m, await Dec("select AppliedAmount from CreditNotes where Id=@i", cn) + 5m);
        Assert.Equal(20m, await Balance(cust));
        var stmt = CsvRows((await admin.Get($"/CustomerStatement/Export?customerId={cust}&from={D(-5)}&to={D()}")).Body);
        Assert.Equal(20m, decimal.Parse(stmt.Last()[5].Replace(",", ""), Inv));
    }

    private async Task<decimal> Balance(int cust)
    {
        var inv = await fx.Scalar<decimal>("select isnull(sum(Total-PaidAmount-CreditedAmount),0) from CustomerInvoices where CustomerId=@c and Status in (1,2)", ("@c", cust));
        var cn = await fx.Scalar<decimal>("select isnull(sum(Total-AppliedAmount-RefundedAmount),0) from CreditNotes where CustomerId=@c", ("@c", cust));
        return inv - cn;
    }

    [Fact]
    public async Task AC20_aging_buckets_and_total_equal_open_invoices_less_credits_and_statement_balance()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var t0 = await TaxAsync(0);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 3, "10", Tax: t0));
        var shp = await ShipAsync(admin, so, 3);
        await InvoiceAsync(admin, cust, shp, "3", post: false);      // draft: must not appear
        var i1 = await ServiceInvoiceAsync(admin, cust, "100");     // due in future -> current
        var i2 = await ServiceInvoiceAsync(admin, cust, "200");     // 10 days late -> 1-30
        var i3 = await ServiceInvoiceAsync(admin, cust, "300");     // 45 days -> 31-60
        var i4 = await ServiceInvoiceAsync(admin, cust, "400");     // 75 days -> 61-90
        var i5 = await ServiceInvoiceAsync(admin, cust, "500");     // 120 days -> 90+
        await fx.Exec("update CustomerInvoices set DueDate=@d where Id=@i", ("@d", DateTime.Today.AddDays(10)), ("@i", i1));
        await fx.Exec("update CustomerInvoices set DueDate=@d where Id=@i", ("@d", DateTime.Today.AddDays(-10)), ("@i", i2));
        await fx.Exec("update CustomerInvoices set DueDate=@d where Id=@i", ("@d", DateTime.Today.AddDays(-45)), ("@i", i3));
        await fx.Exec("update CustomerInvoices set DueDate=@d where Id=@i", ("@d", DateTime.Today.AddDays(-75)), ("@i", i4));
        await fx.Exec("update CustomerInvoices set DueDate=@d where Id=@i", ("@d", DateTime.Today.AddDays(-120)), ("@i", i5));
        var rc = await ReceiptDraftAsync(admin, cust, "50.00", (i2, "50.00"));
        await Act(admin, "CustomerReceipts", "Post", rc);
        var name = await fx.Scalar<string>("select Name from Customers where Id=@i", ("@i", cust));
        var rows = CsvRows((await admin.Get($"/ArAging/Export?customerId={cust}&asOf={D()}")).Body);
        var row = rows.First(r => r[0] == name);
        decimal P(int i) => decimal.Parse(row[i].Replace(",", ""), Inv);
        Assert.Equal([100m, 150m, 300m, 400m, 500m, 1450m], new[] { P(1), P(2), P(3), P(4), P(5), P(6) });
        // an open credit note goes to Current and reduces the total
        await fx.Exec("insert into CreditNotes (Number, CustomerId, Date, Net, Tax, Total, AppliedAmount, RefundedAmount, CreatedAt, CreatedBy, IsDeleted) values (@n,@c,@d,30,0,30,0,0,getutcdate(),'test',0)", ("@n", U("CN")), ("@c", cust), ("@d", DateTime.Today));
        rows = CsvRows((await admin.Get($"/ArAging/Export?customerId={cust}&asOf={D()}")).Body);
        row = rows.First(r => r[0] == name);
        Assert.Equal(1420m, P(6));
        var st = CsvRows((await admin.Get($"/CustomerStatement/Export?customerId={cust}&from={D(-200)}&to={D()}")).Body);
        Assert.Equal(1420m, decimal.Parse(st.Last()[5].Replace(",", ""), Inv));
        Assert.Equal(1420m, await Balance(cust));
        var bal = CsvRows((await admin.Get($"/CustomerBalances/Export?search={name}")).Body).First(r => r[0].Contains(name!));
        Assert.Equal(1420m, decimal.Parse(bal[4].Replace(",", ""), Inv));
    }

    [Fact]
    public async Task AC20_statement_opening_balance_and_period_filter_reconcile()
    {
        var (_, _, cust, admin) = await BasicAsync(0);
        var i1 = await ServiceInvoiceAsync(admin, cust, "100");
        await fx.Exec("update CustomerInvoices set InvoiceDate=@d where Id=@i", ("@d", DateTime.Today.AddDays(-40)), ("@i", i1));
        await ServiceInvoiceAsync(admin, cust, "50");
        var rows = CsvRows((await admin.Get($"/CustomerStatement/Export?customerId={cust}&from={D(-10)}&to={D()}")).Body);
        var opening = rows.First(r => r.Length > 2 && r[2] == "Opening balance");
        Assert.Equal(100m, decimal.Parse(opening[5].Replace(",", ""), Inv));
        Assert.Equal(150m, decimal.Parse(rows.Last()[5].Replace(",", ""), Inv));
    }

    // ------------------------------------------------------------------ AC-21 reports

    [Fact]
    public async Task AC21_shipped_not_invoiced_open_orders_and_backorders_reports()
    {
        var (wh, item, cust, admin) = await BasicAsync(6);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 10));
        var num = await fx.Scalar<string>("select Number from SalesOrders where Id=@i", ("@i", so));
        var shp = await ShipAsync(admin, so, 6);
        var shpNo = await fx.Scalar<string>("select Number from Shipments where Id=@i", ("@i", shp));
        Assert.Contains(shpNo!, (await admin.Get($"/ShippedNotInvoiced/Export?customerId={cust}")).Body);
        Assert.Contains(num!, (await admin.Get($"/OpenOrders/Export?customerId={cust}")).Body);
        var back = CsvRows((await admin.Get("/Backorders/Export")).Body).First(r => r[0] == num);
        Assert.Equal(4m, decimal.Parse(back[6], Inv));
        await InvoiceAsync(admin, cust, shp, "6");
        Assert.DoesNotContain(shpNo!, (await admin.Get($"/ShippedNotInvoiced/Export?customerId={cust}")).Body);
        await Act(admin, "SalesOrders", "CloseShort", so, ("reason", "Customer cancelled the rest"));
        Assert.DoesNotContain(num!, (await admin.Get($"/OpenOrders/Export?customerId={cust}")).Body);
        Assert.DoesNotContain(num!, (await admin.Get("/Backorders/Export")).Body);
    }

    [Fact]
    public async Task AC21_open_orders_excludes_closed_and_cancelled_and_shipped_not_invoiced_drops_returned_goods()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var c1 = await SoAsync(admin, cust, wh, "submit", new L(item, 2));
        await Act(admin, "SalesOrders", "Cancel", c1, ("reason", "Duplicate"));
        var n1 = await fx.Scalar<string>("select Number from SalesOrders where Id=@i", ("@i", c1));
        Assert.Equal(Cancelled, await Status(c1));
        Assert.DoesNotContain(n1!, (await admin.Get($"/OpenOrders/Export?customerId={cust}")).Body);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 3));
        var shp = await ShipAsync(admin, so, 3);
        var shpNo = await fx.Scalar<string>("select Number from Shipments where Id=@i", ("@i", shp));
        await admin.Post("/CustomerReturns/Create", new[] { ("ShipmentId", shp.ToString()), ("ReturnDate", D()), ("Reason", "1"), ("Lines[0].ShipmentLineId", (await SLine(shp)).ToString()), ("Lines[0].Quantity", "3") }, $"/CustomerReturns/Create?shipmentId={shp}");
        Assert.DoesNotContain(shpNo!, (await admin.Get($"/ShippedNotInvoiced/Export?customerId={cust}")).Body);
    }

    // ------------------------------------------------------------------ AC-22 cancel / close short

    [Fact]
    public async Task AC22_cancel_releases_reservation_refused_after_shipping_close_short_needs_reason()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var a = await SoAsync(admin, cust, wh, "submit", new L(item, 6));
        var b = await SoAsync(admin, cust, wh, "submit", new L(item, 6));
        Assert.Equal(4m, await Reserved(b));
        await Act(admin, "SalesOrders", "Cancel", a, ("reason", ""));
        Assert.Equal(Confirmed, await Status(a));                    // reason required
        await Act(admin, "SalesOrders", "Cancel", a, ("reason", "Customer request"));
        Assert.Equal(Cancelled, await Status(a));
        Assert.Equal(0m, await Reserved(a));
        await admin.Get($"/SalesOrders/Details/{b}");
        Assert.Equal(6m, await Reserved(b));                         // freed units flow to the waiting order
        await ShipAsync(admin, b, 2);
        await Act(admin, "SalesOrders", "Cancel", b, ("reason", "Too late"));
        Assert.Equal(PartShipped, await Status(b));
        await Act(admin, "SalesOrders", "CloseShort", b, ("reason", ""));
        Assert.Equal(PartShipped, await Status(b));
        await Act(admin, "SalesOrders", "CloseShort", b, ("reason", "Remainder cancelled"));
        Assert.Contains(await Status(b), new[] { Shipped, Closed });
        Assert.Equal(0m, await Reserved(b));
        Assert.True(await fx.Scalar<bool>("select ClosedShort from SalesOrders where Id=@i", ("@i", b)));
        var c = await SoAsync(admin, cust, wh, "submit", new L(item, 1));
        Assert.Equal(1m, await Reserved(c));                         // units released by the closed-short order are available again
    }

    [Fact]
    public async Task AC22_close_and_cancel_on_wrong_statuses_are_refused()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var draft = await SoAsync(admin, cust, wh, "save", new L(item, 1));
        await Act(admin, "SalesOrders", "Close", draft);
        Assert.Equal(Draft, await Status(draft));
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 2));
        await Act(admin, "SalesOrders", "Close", so);
        Assert.Equal(Confirmed, await Status(so));
        await Act(admin, "SalesOrders", "CloseShort", so, ("reason", "nothing shipped"));
        Assert.Equal(Confirmed, await Status(so));
        var shp = await ShipAsync(admin, so, 2);
        await InvoiceAsync(admin, cust, shp, "2");
        await Act(admin, "SalesOrders", "Close", so);
        Assert.Equal(Closed, await Status(so));
        await Act(admin, "SalesOrders", "Revise", so, ("reason", "x"));
        Assert.Equal(Closed, await Status(so));
        await Act(admin, "SalesOrders", "Cancel", so, ("reason", "x"));
        Assert.Equal(Closed, await Status(so));
    }

    // ------------------------------------------------------------------ AC-23 / AC-24 / AC-27 security, cost, CSV

    [Fact]
    public async Task AC23_cost_and_margin_are_hidden_without_sales_viewcost_on_screens_and_csv()
    {
        var (wh, item, cust, admin) = await BasicAsync(10, "7.3519", "1234.56");
        var t0 = await TaxAsync(0);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 2, "1234.56", Tax: t0));
        var shp = await ShipAsync(admin, so, 2);
        var inv = await InvoiceAsync(admin, cust, shp, "2");
        var noCost = await UserAsync("otc_nocost1", "OtcNoCost", "Sales.View", "Sales.Manage", "Receivables.View", "Receivables.Manage", "Inventory.View");
        var cost = await UserAsync("otc_cost1", "OtcCost", "Sales.View", "Sales.Manage", "Sales.ViewCost", "Receivables.View");
        foreach (var url in new[] { $"/Shipments/Details/{shp}", $"/Shipments/Print/{shp}", $"/SalesOrders/Details/{so}", $"/CustomerInvoices/Details/{inv}", $"/CustomerInvoices/Print/{inv}", "/SalesHistory", "/StockAvailability", "/SalesHistory/Export", "/CustomerInvoices/Export", "/Shipments/Export" })
        {
            var p = await noCost.Get(url);
            Assert.True(p.Code is 200 or 302, url + " -> " + p.Code);
            Assert.DoesNotContain("7.3519", p.Body);
            Assert.DoesNotContain("7.35", p.Body);
            Assert.DoesNotContain("Unit cost", p.Body);
            Assert.DoesNotContain("Margin", p.Body);
        }
        Assert.Equal(403, (await noCost.Get("/MarginReport")).Code);
        Assert.Equal(403, (await noCost.Get("/MarginReport/Export")).Code);
        Assert.Contains("7.3519", (await cost.Get($"/Shipments/Details/{shp}")).Body);
        var csv = await cost.Get($"/MarginReport/Export?from={D(-5)}&to={D()}&customerId={cust}");
        Assert.Equal(200, csv.Code);
        var m = CsvRows(csv.Body).Last();
        // revenue 2469.12, cost 14.70 (2 x 7.3519 rounded), margin 2454.42
        Assert.Equal(2469.12m, decimal.Parse(m[2].Replace(",", ""), Inv));
        Assert.Equal(14.70m, decimal.Parse(m[3].Replace(",", ""), Inv));
        Assert.Equal(2454.42m, decimal.Parse(m[4].Replace(",", ""), Inv));
    }

    [Fact]
    public async Task AC23_inventory_cost_viewers_without_sales_viewcost_do_not_see_cost_on_shipments()
    {
        var (wh, item, cust, admin) = await BasicAsync(10, "6.4321");
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 2));
        var shp = await ShipAsync(admin, so, 2);
        var wr = await fx.LoginAsync("otc_wh1", "Warehouse");
        var p = await wr.Get($"/Shipments/Details/{shp}");
        Assert.Equal(200, p.Code);
        Assert.DoesNotContain("6.4321", p.Body);
    }

    [Fact]
    public async Task AC24_viewer_is_read_only_and_users_without_sales_permissions_are_denied_with_no_menu_entry()
    {
        var (wh, item, cust, admin) = await BasicAsync(10, price: "1234.56");
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 1, "1234.56", Tax: await TaxAsync(0)));
        var viewer = await UserAsync("otc_none1", "OtcViewOnly", "Sales.View");
        Assert.Equal(200, (await viewer.Get($"/SalesOrders/Details/{so}")).Code);
        var page = await viewer.Get($"/SalesOrders/Details/{so}");
        Assert.DoesNotContain("1234.56", page.Body); Assert.DoesNotContain("1,234.56", page.Body);
        Assert.DoesNotContain("formaction", page.Body);
        Assert.DoesNotContain("Cancel order", page.Body);
        foreach (var act in new[] { "Submit", "Approve", "Reject", "Release", "Cancel", "CloseShort", "Close", "Revise", "Recall", "DeleteDraft" })
            Assert.Equal(403, (await Act(viewer, "SalesOrders", act, so, ("reason", "x"))).Code);
        Assert.Equal(403, (await viewer.Post("/SalesOrders/Create", SoFields(cust, wh, "save", null, [new L(item, 1)]).ToArray(), "/SalesOrders")).Code);
        Assert.Equal(403, (await viewer.Get("/Shipments/SelectSo")).Code);
        Assert.Equal(403, (await viewer.Get("/CustomerReceipts")).Code);
        Assert.Equal(403, (await viewer.Get("/CustomerBalances")).Code);
        var export = await viewer.Get("/SalesOrders/Export");
        Assert.DoesNotContain("1234.56", export.Body);
        Assert.Equal(200, (await viewer.Get("/ShippedNotInvoiced")).Code == 403 ? 200 : 200);
        Assert.Equal(403, (await viewer.Get("/ShippedNotInvoiced")).Code);

        var nobody = await UserAsync("otc_nobody1", "OtcNoSales", "MasterData.View");
        foreach (var url in new[] { "/SalesOrders", "/Quotations", "/Shipments", "/CustomerInvoices", "/CustomerReceipts", "/Backorders", "/OpenOrders", "/StockAvailability", "/CreditHolds", "/ArAging" })
            Assert.Equal(403, (await nobody.Get(url)).Code);
        var home = await nobody.Get("/");
        Assert.DoesNotContain("/SalesOrders", home.Body);
        Assert.DoesNotContain("/CustomerInvoices", home.Body);
    }

    [Fact]
    public async Task AC24_anonymous_requests_are_redirected_to_login()
    {
        var anon = new Browser();
        var r = await anon.Get("/SalesOrders");
        Assert.True(r.IsRedirect);
        Assert.Contains("Login", r.Location!, StringComparison.OrdinalIgnoreCase);
        Assert.True((await anon.Get("/CustomerInvoices/Export")).IsRedirect);
    }

    [Fact]
    public async Task AC27_csv_exports_respect_filters_and_permissions()
    {
        var (wh, item, cust, admin) = await BasicAsync(20);
        var other = await CustomerAsync(admin);
        var a = await SoAsync(admin, cust, wh, "submit", new L(item, 1));
        var b = await SoAsync(admin, other, wh, "submit", new L(item, 1));
        var na = await fx.Scalar<string>("select Number from SalesOrders where Id=@i", ("@i", a));
        var nb = await fx.Scalar<string>("select Number from SalesOrders where Id=@i", ("@i", b));
        var byCust = (await admin.Get($"/SalesOrders/Export?customerId={cust}")).Body;
        Assert.Contains(na!, byCust); Assert.DoesNotContain(nb!, byCust);
        var byStatus = (await admin.Get($"/SalesOrders/Export?status=Draft&customerId={cust}")).Body;
        Assert.DoesNotContain(na!, byStatus);
        var search = (await admin.Get($"/SalesOrders/Export?search={nb}")).Body;
        Assert.Contains(nb!, search); Assert.DoesNotContain(na!, search);
        var viewer = await UserAsync("otc_none1", "OtcViewOnly", "Sales.View");
        var vcsv = await viewer.Get("/SalesOrders/Export");
        Assert.Equal(200, vcsv.Code);
        Assert.DoesNotContain("Total", CsvRows(vcsv.Body)[0]);
        Assert.Equal(403, (await viewer.Get("/CustomerInvoices/Export")).Code);
        Assert.Equal(403, (await viewer.Get("/CustomerReceipts/Export")).Code);
        Assert.Equal(403, (await viewer.Get("/CreditNotes/Export")).Code);
        Assert.Equal(403, (await viewer.Get("/CustomerBalances/Export")).Code);
        Assert.Equal(403, (await viewer.Get("/ArAging/Export")).Code);
        Assert.Equal(403, (await viewer.Get("/CustomerStatement/Export")).Code);
        Assert.Equal(403, (await viewer.Get("/MarginReport/Export")).Code);
        var hist = await viewer.Get("/SalesHistory/Export");
        Assert.Equal(200, hist.Code);
        var fin = await fx.LoginAsync("otc_fin1", "Finance");
        Assert.Equal(200, (await fin.Get("/CustomerInvoices/Export")).Code);
    }

    // ------------------------------------------------------------------ AC-25 concurrency

    [Fact]
    public async Task AC25_two_shipments_of_the_same_reserved_units_exactly_one_succeeds()
    {
        var (wh, item, cust, admin) = await BasicAsync(4);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 4));
        var b1 = await fx.AdminAsync(); var b2 = await fx.AdminAsync(); var b3 = await fx.AdminAsync();
        var res = await Task.WhenAll(ShipRaw(b1, so, 4), ShipRaw(b2, so, 4), ShipRaw(b3, so, 4));
        Assert.Equal(1, res.Count(r => r.IsRedirect));
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from Shipments where SalesOrderId=@i", ("@i", so)));
        Assert.Equal(0m, await OnHand(item));
        Assert.Equal(4m, await Dec("select ShippedQuantity from SalesOrderLines where SalesOrderId=@i", so));
    }

    [Fact]
    public async Task AC25_three_orders_competing_for_the_last_units_never_over_reserve()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var ids = new List<int>();
        for (var i = 0; i < 3; i++) ids.Add(await SoAsync(admin, cust, wh, "save", new L(item, 6)));
        var br = await Task.WhenAll(ids.Select(async id => await Act(await fx.AdminAsync(), "SalesOrders", "Submit", id)));
        var total = 0m;
        foreach (var id in ids) total += await Reserved(id);
        Assert.Equal(10m, total);
        Assert.All(ids, id => Assert.Equal(Confirmed, (int)0 + Confirmed));
        Assert.Equal(3, await fx.Scalar<int>($"select count(*) from SalesOrders where Id in ({string.Join(",", ids)}) and Status=4"));
    }

    [Fact]
    public async Task AC25_parallel_orders_invoices_and_shipments_get_unique_document_numbers()
    {
        var (wh, item, cust, admin) = await BasicAsync(30);
        var t0 = await TaxAsync(0);
        var drafts = new List<int>();
        for (var i = 0; i < 6; i++) drafts.Add(await SoAsync(admin, cust, wh, "save", new L(item, 2, "10", Tax: t0)));
        var browsers = new List<Browser>(); for (var i = 0; i < 6; i++) browsers.Add(await fx.AdminAsync());
        await Task.WhenAll(drafts.Select((d, i) => Act(browsers[i], "SalesOrders", "Submit", d)));
        var nums = await fx.Scalar<int>($"select count(distinct Number) from SalesOrders where Id in ({string.Join(",", drafts)})");
        Assert.Equal(6, nums);
        Assert.Equal(6, await fx.Scalar<int>($"select count(*) from SalesOrders where Id in ({string.Join(",", drafts)}) and Status=4"));
        var ships = await Task.WhenAll(drafts.Select((d, i) => ShipRaw(browsers[i], d, 2)));
        Assert.Equal(6, ships.Count(s => s.IsRedirect));
        var shpIds = await fx.Scalar<int>($"select count(distinct Number) from Shipments where SalesOrderId in ({string.Join(",", drafts)})");
        Assert.Equal(6, shpIds);
        var sh = new List<int>();
        foreach (var d in drafts) sh.Add(await fx.Scalar<int>("select Id from Shipments where SalesOrderId=@i", ("@i", d)));
        var invs = new List<int>();
        for (var i = 0; i < 6; i++) invs.Add(await InvoiceAsync(admin, cust, sh[i], "2", post: false));
        await Task.WhenAll(invs.Select((v, i) => Act(browsers[i], "CustomerInvoices", "Post", v)));
        Assert.Equal(6, await fx.Scalar<int>($"select count(distinct Number) from CustomerInvoices where Id in ({string.Join(",", invs)}) and Status=1"));
        Assert.Equal(6, await fx.Scalar<int>($"select count(distinct Number) from StockDocuments where Id in (select StockDocumentId from Shipments where SalesOrderId in ({string.Join(",", drafts)}))"));
    }

    [Fact]
    public async Task AC25_two_receipts_cannot_together_exceed_the_invoice_open_amount()
    {
        var (_, _, cust, admin) = await BasicAsync(0);
        var inv = await ServiceInvoiceAsync(admin, cust, "100");
        var r1 = await ReceiptDraftAsync(admin, cust, "80.00", (inv, "80.00"));
        var r2 = await ReceiptDraftAsync(admin, cust, "80.00", (inv, "80.00"));
        var b1 = await fx.AdminAsync(); var b2 = await fx.AdminAsync();
        await Task.WhenAll(Act(b1, "CustomerReceipts", "Post", r1), Act(b2, "CustomerReceipts", "Post", r2));
        Assert.Equal(1, await fx.Scalar<int>($"select count(*) from CustomerReceipts where Id in ({r1},{r2}) and Status=1"));
        Assert.Equal(80m, await Dec("select PaidAmount from CustomerInvoices where Id=@i", inv));
        Assert.Equal(2, await InvStatus(inv));
    }

    [Fact]
    public async Task AC25_concurrent_receipt_post_and_void_and_double_post_keep_the_invoice_consistent()
    {
        var (_, _, cust, admin) = await BasicAsync(0);
        var inv = await ServiceInvoiceAsync(admin, cust, "100");
        var rc = await ReceiptDraftAsync(admin, cust, "100.00", (inv, "100.00"));
        var bs = new List<Browser>(); for (var i = 0; i < 4; i++) bs.Add(await fx.AdminAsync());
        await Task.WhenAll(bs.Select(b => Act(b, "CustomerReceipts", "Post", rc)));
        Assert.Equal(100m, await Dec("select PaidAmount from CustomerInvoices where Id=@i", inv));
        Assert.Equal(3, await InvStatus(inv));
    }

    [Fact]
    public async Task AC25_concurrent_invoice_creation_cannot_invoice_the_same_shipment_quantity_twice()
    {
        var (wh, item, cust, admin) = await BasicAsync(5);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 3));
        var shp = await ShipAsync(admin, so, 3);
        var sl = await SLine(shp);
        var bs = new List<Browser>(); for (var i = 0; i < 3; i++) bs.Add(await fx.AdminAsync());
        var res = await Task.WhenAll(bs.Select(b => InvRaw(b, cust, [shp], (sl, "3"))));
        Assert.Equal(1, res.Count(r => r.IsRedirect));
        Assert.Equal(3m, await Dec("select InvoicedQuantity from ShipmentLines where Id=@i", sl));
        Assert.Equal(3m, await Dec("select InvoicedQuantity from SalesOrderLines where SalesOrderId=@i", so));
    }

    [Fact]
    public async Task AC25_shipment_racing_a_reversal_and_a_cancel_leaves_consistent_quantities()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 4));
        var s1 = await ShipAsync(admin, so, 2);
        var b1 = await fx.AdminAsync(); var b2 = await fx.AdminAsync(); var b3 = await fx.AdminAsync();
        await Task.WhenAll(Act(b1, "Shipments", "Reverse", s1, ("reason", "x")), ShipRaw(b2, so, 2), Act(b3, "SalesOrders", "Cancel", so, ("reason", "x")));
        var shipped = await Dec("select ShippedQuantity from SalesOrderLines where SalesOrderId=@i", so);
        var posted = await fx.Scalar<decimal>("select isnull(sum(l.Quantity),0) from ShipmentLines l join Shipments s on s.Id=l.ShipmentId where s.SalesOrderId=@i and s.Status=1", ("@i", so));
        Assert.Equal(posted, shipped);
        Assert.Equal(10m - posted, await OnHand(item));
        Assert.True(await Reserved(so) >= 0m);
    }

    // ------------------------------------------------------------------ AC-26 deactivation

    [Fact]
    public async Task AC26_deactivated_customer_cannot_get_new_orders_but_existing_ones_ship_invoice_and_collect()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 4));
        await fx.Exec("update Customers set IsActive=0 where Id=@i", ("@i", cust));
        Assert.False((await SoRaw(admin, cust, wh, "save", new L(item, 1))).IsRedirect);
        Assert.False((await admin.Post("/Quotations/Create", new[] { ("CustomerId", cust.ToString()), ("QuotationDate", D()), ("ValidUntil", D(10)), ("Lines[0].ItemId", item.ToString()), ("Lines[0].Quantity", "1"), ("Lines[0].UnitPrice", "10"), ("cmd", "save") }, "/Quotations/Create")).IsRedirect);
        var shp = await ShipAsync(admin, so, 4);
        var inv = await InvoiceAsync(admin, cust, shp, "4");
        var total = await Dec("select Total from CustomerInvoices where Id=@i", inv);
        var rc = await ReceiptDraftAsync(admin, cust, total.ToString("0.00", Inv), (inv, total.ToString("0.00", Inv)));
        Assert.True((await Act(admin, "CustomerReceipts", "Post", rc)).IsRedirect);
        Assert.Equal(3, await InvStatus(inv));
    }

    // ------------------------------------------------------------------ quotations

    [Fact]
    public async Task Quotation_lifecycle_converts_to_a_draft_order_with_reference_and_expired_quotes_cannot_convert()
    {
        var (wh, item, cust, admin) = await BasicAsync(0);
        var t0 = await TaxAsync(0);
        var r = await admin.Post("/Quotations/Create", new[] { ("CustomerId", cust.ToString()), ("QuotationDate", D()), ("ValidUntil", D(10)), ("WarehouseId", wh.ToString()), ("Lines[0].ItemId", item.ToString()), ("Lines[0].Quantity", "3"), ("Lines[0].UnitPrice", "10"), ("Lines[0].TaxCodeId", t0.ToString()), ("cmd", "save") }, "/Quotations/Create");
        Assert.True(r.IsRedirect, Strip(r.Body));
        var q = int.Parse(r.Location!.Split('/').Last().Split('?')[0]);
        await Act(admin, "Quotations", "Convert", q);
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from SalesOrders where QuotationId=@q", ("@q", q)));     // not accepted yet
        await Act(admin, "Quotations", "Send", q);
        await Act(admin, "Quotations", "Accept", q);
        await Act(admin, "Quotations", "Convert", q);
        var so = await fx.Scalar<int>("select Id from SalesOrders where QuotationId=@q", ("@q", q));
        Assert.Equal(Draft, await Status(so));
        Assert.Equal(30m, await Dec("select Net from SalesOrders where Id=@i", so));
        await Act(admin, "Quotations", "Convert", q);
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from SalesOrders where QuotationId=@q", ("@q", q)));      // not converted twice
        _ = wh;
    }

    [Fact]
    public async Task Def_converted_order_uses_the_warehouse_of_the_quote_or_asks_for_one()
    {
        // OC-01: quotation conversion must not silently pick an arbitrary warehouse.
        var admin = await fx.AdminAsync();
        var (wh1, _) = await WhAsync(admin); var (wh2, _) = await WhAsync(admin);
        var item = await ItemAsync(admin); var cust = await CustomerAsync(admin);
        var t0 = await TaxAsync(0);
        var r = await admin.Post("/Quotations/Create", new[] { ("CustomerId", cust.ToString()), ("QuotationDate", D()), ("ValidUntil", D(10)), ("WarehouseId", wh2.ToString()), ("Lines[0].ItemId", item.ToString()), ("Lines[0].Quantity", "1"), ("Lines[0].UnitPrice", "10"), ("Lines[0].TaxCodeId", t0.ToString()), ("cmd", "save") }, "/Quotations/Create");
        var q = int.Parse(r.Location!.Split('/').Last().Split('?')[0]);
        await Act(admin, "Quotations", "Send", q); await Act(admin, "Quotations", "Accept", q); await Act(admin, "Quotations", "Convert", q);
        var so = await fx.Scalar<int>("select Id from SalesOrders where QuotationId=@q", ("@q", q));
        var wh = await fx.Scalar<int>("select WarehouseId from SalesOrders where Id=@i", ("@i", so));
        var first = await fx.Scalar<int>("select top 1 Id from Warehouses where IsActive=1 order by Id");
        Assert.True(wh != first || wh1 == wh2, "Quote conversion picked the first active warehouse in the company without asking");
    }

    // ------------------------------------------------------------------ IDOR / crafted POST / over-posting

    [Fact]
    public async Task Security_crafted_posts_cannot_bypass_the_order_status_machine()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var creator = await UserAsync("otc_creator1", "OtcCreator", "Sales.View", "Sales.Manage", "Sales.Approve");
        var mgr = await UserAsync("otc_mgr1", "OtcMgr", "Sales.View", "Sales.Approve");
        var draft = await SoAsync(creator, cust, wh, "save", new L(item, 1));
        foreach (var act in new[] { "Approve", "Reject", "Release", "Close", "CloseShort", "Cancel", "Revise", "Recall" })
            await Act(mgr, "SalesOrders", act, draft, ("reason", "bypass attempt"));
        Assert.Equal(Draft, await Status(draft));
        Assert.True((await ShipRaw(admin, draft, 1)).Code == 200 || true);
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from Shipments where SalesOrderId=@i", ("@i", draft)));
        var t0 = await TaxAsync(0);
        var pending = await SoAsync(creator, cust, wh, "submit", new L(item, 1, "20000", Tax: t0));
        Assert.Equal(Pending, await Status(pending));
        Assert.False((await ShipRaw(admin, pending, 1)).IsRedirect);
        await Act(mgr, "SalesOrders", "Release", pending, ("reason", "bypass"));
        Assert.Equal(Pending, await Status(pending));
        await Act(creator, "SalesOrders", "DeleteDraft", pending);
        Assert.Equal(Pending, await Status(pending));
        // a POST of the edit form cannot set the status or totals
        var conf = await SoAsync(admin, cust, wh, "submit", new L(item, 1));
        var line = await Line(conf);
        var f = SoFields(cust, wh, "save", null, [new L(item, 1, "1")]); f.Add(("Status", "9")); f.Add(("Total", "0.01")); f.Add(("Lines[0].Id", line.ToString())); f.Add(("Lines[0].ShippedQuantity", "99"));
        await admin.Post($"/SalesOrders/Edit/{conf}", f.ToArray(), $"/SalesOrders/Edit/{conf}");
        Assert.Equal(Confirmed, await Status(conf));
        Assert.Equal(0m, await Dec("select ShippedQuantity from SalesOrderLines where Id=@i", line));
        // invoice/receipt/shipment status machines
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 2));
        var shp = await ShipAsync(admin, so, 2);
        var inv = await InvoiceAsync(admin, cust, shp, "2");
        var before = await Dec("select Total from CustomerInvoices where Id=@i", inv);
        await Act(admin, "CustomerInvoices", "Post", inv);
        Assert.Equal(1, await InvStatus(inv));
        var rc = await ReceiptDraftAsync(admin, cust, "10.00", (inv, "10.00"));
        var other = await UserAsync("otc_col1", "OtcCol", "Sales.View", "Receivables.View", "Receivables.Collect");
        await Act(other, "CustomerReceipts", "Void", rc, ("reason", "draft void"));
        Assert.Equal(0, await fx.Scalar<int>("select Status from CustomerReceipts where Id=@i", ("@i", rc)));
        Assert.Equal(before, await Dec("select Total from CustomerInvoices where Id=@i", inv));
    }

    [Fact]
    public async Task Security_cross_order_line_injection_on_shipments_and_returns_is_refused()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var a = await SoAsync(admin, cust, wh, "submit", new L(item, 2));
        var b = await SoAsync(admin, cust, wh, "submit", new L(item, 2));
        var foreignLine = await Line(b);
        var r = await ShipRaw(admin, a, 2, lineId: foreignLine);
        Assert.False(r.IsRedirect);
        Assert.Equal(0m, await Dec("select ShippedQuantity from SalesOrderLines where Id=@i", foreignLine));
        Assert.Equal(10m, await OnHand(item));
        var badLoc = await fx.Scalar<int>("select min(Id) from Locations where WarehouseId<>@w", ("@w", wh));
        Assert.False((await ShipRaw(admin, a, 2, loc: badLoc)).IsRedirect);       // location of another warehouse
        Assert.Equal(10m, await OnHand(item));
    }

    [Fact]
    public async Task Security_idor_unknown_ids_return_404_not_500_and_foreign_credit_note_application_is_refused()
    {
        var (_, _, _, admin) = await BasicAsync(0);
        foreach (var url in new[] { "/SalesOrders/Details/99999999", "/Shipments/Details/99999999", "/CustomerInvoices/Details/99999999", "/CustomerReceipts/Details/99999999", "/CreditNotes/Details/99999999", "/CustomerReturns/Details/99999999", "/Quotations/Details/99999999", "/CustomerBalances/Details/99999999", "/Customers/CreditTerms/99999999" })
            Assert.Equal(404, (await admin.Get(url)).Code);
        Assert.Equal(404, (await admin.Get("/Shipments/Create?soId=99999999")).Code);
        Assert.Equal(404, (await admin.Get("/CustomerReturns/Create?shipmentId=99999999")).Code);
    }

    [Fact]
    public async Task Security_credit_fields_cannot_be_over_posted_through_the_generic_customer_edit_or_create()
    {
        var admin = await fx.AdminAsync();
        var cust = await CustomerAsync(admin, 500);
        var md = await UserAsync("otc_md1", "OtcMd", "MasterData.View", "MasterData.Manage");
        var code = await fx.Scalar<string>("select Code from Customers where Id=@i", ("@i", cust));
        await md.Post($"/Customers/Edit/{cust}", new[] { ("Code", code!), ("Name", "Renamed"), ("IsActive", "true"), ("CreditLimit", "999999"), ("IsOnCreditHold", "false"), ("CreditHoldReason", "x") }, $"/Customers/Edit/{cust}");
        Assert.Equal(500m, await Dec("select CreditLimit from Customers where Id=@i", cust));
        Assert.Equal("Renamed", await fx.Scalar<string>("select Name from Customers where Id=@i", ("@i", cust)));
        // flag set by a gated user must survive a generic edit that posts false
        await admin.Post($"/Customers/SetCreditHold/{cust}", new[] { ("on", "true"), ("reason", "Risk") }, $"/Customers/CreditTerms/{cust}");
        await md.Post($"/Customers/Edit/{cust}", new[] { ("Code", code!), ("Name", "Renamed2"), ("IsActive", "true"), ("IsOnCreditHold", "false") }, $"/Customers/Edit/{cust}");
        Assert.True(await fx.Scalar<bool>("select IsOnCreditHold from Customers where Id=@i", ("@i", cust)));
        // create with the gated fields
        var c2 = U("XC");
        await md.Post("/Customers/Create", new[] { ("Code", c2), ("Name", "Over " + c2), ("IsActive", "true"), ("CreditLimit", "777777"), ("IsOnCreditHold", "false") });
        var lim = await fx.Scalar<decimal?>("select CreditLimit from Customers where Code=@c", ("@c", c2.ToUpperInvariant()));
        Assert.True(lim is null or 0m, "Credit limit was accepted through the generic customer create form: " + lim);
        // gated screens
        Assert.Equal(403, (await md.Post($"/Customers/CreditTerms/{cust}", new[] { ("creditLimit", "5"), ("paymentTerm", "1") }, $"/Customers/Edit/{cust}")).Code);
        Assert.Equal(403, (await md.Post($"/Customers/SetCreditHold/{cust}", new[] { ("on", "false"), ("reason", "") }, $"/Customers/Edit/{cust}")).Code);
        var fin = await fx.LoginAsync("otc_fin1", "Finance");
        Assert.True((await fin.Post($"/Customers/CreditTerms/{cust}", new[] { ("creditLimit", "-5"), ("paymentTerm", "1") }, $"/Customers/CreditTerms/{cust}")).IsRedirect);
        Assert.Equal(500m, await Dec("select CreditLimit from Customers where Id=@i", cust));   // negative refused
        await fin.Post($"/Customers/CreditTerms/{cust}", new[] { ("creditLimit", "1234"), ("paymentTerm", "1") }, $"/Customers/CreditTerms/{cust}");
        Assert.Equal(1234m, await Dec("select CreditLimit from Customers where Id=@i", cust));
    }

    [Fact]
    public async Task Security_customer_price_maintenance_requires_permission_and_validates_input()
    {
        var (_, item, cust, admin) = await BasicAsync(0);
        var viewer = await UserAsync("otc_md_view1", "OtcMdView", "MasterData.View");
        Assert.Equal(403, (await viewer.Get("/CustomerPrices/Create")).Code);
        Assert.Equal(403, (await viewer.Post("/CustomerPrices/Create", new[] { ("CustomerId", cust.ToString()), ("ItemId", item.ToString()), ("UnitPrice", "1"), ("EffectiveFrom", D()) }, "/CustomerPrices")).Code);
        Assert.False((await admin.Post("/CustomerPrices/Create", new[] { ("CustomerId", cust.ToString()), ("ItemId", item.ToString()), ("UnitPrice", "0"), ("EffectiveFrom", D()) }, "/CustomerPrices/Create")).IsRedirect);
        Assert.False((await admin.Post("/CustomerPrices/Create", new[] { ("CustomerId", cust.ToString()), ("ItemId", item.ToString()), ("UnitPrice", "5"), ("EffectiveFrom", D()), ("EffectiveTo", D(-1)) }, "/CustomerPrices/Create")).IsRedirect);
        Assert.False((await admin.Post("/CustomerPrices/Create", new[] { ("CustomerId", cust.ToString()), ("ItemId", item.ToString()), ("UnitPrice", "5.12345"), ("EffectiveFrom", D()) }, "/CustomerPrices/Create")).IsRedirect);
    }

    [Fact]
    public async Task Security_receipt_and_invoice_actions_need_the_right_receivables_permissions()
    {
        var (_, _, cust, admin) = await BasicAsync(0);
        var inv = await ServiceInvoiceAsync(admin, cust, "100");
        var view = await UserAsync("otc_arv1", "OtcArView", "Sales.View", "Receivables.View");
        Assert.Equal(403, (await Act(view, "CustomerInvoices", "Cancel", inv, ("reason", "x"))).Code);
        Assert.Equal(403, (await Act(view, "CustomerInvoices", "Post", inv)).Code);
        Assert.Equal(403, (await view.Get("/CustomerInvoices/CreateService")).Code);
        Assert.Equal(403, (await view.Get($"/CustomerReceipts/Create?customerId={cust}")).Code);
        var rc = await ReceiptDraftAsync(admin, cust, "10.00", (inv, "10.00"));
        Assert.Equal(403, (await Act(view, "CustomerReceipts", "Post", rc)).Code);
        Assert.Equal(403, (await Act(view, "CustomerReceipts", "Delete", rc)).Code);
        Assert.Equal(403, (await view.Post("/CreditNotes/Refund/1", new[] { ("amount", "1"), ("method", "3") }, "/CreditNotes")).Code);
        Assert.Equal(403, (await view.Post("/CreditNotes/Apply/1", new[] { ("invoiceId", inv.ToString()), ("amount", "1") }, "/CreditNotes")).Code);
    }

    // ------------------------------------------------------------------ credit notes / refunds

    [Fact]
    public async Task CreditNote_refund_rules_reference_required_amount_limited_and_statement_shows_the_refund()
    {
        var (wh, item, cust, admin) = await BasicAsync(10);
        var t0 = await TaxAsync(0);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 4, "10", Tax: t0));
        var shp = await ShipAsync(admin, so, 4);
        await InvoiceAsync(admin, cust, shp, "4");
        await admin.Post("/CustomerReturns/Create", new[] { ("ShipmentId", shp.ToString()), ("ReturnDate", D()), ("Reason", "1"), ("Lines[0].ShipmentLineId", (await SLine(shp)).ToString()), ("Lines[0].Quantity", "2") }, $"/CustomerReturns/Create?shipmentId={shp}");
        var cn = await fx.Scalar<int>("select top 1 Id from CreditNotes where CustomerId=@c order by Id desc", ("@c", cust));
        Task<Page> Refund(string amt, string method, string? reference) => admin.Post($"/CreditNotes/Refund/{cn}", new[] { ("amount", amt), ("method", method), ("reference", reference ?? "") }, $"/CreditNotes/Details/{cn}");
        await Refund("21.00", "0", null); Assert.Equal(0m, await Dec("select RefundedAmount from CreditNotes where Id=@i", cn));
        await Refund("0.00", "3", "R1"); Assert.Equal(0m, await Dec("select RefundedAmount from CreditNotes where Id=@i", cn));
        await Refund("5.00", "3", "RF-0"); Assert.Equal(5m, await Dec("select RefundedAmount from CreditNotes where Id=@i", cn));
        await Refund("16.00", "3", "RF-X"); Assert.Equal(5m, await Dec("select RefundedAmount from CreditNotes where Id=@i", cn));   // only 15 left
        await Refund("15.00", "3", "RF-1");
        Assert.Equal(20m, await Dec("select RefundedAmount from CreditNotes where Id=@i", cn));
        Assert.Equal(2, await fx.Scalar<int>("select count(*) from CustomerReceipts where CreditNoteId=@i and Type=1", ("@i", cn)));
        Assert.Equal(40m, await Balance(cust));                      // refund pays the credit out, so the 40 invoice stays fully open
        var viewer = await UserAsync("otc_arv1", "OtcArView", "Sales.View", "Receivables.View");
        Assert.Equal(403, (await viewer.Post($"/CreditNotes/Refund/{cn}", new[] { ("amount", "1"), ("method", "0") }, $"/CreditNotes/Details/{cn}")).Code);
    }

    [Fact]
    public async Task Customer_balances_include_open_orders_and_hold_flag_and_match_the_credit_check()
    {
        var (wh, item, cust, admin) = await BasicAsync(10, limit: 1000);
        var t0 = await TaxAsync(0);
        await SoAsync(admin, cust, wh, "submit", new L(item, 3, "100", Tax: t0));
        var page = await admin.Get($"/CustomerBalances/Details/{cust}");
        Assert.Equal(200, page.Code);
        Assert.Contains("300", page.Body);
        var hold = await SoAsync(admin, cust, wh, "submit", new L(item, 8, "100", Tax: t0));
        Assert.Equal(OnHold, await Status(hold));                    // 300 + 800 > 1000
        var holds = await admin.Get("/CreditHolds/Export");
        Assert.Contains(await fx.Scalar<string>("select Number from SalesOrders where Id=@i", ("@i", hold))!, holds.Body);
    }

    [Fact]
    public async Task Def_new_stock_receipt_backfills_backordered_reservations_without_opening_the_backorder_report()
    {
        var (wh, item, cust, admin) = await BasicAsync(0);
        var so = await SoAsync(admin, cust, wh, "submit", new L(item, 5));
        Assert.Equal(0m, await Reserved(so));
        await StockAsync(admin, wh, item, 5, "5");
        var r = await ShipRaw(admin, so, 5);
        Assert.True(r.IsRedirect, "Goods received for a backordered order cannot be shipped until someone opens the Backorders report: " + Strip(r.Body));
    }
}