using Microsoft.EntityFrameworkCore;
using Shop.Api.Cart;
using Shop.Api.Data;

namespace Shop.Api.Orders;

public record OrderLineDto(string Sku, string NameBs, string NameEn, string? Size, string? Color, long UnitPriceFening, int Quantity);

public record OrderDto(
    Guid Id, string Number, string Status, string Email, DateTime CreatedAt,
    long TotalFening, long VatFening, IReadOnlyList<OrderLineDto> Lines);

public static class OrderEndpoints
{
    public static void MapOrders(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/orders");

        // The confirmation page. Knowing the random PublicId is the proof of access, for guests too.
        api.MapGet("/{publicId:guid}", async (Guid publicId, ShopDbContext db) =>
        {
            var order = await db.Orders.AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.PublicId == publicId);
            return order is null ? Results.NotFound() : Results.Ok(ToDto(order));
        });

        api.MapGet("", async (HttpContext http, ShopDbContext db) =>
        {
            var userId = http.User.UserId();
            var orders = await db.Orders.AsNoTracking().Include(o => o.Lines)
                .Where(o => o.UserId == userId)
                .OrderByDescending(o => o.Id)
                .ToListAsync();
            return orders.Select(ToDto).ToList();
        }).RequireAuthorization();
    }

    static OrderDto ToDto(Order o) => new(
        // SQL Server returns DateTime without a kind; mark it UTC so JSON carries the Z.
        o.PublicId, Order.FormatNumber(o.Id), o.Status.ToString(), o.Email, DateTime.SpecifyKind(o.CreatedAt, DateTimeKind.Utc), o.TotalFening, o.VatFening,
        o.Lines.OrderBy(l => l.Id)
            .Select(l => new OrderLineDto(l.Sku, l.NameBs, l.NameEn, l.Size, l.Color, l.UnitPriceFening, l.Quantity))
            .ToList());
}
