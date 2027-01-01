using Erp.Domain.Sales;
using Erp.Domain.Security;
using Erp.Infrastructure.Inventory;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Sales;
using Erp.Web.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Web.Services;

/// <summary>Counts for the Sales / Receivables sidebar badges and the Home cards (computed once per request; no amounts).</summary>
public class SalesAlertService(ErpDbContext db, IUserContext user, ICurrentUser current, SalesPolicy policy)
{
    private int? pending, hold, overdueOrders, overdueInvoices;

    public async Task<int> PendingMyApprovalAsync()
    {
        if (pending is not null) return pending.Value;
        if (!user.Has(Permissions.SalesApprove)) return (pending = 0).Value;
        var me = current.UserName;
        var high = policy.IsHigh(user.Roles);
        var limit = policy.HighLimit;
        pending = await db.SalesOrders.AsNoTracking().CountAsync(p => p.Status == SalesOrderStatus.PendingApproval && p.CreatedBy != me && (high || p.Total <= limit));
        return pending.Value;
    }

    public async Task<int> OnCreditHoldAsync() =>
        hold ??= user.Has(Permissions.SalesView) ? await db.SalesOrders.AsNoTracking().CountAsync(s => s.Status == SalesOrderStatus.OnCreditHold) : 0;

    public async Task<int> OverdueOrdersAsync()
    {
        if (overdueOrders is not null) return overdueOrders.Value;
        if (!user.Has(Permissions.SalesView)) return (overdueOrders = 0).Value;
        var today = StockService.Today;
        var open = new[] { SalesOrderStatus.Confirmed, SalesOrderStatus.PartiallyShipped };
        overdueOrders = await db.SalesOrders.AsNoTracking().CountAsync(s => open.Contains(s.Status) && s.RequestedDate != null && s.RequestedDate < today
            && s.Lines.Any(l => !l.IsDeleted && l.Quantity - l.CancelledQuantity > l.ShippedQuantity));
        return overdueOrders.Value;
    }

    public async Task<int> OverdueInvoicesAsync()
    {
        if (overdueInvoices is not null) return overdueInvoices.Value;
        if (!user.Has(Permissions.ReceivablesView)) return (overdueInvoices = 0).Value;
        var today = StockService.Today;
        var open = new[] { CustomerInvoiceStatus.Posted, CustomerInvoiceStatus.PartiallyPaid };
        overdueInvoices = await db.CustomerInvoices.AsNoTracking().CountAsync(i => open.Contains(i.Status) && i.DueDate < today);
        return overdueInvoices.Value;
    }
}
