namespace Erp.Tests;

/// <summary>Purchase-to-Pay business rules and key acceptance criteria (permissions, approval, receiving, matching, payments, reports).</summary>
[Collection("server")]
public class PurchasingTests(ServerFixture fx)
{
    private static int _seq;
    private static string U(string prefix) => prefix + Interlocked.Increment(ref _seq) + Random.Shared.Next(100, 999);
    private static string D(int days = 0) => DateTime.Today.AddDays(days).ToString("yyyy-MM-dd");

    private async Task<int> SupplierAsync(Browser admin)
    {
        var code = U("S");
        var r = await admin.Post("/Suppliers/Create", ("Code", code), ("Name", "Sup " + code), ("IsActive", "true"), ("PaymentTermsDays", "30"));
        Assert.True(r.IsRedirect, r.Body);
        return await fx.Scalar<int>("select Id from Suppliers where Code=@c", ("@c", code));
    }

    private async Task<(int Id, int Main)> WarehouseAsync(Browser admin)
    {
        var code = U("W");
        var r = await admin.Post("/Warehouses/Create", ("Code", code), ("Name", "WH " + code), ("IsActive", "true"));
        Assert.True(r.IsRedirect, r.Body);
        var id = await fx.Scalar<int>("select Id from Warehouses where Code=@c", ("@c", code));
        return (id, await fx.Scalar<int>("select Id from Locations where WarehouseId=@w and Code='MAIN'", ("@w", id)));
    }

    private async Task<int> ItemAsync(Browser admin, string tracking = "None")
    {
        var code = U("I");
        var cat = await fx.Scalar<int>("select top 1 Id from ItemCategories order by Id");
        var r = await admin.Post("/Items/Create", ("Code", code), ("Name", "Item " + code), ("CategoryId", cat.ToString()), ("UnitOfMeasureId", "1"),
            ("IsActive", "true"), ("IsStockTracked", "true"), ("TrackingType", tracking), ("IsExpiryTracked", "false"),
            ("ReorderLevel", "0"), ("CostPrice", "0"), ("SalePrice", "0"));
        Assert.True(r.IsRedirect, r.Body);
        return await fx.Scalar<int>("select Id from Items where Code=@c", ("@c", code));
    }

    private Task<int> TaxAsync() => fx.Scalar<int>("select top 1 Id from TaxCodes where IsDefault=1 and IsDeleted=0");

    private async Task<Browser> UserAsync(string user, string role, params string[] perms)
    {
        if (await fx.Scalar<int>("select count(*) from AspNetRoles where Name=@n", ("@n", role)) == 0)
        {
            var r = await fx.CreateRole(await fx.AdminAsync(), role, perms);
            Assert.True(r.IsRedirect, r.Body);
        }
        return await fx.LoginAsync(user, role);
    }

    private Task<Browser> Approver() => UserAsync("pur_approver", "PurApprover", "Purchasing.View", "Purchasing.Manage", "Purchasing.Approve", "Inventory.View", "MasterData.View");
    private Task<Browser> Payer() => UserAsync("pur_payer", "PurPayer", "Payables.View", "Payables.Manage", "Payables.Pay", "Purchasing.View", "MasterData.View");

    private async Task<int> NewPoAsync(Browser creator, int supplier, int wh, int item, string qty, string price)
    {
        var tax = await TaxAsync();
        var r = await creator.Post("/PurchaseOrders/Create", ("SupplierId", supplier.ToString()), ("OrderDate", D()), ("RequiredDate", D(10)), ("WarehouseId", wh.ToString()), ("PaymentTerm", "30"),
            ("Lines[0].ItemId", item.ToString()), ("Lines[0].Quantity", qty), ("Lines[0].UnitPrice", price), ("Lines[0].DiscountPct", "0"), ("Lines[0].TaxCodeId", tax.ToString()), ("cmd", "save"));
        Assert.True(r.IsRedirect, r.Body);
        return int.Parse(r.Location!.Split('/').Last());
    }

    private async Task<Page> ActAsync(Browser b, string ctrl, int id, string action, string? reason = null)
    {
        var f = reason is null ? Array.Empty<(string, string)>() : [("reason", reason)];
        return await b.Post($"/{ctrl}/{action}/{id}", f, $"/{ctrl}/Details/{id}");
    }

