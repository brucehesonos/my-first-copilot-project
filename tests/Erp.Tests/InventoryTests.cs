namespace Erp.Tests;

[Collection("server")]
public class InventoryTests(ServerFixture fx)
{
    private static string Date(int daysFromToday = 0) => DateTime.Today.AddDays(daysFromToday).ToString("yyyy-MM-dd");

    private async Task<int> WarehouseAsync(Browser admin, string code)
    {
        var r = await admin.Post("/Warehouses/Create", ("Code", code), ("Name", "Warehouse " + code), ("IsActive", "true"));
        Assert.True(r.IsRedirect, r.Body);
        return await fx.Scalar<int>("select Id from Warehouses where Code=@c", ("@c", code));
    }

    private Task<int> MainLocationAsync(int warehouseId) =>
        fx.Scalar<int>("select Id from Locations where WarehouseId=@w and Code='MAIN'", ("@w", warehouseId));

    private async Task<int> ItemAsync(Browser admin, string code, string tracking = "None", bool expiry = false, decimal reorder = 0)
    {
        var cat = await fx.Scalar<int>("select top 1 Id from ItemCategories order by Id");
        var r = await admin.Post("/Items/Create", ("Code", code), ("Name", "Item " + code), ("CategoryId", cat.ToString()), ("UnitOfMeasureId", "1"),
            ("IsActive", "true"), ("IsStockTracked", "true"), ("TrackingType", tracking), ("IsExpiryTracked", expiry ? "true" : "false"),
            ("ReorderLevel", reorder.ToString()), ("CostPrice", "0"), ("SalePrice", "0"));
        Assert.True(r.IsRedirect, r.Body);
        return await fx.Scalar<int>("select Id from Items where Code=@c", ("@c", code));
    }

    private static Task<Page> PostDocAsync(Browser b, string controller, int warehouseId, string date, params (int Item, string Qty, string? Cost, string? Lot, string? Serials, string? Expiry)[] lines)
    {
        var f = new List<(string, string)> { ("PostingDate", date), ("WarehouseId", warehouseId.ToString()), ("cmd", "post") };
        for (var i = 0; i < lines.Length; i++)
        {
            f.Add(($"Lines[{i}].ItemId", lines[i].Item.ToString()));
            f.Add(($"Lines[{i}].Quantity", lines[i].Qty));
            if (lines[i].Cost is not null) f.Add(($"Lines[{i}].UnitCost", lines[i].Cost!));
            if (lines[i].Lot is not null) f.Add(($"Lines[{i}].LotNumber", lines[i].Lot!));
            if (lines[i].Serials is not null) f.Add(($"Lines[{i}].SerialsText", lines[i].Serials!));
            if (lines[i].Expiry is not null) f.Add(($"Lines[{i}].ExpiryDate", lines[i].Expiry!));
        }
        return b.Post($"/{controller}/Create", f.ToArray());
    }

    private Task<decimal> OnHandAsync(int itemId) =>
        fx.Scalar<decimal>("select isnull(sum(Quantity),0) from StockBalances where ItemId=@i", ("@i", itemId));

    private static (int, string, string?, string?, string?, string?) L(int item, string qty, string? cost = null, string? lot = null, string? serials = null, string? expiry = null) =>
        (item, qty, cost, lot, serials, expiry);

    [Fact]
    public async Task AC1_Warehouse_gets_default_MAIN_location_and_duplicate_code_is_rejected()
    {
        var admin = await fx.AdminAsync();
        var wh = await WarehouseAsync(admin, "W-AC1");
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from Locations where WarehouseId=@w and Code='MAIN' and IsDefault=1", ("@w", wh)));
        var dup = await admin.Post("/Warehouses/Create", ("Code", "w-ac1"), ("Name", "Dup"), ("IsActive", "true"));
        Assert.Equal(200, dup.Code);
        Assert.True(dup.Has("already in use"));
    }

