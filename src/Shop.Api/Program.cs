using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Shop.Api.Cart;
using Shop.Api.Catalog;
using Shop.Api.Checkout;
using Shop.Api.Data;
using Shop.Api.Orders;
using Stripe;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddDbContext<ShopDbContext>(o => o
    .UseSqlServer(builder.Configuration.GetConnectionString("Shop"))
    .UseSeeding((db, _) => SeedData.Seed(db))
    .UseAsyncSeeding((db, _, ct) => SeedData.SeedAsync(db, ct)));

// Cookie sign-in through the built-in Identity endpoints (/api/auth/register, /api/auth/login?useCookies=true).
builder.Services.AddAuthorization();
builder.Services.AddIdentityApiEndpoints<IdentityUser>().AddEntityFrameworkStores<ShopDbContext>();

// Resolved only when a checkout goes to Stripe; with no Stripe:SecretKey the shop runs in demo-payment mode.
builder.Services.AddSingleton<IStripeClient>(sp => new StripeClient(sp.GetRequiredService<IConfiguration>()["Stripe:SecretKey"]));
builder.Services.AddHostedService<ExpireUnpaidOrders>();

var app = builder.Build();

// ponytail: migrate on startup for local dev and tests only; production runs an EF migration bundle from CI (Phase 6).
if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<ShopDbContext>().Database.MigrateAsync();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// ponytail: no UseHttpsRedirection; TLS terminates at the App Service front end / dev proxy.
app.MapHealthChecks("/health");
app.MapCatalog();
app.MapCart();
app.MapCheckout();
app.MapOrders();
app.MapStripeWebhook();

var auth = app.MapGroup("/api/auth");
auth.MapIdentityApi<IdentityUser>();
auth.MapPost("/logout", async (SignInManager<IdentityUser> signIn) =>
{
    await signIn.SignOutAsync();
    return Results.NoContent();
}).RequireAuthorization();

app.Run();
