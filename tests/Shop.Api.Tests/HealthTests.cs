namespace Shop.Api.Tests;

[Collection(nameof(ApiCollection))]
public class HealthTests(ApiFactory factory)
{
    [Fact]
    public async Task Health_returns_healthy()
    {
        var response = await factory.CreateClient().GetAsync("/health");

        response.EnsureSuccessStatusCode();
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}
