using System.Data;
using System.Text.RegularExpressions;
using Erp.Domain.Inventory;
using Erp.Domain.MasterData;
using Erp.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Infrastructure.Inventory;

public record StockResult(bool Success, IReadOnlyList<string> Errors, StockDocument? Document = null)
{
    public static StockResult Fail(params string[] errors) => new(false, errors);
}

public record LotAllocation(string LotNumber, DateOnly? ExpiryDate, decimal Quantity, decimal Available);

/// <summary>
/// Posts stock documents. Every posting runs in one transaction and takes an exclusive application lock per item
/// (and one for the document-number sequence), so concurrent postings of the same item are serialized: stock can
/// never go negative, a serial is issued exactly once and numbers are gapless.
/// </summary>
public partial class StockService(ErpDbContext db, ICurrentUser currentUser, IServiceProvider services)
{
    public const string ConcurrencyMessage = "Stock changed while posting. Nothing was posted; review and try again.";
    public const int BackDatingDays = 30;

    [GeneratedRegex(@"^[A-Za-z0-9\-_./]{1,40}$")]
    public static partial Regex LotFormat();

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public static string Prefix(StockDocumentType type) => type switch
    {
        StockDocumentType.Receipt => "GR",
        StockDocumentType.Issue => "GI",
        StockDocumentType.Transfer => "TR",
        StockDocumentType.Adjustment => "ADJ",
        StockDocumentType.Opening => "OB",
        _ => "DOC",
    };

    public static string Fmt(decimal value) => value.ToString("0.####");

    private enum AvgMode { None, Add, Remove }

    private sealed class Run
    {
        public Dictionary<int, Item> Items = [];
        public Dictionary<int, Location> Locations = [];
        public Dictionary<(int Item, int Location, Lot? Lot), StockBalance> Balances = [];
        public Dictionary<int, decimal> ItemQty = [];
        public Dictionary<(int Item, string Lot), Lot> Lots = [];
        public HashSet<(int Item, string Serial)> DocSerials = [];
        public List<string> Errors = [];
    }

    // ---- public API ----

    /// <summary>
    /// Posts a document that is attached to the context (new, or an existing draft with edited lines) but not yet saved.
    /// On any failure nothing is persisted and the change tracker is cleared.
    /// </summary>
    /// <param name="honourReservations">False only for shipments, which consume the reservation they are posted against.</param>
    public async Task<StockResult> PostAsync(StockDocument doc, Func<Task>? inTransaction = null, bool honourReservations = true)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            var lines = doc.Lines.Where(l => !l.IsDeleted).OrderBy(l => l.LineNo).ToList();
            var errors = ValidateHeader(doc, lines);
            if (errors.Count > 0) return await Abort(tx, errors);

            var itemIds = lines.Select(l => l.ItemId).Where(i => i > 0).Distinct().OrderBy(i => i).ToList();
            foreach (var id in itemIds) await LockAsync("erp-item-" + id);
            await RefreshTrackedAsync();

            var run = await LoadRunAsync(itemIds, LocationIds(doc, lines));
            await ProcessAsync(run, doc, lines);
            if (run.Errors.Count > 0) return await Abort(tx, run.Errors);

