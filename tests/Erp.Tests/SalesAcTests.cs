namespace Erp.Tests;

/// <summary>Integration tests for the Order-to-Cash module (reservation, approval, credit, shipping, invoicing, receipts, security).</summary>
[Collection("server")]
public class SalesAcTests(ServerFixture fx)
{
    private static int _seq;
    private static string U(string prefix) => prefix + Interlocked.Increment(ref _seq) + Random.Shared.Next(100, 999);
    private static string D(int days = 0) => DateTime.Today.AddDays(days).ToString("yyyy-MM-dd");

    private const int Draft = 0, Pending = 1, OnHold = 3, Confirmed = 4, Shipped = 6;

    private async Task<(int Id, int Loc)> WhAsync(Browser admin)
    {
        var code = U("S");
        Assert.True((await admin.Post("/Warehouses/Create", ("Code", code), ("Name", "WH " + code), ("IsActive", "true"))).IsRedirect);
        var id = await fx.Scalar<int>("select Id from Warehouses where Code=@c", ("@c", code.ToUpperInvariant()));
        return (id, await fx.Scalar<int>("select Id from Locations where WarehouseId=@w and Code='MAIN'", ("@w", id)));
    }

    private async Task<int> ItemAsync(Browser admin)
    {
        var code = U("SI");
        var cat = await fx.Scalar<int>("select top 1 Id from ItemCategories order by Id");
        var r = await admin.Post("/Items/Create", ("Code", code), ("Name", "Item " + code), ("CategoryId", cat.ToString()), ("UnitOfMeasureId", "1"), ("IsActive", "true"),
            ("IsStockTracked", "true"), ("TrackingType", "None"), ("IsExpiryTracked", "false"), ("ReorderLevel", "0"), ("CostPrice", "0"), ("SalePrice", "10"));
        Assert.True(r.IsRedirect, r.Body);
        return await fx.Scalar<int>("select Id from Items where Code=@c", ("@c", code));
    }

    private async Task StockAsync(Browser admin, int wh, int item, int qty, string cost)
    {
        var r = await admin.Post("/Receipts/Create", ("PostingDate", D()), ("cmd", "post"), ("WarehouseId", wh.ToString()),
            ("Lines[0].ItemId", item.ToString()), ("Lines[0].Quantity", qty.ToString()), ("Lines[0].UnitCost", cost));
        Assert.True(r.IsRedirect, r.Body);
    }

