namespace Shop.Api.Catalog;

public class Category
{
    public int Id { get; set; }
    public required string Slug { get; set; }
    public required string NameBs { get; set; }
    public required string NameEn { get; set; }
    public List<Product> Products { get; set; } = [];
}

public class Product
{
    public int Id { get; set; }
    public int CategoryId { get; set; }
    public Category Category { get; set; } = null!;
    public required string Slug { get; set; }
    public required string NameBs { get; set; }
    public required string NameEn { get; set; }
    public required string DescriptionBs { get; set; }
    public required string DescriptionEn { get; set; }

    // Gross price in fening (1 KM = 100 fening), 17% PDV already included.
    public long PriceFening { get; set; }

    // "Deleted" in admin. Ordered variants can't be deleted, so a product is hidden instead (global query filter).
    public bool IsHidden { get; set; }

    public List<ProductVariant> Variants { get; set; } = [];
    public List<ProductImage> Images { get; set; } = [];
}

public class ProductVariant
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public required string Sku { get; set; }
    public string? Size { get; set; }
    public string? Color { get; set; }

    // Gross price in fening; null means the product's base price.
    public long? PriceOverrideFening { get; set; }

    // Set by the ERP, which owns stock and prices; the shop only moves it for its own orders.
    public int Stock { get; set; }
    public int Reserved { get; set; }

    // Version of the last ERP update applied; an older update arriving late is ignored.
    public long ErpVersion { get; set; }
}

public class ProductImage
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public required string Url { get; set; }
    public int SortOrder { get; set; }
}
