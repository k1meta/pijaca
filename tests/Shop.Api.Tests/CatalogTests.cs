using System.Net;
using System.Net.Http.Json;
using Shop.Api.Catalog;

namespace Shop.Api.Tests;

[Collection(nameof(ApiCollection))]
public class CatalogTests(ApiFactory factory)
{
    readonly HttpClient _client = factory.CreateClient();

    Task<PagedResult<ProductListItem>?> List(string query) =>
        _client.GetFromJsonAsync<PagedResult<ProductListItem>>("/api/products" + query);

    [Fact]
    public async Task Categories_lists_the_five_seeded_categories()
    {
        var categories = await _client.GetFromJsonAsync<List<CategoryDto>>("/api/categories");

        Assert.Equal(["jakne", "majice", "hlace", "obuca", "oprema"], categories!.Select(c => c.Slug));
    }

    [Fact]
    public async Task Products_are_paged()
    {
        var first = await List("?page=1&pageSize=12");
        var last = await List("?page=4&pageSize=12");

        Assert.Equal(40, first!.Total);
        Assert.Equal(12, first.Items.Count);
        Assert.Equal(4, last!.Items.Count);
        Assert.Empty(first.Items.Select(i => i.Slug).Intersect(last.Items.Select(i => i.Slug)));
    }

    [Fact]
    public async Task Products_filter_by_category()
    {
        var page = await List("?category=obuca&pageSize=48");

        Assert.Equal(8, page!.Total);
        Assert.All(page.Items, i => Assert.Equal("obuca", i.CategorySlug));
    }

    [Fact]
    public async Task Search_matches_names_and_ignores_accents()
    {
        var jakna = await List("?q=jakna&pageSize=48");
        var hlace = await List("?q=hlace&pageSize=48");

        Assert.Contains(jakna!.Items, i => i.Slug == "skijaska-jakna-alpina");
        Assert.Contains(hlace!.Items, i => i.Slug == "kisne-hlace-una"); // stored as "Kišne hlače Una"
    }

    [Fact]
    public async Task Product_detail_has_variants_with_price_override()
    {
        var product = await _client.GetFromJsonAsync<ProductDetail>("/api/products/skijaska-jakna-alpina");

        Assert.Equal("Alpina Ski Jacket", product!.NameEn);
        Assert.Equal(8, product.Variants.Count); // 2 colors x 4 sizes
        Assert.All(product.Variants.Where(v => v.Size == "XL"), v => Assert.Equal(product.PriceFening + 1000, v.PriceFening));
    }

    [Fact]
    public async Task Unknown_product_returns_404()
    {
        var response = await _client.GetAsync("/api/products/does-not-exist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
