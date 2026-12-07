namespace Shop.Api.Orders;

// Stored as a string, so adding values needs no data migration.
public enum OrderStatus { PendingPayment, Paid, Shipped, Delivered, Cancelled, Refunded }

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
    public string? StripePaymentIntentId { get; set; }
    public DateTime CreatedAt { get; set; }

    // Set when a payment arrives, also on a Cancelled order (a late payment that needs a refund).
    public DateTime? PaidAt { get; set; }

    public List<OrderLine> Lines { get; set; } = [];
    public List<OrderStatusChange> History { get; set; } = [];

    public static string FormatNumber(int id) => $"PJ-{id:D6}";

    /// <summary>Reverse of FormatNumber: "PJ-000123" (or "123") to 123.</summary>
    public static int? ParseNumber(string text)
    {
        var t = text.Trim();
        if (t.StartsWith("PJ-", StringComparison.OrdinalIgnoreCase)) t = t[3..];
        return int.TryParse(t, out var id) && id > 0 ? id : null;
    }

    // The order life cycle. Transitions.Move is the only code that changes Status, and it checks this table first.
    static readonly Dictionary<OrderStatus, OrderStatus[]> Allowed = new()
    {
        [OrderStatus.PendingPayment] = [OrderStatus.Paid, OrderStatus.Cancelled],
        [OrderStatus.Paid] = [OrderStatus.Shipped, OrderStatus.Refunded],
        [OrderStatus.Shipped] = [OrderStatus.Delivered],
        [OrderStatus.Delivered] = [OrderStatus.Refunded], // a return
        [OrderStatus.Cancelled] = [OrderStatus.Refunded], // only after a late payment; the refund endpoint checks PaidAt
        [OrderStatus.Refunded] = [],
    };

    public static bool CanMove(OrderStatus from, OrderStatus to) => Allowed[from].Contains(to);

    /// <summary>A cancelled order can be refunded only if a payment arrived after all (PaidAt set).</summary>
    public static bool CanRefund(OrderStatus status, DateTime? paidAt) =>
        status == OrderStatus.Cancelled ? paidAt is not null : CanMove(status, OrderStatus.Refunded);

    public static void EnsureCanMove(OrderStatus from, OrderStatus to)
    {
        if (!CanMove(from, to))
            throw new InvalidOperationException($"An order can't go from {from} to {to}.");
    }
}

/// <summary>One row per status change: what changed, who or what changed it, and when.</summary>
public class OrderStatusChange
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public OrderStatus? From { get; set; }
    public OrderStatus To { get; set; }

    // An admin's email, or a system label such as "stripe-webhook" or "expiry-job".
    public required string ChangedBy { get; set; }
    public string? Note { get; set; }
    public DateTime At { get; set; }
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