            doc.Status = StockDocumentStatus.Posted;
            doc.PostedAt = DateTime.UtcNow;
            doc.PostedBy = currentUser.UserName;
            doc.Number = await NextNumberAsync(Prefix(doc.Type));
            if (inTransaction is not null) await inTransaction();
            await db.SaveChangesAsync();
            var removes = doc.Type is StockDocumentType.Issue or StockDocumentType.Transfer || (doc.Type == StockDocumentType.Adjustment && lines.Any(l => !l.IsIncrease));
            if (honourReservations && removes && await ReservationBreachAsync(run, itemIds, LocationIds(doc, lines)) is { } breach) return await Abort(tx, [breach]);
            if (doc.Type != StockDocumentType.Issue) await Reservations.FillCoreAsync(itemIds);
            await tx.CommitAsync();
            return new StockResult(true, [], doc);
        }
        catch (Exception ex) when (ex is DbUpdateException or StockBusyException)
        {
            return await Abort(tx, [ConcurrencyMessage]);
        }
    }

    /// <summary>Creates a posted reversal that exactly undoes <paramref name="documentId"/> (IN-16).</summary>
    public async Task<StockResult> ReverseAsync(int documentId, string? note, Func<StockDocument, Task>? inTransaction = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            var original = await db.StockDocuments.Include(d => d.Lines).FirstOrDefaultAsync(d => d.Id == documentId);
            if (original is null || original.Status != StockDocumentStatus.Posted) return await Abort(tx, ["Only posted documents can be reversed."]);
            if (original.ReversesDocumentId is not null) return await Abort(tx, ["A reversal cannot be reversed."]);
            if (string.IsNullOrWhiteSpace(note)) return await Abort(tx, ["A note is required to reverse a document."]);

            var itemIds = await db.StockLedgerEntries.Where(e => e.StockDocumentId == documentId)
                .Select(e => e.ItemId).Distinct().OrderBy(i => i).ToListAsync();
            foreach (var id in itemIds) await LockAsync("erp-item-" + id);
            await RefreshTrackedAsync();
            await db.Entry(original).ReloadAsync();
            if (original.ReversedByDocumentId is not null) return await Abort(tx, ["This document has already been reversed."]);

            var entries = await db.StockLedgerEntries.AsNoTracking().Where(e => e.StockDocumentId == documentId).OrderBy(e => e.Id).ToListAsync();
            var locIds = entries.Select(e => e.LocationId).Distinct().ToList();
            var run = await LoadRunAsync(itemIds, locIds);
            var lotsById = run.Lots.Values.ToDictionary(l => l.Id);

            var reversal = new StockDocument
            {
                Type = original.Type, Status = StockDocumentStatus.Posted, PostingDate = Today,
                WarehouseId = original.WarehouseId, FromLocationId = original.FromLocationId, ToLocationId = original.ToLocationId,
                Reason = original.Reason, Reference = original.Number, Note = note.Trim(), ReversesDocument = original,
                PostedAt = DateTime.UtcNow, PostedBy = currentUser.UserName,
            };
            foreach (var l in original.Lines.OrderBy(l => l.LineNo))
                reversal.Lines.Add(new StockDocumentLine
                {
                    LineNo = l.LineNo, ItemId = l.ItemId, LocationId = l.LocationId, LotNumber = l.LotNumber, ManufactureDate = l.ManufactureDate,
                    ExpiryDate = l.ExpiryDate, SerialsText = l.SerialsText, Quantity = l.Quantity, UnitCost = l.UnitCost, IsIncrease = l.IsIncrease,
                });
            db.StockDocuments.Add(reversal);

            var serialIds = entries.Where(e => e.SerialNumberId != null).Select(e => e.SerialNumberId!.Value).Distinct().ToList();
            var serials = await db.SerialNumbers.Where(s => serialIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id);

            foreach (var e in entries)
            {
                var item = run.Items[e.ItemId];
                var loc = run.Locations[e.LocationId];
                var lot = e.LotId is { } lid ? lotsById[lid] : null;
                var qty = -e.Quantity;
                var serial = e.SerialNumberId is { } sid ? serials[sid] : null;

                if (qty < 0)
                {
                    if (serial is not null)
                    {
                        if (!serial.IsInStock || serial.LocationId != e.LocationId)
                        {
                            run.Errors.Add($"Cannot reverse: serial {serial.Serial} has left stock.");
                            continue;
                        }
                    }
                    else if (GetBalance(run, e.ItemId, e.LocationId, lot, false)?.Quantity + qty is null or < 0)
                    {
                        run.Errors.Add(lot is not null
                            ? $"Cannot reverse: lot {lot.LotNumber} has already been partly issued."
                            : $"Cannot reverse: it would make stock negative for {item.Code} at {Label(loc)}.");
                        continue;
                    }
                }
                else if (serial is not null)
                {
                    if (serial.IsInStock)
                    {
                        run.Errors.Add($"Cannot reverse: serial {serial.Serial} is already in stock again.");
                        continue;
                    }
                }

                var mode = original.Type == StockDocumentType.Transfer ? AvgMode.None : qty < 0 ? AvgMode.Remove : AvgMode.Add;
                ApplyAverage(run, item, Math.Abs(qty), e.UnitCost, mode);
                Apply(run, reversal, item, e.LocationId, lot, serial, qty, e.UnitCost);
                if (serial is not null)
                {
                    serial.IsInStock = qty > 0;
                    serial.LocationId = qty > 0 ? e.LocationId : null;
                }
            }
            if (run.Errors.Count > 0) return await Abort(tx, run.Errors.Distinct().ToList());

            reversal.Number = await NextNumberAsync(Prefix(reversal.Type));
            original.ReversedByDocument = reversal;
            if (inTransaction is not null) await inTransaction(reversal);
            await db.SaveChangesAsync();
            if (original.Type != StockDocumentType.Issue && await ReservationBreachAsync(run, itemIds, locIds) is { } breach) return await Abort(tx, [breach]);
            await Reservations.FillCoreAsync(itemIds);
            await tx.CommitAsync();
            return new StockResult(true, [], reversal);
        }
        catch (Exception ex) when (ex is DbUpdateException or StockBusyException)
        {
            return await Abort(tx, [ConcurrencyMessage]);
        }
    }

    /// <summary>Allocates a requested quantity to lots in first-expiry-first-out order (IN-37).</summary>
    public async Task<(List<LotAllocation> Allocations, decimal Shortfall)> SuggestLotsAsync(int itemId, int locationId, decimal quantity, DateOnly postingDate)
    {
        var lots = await db.StockBalances.AsNoTracking()
            .Where(b => b.ItemId == itemId && b.LocationId == locationId && b.LotId != null && b.Quantity > 0
                        && b.Lot!.Status == TrackingStatus.Available && (b.Lot.ExpiryDate == null || b.Lot.ExpiryDate >= postingDate))
            .Select(b => new { b.Lot!.LotNumber, b.Lot.ExpiryDate, b.Lot.FirstReceiptDate, LotId = b.Lot.Id, b.Quantity })
            .ToListAsync();
        var ordered = lots.OrderBy(l => l.ExpiryDate is null ? 1 : 0).ThenBy(l => l.ExpiryDate).ThenBy(l => l.FirstReceiptDate).ThenBy(l => l.LotId);

        var result = new List<LotAllocation>();
        var remaining = quantity;
        foreach (var l in ordered)
        {
            if (remaining <= 0) break;
            var take = Math.Min(remaining, l.Quantity);
            result.Add(new LotAllocation(l.LotNumber, l.ExpiryDate, take, l.Quantity));
            remaining -= take;
        }
        return (result, Math.Max(0, remaining));
    }

    /// <summary>True when the item has any posted movement (locks its unit of measure and tracking type, IN-07).</summary>
    public Task<bool> HasMovementsAsync(int itemId) => db.StockLedgerEntries.AnyAsync(e => e.ItemId == itemId);

    /// <summary>Blocks or unblocks a lot or serial and logs the change (IN-35, IN-28).</summary>
    public async Task<string?> SetStatusAsync(int? lotId, int? serialId, bool block, string? note)
    {
        if (string.IsNullOrWhiteSpace(note)) return "A note is required.";
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            int itemId;
            if (lotId is not null) itemId = await db.Lots.Where(l => l.Id == lotId).Select(l => l.ItemId).FirstOrDefaultAsync();
            else itemId = await db.SerialNumbers.Where(s => s.Id == serialId).Select(s => s.ItemId).FirstOrDefaultAsync();
            if (itemId == 0) return "Not found.";
            await LockAsync("erp-item-" + itemId);
            await RefreshTrackedAsync();

            var target = block ? TrackingStatus.Blocked : TrackingStatus.Available;
            TrackingStatus current;
            if (lotId is not null)
            {
                var lot = await db.Lots.FirstAsync(l => l.Id == lotId);
                current = lot.Status;
                lot.Status = target;
            }
            else
            {
                var serial = await db.SerialNumbers.FirstAsync(s => s.Id == serialId);
                current = serial.Status;
                serial.Status = target;
            }
            if (current == target)
            {
                await tx.RollbackAsync();
                db.ChangeTracker.Clear();
                return block ? "It is already blocked." : "It is not blocked.";
            }
            db.TrackingStatusLogs.Add(new TrackingStatusLog { LotId = lotId, SerialNumberId = serialId, FromStatus = current, ToStatus = target, Note = note.Trim() });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return null;
        }
        catch (Exception ex) when (ex is DbUpdateException or StockBusyException)
        {
            await tx.RollbackAsync();
            db.ChangeTracker.Clear();
            return ConcurrencyMessage;
        }
    }

    /// <summary>Next gapless number; only call inside a posting transaction (the lock is held until it ends).</summary>
    public async Task<string> NextNumberAsync(string prefix)
    {
        var year = DateTime.Today.Year;
        await LockAsync($"erp-seq-{prefix}-{year}");
        var seq = await db.DocumentSequences.FirstOrDefaultAsync(s => s.Prefix == prefix && s.Year == year);
        if (seq is null)
        {
            seq = new DocumentSequence { Prefix = prefix, Year = year };
            db.DocumentSequences.Add(seq);
        }
        else await db.Entry(seq).ReloadAsync();
        seq.LastNumber++;
        return $"{prefix}-{year}-{seq.LastNumber:D6}";
    }

    private Sales.ReservationService Reservations => services.GetRequiredService<Sales.ReservationService>();

    /// <summary>Stock reserved for sales orders must stay on hand: refuses a posting that leaves less usable stock than is reserved.</summary>
    private async Task<string?> ReservationBreachAsync(Run run, List<int> itemIds, List<int> locationIds)
    {
        var warehouses = locationIds.Where(run.Locations.ContainsKey).Select(l => run.Locations[l].WarehouseId).ToHashSet();
        var snap = await Reservations.SnapshotAsync(itemIds);
        foreach (var ((itemId, warehouseId), s) in snap.OrderBy(k => k.Key.Item).ThenBy(k => k.Key.Warehouse))
        {
            if (!warehouses.Contains(warehouseId) || s.Usable >= s.Reserved) continue;
            var code = run.Items.TryGetValue(itemId, out var it) ? it.Code : itemId.ToString();
            return $"Cannot post: {Fmt(s.Reserved)} of {code} is reserved for sales orders, so at least {Fmt(s.Reserved)} must stay on hand; only {Fmt(s.Usable)} would remain usable. Cancel or close the reserving orders first.";
        }
        return null;
    }

    // ---- infrastructure ----

    public sealed class StockBusyException() : Exception("Could not obtain the stock lock.");

    public async Task LockAsync(string resource)
    {
        var result = new SqlParameter("@result", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await db.Database.ExecuteSqlRawAsync(
            "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 20000",
            result, new SqlParameter("@resource", resource));
        if (result.Value is not int code || code < 0) throw new StockBusyException();
    }

    private async Task<StockResult> Abort(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx, IReadOnlyList<string> errors)
    {
        await tx.RollbackAsync();
        db.ChangeTracker.Clear();
        return new StockResult(false, errors);
    }

    /// <summary>Entities read before the lock was taken may be stale; reload the ones that matter.</summary>
    private async Task RefreshTrackedAsync()
    {
        foreach (var entry in db.ChangeTracker.Entries()
                     .Where(e => e.State == EntityState.Unchanged && e.Entity is Item or StockBalance or Lot or SerialNumber).ToList())
            await entry.ReloadAsync();
    }

    private static List<int> LocationIds(StockDocument doc, List<StockDocumentLine> lines)
    {
        var ids = lines.Where(l => l.LocationId != null).Select(l => l.LocationId!.Value).ToList();
        if (doc.FromLocationId != null) ids.Add(doc.FromLocationId.Value);
        if (doc.ToLocationId != null) ids.Add(doc.ToLocationId.Value);
        return ids.Distinct().ToList();
    }

    private async Task<Run> LoadRunAsync(List<int> itemIds, List<int> locationIds)
    {
        var run = new Run();
        run.Items = await db.Items.Include(i => i.UnitOfMeasure).Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var lots = await db.Lots.Where(l => itemIds.Contains(l.ItemId)).ToListAsync();
        foreach (var l in lots) run.Lots[(l.ItemId, l.LotNumber.ToUpperInvariant())] = l;
        var lotsById = lots.ToDictionary(l => l.Id);
        foreach (var b in await db.StockBalances.Where(b => itemIds.Contains(b.ItemId)).ToListAsync())
        {
            run.Balances[(b.ItemId, b.LocationId, b.LotId is { } id ? lotsById[id] : null)] = b;
            run.ItemQty[b.ItemId] = run.ItemQty.GetValueOrDefault(b.ItemId) + b.Quantity;
        }
        await LoadLocationsAsync(run, locationIds);
        return run;
    }

    private async Task LoadLocationsAsync(Run run, IEnumerable<int> ids)
    {
        var missing = ids.Where(i => !run.Locations.ContainsKey(i)).Distinct().ToList();
        if (missing.Count == 0) return;
        foreach (var l in await db.Locations.Include(l => l.Warehouse).Where(l => missing.Contains(l.Id)).ToListAsync())
            run.Locations[l.Id] = l;
    }

    private static string Label(Location l) => $"{l.Warehouse?.Code}/{l.Code}";

    private StockBalance? GetBalance(Run r, int itemId, int locationId, Lot? lot, bool create)
    {
        if (r.Balances.TryGetValue((itemId, locationId, lot), out var b)) return b;
        if (!create) return null;
        b = new StockBalance { ItemId = itemId, LocationId = locationId, Lot = lot };
        db.StockBalances.Add(b);
        r.Balances[(itemId, locationId, lot)] = b;
        return b;
    }

    private void Apply(Run r, StockDocument doc, Item item, int locationId, Lot? lot, SerialNumber? serial, decimal qty, decimal unitCost)
    {
        GetBalance(r, item.Id, locationId, lot, true)!.Quantity += qty;
        r.ItemQty[item.Id] = r.ItemQty.GetValueOrDefault(item.Id) + qty;
        db.StockLedgerEntries.Add(new StockLedgerEntry
        {
            Document = doc, ItemId = item.Id, LocationId = locationId, Lot = lot, SerialNumber = serial,
            PostingDate = doc.PostingDate, Quantity = qty, UnitCost = unitCost,
        });
    }

    /// <summary>Moving average (IN-20); call before <see cref="Apply"/> so the existing quantity is still the old one.</summary>
    private static void ApplyAverage(Run r, Item item, decimal qty, decimal cost, AvgMode mode)
    {
        var existing = r.ItemQty.GetValueOrDefault(item.Id);
        if (mode == AvgMode.Add)
        {
            item.AverageCost = existing <= 0 ? cost : Math.Round((existing * item.AverageCost + qty * cost) / (existing + qty), 4, MidpointRounding.AwayFromZero);
        }
        else if (mode == AvgMode.Remove && existing - qty > 0)
        {
            item.AverageCost = Math.Max(0, Math.Round((existing * item.AverageCost - qty * cost) / (existing - qty), 4, MidpointRounding.AwayFromZero));
        }
    }

    private static List<string> ValidateHeader(StockDocument doc, List<StockDocumentLine> lines)
    {
        var errors = new List<string>();
        if (doc.PostingDate > Today) errors.Add("Posting date cannot be in the future.");
        else if (doc.PostingDate < Today.AddDays(-BackDatingDays)) errors.Add("Posting date cannot be more than 30 days in the past.");
        if (doc.Type == StockDocumentType.Adjustment)
        {
            if (doc.Reason is null) errors.Add("Select a reason.");
            else if (doc.Reason == AdjustmentReason.Other && string.IsNullOrWhiteSpace(doc.Note)) errors.Add("Describe the reason in the note.");
        }
        if (doc.Type == StockDocumentType.Transfer)
        {
            if (doc.FromLocationId is null || doc.ToLocationId is null) errors.Add("Select the From and To locations.");
            else if (doc.FromLocationId == doc.ToLocationId) errors.Add("From and To locations must be different.");
        }
        if (lines.Count == 0) errors.Add("Add at least one line.");
        return errors;
    }

    private async Task ProcessAsync(Run r, StockDocument doc, List<StockDocumentLine> lines)
    {
        var transfer = doc.Type == StockDocumentType.Transfer;
        Location? from = null, to = null;
        if (transfer)
        {
            from = r.Locations.GetValueOrDefault(doc.FromLocationId!.Value);
            to = r.Locations.GetValueOrDefault(doc.ToLocationId!.Value);
            if (from is null || to is null) { r.Errors.Add("Select active From and To locations."); return; }
            foreach (var l in new[] { from, to })
                if (!l.IsActive || l.Warehouse is not { IsActive: true }) r.Errors.Add($"Location {Label(l)} is inactive.");
            if (r.Errors.Count > 0) return;
        }

        Dictionary<int, Location>? defaults = null;
        var n = 0;
        foreach (var line in lines)
        {
            n++;
            var errorsBefore = r.Errors.Count;
            void Err(string m) => r.Errors.Add($"Line {n}: {m}");
            line.LineNo = n;

            if (!r.Items.TryGetValue(line.ItemId, out var item)) { Err("Select an item."); continue; }
            if (!item.IsStockTracked) { Err($"Item {item.Code} is not stock-tracked and cannot be moved."); continue; }
            if (!item.IsActive) { Err($"Item {item.Code} is inactive."); continue; }

            var incoming = doc.Type is StockDocumentType.Receipt or StockDocumentType.Opening || (doc.Type == StockDocumentType.Adjustment && line.IsIncrease);

            // Location
            Location? loc = from;
            if (!transfer)
            {
                var locId = line.LocationId;
                if (locId is null && doc.WarehouseId is { } wid)
                {
                    defaults ??= await db.Locations.Include(l => l.Warehouse).Where(l => l.WarehouseId == doc.WarehouseId && l.IsDefault).ToDictionaryAsync(l => l.WarehouseId);
                    locId = defaults.GetValueOrDefault(wid)?.Id;
                }
                if (locId is null) { Err("Select an active location."); continue; }
                await LoadLocationsAsync(r, [locId.Value]);
                loc = r.Locations.GetValueOrDefault(locId.Value);
                if (loc is null) { Err("Select an active location."); continue; }
                if (!loc.IsActive || loc.Warehouse is not { IsActive: true }) { Err($"Location {Label(loc)} is inactive."); continue; }
                if (doc.WarehouseId is { } dw && loc.WarehouseId != dw) { Err($"Location {Label(loc)} does not belong to the selected warehouse."); continue; }
            }
            line.LocationId = loc!.Id;

            // Serials / quantity
            List<string> serialNames = [];
            if (item.TrackingType == TrackingType.Serial)
            {
                var (parsed, perr) = SerialParser.Parse(line.SerialsText);
                if (perr is not null) { Err(perr); continue; }
                serialNames = parsed;
                if (line.Quantity <= 0 && serialNames.Count > 0) line.Quantity = serialNames.Count;
                if (line.Quantity != Math.Floor(line.Quantity)) { Err("Serial items must be whole numbers."); continue; }
            }
            if (line.Quantity <= 0) { Err("Quantity must be greater than zero."); continue; }
            if (line.Quantity != Math.Round(line.Quantity, 4)) { Err("Quantity allows at most 4 decimals."); continue; }
            if (item.UnitOfMeasure is { IsWholeNumber: true } && line.Quantity != Math.Floor(line.Quantity))
            { Err($"Quantity must be a whole number for unit {item.UnitOfMeasure.Code}."); continue; }
            if (item.TrackingType == TrackingType.Serial && serialNames.Count != line.Quantity)
            {
                Err($"Quantity {Fmt(line.Quantity)} does not match the {serialNames.Count} serial numbers entered.");
                continue;
            }

            // Cost
            decimal cost;
            if (doc.Type is StockDocumentType.Receipt or StockDocumentType.Opening)
            {
                if (line.UnitCost is null) { Err("Unit cost is required."); continue; }
                if (line.UnitCost < 0) { Err("Unit cost cannot be negative."); continue; }
                cost = Math.Round(line.UnitCost.Value, 4, MidpointRounding.AwayFromZero);
            }
            else if (incoming)
            {
                if (line.UnitCost < 0) { Err("Unit cost cannot be negative."); continue; }
                cost = Math.Round(line.UnitCost ?? item.AverageCost, 4, MidpointRounding.AwayFromZero);
            }
            else cost = item.AverageCost;

            if (doc.Type == StockDocumentType.Opening
                && await db.StockLedgerEntries.AnyAsync(e => e.ItemId == item.Id && e.Document!.Type != StockDocumentType.Opening))
            {
                Err($"Opening balance is only allowed while item {item.Code} has no other movements.");
                continue;
            }

            switch (item.TrackingType)
            {
                case TrackingType.Serial:
                    await ProcessSerialLine(r, doc, item, loc, to, serialNames, incoming, transfer, cost, Err);
                    break;
                case TrackingType.Lot:
                    ProcessLotLine(r, doc, line, item, loc, to, incoming, transfer, cost, Err);
                    break;
                default:
                    ProcessPlainLine(r, doc, line, item, loc, to, incoming, transfer, cost, Err);
                    break;
            }
            if (r.Errors.Count == errorsBefore) line.UnitCost = cost;
        }
    }

    private void ProcessPlainLine(Run r, StockDocument doc, StockDocumentLine line, Item item, Location loc, Location? to,
        bool incoming, bool transfer, decimal cost, Action<string> err)
    {
        var qty = line.Quantity;
        if (incoming)
        {
            ApplyAverage(r, item, qty, cost, AvgMode.Add);
            Apply(r, doc, item, loc.Id, null, null, qty, cost);
            return;
        }
        var available = GetBalance(r, item.Id, loc.Id, null, false)?.Quantity ?? 0;
        if (available < qty) { err(Insufficient(item, loc, null, available, qty)); return; }
        Apply(r, doc, item, loc.Id, null, null, -qty, cost);
        if (transfer) Apply(r, doc, item, to!.Id, null, null, qty, cost);
    }

    private void ProcessLotLine(Run r, StockDocument doc, StockDocumentLine line, Item item, Location loc, Location? to,
        bool incoming, bool transfer, decimal cost, Action<string> err)
    {
        var number = line.LotNumber?.Trim();
        if (string.IsNullOrEmpty(number)) { err($"Lot number is required for item {item.Code}."); return; }
        if (!LotFormat().IsMatch(number)) { err("Lot number may contain letters, digits and - _ . / only, up to 40 characters."); return; }
        r.Lots.TryGetValue((item.Id, number.ToUpperInvariant()), out var lot);
        var qty = line.Quantity;

        if (incoming)
        {
            var expiry = item.IsExpiryTracked ? line.ExpiryDate : null;
            if (lot is null)
            {
                if (item.IsExpiryTracked && expiry is null) { err($"Expiry date is required for expiry-tracked item {item.Code}."); return; }
                if (expiry is not null && line.ManufactureDate is not null && expiry <= line.ManufactureDate) { err("Expiry date must be after the manufacture date."); return; }
                lot = new Lot { ItemId = item.Id, LotNumber = number, ManufactureDate = line.ManufactureDate, ExpiryDate = expiry, FirstReceiptDate = doc.PostingDate };
                db.Lots.Add(lot);
                r.Lots[(item.Id, number.ToUpperInvariant())] = lot;
            }
            else
            {
                if (item.IsExpiryTracked && line.ExpiryDate is not null && line.ExpiryDate != lot.ExpiryDate)
                { err($"Lot {lot.LotNumber} already exists with expiry {lot.ExpiryDate?.ToString("yyyy-MM-dd") ?? "(none)"}. Use the same date or leave it blank."); return; }
                if (line.ManufactureDate is not null && line.ManufactureDate != lot.ManufactureDate)
                { err($"Lot {lot.LotNumber} already exists with manufacture date {lot.ManufactureDate?.ToString("yyyy-MM-dd") ?? "(none)"}. Use the same date or leave it blank."); return; }
            }
            line.LotNumber = lot.LotNumber;
            ApplyAverage(r, item, qty, cost, AvgMode.Add);
            Apply(r, doc, item, loc.Id, lot, null, qty, cost);
            return;
        }

        var available = lot is null ? 0 : GetBalance(r, item.Id, loc.Id, lot, false)?.Quantity ?? 0;
        if (lot is null || available < qty) { err(Insufficient(item, loc, number, available, qty)); return; }
        line.LotNumber = lot.LotNumber;

        var leaving = doc.Type is StockDocumentType.Issue or StockDocumentType.Transfer;
        if (leaving && lot.Status == TrackingStatus.Blocked) { err($"Lot {lot.LotNumber} is blocked and cannot be issued or transferred out."); return; }
        var expired = lot.ExpiryDate is not null && lot.ExpiryDate < doc.PostingDate;
        if (expired && (doc.Type == StockDocumentType.Issue || (transfer && to!.IsQuarantine == false)))
        {
            err($"Lot {lot.LotNumber} expired on {lot.ExpiryDate:yyyy-MM-dd} and cannot be issued or transferred out. Adjust it down or transfer it to a quarantine location.");
            return;
        }

        Apply(r, doc, item, loc.Id, lot, null, -qty, cost);
        if (transfer) Apply(r, doc, item, to!.Id, lot, null, qty, cost);
    }

    private async Task ProcessSerialLine(Run r, StockDocument doc, Item item, Location loc, Location? to, List<string> names,
        bool incoming, bool transfer, decimal cost, Action<string> err)
    {
        var failed = false;
        foreach (var dup in names.Where(s => !r.DocSerials.Add((item.Id, s.ToUpperInvariant()))).Take(5))
        {
            err($"Serial {dup} appears more than once.");
            failed = true;
        }
        if (failed) return;

        var existing = (await db.SerialNumbers.Where(s => s.ItemId == item.Id && names.Contains(s.Serial)).ToListAsync())
            .ToDictionary(s => s.Serial.ToUpperInvariant());

        if (incoming)
        {
            var inStock = names.Where(s => existing.TryGetValue(s.ToUpperInvariant(), out var e) && e.IsInStock).ToList();
            if (inStock.Count > 0)
            {
                foreach (var s in inStock.Take(5)) err($"Serial {s} is already in stock.");
                if (inStock.Count > 5) err($"{inStock.Count - 5} more serials are already in stock.");
                return;
            }
            ApplyAverage(r, item, names.Count, cost, AvgMode.Add);
            foreach (var s in names)
            {
                if (!existing.TryGetValue(s.ToUpperInvariant(), out var serial))
                {
                    serial = new SerialNumber { ItemId = item.Id, Serial = s };
                    db.SerialNumbers.Add(serial);
                }
                serial.IsInStock = true;
                serial.LocationId = loc.Id;
                Apply(r, doc, item, loc.Id, null, serial, 1, cost);
            }
            return;
        }

        var leaving = doc.Type is StockDocumentType.Issue or StockDocumentType.Transfer;
        var problems = new List<string>();
        foreach (var s in names)
        {
            if (!existing.TryGetValue(s.ToUpperInvariant(), out var serial) || !serial.IsInStock || serial.LocationId != loc.Id)
                problems.Add($"Serial {s} is not in stock at {Label(loc)}.");
            else if (leaving && serial.Status == TrackingStatus.Blocked)
                problems.Add($"Serial {s} is blocked and cannot be issued or transferred out.");
        }
        if (problems.Count > 0)
        {
            foreach (var p in problems.Take(5)) err(p);
            if (problems.Count > 5) err($"{problems.Count - 5} more serials failed.");
            return;
        }

        foreach (var s in names)
        {
            var serial = existing[s.ToUpperInvariant()];
            Apply(r, doc, item, loc.Id, null, serial, -1, cost);
            if (transfer)
            {
                Apply(r, doc, item, to!.Id, null, serial, 1, cost);
                serial.LocationId = to.Id;
            }
            else
            {
                serial.IsInStock = false;
                serial.LocationId = null;
            }
        }
    }

    private static string Insufficient(Item item, Location loc, string? lot, decimal available, decimal requested) =>
        $"Insufficient stock: {Fmt(available)} available of {item.Code} at {Label(loc)}{(lot is null ? "" : " / " + lot)}, {Fmt(requested)} requested.";
}