    private async Task<int> CustomerAsync(Browser admin, decimal limit)
    {
        var code = U("SC");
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

    private static List<(string, string)> SoFields(int cust, int wh, string cmd, params (int Item, int Qty, string Price)[] lines)
    {
        var f = new List<(string, string)> { ("CustomerId", cust.ToString()), ("WarehouseId", wh.ToString()), ("OrderDate", D()), ("RequestedDate", D(7)), ("cmd", cmd) };
        for (var i = 0; i < lines.Length; i++)
        {
            f.Add(($"Lines[{i}].ItemId", lines[i].Item.ToString()));
            f.Add(($"Lines[{i}].Quantity", lines[i].Qty.ToString()));
            f.Add(($"Lines[{i}].UnitPrice", lines[i].Price));
        }
        return f;
    }

    private async Task<int> SoAsync(Browser b, int cust, int wh, string cmd, params (int Item, int Qty, string Price)[] lines)
    {
        var r = await b.Post("/SalesOrders/Create", SoFields(cust, wh, cmd, lines).ToArray(), "/SalesOrders/Create");
        Assert.True(r.IsRedirect, r.Body.Length > 3000 ? Regex(r.Body) : r.Body);
        return int.Parse(r.Location!.Split('/').Last().Split('?')[0]);
    }

    private static string Regex(string html)
    {
        var m = System.Text.RegularExpressions.Regex.Match(html, "alert-danger");
        var s = m.Success ? html.Substring(m.Index, Math.Min(800, html.Length - m.Index)) : html[..Math.Min(400, html.Length)];
        return System.Text.RegularExpressions.Regex.Replace(s, "<[^>]+>", " ");
    }

    private Task<int> Status(int so) => fx.Scalar<int>("select Status from SalesOrders where Id=@i", ("@i", so));
    private Task<decimal> Reserved(int so) => fx.Scalar<decimal>("select isnull(sum(ReservedQuantity),0) from SalesOrderLines where SalesOrderId=@i", ("@i", so));
    private Task<decimal> OnHand(int item) => fx.Scalar<decimal>("select isnull(sum(Quantity),0) from StockBalances where ItemId=@i", ("@i", item));

    private static Task<Page> Act(Browser b, string ctrl, string action, int id, params (string, string)[] extra) =>
        b.Post($"/{ctrl}/{action}/{id}", extra, $"/{ctrl}/Details/{id}");

    private async Task<int> ShipAsync(Browser b, int so, int qty)
    {
        var line = await fx.Scalar<int>("select top 1 Id from SalesOrderLines where SalesOrderId=@i order by Id", ("@i", so));
        var loc = await fx.Scalar<int>("select l.Id from Locations l join SalesOrders s on s.WarehouseId=l.WarehouseId where s.Id=@i and l.Code='MAIN'", ("@i", so));
        var r = await b.Post("/Shipments/Create", new[] { ("SalesOrderId", so.ToString()), ("ShipDate", D()), ("Lines[0].SalesOrderLineId", line.ToString()), ("Lines[0].Quantity", qty.ToString()), ("Lines[0].LocationId", loc.ToString()) }, $"/Shipments/Create?soId={so}");
        Assert.True(r.IsRedirect, Regex(r.Body));
        return int.Parse(r.Location!.Split('/').Last().Split('?')[0]);
    }

    [Fact]
    public async Task Reservation_reserves_up_to_available_and_backorders_the_rest()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin); var item = await ItemAsync(admin); var cust = await CustomerAsync(admin, 1_000_000);
        await StockAsync(admin, wh, item, 10, "5");
        var a = await SoAsync(admin, cust, wh, "submit", (item, 4, "10"));
        var b = await SoAsync(admin, cust, wh, "submit", (item, 8, "10"));
        Assert.Equal(Confirmed, await Status(a));
        Assert.Equal(4m, await Reserved(a));
        Assert.Equal(Confirmed, await Status(b));
        Assert.Equal(6m, await Reserved(b));
        var back = await admin.Get("/Backorders");
        Assert.Equal(200, back.Code);
    }

    [Fact]
    public async Task Concurrent_orders_cannot_over_reserve()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin); var item = await ItemAsync(admin); var cust = await CustomerAsync(admin, 1_000_000);
        await StockAsync(admin, wh, item, 10, "5");
        var a = await SoAsync(admin, cust, wh, "save", (item, 8, "10"));
        var b = await SoAsync(admin, cust, wh, "save", (item, 8, "10"));
        var b1 = await fx.AdminAsync(); var b2 = await fx.AdminAsync();
        await Task.WhenAll(Act(b1, "SalesOrders", "Submit", a), Act(b2, "SalesOrders", "Submit", b));
        Assert.True(await Reserved(a) + await Reserved(b) <= 10m);
        Assert.Equal(10m, await Reserved(a) + await Reserved(b));
    }

    [Fact]
    public async Task Shipment_issues_stock_at_moving_average_cost_and_can_be_reversed_and_over_shipment_is_refused()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin); var item = await ItemAsync(admin); var cust = await CustomerAsync(admin, 1_000_000);
        await StockAsync(admin, wh, item, 10, "5");
        var so = await SoAsync(admin, cust, wh, "submit", (item, 4, "12"));
        var line = await fx.Scalar<int>("select top 1 Id from SalesOrderLines where SalesOrderId=@i", ("@i", so));
        var loc = await fx.Scalar<int>("select l.Id from Locations l join SalesOrders s on s.WarehouseId=l.WarehouseId where s.Id=@i and l.Code='MAIN'", ("@i", so));
        var over = await admin.Post("/Shipments/Create", new[] { ("SalesOrderId", so.ToString()), ("ShipDate", D()), ("Lines[0].SalesOrderLineId", line.ToString()), ("Lines[0].Quantity", "5"), ("Lines[0].LocationId", loc.ToString()) }, $"/Shipments/Create?soId={so}");
        Assert.False(over.IsRedirect);
        Assert.Equal(10m, await OnHand(item));

        var shp = await ShipAsync(admin, so, 4);
        Assert.Equal(6m, await OnHand(item));
        Assert.Equal(5m, await fx.Scalar<decimal>("select UnitCost from ShipmentLines where ShipmentId=@s", ("@s", shp)));
        Assert.Equal(Shipped, await Status(so));
        Assert.NotNull(await fx.Scalar<string>("select sd.Number from Shipments s join StockDocuments sd on sd.Id=s.StockDocumentId where s.Id=@s", ("@s", shp)));

        var rev = await Act(admin, "Shipments", "Reverse", shp, ("reason", "wrong goods"));
        Assert.True(rev.IsRedirect);
        Assert.Equal(10m, await OnHand(item));
        Assert.Equal(Confirmed, await Status(so));
    }

    [Fact]
    public async Task Invoice_receipt_and_void_follow_segregation_of_duties()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin); var item = await ItemAsync(admin); var cust = await CustomerAsync(admin, 1_000_000);
        await StockAsync(admin, wh, item, 10, "5");
        var so = await SoAsync(admin, cust, wh, "submit", (item, 4, "12"));
        var shp = await ShipAsync(admin, so, 4);
        var sl = await fx.Scalar<int>("select top 1 Id from ShipmentLines where ShipmentId=@s", ("@s", shp));

        var inv = await admin.Post("/CustomerInvoices/Create", new[] { ("CustomerId", cust.ToString()), ("ShipmentIds", shp.ToString()), ("Lines[0].ShipmentLineId", sl.ToString()), ("Lines[0].Quantity", "4") }, $"/CustomerInvoices/Create?customerId={cust}&shipmentIds={shp}");
        Assert.True(inv.IsRedirect, Regex(inv.Body));
        var invId = int.Parse(inv.Location!.Split('/').Last());
        Assert.True((await Act(admin, "CustomerInvoices", "Post", invId)).IsRedirect);
        var total = await fx.Scalar<decimal>("select Total from CustomerInvoices where Id=@i", ("@i", invId));
        Assert.True(total >= 48m);
        Assert.StartsWith("INV", await fx.Scalar<string>("select Number from CustomerInvoices where Id=@i", ("@i", invId))!);

        // over-invoicing the same shipment line is refused
        var again = await admin.Post("/CustomerInvoices/Create", new[] { ("CustomerId", cust.ToString()), ("ShipmentIds", shp.ToString()), ("Lines[0].ShipmentLineId", sl.ToString()), ("Lines[0].Quantity", "1") }, $"/CustomerInvoices/Create?customerId={cust}&shipmentIds={shp}");
        Assert.False(again.IsRedirect);

        var rc = await admin.Post("/CustomerReceipts/Create", new[] { ("CustomerId", cust.ToString()), ("Date", D()), ("Method", "3"), ("Amount", total.ToString("0.00")), ("Allocations[0].InvoiceId", invId.ToString()), ("Allocations[0].Amount", total.ToString("0.00")) }, $"/CustomerReceipts/Create?customerId={cust}");
        Assert.True(rc.IsRedirect, Regex(rc.Body));
        var rcId = int.Parse(rc.Location!.Split('/').Last());
        Assert.True((await Act(admin, "CustomerReceipts", "Post", rcId)).IsRedirect);
        Assert.Equal(3, await fx.Scalar<int>("select Status from CustomerInvoices where Id=@i", ("@i", invId)));

        await Act(admin, "CustomerReceipts", "Void", rcId, ("reason", "bounced"));
        Assert.Equal(1, await fx.Scalar<int>("select Status from CustomerReceipts where Id=@i", ("@i", rcId)));

        var other = await UserAsync("sales_collect2", "SalesCollect", "Sales.View", "Receivables.View", "Receivables.Collect");
        await Act(other, "CustomerReceipts", "Void", rcId, ("reason", "bounced"));
        Assert.Equal(2, await fx.Scalar<int>("select Status from CustomerReceipts where Id=@i", ("@i", rcId)));
        Assert.Equal(1, await fx.Scalar<int>("select Status from CustomerInvoices where Id=@i", ("@i", invId)));
    }

    [Fact]
    public async Task Zero_total_service_invoice_is_rejected_and_positive_one_is_accepted()
    {
        var admin = await fx.AdminAsync();
        var cust = await CustomerAsync(admin, 1000);
        var cat = U("RC");
        Assert.True((await admin.Post("/RevenueCategories/Create", ("Code", cat), ("Name", "Cat " + cat), ("IsActive", "true"))).IsRedirect);
        var catId = await fx.Scalar<int>("select Id from RevenueCategories where Code=@c", ("@c", cat.ToUpperInvariant()));
        var tax = await fx.Scalar<int>("select top 1 Id from TaxCodes where IsActive=1 order by IsDefault desc, Id");
        (string, string)[] F(string price) => [("CustomerId", cust.ToString()), ("InvoiceDate", D()), ("Lines[0].RevenueCategoryId", catId.ToString()), ("Lines[0].Description", "Install"), ("Lines[0].Quantity", "1"), ("Lines[0].UnitPrice", price), ("Lines[0].TaxCodeId", tax.ToString())];
        Assert.False((await admin.Post("/CustomerInvoices/CreateService", F("0"), $"/CustomerInvoices/CreateService?customerId={cust}")).IsRedirect);
        Assert.True((await admin.Post("/CustomerInvoices/CreateService", F("100"), $"/CustomerInvoices/CreateService?customerId={cust}")).IsRedirect);
    }

    [Fact]
    public async Task Credit_hold_blocks_order_and_creator_cannot_release()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin); var item = await ItemAsync(admin); var cust = await CustomerAsync(admin, 0);
        await StockAsync(admin, wh, item, 5, "5");
        var so = await SoAsync(admin, cust, wh, "submit", (item, 1, "10"));
        Assert.Equal(OnHold, await Status(so));
        await Act(admin, "SalesOrders", "Release", so, ("reason", "ok"));
        Assert.Equal(OnHold, await Status(so));
        var approver = await UserAsync("sales_approver1", "SalesApprover", "Sales.View", "Sales.Approve", "MasterData.View");
        await Act(approver, "SalesOrders", "Release", so, ("reason", "Prepaid"));
        Assert.Equal(Confirmed, await Status(so));
    }

    [Fact]
    public async Task Large_orders_need_approval_and_the_creator_cannot_approve()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin); var item = await ItemAsync(admin); var cust = await CustomerAsync(admin, 1_000_000);
        await StockAsync(admin, wh, item, 5, "5");
        var so = await SoAsync(admin, cust, wh, "submit", (item, 3, "5000"));
        Assert.Equal(Pending, await Status(so));
        await Act(admin, "SalesOrders", "Approve", so);
        Assert.Equal(Pending, await Status(so));
        var approver = await UserAsync("sales_approver1", "SalesApprover", "Sales.View", "Sales.Approve", "MasterData.View");
        await Act(approver, "SalesOrders", "Approve", so);
        Assert.Equal(Confirmed, await Status(so));
    }

    [Fact]
    public async Task Customer_edit_does_not_expose_or_bind_gated_fields()
    {
        var admin = await fx.AdminAsync();
        var cust = await CustomerAsync(admin, 500);
        var md = await UserAsync("sales_mdmanage", "SalesMdManage", "MasterData.View", "MasterData.Manage");
        var page = await md.Get($"/Customers/Edit/{cust}");
        Assert.Equal(200, page.Code);
        Assert.False(page.Has("name=\"CreditLimit\""));
        Assert.False(page.Has("name=\"IsOnCreditHold\""));
        var code = await fx.Scalar<string>("select Code from Customers where Id=@i", ("@i", cust));
        await md.Post($"/Customers/Edit/{cust}", new[] { ("Code", code!), ("Name", "Renamed"), ("IsActive", "true"), ("CreditLimit", "999999"), ("IsOnCreditHold", "true") }, $"/Customers/Edit/{cust}");
        Assert.Equal(500m, await fx.Scalar<decimal>("select CreditLimit from Customers where Id=@i", ("@i", cust)));
        Assert.False(await fx.Scalar<bool>("select IsOnCreditHold from Customers where Id=@i", ("@i", cust)));
    }

    [Fact]
    public async Task Lines_of_another_order_are_rejected_on_edit()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin); var item = await ItemAsync(admin); var cust = await CustomerAsync(admin, 1_000_000);
        var a = await SoAsync(admin, cust, wh, "save", (item, 1, "10"));
        var b = await SoAsync(admin, cust, wh, "save", (item, 2, "10"));
        var foreign = await fx.Scalar<int>("select top 1 Id from SalesOrderLines where SalesOrderId=@i", ("@i", b));
        var f = SoFields(cust, wh, "save", (item, 1, "10"));
        f.Add(("Lines[0].Id", foreign.ToString()));
        var r = await admin.Post($"/SalesOrders/Edit/{a}", f.ToArray(), $"/SalesOrders/Edit/{a}");
        Assert.False(r.IsRedirect);
        Assert.Equal(2m, await fx.Scalar<decimal>("select Quantity from SalesOrderLines where Id=@i", ("@i", foreign)));
    }

    [Fact]
    public async Task Warehouse_is_locked_once_something_has_shipped()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin); var (wh2, _) = await WhAsync(admin);
        var item = await ItemAsync(admin); var cust = await CustomerAsync(admin, 1_000_000);
        await StockAsync(admin, wh, item, 10, "5");
        var so = await SoAsync(admin, cust, wh, "submit", (item, 4, "10"));
        await ShipAsync(admin, so, 2);
        await Act(admin, "SalesOrders", "Revise", so, ("reason", "change"));
        var line = await fx.Scalar<int>("select top 1 Id from SalesOrderLines where SalesOrderId=@i", ("@i", so));
        var f = SoFields(cust, wh2, "save", (item, 4, "10"));
        f.Add(("Lines[0].Id", line.ToString()));
        var r = await admin.Post($"/SalesOrders/Edit/{so}", f.ToArray(), $"/SalesOrders/Edit/{so}");
        Assert.False(r.IsRedirect);
        Assert.Equal(wh, await fx.Scalar<int>("select WarehouseId from SalesOrders where Id=@i", ("@i", so)));
    }

    [Fact]
    public async Task Return_creates_credit_note_that_can_be_applied_and_refunded()
    {
        var admin = await fx.AdminAsync();
        var (wh, _) = await WhAsync(admin); var item = await ItemAsync(admin); var cust = await CustomerAsync(admin, 1_000_000);
        await StockAsync(admin, wh, item, 10, "5");
        var so = await SoAsync(admin, cust, wh, "submit", (item, 4, "12"));
        var shp = await ShipAsync(admin, so, 4);
        var sl = await fx.Scalar<int>("select top 1 Id from ShipmentLines where ShipmentId=@s", ("@s", shp));
        var inv = await admin.Post("/CustomerInvoices/Create", new[] { ("CustomerId", cust.ToString()), ("ShipmentIds", shp.ToString()), ("Lines[0].ShipmentLineId", sl.ToString()), ("Lines[0].Quantity", "4") }, $"/CustomerInvoices/Create?customerId={cust}&shipmentIds={shp}");
        Assert.True(inv.IsRedirect, Regex(inv.Body));
        Assert.True((await Act(admin, "CustomerInvoices", "Post", int.Parse(inv.Location!.Split('/').Last()))).IsRedirect);
        var ret = await admin.Post("/CustomerReturns/Create", new[] { ("ShipmentId", shp.ToString()), ("ReturnDate", D()), ("Reason", "1"), ("Lines[0].ShipmentLineId", sl.ToString()), ("Lines[0].Quantity", "2") }, $"/CustomerReturns/Create?shipmentId={shp}");
        Assert.True(ret.IsRedirect, Regex(ret.Body));
        Assert.Equal(8m, await OnHand(item));
        var cn = await fx.Scalar<int>("select top 1 Id from CreditNotes where CustomerId=@c order by Id desc", ("@c", cust));
        Assert.True(await fx.Scalar<decimal>("select Total from CreditNotes where Id=@i", ("@i", cn)) > 0);
        var refund = await admin.Post($"/CreditNotes/Refund/{cn}", new[] { ("amount", "5.00"), ("method", "3") }, $"/CreditNotes/Details/{cn}");
        Assert.True(refund.IsRedirect);
        Assert.Equal(5m, await fx.Scalar<decimal>("select RefundedAmount from CreditNotes where Id=@i", ("@i", cn)));
    }

    [Fact]
    public async Task Server_side_permissions_and_cost_gating()
    {
        var viewer = await UserAsync("sales_viewer1", "SalesViewerOnly", "Sales.View");
        Assert.Equal(403, (await viewer.Get("/SalesOrders/Create")).Code);
        Assert.Equal(403, (await viewer.Get("/MarginReport")).Code);
        Assert.Equal(403, (await viewer.Get("/ArAging")).Code);
        Assert.Equal(403, (await viewer.Get("/CustomerInvoices")).Code);
        Assert.Equal(200, (await viewer.Get("/SalesOrders")).Code);
        var fin = await fx.LoginAsync("sales_fin1", "Finance");
        Assert.Equal(200, (await fin.Get("/MarginReport")).Code);
        Assert.Equal(200, (await fin.Get("/ArAging")).Code);
    }
}
