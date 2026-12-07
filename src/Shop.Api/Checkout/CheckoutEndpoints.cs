using System.Net.Mail;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Shop.Api.Cart;
using Shop.Api.Data;
using Shop.Api.Orders;
using Stripe;
using Stripe.Checkout;

namespace Shop.Api.Checkout;

public record CheckoutRequest(string? Email);

public record CheckoutResponse(string Url);

public record OutOfStock(string Sku, string NameBs, string NameEn, int Available);

public static class CheckoutEndpoints
{
    // Stripe accepts expires_at from 30 minutes after creation; one extra minute covers clock skew and request time.
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(31);

    public static void MapCheckout(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/checkout", async (
            CheckoutRequest body, HttpContext http, ShopDbContext db, IConfiguration config, ILogger<CheckoutRequest> log) =>
        {
            var userId = http.User.UserId();
            var email = userId is null ? body.Email?.Trim() : http.User.FindFirstValue(ClaimTypes.Email);
            if (string.IsNullOrEmpty(email) || email.Length > 256 || !MailAddress.TryCreate(email, out _))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["A valid email is required."] });

            var cart = await CartEndpoints.GetCart(http, db, create: false);
            var lines = cart is null ? [] : await CartEndpoints.LoadLines(db, cart.Id);
            if (lines.Count == 0)
                return Results.Problem("The cart is empty.", statusCode: StatusCodes.Status400BadRequest);

            var total = lines.Sum(l => l.UnitPriceFening * l.Quantity);
            var order = new Order
            {
                PublicId = Guid.NewGuid(),
                Status = OrderStatus.PendingPayment,
                Email = email,
                UserId = userId,
                CartId = cart!.Id,
                TotalFening = total,
                VatFening = Money.VatFromGross(total),
                CreatedAt = DateTime.UtcNow,
                Lines = lines.Select(l => new OrderLine
                {
                    VariantId = l.VariantId, Sku = l.Sku, NameBs = l.NameBs, NameEn = l.NameEn,
                    Size = l.Size, Color = l.Color, UnitPriceFening = l.UnitPriceFening, Quantity = l.Quantity,
                }).ToList(),
            };

            // Reserve every line or none. Locking rows in VariantId order keeps two carts from deadlocking.
            await using (var tx = await db.Database.BeginTransactionAsync())
            {
                foreach (var line in lines.OrderBy(l => l.VariantId))
                {
                    if (!await Reservations.TryReserve(db, line.VariantId, line.Quantity))
                    {
                        var available = await db.ProductVariants.Where(v => v.Id == line.VariantId)
                            .Select(v => v.Stock - v.Reserved).SingleAsync();
                        return Results.Conflict(new OutOfStock(line.Sku, line.NameBs, line.NameEn, available));
                    } // leaving the block without Commit rolls back the reservations made so far
                }
                db.Orders.Add(order);
                await db.SaveChangesAsync();
                await tx.CommitAsync();
            }

            if (DemoMode(config))
                return Results.Ok(new CheckoutResponse($"/order/{order.PublicId}?demo=1"));

            try
            {
                var stripe = http.RequestServices.GetRequiredService<IStripeClient>();
                var session = await new SessionService(stripe).CreateAsync(SessionOptions(order, config));
                order.StripeSessionId = session.Id;
                await db.SaveChangesAsync();
                return Results.Ok(new CheckoutResponse(session.Url));
            }
            catch (Exception ex) // any failure (Stripe error, network, bad config) must not leave stock reserved
            {
                log.LogError(ex, "Stripe session for order {OrderId} failed; releasing its reservation", order.Id);
                await Reservations.CancelAndRelease(db, order.Id, "checkout");
                return Results.Problem("The payment provider is unavailable. Please try again.", statusCode: StatusCodes.Status502BadGateway);
            }
        });

        // Demo payment: the order page's "Pay (demo)" button. Runs the same MarkPaid as the Stripe webhook.
        // ponytail: anyone holding the order link can "pay" for free, so stock really drops; fine for a demo shop,
        // and the endpoint is gone (404) as soon as a Stripe key is configured.
        app.MapPost("/api/orders/{publicId:guid}/demo-pay", async (Guid publicId, ShopDbContext db, IConfiguration config) =>
        {
            if (!DemoMode(config)) return Results.NotFound();
            var orderId = await db.Orders.Where(o => o.PublicId == publicId).Select(o => (int?)o.Id).FirstOrDefaultAsync();
            if (orderId is null) return Results.NotFound();
            return await Reservations.MarkPaid(db, orderId.Value, "demo-pay")
                ? Results.NoContent()
                : Results.Problem("The order is no longer awaiting payment.", statusCode: StatusCodes.Status409Conflict);
        });
    }

    /// <summary>No Stripe key configured: checkout skips Stripe and the order page takes a demo payment instead.</summary>
    public static bool DemoMode(IConfiguration config) => string.IsNullOrEmpty(config["Stripe:SecretKey"]);

    static SessionCreateOptions SessionOptions(Order order, IConfiguration config)
    {
        var frontend = config["Frontend:BaseUrl"]?.TrimEnd('/');
        // BAM by default; Stripe:Currency=eur is the fallback if an account can't charge BAM.
        var currency = config["Stripe:Currency"] ?? "bam";
        return new SessionCreateOptions
        {
            Mode = "payment",
            // Card only: a card payment is settled when checkout.session.completed arrives, so no async-payment events are needed.
            AllowedPaymentMethodTypes = ["card"],
            ClientReferenceId = order.PublicId.ToString(),
            CustomerEmail = order.Email,
            ExpiresAt = DateTime.UtcNow + SessionLifetime,
            SuccessUrl = $"{frontend}/order/{order.PublicId}",
            CancelUrl = $"{frontend}/cart",
            LineItems = order.Lines.Select(l => new SessionLineItemOptions
            {
                Quantity = l.Quantity,
                PriceData = new SessionLineItemPriceDataOptions
                {
                    Currency = currency,
                    UnitAmount = l.UnitPriceFening,
                    ProductData = new SessionLineItemPriceDataProductDataOptions
                    {
                        Name = string.Join(" · ", new[] { l.NameBs, l.Color, l.Size }.Where(x => !string.IsNullOrEmpty(x))),
                    },
                },
            }).ToList(),
        };
    }
}
