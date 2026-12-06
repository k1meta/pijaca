using Shop.Api.Catalog;

namespace Shop.Api.Cart;

// Named ShoppingCart so it doesn't clash with the Shop.Api.Cart namespace.
public class ShoppingCart
{
    public Guid Id { get; set; }

    // Set for a logged-in user's cart; null for an anonymous cart found through the cart_id cookie.
    public string? UserId { get; set; }

    public DateTime UpdatedAt { get; set; }
    public List<CartItem> Items { get; set; } = [];
}

public class CartItem
{
    public Guid CartId { get; set; }
    public int VariantId { get; set; }
    public ProductVariant Variant { get; set; } = null!;
    public int Quantity { get; set; }
}
