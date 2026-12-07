using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Shop.Api.Catalog;
using Shop.Api.Checkout;
using Shop.Api.Data;
using Shop.Api.Orders;
using Stripe;

namespace Shop.Api.Admin;

public record AdminOrderListItem(
    int Id, string Number, string Status, string Email, DateTime CreatedAt, long TotalFening, bool NeedsRefund);

public record StatusChangeDto(string? From, string To, string ChangedBy, string? Note, DateTime At);

public record AdminOrderDetail(
    int Id, Guid PublicId, string Number, string Status, string Email, bool HasAccount,
    DateTime CreatedAt, DateTime? PaidAt, long TotalFening, long VatFening, bool NeedsRefund,
    IReadOnlyList<string> Actions, IReadOnlyList<OrderLineDto> Lines, IReadOnlyList<StatusChangeDto> History);

public static class AdminEndpoints
{
    const int PageSize = 20;

    public static void MapAdmin(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin").RequireAuthorization(p => p.RequireRole(Roles.Admin));
        MapOrders(admin);
        admin.MapAdminProducts();
    }

    static void MapOrders(RouteGroupBuilder admin)
    {
        admin.MapGet("/orders", async (ShopDbContext db, string? status, string? q, bool needsRefund = false, int page = 1) =>
        {
            page = Math.Max(page, 1);
            var query = db.Orders.AsNoTracking();
            if (Enum.TryParse<OrderStatus>(status, out var s))
                query = query.Where(o => o.Status == s);
            if (needsRefund)
                query = query.Where(o => o.Status == OrderStatus.Cancelled && o.PaidAt != null);
            if (!string.IsNullOrWhiteSpace(q))
            {
                var term = q.Trim();
                var id = Order.ParseNumber(term);
                query = query.Where(o => o.Id == id || o.Email.Contains(term));
            }

            var total = await query.CountAsync();
            var rows = await query.OrderByDescending(o => o.Id).Skip((page - 1) * PageSize).Take(PageSize)
                .Select(o => new { o.Id, o.Status, o.Email, o.CreatedAt, o.TotalFening, o.PaidAt })
                .ToListAsync();
            var items = rows.Select(o => new AdminOrderListItem(
                o.Id, Order.FormatNumber(o.Id), o.Status.ToString(), o.Email, Utc(o.CreatedAt), o.TotalFening,
                NeedsRefund(o.Status, o.PaidAt))).ToList();
            return new PagedResult<AdminOrderListItem>(items, total, page, PageSize);
        });

        admin.MapGet("/orders/{id:int}", async (int id, ShopDbContext db) =>
            await Detail(db, id) is { } order ? Results.Ok(order) : Results.NotFound());

        admin.MapPost("/orders/{id:int}/ship", (int id, ShopDbContext db, ClaimsPrincipal user) =>
            Advance(db, id, OrderStatus.Shipped, user));

        // ponytail: set by hand until Phase 4's courier webhook reports deliveries.
        admin.MapPost("/orders/{id:int}/deliver", (int id, ShopDbContext db, ClaimsPrincipal user) =>
            Advance(db, id, OrderStatus.Delivered, user));

        admin.MapPost("/orders/{id:int}/refund", async (
            int id, ShopDbContext db, ClaimsPrincipal user, IConfiguration config, IServiceProvider services, ILogger<AdminOrderDetail> log) =>
        {
            var order = await db.Orders.Where(o => o.Id == id)
                .Select(o => new { o.Status, o.PaidAt, o.StripePaymentIntentId }).FirstOrDefaultAsync();
            if (order is null) return Results.NotFound();
            if (!Order.CanRefund(order.Status, order.PaidAt))
                return Results.Problem($"A {order.Status} order can't be refunded.", statusCode: StatusCodes.Status409Conflict);

            // Money first, then status. The idempotency key makes a retry (e.g. after a failed status update)
            // return the same Stripe refund instead of refunding twice. Demo-mode orders have no payment to refund.
            if (order.StripePaymentIntentId is not null && !CheckoutEndpoints.DemoMode(config))
            {
                try
                {
                    await new RefundService(services.GetRequiredService<IStripeClient>()).CreateAsync(
                        new RefundCreateOptions { PaymentIntent = order.StripePaymentIntentId },
                        new RequestOptions { IdempotencyKey = $"refund-{id}" });
                }
                catch (StripeException ex)
                {
                    log.LogError(ex, "Stripe refund for order {OrderId} failed", id);
                    return Results.Problem("The payment provider refused the refund: " + ex.Message, statusCode: StatusCodes.Status502BadGateway);
                }
            }

            // A refund before shipping puts the items back in stock; after delivery (a return) the admin decides.
            var by = Actor(user);
            var refunded = order.Status == OrderStatus.Paid
                ? await Reservations.RefundAndRestock(db, id, by)
                : await Transitions.Move(db, id, order.Status, OrderStatus.Refunded, by);
            return refunded ? Results.Ok(await Detail(db, id)) : ChangedMeanwhile();
        });
    }

    static async Task<IResult> Advance(ShopDbContext db, int id, OrderStatus to, ClaimsPrincipal user)
    {
        var from = await db.Orders.Where(o => o.Id == id).Select(o => (OrderStatus?)o.Status).FirstOrDefaultAsync();
        if (from is null) return Results.NotFound();
        if (!Order.CanMove(from.Value, to))
            return Results.Problem($"An order can't go from {from} to {to}.", statusCode: StatusCodes.Status409Conflict);

        return await Transitions.Move(db, id, from.Value, to, Actor(user))
            ? Results.Ok(await Detail(db, id))
            : ChangedMeanwhile();
    }

    static async Task<AdminOrderDetail?> Detail(ShopDbContext db, int id)
    {
        var o = await db.Orders.AsNoTracking().Include(x => x.Lines).Include(x => x.History)
            .AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id);
        if (o is null) return null;

        var actions = new List<string>();
        if (Order.CanMove(o.Status, OrderStatus.Shipped)) actions.Add("ship");
        if (Order.CanMove(o.Status, OrderStatus.Delivered)) actions.Add("deliver");
        if (Order.CanRefund(o.Status, o.PaidAt)) actions.Add("refund");

        return new AdminOrderDetail(
            o.Id, o.PublicId, Order.FormatNumber(o.Id), o.Status.ToString(), o.Email, o.UserId is not null,
            Utc(o.CreatedAt), o.PaidAt is { } paid ? Utc(paid) : null, o.TotalFening, o.VatFening,
            NeedsRefund(o.Status, o.PaidAt), actions,
            o.Lines.OrderBy(l => l.Id)
                .Select(l => new OrderLineDto(l.Sku, l.NameBs, l.NameEn, l.Size, l.Color, l.UnitPriceFening, l.Quantity)).ToList(),
            o.History.OrderBy(h => h.Id)
                .Select(h => new StatusChangeDto(h.From?.ToString(), h.To.ToString(), h.ChangedBy, h.Note, Utc(h.At))).ToList());
    }

    static bool NeedsRefund(OrderStatus status, DateTime? paidAt) => status == OrderStatus.Cancelled && paidAt is not null;

    static string Actor(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.Email) ?? "admin";

    // SQL Server returns DateTime without a kind; mark it UTC so JSON carries the Z.
    static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);

    static IResult ChangedMeanwhile() =>
        Results.Problem("The order changed in the meantime. Reload and try again.", statusCode: StatusCodes.Status409Conflict);
}
