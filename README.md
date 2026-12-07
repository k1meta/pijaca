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
Run `dotnet run --project src/Erp.Mock` (:5160) next to it and set the same `Erp:WebhookSecret` (shop) and
`Shop:WebhookSecret` (ERP mock) with user-secrets or environment variables; see `appsettings.Development.example.json`.
The ERP mock's control page also needs `Erp:ControlPassword`.

### Admin

On startup the API creates the `Admin` and `Customer` roles and an admin account from `Admin:Email` / `Admin:Password`.
Locally (compose and Development) this is **admin@pijaca.local / Admin-Pijaca-1**. Log in and open "Administracija"
(`/admin`): order list with filters, order detail with status history and refund, product editing, a stock view and
the integration log (orders sent to the ERP, webhooks received, a retry button for failed deliveries).

### ERP and courier (Erp.Mock)

The ERP owns stock and prices; the shop owns orders. Open http://localhost:5090 for the ERP mock's control page
(Basic auth; locally **erp / erp-dev-password**, from `Erp:ControlUser` / `Erp:ControlPassword`):
change a SKU's stock or price (the shop updates within a second), and ship / deliver received orders (the shop's order
status follows). In compose the mock fails about 30% of incoming orders (`Erp__FailureRate`), half with a 500 and half
by saving the order and answering too late, to show the outbox retrying. In admin, stock and prices of existing
products are read-only; shipping and delivery come from the courier.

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
- Order status changes only through `Transitions.Move`: it checks the life cycle table on `Order`
  (`PendingPayment → Paid → Shipped → Delivered`, `Cancelled`, `Refunded`), changes the status with a conditional
  `UPDATE ... WHERE Status = @from` and writes an `OrderStatusChanges` row (who/what, when) in the same transaction.
- A payment that arrives after the expiry job cancelled the order is recorded and flagged "needs refund" for the admin.
  Refunds go through the Stripe refund API with an idempotency key; a refund before shipping puts the items back in stock.
- A database check constraint keeps `Stock >= Reserved`; an ERP stock update never goes below what open checkouts
  have reserved.
- **Outbox.** When an order becomes Paid, an `OutboxMessages` row is written in the same transaction, so the ERP hears
  about every paid order and only about paid orders. A background worker posts it through an `HttpClient` with the
  standard resilience handler (retries with backoff and jitter, attempt timeout, circuit breaker); a failed round is
  tried again later with a growing delay, and after 5 rounds the message is `Failed` with a retry button in admin.
  Delivery is at least once; the ERP dedupes on order number, which makes it exactly once (the control page counts
  repeat deliveries).
- **ERP mock access.** The control page and its API need Basic auth, and its writes need an `X-Requested-With`
  header that a cross-site form can't send (CSRF). The shop signs its orders with the same HMAC scheme and shared
  secret, so `POST /orders` only accepts the shop. With no password or secret configured, nothing gets in.
- **Inbound webhooks** from the ERP (`sku.updated`) and courier (`shipment.status`) carry
  `X-Signature: sha256=<HMAC-SHA256(body, shared secret)>`, checked in constant time (401 otherwise). Each event ID is
  stored in `InboundWebhooks` in the same transaction as its change, so a redelivery does nothing; the table is also
  the integration log. SKU updates carry a per-SKU version, so an older update arriving late is dropped.
