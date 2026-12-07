using Shop.Api.Orders;

namespace Shop.Api.Tests;

// Plain unit tests: no container needed.
public class OrderStatusTests
{
    static readonly HashSet<(OrderStatus, OrderStatus)> Legal =
    [
        (OrderStatus.PendingPayment, OrderStatus.Paid),
        (OrderStatus.PendingPayment, OrderStatus.Cancelled),
        (OrderStatus.Paid, OrderStatus.Shipped),
        (OrderStatus.Paid, OrderStatus.Refunded),
        (OrderStatus.Shipped, OrderStatus.Delivered),
        (OrderStatus.Delivered, OrderStatus.Refunded),
        (OrderStatus.Cancelled, OrderStatus.Refunded),
    ];

    public static TheoryData<OrderStatus, OrderStatus> AllPairs()
    {
        var data = new TheoryData<OrderStatus, OrderStatus>();
        foreach (var from in Enum.GetValues<OrderStatus>())
        foreach (var to in Enum.GetValues<OrderStatus>())
            data.Add(from, to);
        return data;
    }

    [Theory]
    [MemberData(nameof(AllPairs))]
    public void Only_life_cycle_moves_are_allowed(OrderStatus from, OrderStatus to)
    {
        if (Legal.Contains((from, to)))
            Order.EnsureCanMove(from, to);
        else
            Assert.Throws<InvalidOperationException>(() => Order.EnsureCanMove(from, to));
    }

    [Fact]
    public void A_cancelled_order_is_refundable_only_after_a_late_payment()
    {
        Assert.False(Order.CanRefund(OrderStatus.Cancelled, paidAt: null));
        Assert.True(Order.CanRefund(OrderStatus.Cancelled, paidAt: DateTime.UtcNow));
        Assert.False(Order.CanRefund(OrderStatus.Shipped, paidAt: DateTime.UtcNow));
        Assert.True(Order.CanRefund(OrderStatus.Paid, paidAt: DateTime.UtcNow));
    }

    [Theory]
    [InlineData("PJ-000123", 123)]
    [InlineData("pj-42", 42)]
    [InlineData(" 7 ", 7)]
    [InlineData("kupac@example.com", null)]
    [InlineData("PJ-0", null)]
    public void Order_numbers_parse(string text, int? id) => Assert.Equal(id, Order.ParseNumber(text));
}
