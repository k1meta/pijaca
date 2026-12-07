using Microsoft.EntityFrameworkCore;
using Shop.Api.Data;
using Shop.Api.Orders;
using Shop.Api.Sync;

namespace Shop.Api.Checkout;

/// <summary>
/// Stock reservation and order payment state, each step a single conditional UPDATE.
/// SQL Server locks the row for the UPDATE, so two buyers can never both take the last item,
/// and two callers (webhook, expiry job) can never both move the same order out of PendingPayment.
/// </summary>
public static class Reservations
{
    /// <summary>Reserves stock if enough is available. Run inside the checkout transaction.</summary>
    public static async Task<bool> TryReserve(ShopDbContext db, int variantId, int quantity) =>
        await db.ProductVariants
            .Where(v => v.Id == variantId && v.Stock - v.Reserved >= quantity)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.Reserved, v => v.Reserved + quantity)) == 1;

    /// <summary>
    /// PendingPayment to Paid: the reservation becomes a stock decrement, the ordered items leave the cart,
    /// and the order is queued for the ERP (outbox), all in one transaction.
    /// Returns false when the order was no longer pending (already paid or already cancelled).
    /// </summary>
    public static Task<bool> MarkPaid(ShopDbContext db, int orderId, string changedBy) => Transitions.InTransaction(db, async () =>
    {
        if (!await Transitions.Move(db, orderId, OrderStatus.PendingPayment, OrderStatus.Paid, changedBy)) return false;

        var lines = await Lines(db, orderId);
        foreach (var (variantId, quantity) in lines)
            await db.ProductVariants.Where(v => v.Id == variantId).ExecuteUpdateAsync(s => s
                .SetProperty(v => v.Stock, v => v.Stock - quantity)
                .SetProperty(v => v.Reserved, v => v.Reserved - quantity));

        var cartId = await db.Orders.Where(o => o.Id == orderId).Select(o => o.CartId).SingleAsync();
        var variantIds = lines.Select(l => l.VariantId).ToList();
        await db.CartItems.Where(i => i.CartId == cartId && variantIds.Contains(i.VariantId)).ExecuteDeleteAsync();
        await ErpOutbox.Enqueue(db, orderId);
        return true;
    });

    /// <summary>PendingPayment to Cancelled, releasing the reservation. Returns false when the order was no longer pending.</summary>
    public static Task<bool> CancelAndRelease(ShopDbContext db, int orderId, string changedBy) => Transitions.InTransaction(db, async () =>
    {
        if (!await Transitions.Move(db, orderId, OrderStatus.PendingPayment, OrderStatus.Cancelled, changedBy)) return false;

        foreach (var (variantId, quantity) in await Lines(db, orderId))
            await db.ProductVariants.Where(v => v.Id == variantId)
                .ExecuteUpdateAsync(s => s.SetProperty(v => v.Reserved, v => v.Reserved - quantity));
        return true;
    });

    /// <summary>Paid to Refunded before shipping: the sold items go back into stock.</summary>
    public static Task<bool> RefundAndRestock(ShopDbContext db, int orderId, string changedBy) => Transitions.InTransaction(db, async () =>
    {
        if (!await Transitions.Move(db, orderId, OrderStatus.Paid, OrderStatus.Refunded, changedBy)) return false;

        foreach (var (variantId, quantity) in await Lines(db, orderId))
            await db.ProductVariants.Where(v => v.Id == variantId)
                .ExecuteUpdateAsync(s => s.SetProperty(v => v.Stock, v => v.Stock + quantity));
        return true;
    });

    static async Task<List<(int VariantId, int Quantity)>> Lines(ShopDbContext db, int orderId) =>
        (await db.OrderLines.Where(l => l.OrderId == orderId).Select(l => new { l.VariantId, l.Quantity }).ToListAsync())
        .Select(l => (l.VariantId, l.Quantity)).ToList();
}
