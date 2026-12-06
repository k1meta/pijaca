namespace Shop.Api.Orders;

// Phase 3 adds Shipped, Delivered and Refunded and moves all transitions into one method on Order.
// Stored as a string, so adding values needs no data migration.
public enum OrderStatus { PendingPayment, Paid, Cancelled }

public class Order
{
    public int Id { get; set; }

    // Unguessable ID for the confirmation URL, so a guest can view their order without an account.
    public Guid PublicId { get; set; }

    public OrderStatus Status { get; set; }
    public required string Email { get; set; }
    public string? UserId { get; set; }

    // The cart the order came from; its ordered items are removed once the order is paid.
    public Guid? CartId { get; set; }

    // Gross amounts in fening; VatFening is the 17% PDV contained in TotalFening.
    public long TotalFening { get; set; }
    public long VatFening { get; set; }

    public string? StripeSessionId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? PaidAt { get; set; }
    public List<OrderLine> Lines { get; set; } = [];

    public static string FormatNumber(int id) => $"PJ-{id:D6}";
}

// A snapshot of the product at checkout time; later catalog edits don't change past orders.
public class OrderLine
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int VariantId { get; set; }
    public required string Sku { get; set; }
    public required string NameBs { get; set; }
    public required string NameEn { get; set; }
    public string? Size { get; set; }
    public string? Color { get; set; }
    public long UnitPriceFening { get; set; }
    public int Quantity { get; set; }
}

public static class Money
{
    public const int VatPercent = 17;

    /// <summary>The PDV contained in a gross amount, rounded to the nearest fening: gross * 17 / 117.</summary>
    public static long VatFromGross(long grossFening) =>
        (grossFening * VatPercent + (100 + VatPercent) / 2) / (100 + VatPercent);
}
