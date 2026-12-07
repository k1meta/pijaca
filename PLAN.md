# Pijaca: E-commerce Platform with ERP Sync and AI Layer

Work plan for a coding agent. Read the whole file before starting.

## Goal

Build a portfolio project for a freelance developer application at ZenDev, a Swedish-Bosnian software agency that does e-commerce, system integrations and .NET + Angular work. The project must show:

1. A real e-commerce flow (catalog, cart, payment, orders)
2. Integration with an external business system (ERP), done reliably
3. Practical AI features (semantic search, support agent with tool calls)
4. Cloud deployment on Azure with CI/CD and tests

**A deployed, working demo matters more than feature count.** Ship each phase end to end before starting the next.

## Owner context

- Owner: Emin Ćenanović (GitHub @k1meta), software engineering student in Sarajevo
- Already comfortable with: C#, ASP.NET Core, Angular, SignalR, xUnit + Testcontainers, GitHub Actions, Docker, Kubernetes, Python, Claude API tool-calling agents
- New to: Azure, SQL Server / Azure SQL, Stripe, e-commerce domain

## Tech stack (fixed, do not swap without asking)

| Area | Choice |
|---|---|
| Backend | ASP.NET Core Web API, current LTS .NET (.NET 10), C# |
| ORM / DB | EF Core + SQL Server (local Docker container), Azure SQL in production |
| Frontend | Angular (current stable), standalone components, Angular Material or plain SCSS |
| Auth | ASP.NET Core Identity, roles `Customer` and `Admin` |
| Payments | Stripe Checkout (hosted page), test mode only |
| Resilience | `Microsoft.Extensions.Http.Resilience` (built on Polly) |
| AI | Claude API (Anthropic .NET SDK or raw HttpClient) for chat and text generation; an embeddings API (Voyage AI or OpenAI) for search |
| Tests | xUnit + Testcontainers (MsSql) |
| CI/CD | GitHub Actions |
| Hosting | Azure App Service (API + ERP mock), Azure Static Web Apps (Angular), Azure SQL (free offer / serverless) |

## Engineering rules

- **Keep it simple.** No Clean Architecture onion with 4 projects, no MediatR, no repository-over-EF-Core, no generic base classes. Use feature folders inside one API project.
- Ask before adding any NuGet/npm dependency that isn't listed above.
- Money is stored as integers in minor units (`long PriceFening`), never `decimal` floats passed around loosely, never `double`.
- Currency: BAM. Prices are shown with 17% PDV (VAT) included, and the VAT amount is shown on the order summary. If Stripe test mode rejects BAM, fall back to EUR and note it in the README.
- Secrets only from configuration / user-secrets / Azure App Settings. Never commit keys. Provide `appsettings.Development.example.json`.
- Every webhook endpoint verifies a signature and is idempotent.
- Commit after each completed task with a clear message. One phase = one PR-sized chunk.
- When something is a deliberate shortcut, leave a short comment naming the limit and the upgrade path.

## Repository layout

```
/src
  Shop.Api/          ASP.NET Core API (feature folders: Catalog, Cart, Checkout, Orders, Admin, Sync, Ai)
  Shop.Web/          Angular app (storefront + /admin routes)
  Erp.Mock/          Minimal API simulating the client's ERP and a courier (own SQLite DB)
/tests
  Shop.Api.Tests/    xUnit + Testcontainers integration tests
docker-compose.yml   SQL Server, Shop.Api, Erp.Mock
README.md
PLAN.md              this file
```

## Where we left off (2026-12-07)