    private Task<string> PoStatus(int id) => fx.Scalar<string>("select cast(Status as varchar(20)) from PurchaseOrders where Id=@i", ("@i", id))!;

    /// <summary>Creates, submits and approves (by another user) a PO; optionally marks it sent.</summary>
    private async Task<int> ApprovedPoAsync(Browser admin, int supplier, int wh, int item, string qty, string price)
    {
        var id = await NewPoAsync(admin, supplier, wh, item, qty, price);
        Assert.True((await ActAsync(admin, "PurchaseOrders", id, "Submit")).IsRedirect);
        var appr = await Approver();
        Assert.True((await ActAsync(appr, "PurchaseOrders", id, "Approve")).IsRedirect);
        Assert.Equal("2", await PoStatus(id));
        return id;
    }

    private async Task<int> ReceiveAsync(Browser admin, int po, string qty, string? lot = null, int? loc = null)
    {
        var line = await fx.Scalar<int>("select top 1 Id from PurchaseOrderLines where PurchaseOrderId=@p", ("@p", po));
        var f = new List<(string, string)> { ("PurchaseOrderId", po.ToString()), ("ReceiptDate", D()), ("DeliveryNote", "DN1"), ("Lines[0].PurchaseOrderLineId", line.ToString()), ("Lines[0].Quantity", qty) };
        if (lot is not null) f.Add(("Lines[0].LotNumber", lot));
        if (loc is not null) f.Add(("Lines[0].LocationId", loc.ToString()!));
        var r = await admin.Post("/GoodsReceipts/Create", f.ToArray(), $"/GoodsReceipts/Create?poId={po}");
        return r.IsRedirect ? int.Parse(r.Location!.Split('/').Last()) : throw new Xunit.Sdk.XunitException(r.Body);
    }

    private async Task<Page> TryReceiveAsync(Browser admin, int po, string qty)
    {
        var line = await fx.Scalar<int>("select top 1 Id from PurchaseOrderLines where PurchaseOrderId=@p", ("@p", po));
        return await admin.Post("/GoodsReceipts/Create", new[] { ("PurchaseOrderId", po.ToString()), ("ReceiptDate", D()), ("DeliveryNote", "DN1"), ("Lines[0].PurchaseOrderLineId", line.ToString()), ("Lines[0].Quantity", qty) }, $"/GoodsReceipts/Create?poId={po}");
    }

    private async Task<Page> InvoiceAsync(Browser b, int supplier, string number, string total, int grn, string qty, string price, string cmd = "submit")
    {
        var gl = await fx.Scalar<int>("select top 1 Id from GoodsReceiptLines where GoodsReceiptId=@g", ("@g", grn));
        return await b.Post("/SupplierInvoices/Create", new[] { ("SupplierId", supplier.ToString()), ("SupplierInvoiceNumber", number), ("InvoiceDate", D()), ("PaymentTerm", "30"), ("Total", total),
            ("Lines[0].GoodsReceiptLineId", gl.ToString()), ("Lines[0].Quantity", qty), ("Lines[0].UnitPrice", price), ("cmd", cmd) }, "/SupplierInvoices/Create");
    }

    private Task<string> InvStatus(int id) => fx.Scalar<string>("select cast(Status as varchar(20)) from SupplierInvoices where Id=@i", ("@i", id))!;
    private Task<int> InvId(string supplierInvoiceNo, int supplier) => fx.Scalar<int>("select Id from SupplierInvoices where SupplierInvoiceNumber=@n and SupplierId=@s", ("@n", supplierInvoiceNo), ("@s", supplier));

