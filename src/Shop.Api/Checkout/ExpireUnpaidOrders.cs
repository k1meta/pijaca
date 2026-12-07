using Microsoft.EntityFrameworkCore;
using Shop.Api.Data;
using Shop.Api.Orders;

namespace Shop.Api.Checkout;

/// <summary>
/// Fallback for checkout.session.expired: releases reservations of orders still unpaid well after
/// their Stripe session expired (webhook lost, or session creation never finished).
/// </summary>
public class ExpireUnpaidOrders(IServiceScopeFactory scopes, ILogger<ExpireUnpaidOrders> log) : BackgroundService
{
    // Session lifetime plus a grace period, so a late checkout.session.completed still wins over this job.
    public static readonly TimeSpan MaxAge = CheckoutEndpoints.SessionLifetime + TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ShopDbContext>();
                var released = await Run(db, DateTime.UtcNow - MaxAge);
                if (released > 0) log.LogInformation("Released {Count} unpaid orders", released);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Expiring unpaid orders failed");
            }
        }
    }

    /// <summary>Cancels pending orders created before the cutoff and releases their stock. Returns how many.</summary>
    public static async Task<int> Run(ShopDbContext db, DateTime createdBefore)
    {
        var ids = await db.Orders
            .Where(o => o.Status == OrderStatus.PendingPayment && o.CreatedAt < createdBefore)
            .Select(o => o.Id)
            .ToListAsync();

        var released = 0;
        foreach (var id in ids)
            if (await Reservations.CancelAndRelease(db, id, "expiry-job")) released++;
        return released;
    }
}
