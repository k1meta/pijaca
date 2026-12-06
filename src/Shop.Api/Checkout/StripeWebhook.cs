using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Shop.Api.Data;
using Stripe;
using Stripe.Checkout;

namespace Shop.Api.Checkout;

public class ProcessedWebhookEvent
{
    public required string EventId { get; set; }
    public DateTime ProcessedAt { get; set; }
}

public static class StripeWebhook
{
    public static void MapStripeWebhook(this IEndpointRouteBuilder app)
    {
        app.MapPost("/webhooks/stripe", async (HttpRequest request, ShopDbContext db, IConfiguration config, ILogger<ProcessedWebhookEvent> log) =>
        {
            var json = await new StreamReader(request.Body).ReadToEndAsync();
            Event stripeEvent;
            try
            {
                stripeEvent = EventUtility.ConstructEvent(
                    json, request.Headers["Stripe-Signature"], config["Stripe:WebhookSecret"], throwOnApiVersionMismatch: false);
            }
            catch (StripeException)
            {
                return Results.BadRequest();
            }

            if (stripeEvent.Type is not (EventTypes.CheckoutSessionCompleted or EventTypes.CheckoutSessionExpired)
                || stripeEvent.Data.Object is not Session session
                || !Guid.TryParse(session.ClientReferenceId, out var publicId))
                return Results.Ok();

            // Idempotency: the event ID is inserted in the same transaction as the state change.
            // A duplicate key means this event was processed before, so nothing else happens.
            await using var tx = await db.Database.BeginTransactionAsync();
            db.ProcessedWebhookEvents.Add(new ProcessedWebhookEvent { EventId = stripeEvent.Id, ProcessedAt = DateTime.UtcNow });
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2627 or 2601 })
            {
                return Results.Ok();
            }

            var orderId = await db.Orders.Where(o => o.PublicId == publicId).Select(o => (int?)o.Id).FirstOrDefaultAsync();
            if (orderId is null)
                log.LogWarning("Stripe event {EventId} refers to unknown order {PublicId}", stripeEvent.Id, publicId);
            else if (stripeEvent.Type == EventTypes.CheckoutSessionCompleted)
            {
                // ponytail: if the expiry job cancelled the order first, the customer paid for released stock.
                // Logged for now; Phase 3's admin refund button resolves it.
                if (!await Reservations.MarkPaid(db, orderId.Value))
                    log.LogWarning("Order {OrderId} was paid but is no longer pending; refund needed", orderId);
            }
            else
                await Reservations.CancelAndRelease(db, orderId.Value);

            await tx.CommitAsync();
            return Results.Ok();
        });
    }
}
