# Pijaca

E-commerce platform with ERP sync and an AI layer (.NET 10, Angular, Azure). Work in progress; see [PLAN.md](PLAN.md).

## Run locally

```
docker compose up --build        # SQL Server, Shop.Api on :5080, Erp.Mock on :5090
cd src/Shop.Web && npm ci && npx ng serve   # http://localhost:4200, proxies /api to :5080
```

The API applies EF Core migrations and seeds the demo catalog (40 products, 5 categories) on startup
when `Database:MigrateOnStartup` is true (compose and Development).

To run the API outside Docker: `docker compose up -d sql`, then `dotnet run --project src/Shop.Api` (also on :5080).

### Payments

**Demo mode (default).** With no `Stripe:SecretKey` configured, checkout skips Stripe: it reserves the stock and opens
the order page, where a "Pay (demo)" button marks the order paid. Nothing is charged. The button calls
`POST /api/orders/{id}/demo-pay`, which runs the same code as the Stripe webhook (stock decrement, cart cleared) and
returns 404 as soon as a Stripe key is set.

**Stripe test mode (optional).** Set a test key and checkout goes to Stripe's hosted page instead. You need a Stripe
account in test mode and the [Stripe CLI](https://docs.stripe.com/stripe-cli):

```
stripe login
stripe listen --forward-to localhost:5080/webhooks/stripe     # prints a whsec_... signing secret
dotnet user-secrets --project src/Shop.Api set Stripe:SecretKey sk_test_...
dotnet user-secrets --project src/Shop.Api set Stripe:WebhookSecret whsec_...
```

For `docker compose`, put `STRIPE_SECRET_KEY` and `STRIPE_WEBHOOK_SECRET` in a git-ignored `.env` file instead.
Pay with test card `4242 4242 4242 4242`, any future date, any CVC. See `src/Shop.Api/appsettings.Development.example.json`.
Prices are charged in BAM; if a Stripe account can't charge BAM, set `Stripe:Currency` to `eur`.

## Tests

```
dotnet test    # needs Docker: integration tests start their own SQL Server container (Testcontainers)
```

## Notes

- Money is stored as integer fening (`long`), prices include 17% PDV.
- Catalog search is accent-insensitive (`hlace` finds `Hlače`) through a column collation.
- Checkout reserves stock with one conditional `UPDATE ... WHERE Stock - Reserved >= @q` per line, all lines or none,
  so parallel buyers can't oversell (tested with 20 parallel checkouts for 5 items).
- The Stripe webhook verifies the signature and records each event ID in `ProcessedWebhookEvents` in the same
  transaction as the order change, so a redelivered event does nothing. Unpaid orders release their stock when the
  session expires, or through a background job if that webhook never arrives.
- The cart lives on the server, keyed by the account or an anonymous `cart_id` cookie; a guest cart merges into the
  account cart on login.