    [Fact]
    public async Task Pur01_Permissions_are_enforced_server_side()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin);
        var viewer = await UserAsync("pur_viewer", "PurViewer", "Purchasing.View", "MasterData.View");
        Assert.Equal(200, (await viewer.Get("/PurchaseOrders")).Code);
        Assert.Equal(200, (await viewer.Get("/Requisitions")).Code);
        Assert.Equal(403, (await viewer.Get("/PurchaseOrders/Create")).Code);
        Assert.Equal(403, (await viewer.Get("/Requisitions/Create")).Code);
        Assert.Equal(403, (await viewer.Get("/GoodsReceipts/SelectPo")).Code);
        Assert.Equal(403, (await viewer.Get("/Payments")).Code);
        Assert.Equal(403, (await viewer.Get("/SupplierInvoices")).Code);
        Assert.Equal(403, (await viewer.Get("/ApAging")).Code);
        Assert.Equal(403, (await viewer.Get($"/Suppliers/PaymentDetails/{sup}")).Code);
        var payer = await Payer();
        Assert.Equal(403, (await payer.Get("/PurchaseOrders/Create")).Code);
        Assert.Equal(200, (await payer.Get("/Payments/Create")).Code);
        Assert.Equal(200, (await payer.Get($"/Suppliers/PaymentDetails/{sup}")).Code);
        var noPay = await UserAsync("pur_nopay", "PurNoPay", "Payables.View", "Payables.Manage");
        Assert.Equal(403, (await noPay.Get("/Payments/Create")).Code);
        Assert.Equal(200, (await noPay.Get("/SupplierInvoices/Create")).Code);
    }

    [Fact]
    public async Task Pur02_Creator_cannot_approve_and_other_approver_can()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var id = await NewPoAsync(admin, sup, wh.Id, item, "10", "7");
        Assert.Equal("0", await PoStatus(id));
        Assert.True((await ActAsync(admin, "PurchaseOrders", id, "Submit")).IsRedirect);
        Assert.Equal("1", await PoStatus(id));
        await ActAsync(admin, "PurchaseOrders", id, "Approve");
        Assert.Equal("1", await PoStatus(id));
        var appr = await Approver();
        await ActAsync(appr, "PurchaseOrders", id, "Approve");
        Assert.Equal("2", await PoStatus(id));
        var noRole = await UserAsync("pur_viewer", "PurViewer", "Purchasing.View", "MasterData.View");
        Assert.Equal(403, (await noRole.Post($"/PurchaseOrders/Approve/{id}", Array.Empty<(string, string)>(), $"/PurchaseOrders/Details/{id}")).Code);
    }

    [Fact]
    public async Task Pur03_High_value_po_needs_a_high_approver()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var id = await NewPoAsync(admin, sup, wh.Id, item, "100", "500");
        await ActAsync(admin, "PurchaseOrders", id, "Submit");
        var appr = await Approver();
        await ActAsync(appr, "PurchaseOrders", id, "Approve");
        Assert.Equal("1", await PoStatus(id));
        var fin = await fx.LoginAsync("pur_fin", "Finance");
        await ActAsync(fin, "PurchaseOrders", id, "Approve");
        Assert.Equal("2", await PoStatus(id));
    }

    [Fact]
    public async Task Pur04_Goods_receipt_creates_inventory_receipt_with_moving_average_and_tolerance()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var po1 = await ApprovedPoAsync(admin, sup, wh.Id, item, "10", "7");
        var g1 = await ReceiveAsync(admin, po1, "10");
        Assert.Equal(10m, await fx.Scalar<decimal>("select isnull(sum(Quantity),0) from StockBalances where ItemId=@i", ("@i", item)));
        Assert.Equal(7m, await fx.Scalar<decimal>("select AverageCost from Items where Id=@i", ("@i", item)));
        Assert.Equal("5", await PoStatus(po1)); // Received
        Assert.NotNull(await fx.Scalar<int?>("select StockDocumentId from GoodsReceipts where Id=@g", ("@g", g1)));

        var po2 = await ApprovedPoAsync(admin, sup, wh.Id, item, "10", "5");
        var over = await TryReceiveAsync(admin, po2, "12");
        Assert.False(over.IsRedirect);
        Assert.True(over.Has("tolerance"));
        Assert.Equal(10m, await fx.Scalar<decimal>("select isnull(sum(Quantity),0) from StockBalances where ItemId=@i", ("@i", item)));
        await ReceiveAsync(admin, po2, "10");
        Assert.Equal(6m, await fx.Scalar<decimal>("select AverageCost from Items where Id=@i", ("@i", item)));
        Assert.Equal(20m, await fx.Scalar<decimal>("select isnull(sum(Quantity),0) from StockBalances where ItemId=@i", ("@i", item)));
    }

    [Fact]
    public async Task Pur05_Receipt_reversal_restores_stock_and_is_blocked_once_invoiced()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var po = await ApprovedPoAsync(admin, sup, wh.Id, item, "10", "7");
        var g = await ReceiveAsync(admin, po, "10");
        var rev = await ActAsync(admin, "GoodsReceipts", g, "Reverse", "Wrong delivery");
        Assert.True(rev.IsRedirect);
        Assert.Equal(0m, await fx.Scalar<decimal>("select isnull(sum(Quantity),0) from StockBalances where ItemId=@i", ("@i", item)));
        Assert.Equal("2", await fx.Scalar<string>("select cast(Status as varchar(5)) from GoodsReceipts where Id=@g", ("@g", g))!);

        var g2 = await ReceiveAsync(admin, po, "10");
        var payer = await Payer();
        var inv = await InvoiceAsync(payer, sup, U("INV"), "70", g2, "10", "7");
        Assert.True(inv.IsRedirect, inv.Body);
        var blocked = await admin.Post($"/GoodsReceipts/Reverse/{g2}", new[] { ("reason", "x") }, $"/GoodsReceipts/Details/{g2}");
        Assert.Equal(10m, await fx.Scalar<decimal>("select isnull(sum(Quantity),0) from StockBalances where ItemId=@i", ("@i", item)));
        Assert.Equal("1", await fx.Scalar<string>("select cast(Status as varchar(5)) from GoodsReceipts where Id=@g", ("@g", g2))!);
        Assert.True(blocked.IsRedirect);
    }

    [Fact]
    public async Task Pur06_Invoice_three_way_match_hold_release_and_duplicate_number()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var po = await ApprovedPoAsync(admin, sup, wh.Id, item, "10", "10");
        var g = await ReceiveAsync(admin, po, "10");
        var payer = await Payer();

        var okNo = U("OK");
        var ok = await InvoiceAsync(payer, sup, okNo, "50", g, "5", "10");
        Assert.True(ok.IsRedirect, ok.Body);
        Assert.Equal("3", await InvStatus(await InvId(okNo, sup))); // Approved

        var dup = await InvoiceAsync(payer, sup, okNo, "50", g, "5", "10");
        Assert.False(dup.IsRedirect);
        Assert.True(dup.Has("already"));

        var holdNo = U("HOLD");
        var hold = await InvoiceAsync(payer, sup, holdNo, "60", g, "5", "12");
        Assert.True(hold.IsRedirect, hold.Body);
        var hid = await InvId(holdNo, sup);
        Assert.Equal("1", await InvStatus(hid)); // OnHold

        var rel = await payer.Post($"/SupplierInvoices/Release/{hid}", new[] { ("reason", "Agreed with supplier"), ("acceptVariance", "true") }, $"/SupplierInvoices/Details/{hid}");
        Assert.True(rel.IsRedirect);
        Assert.Equal("3", await InvStatus(hid));
    }

    [Fact]
    public async Task Pur07_Payment_segregation_of_duties_allocation_and_void()
    {
        var admin = await fx.AdminAsync();
        var sup = await SupplierAsync(admin); var wh = await WarehouseAsync(admin); var item = await ItemAsync(admin);
        var po = await ApprovedPoAsync(admin, sup, wh.Id, item, "10", "10");
        var g = await ReceiveAsync(admin, po, "10");
        var payer = await Payer();
        var no = U("PAYINV");
        Assert.True((await InvoiceAsync(payer, sup, no, "100", g, "10", "10")).IsRedirect);
        var inv = await InvId(no, sup);
        Assert.Equal("3", await InvStatus(inv));

        // The invoice entry user cannot pay it.
        var self = await payer.Post("/Payments/Create", new[] { ("SupplierId", sup.ToString()), ("PaymentDate", D()), ("Method", "1"), ("Reference", "R1"), ("Lines[0].SupplierInvoiceId", inv.ToString()), ("Lines[0].Amount", "40") }, $"/Payments/Create?supplierId={sup}");
        Assert.False(self.IsRedirect);
        Assert.Equal("3", await InvStatus(inv));

        var payer2 = await UserAsync("pur_payer2", "PurPayer2", "Payables.View", "Payables.Pay");
        var p1 = await payer2.Post("/Payments/Create", new[] { ("SupplierId", sup.ToString()), ("PaymentDate", D()), ("Method", "1"), ("Reference", "R2"), ("Lines[0].SupplierInvoiceId", inv.ToString()), ("Lines[0].Amount", "40") }, $"/Payments/Create?supplierId={sup}");
        Assert.True(p1.IsRedirect, p1.Body);
        Assert.Equal("4", await InvStatus(inv)); // PartiallyPaid
        Assert.Equal(60m, await fx.Scalar<decimal>("select Total-PaidAmount from SupplierInvoices where Id=@i", ("@i", inv)));

        var over = await payer2.Post("/Payments/Create", new[] { ("SupplierId", sup.ToString()), ("PaymentDate", D()), ("Method", "1"), ("Reference", "R3"), ("Lines[0].SupplierInvoiceId", inv.ToString()), ("Lines[0].Amount", "61") }, $"/Payments/Create?supplierId={sup}");
        Assert.False(over.IsRedirect);

        var pid = int.Parse(p1.Location!.Split('/').Last());
        var v = await payer2.Post($"/Payments/Void/{pid}", new[] { ("reason", "Entered in error") }, $"/Payments/Details/{pid}");
        Assert.True(v.IsRedirect);
        Assert.Equal("3", await InvStatus(inv));
        Assert.Equal(0m, await fx.Scalar<decimal>("select PaidAmount from SupplierInvoices where Id=@i", ("@i", inv)));
        foreach (var url in new[] { $"/PurchaseOrders/Details/{po}", $"/PurchaseOrders/Print/{po}", $"/GoodsReceipts/Details/{g}", $"/SupplierInvoices/Details/{inv}",
                     $"/Payments/Details/{pid}", "/SupplierInvoices/Create", "/ExpenseInvoices/Create", $"/Payments/Create?supplierId={sup}", $"/SupplierReturns/Create?grnId={g}" })
        {
            var pg = await admin.Get(url);
            Assert.True(pg.Code == 200, url + " -> " + pg.Code + pg.Body[..Math.Min(400, pg.Body.Length)]);
        }
    }

    [Fact]
    public async Task Pur08_Reports_exports_and_dashboard_are_available()
    {
        var admin = await fx.AdminAsync();
        foreach (var url in new[] { "/OpenPos", "/OverduePos", "/ReceivedNotInvoiced", "/PurchaseHistory", "/InvoicesOnHold", "/ApAging", "/SupplierStatement",
                     "/PurchaseOrders", "/Requisitions", "/GoodsReceipts", "/SupplierReturns", "/DebitNotes", "/SupplierInvoices", "/ExpenseInvoices", "/Payments", "/TaxCodes", "/ExpenseCategories" })
            Assert.Equal(200, (await admin.Get(url)).Code);
        foreach (var url in new[] { "/PurchaseOrders/Export", "/ApAging/Export", "/OpenPos/Export", "/Payments/Export" })
        {
            var r = await admin.Get(url);
            Assert.Equal(200, r.Code);
        }
        var home = await admin.Get("/");
        Assert.True(home.Has("PURCHASING") || home.Has("Purchasing"));
        Assert.True(home.Has("PAYABLES") || home.Has("Payables"));
    }

    [Fact]
    public async Task Pur09_Tax_code_rules()
    {
        var admin = await fx.AdminAsync();
        var def = await TaxAsync();
        var edit = await admin.Post($"/TaxCodes/Edit/{def}", new[] { ("Code", await fx.Scalar<string>("select Code from TaxCodes where Id=@i", ("@i", def))!), ("Name", "Default"), ("Rate", "0"), ("IsDefault", "true"), ("IsActive", "false") }, $"/TaxCodes/Edit/{def}");
        Assert.False(edit.IsRedirect);
        Assert.True(edit.Has("another default"));
        var tooLong = await admin.Post("/TaxCodes/Create", ("Code", "ABCDEFGHIJKL"), ("Name", "x"), ("Rate", "5"), ("IsActive", "true"));
        Assert.False(tooLong.IsRedirect);
    }
}