    [Fact]
    public async Task AC2_3_Moving_average_cost_and_no_negative_stock()
    {
        var admin = await fx.AdminAsync();
        var wh = await WarehouseAsync(admin, "W-AVG");
        var item = await ItemAsync(admin, "I-AVG");
        Assert.True((await PostDocAsync(admin, "Receipts", wh, Date(), L(item, "10", "5"))).IsRedirect);
        Assert.True((await PostDocAsync(admin, "Receipts", wh, Date(), L(item, "10", "7"))).IsRedirect);
        Assert.Equal(6m, await fx.Scalar<decimal>("select AverageCost from Items where Id=@i", ("@i", item)));

        var tooMuch = await PostDocAsync(admin, "Issues", wh, Date(), L(item, "25"));
        Assert.Equal(200, tooMuch.Code);
        Assert.True(tooMuch.Has("Insufficient stock"));
        Assert.Equal(20m, await OnHandAsync(item));

        Assert.True((await PostDocAsync(admin, "Issues", wh, Date(), L(item, "5"))).IsRedirect);
        Assert.Equal(15m, await OnHandAsync(item));
    }

    [Fact]
    public async Task AC5_Multi_line_document_is_all_or_nothing()
    {
        var admin = await fx.AdminAsync();
        var wh = await WarehouseAsync(admin, "W-ATOM");
        var a = await ItemAsync(admin, "I-ATOM-A");
        var b = await ItemAsync(admin, "I-ATOM-B");
        Assert.True((await PostDocAsync(admin, "Receipts", wh, Date(), L(a, "10", "1"), L(b, "2", "1"))).IsRedirect);
        var r = await PostDocAsync(admin, "Issues", wh, Date(), L(a, "5"), L(b, "3"));
        Assert.Equal(200, r.Code);
        Assert.Equal(10m, await OnHandAsync(a));
        Assert.Equal(2m, await OnHandAsync(b));
        Assert.Equal(0, await fx.Scalar<int>("select count(*) from StockDocuments d join StockDocumentLines l on l.StockDocumentId=d.Id where d.Type=2 and d.Status=1 and l.ItemId in (@a,@b)", ("@a", a), ("@b", b)));
    }

    [Fact]
    public async Task AC7_Posted_document_can_be_reversed_once_and_not_deleted()
    {
        var admin = await fx.AdminAsync();
        var wh = await WarehouseAsync(admin, "W-REV");
        var item = await ItemAsync(admin, "I-REV");
        var posted = await PostDocAsync(admin, "Receipts", wh, Date(), L(item, "4", "2"));
        Assert.True(posted.IsRedirect);
        var id = posted.Location!.Split('/').Last();

        var del = await admin.Post($"/Receipts/Delete/{id}", new[] { ("x", "1") }, $"/Receipts/Details/{id}");
        Assert.Equal(4m, await OnHandAsync(item));
        Assert.True(del.IsRedirect);

        var rev = await admin.Post($"/Receipts/Reverse/{id}", new[] { ("note", "wrong supplier") }, $"/Receipts/Details/{id}");
        Assert.True(rev.IsRedirect);
        Assert.Equal(0m, await OnHandAsync(item));
        await admin.Post($"/Receipts/Reverse/{id}", new[] { ("note", "again") }, $"/Receipts/Details/{id}");
        Assert.Equal(1, await fx.Scalar<int>("select count(*) from StockDocuments where ReversesDocumentId=@i", ("@i", int.Parse(id))));
        Assert.Equal(0m, await OnHandAsync(item));
    }

    [Fact]
    public async Task AC9_Posting_date_cannot_be_future_or_older_than_30_days()
    {
        var admin = await fx.AdminAsync();
        var wh = await WarehouseAsync(admin, "W-DATE");
        var item = await ItemAsync(admin, "I-DATE");
        Assert.Equal(200, (await PostDocAsync(admin, "Receipts", wh, Date(-31), L(item, "1", "1"))).Code);
        Assert.Equal(200, (await PostDocAsync(admin, "Receipts", wh, Date(1), L(item, "1", "1"))).Code);
        Assert.Equal(0m, await OnHandAsync(item));
        Assert.True((await PostDocAsync(admin, "Receipts", wh, Date(-30), L(item, "1", "1"))).IsRedirect);
    }

    [Fact]
    public async Task AC13_Viewer_can_read_stock_but_posting_is_forbidden()
    {
        var v = await fx.LoginAsync("inv_viewer", "Viewer");
        foreach (var url in new[] { "/StockOnHand", "/StockLedger", "/Warehouses", "/Receipts", "/LowStock", "/ExpiryReport", "/Traceability" })
            Assert.Equal(200, (await v.Get(url)).Code);
        Assert.Equal(403, (await v.Get("/Receipts/Create")).Code);
        var post = await v.Post("/Receipts/Create", new[] { ("PostingDate", Date()), ("cmd", "post") }, "/Receipts");
        Assert.Equal(403, post.Code);
    }

