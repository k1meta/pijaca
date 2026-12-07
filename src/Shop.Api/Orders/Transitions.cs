using Microsoft.EntityFrameworkCore;
using Shop.Api.Data;

namespace Shop.Api.Orders;

/// <summary>
/// The one place that changes an order's status. Each move is a conditional UPDATE
/// (WHERE Status = from), so of two concurrent callers (webhook, expiry job, admin) exactly one wins,
/// and every move writes a history row in the same transaction.
/// </summary>
public static class Transitions
{
    /// <summary>Moves the order from one status to another. Returns false if it was no longer in <paramref name="from"/>.</summary>
    /// <exception cref="InvalidOperationException">The move is not allowed by the order life cycle.</exception>
    public static Task<bool> Move(
        ShopDbContext db, int orderId, OrderStatus from, OrderStatus to, string changedBy, string? note = null)
    {
        Order.EnsureCanMove(from, to);
        return InTransaction(db, async () =>
        {
            var now = DateTime.UtcNow;
            var moved = await db.Orders
                .Where(o => o.Id == orderId && o.Status == from)
                .ExecuteUpdateAsync(s =>
                {
                    s.SetProperty(o => o.Status, to);
                    if (to == OrderStatus.Paid) s.SetProperty(o => o.PaidAt, now);
                });
            if (moved == 0) return false;

            db.OrderStatusChanges.Add(new OrderStatusChange
            {
                OrderId = orderId, From = from, To = to, ChangedBy = changedBy, Note = note, At = now,
            });
            await db.SaveChangesAsync();
            return true;
        });
    }

    /// <summary>
    /// A payment arrived for an order that was already cancelled (the expiry job beat the webhook).
    /// The status stays Cancelled; PaidAt marks it as "refund needed" for the admin order list.
    /// Returns false if the order isn't cancelled or the payment was already recorded.
    /// </summary>
    public static Task<bool> RecordLatePayment(ShopDbContext db, int orderId, string changedBy) => InTransaction(db, async () =>
    {
        var now = DateTime.UtcNow;
        var updated = await db.Orders
            .Where(o => o.Id == orderId && o.Status == OrderStatus.Cancelled && o.PaidAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.PaidAt, now));
        if (updated == 0) return false;

        db.OrderStatusChanges.Add(new OrderStatusChange
        {
            OrderId = orderId, From = OrderStatus.Cancelled, To = OrderStatus.Cancelled, ChangedBy = changedBy,
            Note = "Payment arrived after cancellation; refund needed.", At = now,
        });
        await db.SaveChangesAsync();
        return true;
    });

    /// <summary>Joins the caller's transaction (e.g. the webhook's, with its idempotency insert) or opens its own.</summary>
    public static async Task<bool> InTransaction(ShopDbContext db, Func<Task<bool>> work)
    {
        if (db.Database.CurrentTransaction is not null) return await work();

        await using var tx = await db.Database.BeginTransactionAsync();
        var result = await work();
        await tx.CommitAsync();
        return result;
    }
}