- Phases 0, 1 and 2 are done and merged to `main` (PRs #1, #2 and #3). CI is green.
- **Phase 3 (orders and admin)** is done and merged to `main` (PR #4, CI green): state machine + status history, roles and
  a seeded admin, admin API and pages, the late-payment refund case. 68 tests pass (36 of them the unit-tested
  transition table).
- **Phase 4 (ERP and courier)** is done and merged to `main` (PR #5, CI green): Erp.Mock (SQLite, simulated failures, signed
  webhooks, control page on :5090), outbox + resilient worker, HMAC-verified idempotent inbound webhooks with per-SKU
  versions, integration log page. Admin stock/price edits on existing products are locked; the admin ship/deliver
  buttons are gone (the courier drives them). Erp.Mock is locked down: Basic auth (`Erp:ControlPassword`) plus a
  CSRF header on the control page, and the shop's `POST /orders` must carry the shared-secret HMAC; it fails closed.
  82 tests pass (4 in the new `tests/Erp.Mock.Tests`). Next: Phase 5, AI layer.
- Phase 4 shortcuts (commented in code): one outbox worker instance; refunds after payment are not sent to the ERP;
  the mock's outbound webhooks are fire-once; one webhook endpoint and secret for ERP and courier (and for both
  directions); no lockout on wrong control passwords, so use a long random one in Phase 6.
- **Payments decision (2026-12-07):** the demo takes no real payments. With no `Stripe:SecretKey` the shop runs in
  demo-payment mode: checkout opens the order page with a "Pay (demo)" button (`POST /api/orders/{id}/demo-pay`, same
  `MarkPaid` as the webhook). The Stripe Checkout + webhook code stays and switches on when a key is set; a run with
  real Stripe test keys was never done and is not planned. 20 integration tests pass.
- Phase 2 items carried into Phase 3 (roles + admin seed, refund for a payment after expiry) are done.
- Local dev: `docker compose up --build` rebuilds the API container. To run the API with `dotnet run`, stop the
  compose `shop-api` container first: both use port 5080.

## Phases

### Phase 0: Setup

- [x] Solution, three projects, test project, `.gitignore`, `.editorconfig`
- [x] `docker-compose.yml` with SQL Server (`mcr.microsoft.com/mssql/server`), API and ERP mock
- [x] GitHub Actions workflow: restore, build, test (backend), build (Angular) on every push/PR
- [x] Health endpoint `/health` on both APIs

**Done when:** `docker compose up` runs everything locally and CI is green.

### Phase 1: Catalog

- [x] Entities: `Category`, `Product` (name, slug, description BS + EN, base price), `ProductVariant` (SKU, size/color, price override, `Stock`, `Reserved`), `ProductImage` (URL only)
- [x] EF Core migrations + seed data: ~40 products in 5 categories (clothing/outdoor shop works well with variants)
- [x] API: list with paging, filter by category, basic text search, product detail by slug
- [x] Angular: home, category page, product detail with variant picker, language toggle BS/EN

**Done when:** a user can browse and view products in the browser.

### Phase 2: Cart and checkout

- [x] Identity with cookie auth; guest checkout allowed (email required), accounts optional
- [x] Cart stored server-side, keyed by user ID or an anonymous cookie ID; merge on login
- [x] Checkout creates an `Order` in status `PendingPayment` and a Stripe Checkout Session
- [x] **Stock reservation, race-safe:** reserve with a single conditional update, e.g.
      `UPDATE ProductVariants SET Reserved = Reserved + @q WHERE Id = @id AND Stock - Reserved >= @q`
      and check rows affected. If any line fails, roll back the whole reservation and tell the user which item ran out.
- [x] Stripe webhook `/webhooks/stripe`: verify signature; handle `checkout.session.completed` (mark `Paid`, convert reservation into a stock decrement) and `checkout.session.expired` (release reservation)
- [x] **Webhook idempotency:** table `ProcessedWebhookEvents(EventId PK)`; insert in the same transaction as the state change; duplicate key means already processed, return 200
- [x] Fallback: background job releases reservations on orders unpaid after 30 minutes
- [x] Order confirmation page and "my orders" page

**Done when:** a test-card purchase works end to end, stock changes correctly, and replaying the same webhook does nothing.

**Required tests:**
- 20 parallel checkouts for a variant with stock 5 lead to exactly 5 successful reservations
- Same Stripe event delivered twice is processed once
- Expired session releases stock

### Phase 3: Orders and admin

- [x] Order state machine: `PendingPayment, Paid, Shipped, Delivered, Cancelled, Refunded`. Put the transitions in one place (a method on `Order` that throws on illegal transitions); no scattered status assignments.
- [x] Admin area (role `Admin`): product CRUD, stock view, order list with filters, order detail, buttons for "mark shipped" and "refund" (Stripe refund API)
- [x] Order status history table (who/what changed it, when)

**Done when:** an admin can run an order through its full life cycle, and illegal transitions are rejected (unit tested).

### Phase 4: ERP and courier integration

The ERP mock represents the client's existing business system. **The ERP owns stock levels and prices; the shop owns orders.**

`Erp.Mock` (minimal API, SQLite):
- [x] `POST /orders`: receives orders from the shop. Add a config flag that makes it randomly fail (500 or timeout) about 30% of the time, to demonstrate retries.
- [x] Admin-ish endpoints to change stock and price for a SKU; each change sends a webhook to the shop
- [x] Courier simulation: `POST /shipments/{orderNumber}/advance` sends status webhooks (`InTransit`, `Delivered`) to the shop

Shop side:
- [x] **Outbox pattern:** when an order becomes `Paid`, write an `OutboxMessage` row in the same transaction
- [x] `BackgroundService` polls the outbox, sends to ERP via `HttpClient` with the standard resilience handler (retry with exponential backoff + jitter, timeout, circuit breaker), marks sent; after N failures marks `Failed` and shows it in admin with a "retry" button
- [x] Inbound webhooks from ERP (stock/price) and courier (shipment status) signed with HMAC-SHA256 over the body with a shared secret; verify, then process idempotently
- [x] Admin page "Integration log": outbox messages and inbound webhooks with status

**Done when:** with the ERP failing 30% of the time, every paid order still reaches the ERP exactly once, and stock/price changes in the ERP show up in the shop.

**Required tests:**
- Outbox message is retried and delivered after transient failures
- Invalid HMAC signature is rejected with 401
- Duplicate inbound webhook is ignored

### Phase 5: AI layer

- [ ] **Semantic search:** generate an embedding per product (name + description + attributes) on create/update; store as a vector column (`varbinary` or JSON) in the products table; at query time embed the query and rank by cosine similarity in memory.
      Leave a comment: in-memory ranking is fine for a catalog of a few thousand products; move to a vector index (Azure SQL vector support or Azure AI Search) beyond that.
      Combine with the normal text search: semantic results when text search finds little.
- [ ] **Support chat agent** (chat widget on storefront): Claude with tool calling, agent loop written by hand (no framework). Tools:
  - `search_products(query)`
  - `get_order_status(order_number, email)`
  - `start_return(order_number, email, reason)` creates a return request for admin review; it does **not** refund automatically
  - `get_faq(topic)` (shipping, returns, payment) from a small static FAQ file
- [ ] **Security for the agent:** tools enforce authorization in code. Order tools require order number + matching email (or the logged-in user's own orders). Never trust the model to check this. Cap tool-loop iterations and tokens per conversation. Rate-limit the chat endpoint.
- [ ] **Product description generator** in admin: from name + attributes, generate description in BS and EN; admin reviews and edits before saving
- [ ] Small eval: 15–20 scripted conversations (including an attempt to read someone else's order and a prompt injection in the user message) with expected tool calls / outcomes, runnable as a test

**Done when:** "topla jakna za skijanje" finds ski jackets, the agent answers order status correctly for the right email and refuses for the wrong one, and the eval passes.

### Phase 6: Azure deployment

- [ ] Azure SQL database (free offer / serverless), App Service for `Shop.Api` and `Erp.Mock`, Static Web Apps for `Shop.Web`
- [ ] Secrets in App Service configuration (Key Vault optional)
- [ ] GitHub Actions: on push to `main`, run tests, run EF migrations (migration bundle), deploy all three
- [ ] No Stripe key in production: the demo runs in demo-payment mode (decided 2026-12-07)
- [ ] Seed a demo admin account
- [ ] Erp.Mock: set a long random `Erp:ControlPassword` and the shared `WebhookSecret` in App Settings

**Done when:** public demo URL works end to end, including (demo) payment, ERP sync and chat.

### Phase 7: Portfolio polish

- [ ] README: one-paragraph pitch, live demo link, demo credentials, screenshots/GIF, architecture diagram (Mermaid), the "interesting problems" section (stock race, idempotent webhooks, outbox, agent authorization) with short explanations, how to run locally
- [ ] Draft resume bullets for the owner (see below), updated with real numbers (test count, eval results)

## Out of scope (do not build)

Reviews and ratings, wishlists, coupons/discount engine, multi-currency, multi-vendor marketplace, email marketing, recommendation engine, mobile app, Kubernetes for this project (App Service is enough).

## Draft resume bullets (update with real numbers at the end)

- Built a full-stack e-commerce platform (ASP.NET Core, Angular, Azure SQL) with Stripe checkout, idempotent webhooks and race-safe stock reservation
- Integrated with an external ERP through the outbox pattern and a background worker with retries and circuit breaking; HMAC-signed inbound webhooks for stock, price and shipment updates
- Added an LLM support agent with tool calling for order lookup and returns, with authorization enforced in code, plus embedding-based product search in Bosnian and English
- Deployed to Azure (App Service, Static Web Apps, Azure SQL) with GitHub Actions CI/CD; xUnit + Testcontainers integration tests