    [Fact]
    public async Task AC15_Concurrent_issues_of_the_same_lot_cannot_overdraw()
    {
        var admin = await fx.AdminAsync();
        var wh = await WarehouseAsync(admin, "W-CONC");
        var item = await ItemAsync(admin, "I-CONC", "Lot");
        Assert.True((await PostDocAsync(admin, "Receipts", wh, Date(), L(item, "10", "1", "LOT-C1"))).IsRedirect);
        var b1 = await fx.AdminAsync();
        var b2 = await fx.AdminAsync();
        var results = await Task.WhenAll(
            PostDocAsync(b1, "Issues", wh, Date(), L(item, "8", lot: "LOT-C1")),
            PostDocAsync(b2, "Issues", wh, Date(), L(item, "8", lot: "LOT-C1")));
        Assert.Equal(1, results.Count(r => r.IsRedirect));
        Assert.Equal(2m, await OnHandAsync(item));
    }

    [Fact]
    public async Task AC27_Same_serial_issued_concurrently_succeeds_exactly_once()
    {
        var admin = await fx.AdminAsync();
        var wh = await WarehouseAsync(admin, "W-SER");
        var item = await ItemAsync(admin, "I-SER", "Serial");
        Assert.True((await PostDocAsync(admin, "Receipts", wh, Date(), L(item, "2", "10", serials: "SN-1\nSN-2"))).IsRedirect);
        var b1 = await fx.AdminAsync();
        var b2 = await fx.AdminAsync();
        var results = await Task.WhenAll(
            PostDocAsync(b1, "Issues", wh, Date(), L(item, "1", serials: "SN-1")),
            PostDocAsync(b2, "Issues", wh, Date(), L(item, "1", serials: "SN-1")));
        Assert.Equal(1, results.Count(r => r.IsRedirect));
        Assert.Equal(1m, await OnHandAsync(item));
    }

    [Fact]
    public async Task AC20_Serial_count_must_match_quantity()
    {
        var admin = await fx.AdminAsync();
        var wh = await WarehouseAsync(admin, "W-SMIS");
        var item = await ItemAsync(admin, "I-SMIS", "Serial");
        var r = await PostDocAsync(admin, "Receipts", wh, Date(), L(item, "3", "1", serials: "A1,A2"));
        Assert.Equal(200, r.Code);
        Assert.Equal(0m, await OnHandAsync(item));
        var range = await PostDocAsync(admin, "Receipts", wh, Date(), L(item, "3", "1", serials: "R1-R3"));
        Assert.True(range.IsRedirect, range.Body);
        Assert.Equal(3m, await OnHandAsync(item));
    }

    [Fact]
    public async Task AC26_Users_without_ViewCost_never_see_cost()
    {
        var admin = await fx.AdminAsync();
        var wh = await WarehouseAsync(admin, "W-COST");
        var item = await ItemAsync(admin, "I-COST");
        var posted = await PostDocAsync(admin, "Receipts", wh, Date(), L(item, "3", "12.3456"));
        Assert.True(posted.IsRedirect);
        var id = posted.Location!.Split('/').Last();

        var v = await fx.LoginAsync("inv_viewer", "Viewer");
        Assert.False((await v.Get($"/Receipts/Details/{id}")).Has("Unit cost"));
        Assert.False((await v.Get("/StockOnHand?expanded=true")).Has("Average cost"));
        Assert.Equal(403, (await v.Get("/StockOnHand?tab=valuation")).Code);
        Assert.False((await v.Get("/StockLedger")).Has("Unit cost"));
        Assert.DoesNotContain("Average cost", (await v.Get("/StockOnHand/Csv")).Body);
        Assert.DoesNotContain("Unit cost", (await v.Get("/StockLedger/Csv")).Body);

        Assert.True((await admin.Get($"/Receipts/Details/{id}")).Has("Unit cost"));
        Assert.Contains("Average cost", (await admin.Get("/StockOnHand/Csv")).Body);
    }
}

