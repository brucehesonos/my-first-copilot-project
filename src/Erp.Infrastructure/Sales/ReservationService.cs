using System.Data;
using Erp.Domain.Inventory;
using Erp.Domain.Sales;
using Erp.Infrastructure.Inventory;
using Erp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Sales;

/// <summary>
/// Stock reservation engine: usable on hand (no quarantine, blocked or expired stock) minus reservations. All writes happen
/// under the same per-item application lock the stock posting uses, so two orders can never over-reserve.
/// </summary>
public class ReservationService(ErpDbContext db, StockService stock)
{
    public static readonly SalesOrderStatus[] Reserving = [SalesOrderStatus.Confirmed, SalesOrderStatus.PartiallyShipped, SalesOrderStatus.OnCreditHold];

    public record Snapshot(decimal Total, decimal Usable, decimal Reserved)
    {
        public decimal Available => Math.Max(0, Usable - Reserved);
    }

    public async Task<Dictionary<(int Item, int Warehouse), Snapshot>> SnapshotAsync(IEnumerable<int>? itemIds = null, int? warehouseId = null)
    {
        var today = StockService.Today;
        var ids = itemIds?.Distinct().ToList();
        var bq = db.StockBalances.AsNoTracking().Where(b => b.Quantity != 0);
        if (ids is not null) bq = bq.Where(b => ids.Contains(b.ItemId));
        if (warehouseId is int w) bq = bq.Where(b => b.Location!.WarehouseId == w);
        var bal = await bq.Select(b => new { b.ItemId, WarehouseId = b.Location!.WarehouseId, b.Quantity, Q = b.Location.IsQuarantine, LotStatus = (TrackingStatus?)b.Lot!.Status, Exp = b.Lot!.ExpiryDate, HasLot = b.LotId != null }).ToListAsync();

        var sq = db.SerialNumbers.AsNoTracking().Where(s => s.IsInStock && s.Status == TrackingStatus.Blocked && s.LocationId != null && !s.Location!.IsQuarantine);
        if (ids is not null) sq = sq.Where(s => ids.Contains(s.ItemId));
        var blocked = await sq.Select(s => new { s.ItemId, WarehouseId = s.Location!.WarehouseId }).ToListAsync();

        var rq = db.SalesOrderLines.AsNoTracking().Where(l => Reserving.Contains(l.SalesOrder!.Status) && l.ReservedQuantity > 0);
        if (ids is not null) rq = rq.Where(l => ids.Contains(l.ItemId));
        var res = await rq.Select(l => new { l.ItemId, l.SalesOrder!.WarehouseId, l.ReservedQuantity }).ToListAsync();

        var keys = bal.Select(b => (b.ItemId, b.WarehouseId)).Concat(res.Select(r => (r.ItemId, r.WarehouseId))).Distinct();
        var result = new Dictionary<(int, int), Snapshot>();
        foreach (var k in keys)
        {
            var mine = bal.Where(b => b.ItemId == k.ItemId && b.WarehouseId == k.WarehouseId).ToList();
            var total = mine.Sum(b => b.Quantity);
            var usable = mine.Where(b => !b.Q && (!b.HasLot || (b.LotStatus == TrackingStatus.Available && (b.Exp == null || b.Exp >= today)))).Sum(b => b.Quantity)
                         - blocked.Count(x => x.ItemId == k.ItemId && x.WarehouseId == k.WarehouseId);
            result[k] = new Snapshot(total, Math.Max(0, usable), res.Where(r => r.ItemId == k.ItemId && r.WarehouseId == k.WarehouseId).Sum(r => r.ReservedQuantity));
        }
        return result;
    }

    /// <summary>Reserves stock for back-ordered lines in order-date order. Call only while holding the item locks.</summary>
    public async Task FillCoreAsync(IEnumerable<int> itemIds)
    {
        var ids = itemIds.Distinct().ToList();
        if (ids.Count == 0) return;
        var snap = await SnapshotAsync(ids);
        var lines = await db.SalesOrderLines.AsNoTracking()
            .Where(l => ids.Contains(l.ItemId) && Reserving.Contains(l.SalesOrder!.Status))
            .Select(l => new { l.Id, l.ItemId, l.SalesOrderId, l.LineNo, l.SalesOrder!.WarehouseId, l.SalesOrder.OrderDate, l.Quantity, l.CancelledQuantity, l.ShippedQuantity, l.ReservedQuantity })
            .ToListAsync();
        var changed = false;
        foreach (var l in lines.OrderBy(l => l.OrderDate).ThenBy(l => l.SalesOrderId).ThenBy(l => l.LineNo))
        {
            var need = l.Quantity - l.CancelledQuantity - l.ShippedQuantity - l.ReservedQuantity;
            if (need <= 0 || !snap.TryGetValue((l.ItemId, l.WarehouseId), out var s)) continue;
            var take = Math.Min(need, s.Available);
            if (take <= 0) continue;
            snap[(l.ItemId, l.WarehouseId)] = s with { Reserved = s.Reserved + take };
            await db.SalesOrderLines.Where(x => x.Id == l.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.ReservedQuantity, x => x.ReservedQuantity + take));
            db.DocumentEvents.Add(new Erp.Domain.Purchasing.DocumentEvent { DocType = "SO", DocumentId = l.SalesOrderId, Event = "Reservation changed", Note = $"Line {l.LineNo} reserved +{StockService.Fmt(take)}" });
            changed = true;
        }
        if (changed) await db.SaveChangesAsync();
        await RefreshAsync();
    }

    /// <summary>Tracked order lines may be stale after a set-based update.</summary>
    public async Task RefreshAsync()
    {
        foreach (var e in db.ChangeTracker.Entries<SalesOrderLine>().Where(e => e.State == EntityState.Unchanged).ToList()) await e.ReloadAsync();
    }

    public async Task FillAsync(IEnumerable<int> itemIds)
    {
        var ids = itemIds.Distinct().OrderBy(i => i).ToList();
        if (ids.Count == 0) return;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            foreach (var id in ids) await stock.LockAsync("erp-item-" + id);
            await FillCoreAsync(ids);
            await tx.CommitAsync();
        }
        catch (Exception ex) when (ex is DbUpdateException or StockService.StockBusyException)
        {
            await tx.RollbackAsync();
            db.ChangeTracker.Clear();
        }
    }

    public async Task FillAllAsync()
    {
        var ids = await db.SalesOrderLines.AsNoTracking().Where(l => Reserving.Contains(l.SalesOrder!.Status) && l.Quantity - l.CancelledQuantity - l.ShippedQuantity - l.ReservedQuantity > 0)
            .Select(l => l.ItemId).Distinct().ToListAsync();
        await FillAsync(ids);
    }
}
