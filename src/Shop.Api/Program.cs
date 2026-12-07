using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Shop.Api.Admin;
using Shop.Api.Cart;
using Shop.Api.Catalog;
using Shop.Api.Checkout;
using Shop.Api.Data;
using Shop.Api.Orders;
using Shop.Api.Sync;
using Stripe;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddDbContext<ShopDbContext>(o => o
    .UseSqlServer(builder.Configuration.GetConnectionString("Shop"))
    // Hidden products' variants are wanted through the variant (stock updates for orders already placed),
    // so the Product query filter deliberately has no matching filter on ProductVariant.
    .ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning))
    .UseSeeding((db, _) => SeedData.Seed(db))
    .UseAsyncSeeding((db, _, ct) => SeedData.SeedAsync(db, ct)));

// Cookie sign-in through the built-in Identity endpoints (/api/auth/register, /api/auth/login?useCookies=true).
builder.Services.AddAuthorization();
// AddRoles puts the user's roles into the cookie as role claims.
builder.Services.AddIdentityApiEndpoints<IdentityUser>().AddRoles<IdentityRole>().AddEntityFrameworkStores<ShopDbContext>();

// Resolved only when a checkout goes to Stripe; with no Stripe:SecretKey the shop runs in demo-payment mode.
builder.Services.AddSingleton<IStripeClient>(sp => new StripeClient(sp.GetRequiredService<IConfiguration>()["Stripe:SecretKey"]));
builder.Services.AddHostedService<ExpireUnpaidOrders>();

// The ERP client retries with exponential backoff and jitter, times out each attempt and breaks the circuit
// when the ERP keeps failing; Erp:Resilience can tune all of it (Retry, AttemptTimeout, CircuitBreaker, ...).
builder.Services.AddHttpClient(ErpOutbox.ClientName, c => c.BaseAddress = new Uri(builder.Configuration["Erp:BaseUrl"] ?? "http://localhost:5160"))
    .AddStandardResilienceHandler(o => builder.Configuration.GetSection("Erp:Resilience").Bind(o));
builder.Services.AddHostedService<ErpOutbox>();

var app = builder.Build();

// ponytail: migrate on startup for local dev and tests only; production runs an EF migration bundle from CI (Phase 6).
if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<ShopDbContext>().Database.MigrateAsync();
}

using (var scope = app.Services.CreateScope())
    await AdminSeed.Run(scope.ServiceProvider, app.Configuration);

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
app.MapErpWebhook();
app.MapAdmin();

var auth = app.MapGroup("/api/auth");
auth.MapIdentityApi<IdentityUser>();
auth.MapPost("/logout", async (SignInManager<IdentityUser> signIn) =>
{
    await signIn.SignOutAsync();
    return Results.NoContent();
}).RequireAuthorization();

// The header's "who am I": 401 for guests.
auth.MapGet("/me", (ClaimsPrincipal user) =>
    new { email = user.FindFirstValue(ClaimTypes.Email), isAdmin = user.IsInRole(Roles.Admin) }).RequireAuthorization();

app.Run();
