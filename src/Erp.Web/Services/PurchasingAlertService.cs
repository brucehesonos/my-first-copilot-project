using Erp.Domain.Purchasing;
using Erp.Infrastructure.Inventory;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Purchasing;
using Erp.Web.Security;
using Microsoft.EntityFrameworkCore;

namespace Erp.Web.Services;

/// <summary>Counts for the Purchasing / Payables sidebar badges and the Home cards (computed once per request; no amounts).</summary>
public class PurchasingAlertService(ErpDbContext db, IUserContext user, ICurrentUser current, ApprovalPolicy policy)
{
    private int? pending, overdue, onHold;

    public async Task<int> PendingMyApprovalAsync()
    {
        if (pending is not null) return pending.Value;
        if (!user.Has(Erp.Domain.Security.Permissions.PurchasingApprove)) return (pending = 0).Value;
        var me = current.UserName;
        var high = policy.IsHigh(user.Roles);
        var limit = policy.Limit;
        pending = await db.PurchaseOrders.AsNoTracking().CountAsync(p => p.Status == PurchaseOrderStatus.PendingApproval
            && p.CreatedBy != me && p.SubmittedBy != me && (high || p.Total <= limit));
        return pending.Value;
    }

    public async Task<int> OverduePosAsync()
    {
        if (overdue is not null) return overdue.Value;
        var today = StockService.Today;
        var open = new[] { PurchaseOrderStatus.Approved, PurchaseOrderStatus.Sent, PurchaseOrderStatus.PartiallyReceived };
        overdue = await db.PurchaseOrders.AsNoTracking().CountAsync(p => open.Contains(p.Status)
            && p.Lines.Any(l => !l.IsDeleted && l.Quantity > l.ReceivedQuantity && l.RequiredDate < today));
        return overdue.Value;
    }

    public async Task<int> InvoicesOnHoldAsync() =>
        onHold ??= await db.SupplierInvoices.AsNoTracking().CountAsync(i => i.Status == InvoiceStatus.OnHold);
}
