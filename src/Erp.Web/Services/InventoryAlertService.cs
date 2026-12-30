using Erp.Domain.Inventory;
using Erp.Infrastructure.Inventory;
using Erp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Erp.Web.Services;

public record LowStockRow(int ItemId, string Code, string Name, string Uom, decimal OnHand, decimal Unusable, decimal Usable, decimal Reorder)
{
    public decimal Shortfall => Math.Max(0, Reorder - Usable);
}

public record ExpiryRow(int LotId, int ItemId, string ItemCode, string ItemName, string LotNumber, DateOnly Expiry, int DaysLeft, TrackingStatus Status, decimal Quantity, string Locations);

/// <summary>Low-stock and expiry queries shared by the reports, the sidebar badges and the Home cards (computed once per request).</summary>
public class InventoryAlertService(ErpDbContext db)
{
    private List<LowStockRow>? lowStock;
    private int? expiredCount;

    public async Task<List<LowStockRow>> LowStockAsync()
    {
        if (lowStock is not null) return lowStock;
        var today = StockService.Today;
        var items = await db.Items.AsNoTracking()
            .Where(i => i.IsStockTracked && i.IsActive && i.ReorderLevel > 0)
            .Select(i => new { i.Id, i.Code, i.Name, Uom = i.UnitOfMeasure!.Code, Reorder = i.ReorderLevel }).ToListAsync();
        var ids = items.Select(i => i.Id).ToList();
        var balances = await db.StockBalances.AsNoTracking()
            .Where(b => ids.Contains(b.ItemId) && b.Quantity != 0)
            .Select(b => new { b.ItemId, b.Quantity, Blocked = b.Lot != null && b.Lot.Status == TrackingStatus.Blocked, Expired = b.Lot != null && b.Lot.ExpiryDate < today })
            .ToListAsync();
        var blockedSerials = await db.SerialNumbers.AsNoTracking()
            .Where(s => ids.Contains(s.ItemId) && s.IsInStock && s.Status == TrackingStatus.Blocked)
            .GroupBy(s => s.ItemId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var byItem = balances.GroupBy(b => b.ItemId).ToDictionary(g => g.Key);
        lowStock = [];
        foreach (var i in items)
        {
            var rows = byItem.GetValueOrDefault(i.Id);
            var onHand = rows?.Sum(r => r.Quantity) ?? 0;
            var unusable = (rows?.Where(r => r.Blocked || r.Expired).Sum(r => r.Quantity) ?? 0)
                           + (blockedSerials.FirstOrDefault(s => s.Key == i.Id)?.Count ?? 0);
            if (onHand - unusable <= i.Reorder)
                lowStock.Add(new LowStockRow(i.Id, i.Code, i.Name, i.Uom, onHand, unusable, onHand - unusable, i.Reorder));
        }
        lowStock = lowStock.OrderByDescending(r => r.Shortfall).ThenBy(r => r.Code).ToList();
        return lowStock;
    }

    public async Task<int> ExpiredLotCountAsync()
    {
        expiredCount ??= await db.StockBalances.AsNoTracking()
            .Where(b => b.Quantity > 0 && b.Lot != null && b.Lot.ExpiryDate < StockService.Today)
            .Select(b => b.LotId).Distinct().CountAsync();
        return expiredCount.Value;
    }

    /// <summary>Lots with stock that expire within <paramref name="days"/> days (or already expired).</summary>
    public async Task<List<ExpiryRow>> ExpiryAsync(int days)
    {
        var today = StockService.Today;
        var limit = today.AddDays(days);
        var rows = await db.StockBalances.AsNoTracking()
            .Where(b => b.Quantity > 0 && b.Lot != null && b.Lot.ExpiryDate != null && b.Lot.ExpiryDate <= limit)
            .Select(b => new
            {
                LotId = b.Lot!.Id, b.ItemId, ItemCode = b.Item!.Code, ItemName = b.Item.Name, b.Lot.LotNumber, Expiry = b.Lot.ExpiryDate!.Value,
                b.Lot.Status, b.Quantity, Loc = b.Location!.Warehouse!.Code + "/" + b.Location.Code,
            }).ToListAsync();
        return rows.GroupBy(r => r.LotId).Select(g =>
        {
            var f = g.First();
            return new ExpiryRow(f.LotId, f.ItemId, f.ItemCode, f.ItemName, f.LotNumber, f.Expiry, f.Expiry.DayNumber - today.DayNumber,
                f.Status, g.Sum(x => x.Quantity), string.Join(", ", g.Select(x => x.Loc).Distinct().Order()));
        }).OrderBy(r => r.Expiry).ThenBy(r => r.ItemCode).ToList();
    }
}
