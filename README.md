# SafiStore — Backend API

ASP.NET Core 8 Web API for the SafiStore e-commerce platform: Identity + JWT authentication, catalog with variants/SKU filters, server-side carts, transactional checkout, order lifecycle management, verified reviews, wishlist, coupons, saved addresses, admin dashboards, and a native AI storefront assistant with deterministic fallbacks.

> Frontend repository: `SafiiStore Front_end` (Angular 20).

---

## Tech stack

| Layer | Choice |
|---|---|
| Runtime | ASP.NET Core 8 |
| ORM / DB | Entity Framework Core 8, SQL Server (LocalDB for dev) |
| Identity | ASP.NET Core Identity + JWT Bearer (access + refresh tokens) |
| Rate limiting | ASP.NET Core built-in `AddRateLimiter` (fixed-window) |
| Docs | Swagger / OpenAPI (Development only) |
| AI provider | OpenAI-compatible HTTP API (optional; deterministic DB fallback) |
| Tests | xUnit + EF Core SQLite in-memory (20 tests) |

---

## Architecture

```text
SafiStore.Api/
├── Application/DTOs/               # Request/response DTOs (enveloped via ApiResponse<T>)
├── Common/                         # Shared extensions/helpers
├── Controllers/
│   ├── AuthController              # /api/v1/auth
│   ├── ProductsController          # /api/v1/products
│   ├── CartController              # /api/v1/cart
│   ├── OrdersController            # /api/v1/orders
│   ├── ReviewsController           # /api/v1/reviews
│   ├── WishlistController          # /api/v1/wishlist
│   ├── AddressesController         # /api/v1/addresses
│   ├── CouponsController           # /api/v1/coupons
│   ├── NotificationsController     # /api/v1/notifications
│   ├── AdminController             # /api/v1/admin (Admin role)
│   └── AiController                # /api/v1/ai (chat public, diagnostics Admin)
├── Data/
│   ├── AppDbContext.cs
│   ├── DbSeeder.cs                 # Roles, catalog, coupons, optional admin
│   └── Migrations/
├── Filters/                        # ApiResponseResultFilter (consistent envelope)
├── Infrastructure/
│   ├── Exceptions/                 # Domain/application exceptions
│   └── Services/                   # Jwt, Product, Cart, Order, Review, Coupon,
│                                   # Wishlist, Address, Notification, AdminSummary
│       └── Ai/                     # AiAssistantOptions, SafiAiAssistantService,
│                                   # StoreSnapshotProvider, diagnostics state
├── Middleware/
├── Models/Domain/                  # Product, ProductVariant, Order, OrderStatuses,
│                                   # PricingRules, Coupon, UserAddress, WishlistItem, ...
├── Properties/launchSettings.json  # Dev HTTP http://localhost:5084
├── Program.cs
└── .env.example

../SafiStore.Tests/                 # xUnit integration/unit tests (SQLite in-memory)
```

### Design notes

- **Consistent envelopes**: successful controller actions return `ApiResponse<T>` `{ success, data, message?, timestamp }`; failures use `{ success:false, error:{ code, message, errors? } }` or `ProblemDetails` for framework validation. Auth endpoints intentionally keep the flat `AuthResponse` shape (`success`, `message`, `accessToken`, `refreshToken`, `accessTokenExpiry`, `user?`, `errors`). `/auth/me` returns `UserDto` with `roles: string[]`.
- **Pricing rules are server-side**: `PricingRules` in `Models/Domain/OrderStatuses.cs` — 10% tax applied after discount, `$10` standard shipping, `$15` express shipping, 2-decimal rounding, empty cart totals 0. The Angular cart mirrors this only for display.
- **Checkout is transactional**: order creation uses EF Core execution strategies + a transaction, checks stock, snapshots prices into order lines, deducts stock, clears the cart, and records the idempotency key. Retries with the same key do not create duplicate orders. Stock concurrency conflicts return a conflict error instead of overselling.
- **Order lifecycle**: `Pending → Processing → Shipped → Delivered`, with `Cancelled` reachable from `Pending`/`Processing`. `Delivered` and `Cancelled` are terminal. Customers may cancel their own orders only while `Pending` or `Processing`. Transitions are validated in `OrderStatuses` and enforced by the services.
- **Ownership checks**: orders, addresses, cart items, wishlist rows, and reviews are scoped to the authenticated user; admins can read/update across users where required by admin endpoints.
- **Reviews**: only customers who purchased the product can submit a review; the verified-purchase flag is computed from real order history.
- **Secrets**: no production secrets are committed. JWT and AI keys come from environment variables / User Secrets; seed admin credentials come only from environment variables.

---

## Authentication & authorization

```text
POST /api/v1/auth/register | /login
        ↓
AuthResponse: accessToken (60 min) + refreshToken (7 days) + user
        ↓
Authorization: Bearer <accessToken> on protected endpoints
        ↓
POST /api/v1/auth/refresh { accessToken, refreshToken } → new token pair
        ↓
Logout / password reset revokes the stored refresh token
```

- JWT claims: `NameIdentifier` (user id), `Email`, `Name`, `Role` (`ClaimTypes.Role`), `jti`, `iat`. Roles are `Admin`, `Customer` (and `Vendor` exists in seeding for future use).
- On authentication failure for an expired token, the API adds the `Token-Expired: true` header; invalid tokens get `401`.
- Passwords are hashed by ASP.NET Identity; policy requires uppercase, digit, special char, and minimum length 8.
- Refresh tokens are stored on the user and rotated on refresh; logout clears them; password reset/change revokes them.
- JWT secret precedence: `JwtSettings:SecretKey` → `JwtSettings__SecretKey` env → `JWT_SECRET` env. In Development, if missing/short a random ephemeral key is generated with a warning (sessions reset on restart); in Production the app fails fast.
- **No default admin account is seeded.** Set `SEED_ADMIN_EMAIL` and `SEED_ADMIN_PASSWORD` (optionally `SEED_ADMIN_FIRST_NAME`, `SEED_ADMIN_LAST_NAME`) before first run to create the initial administrator. Never commit those values.

---

## Role matrix

| Capability | Public | Customer | Admin |
|---|---|---|---|
| Browse catalog, categories, product detail | ✅ | ✅ | ✅ |
| Read product reviews and rating summaries | ✅ | ✅ | ✅ |
| AI assistant chat (`POST /api/v1/ai/chat`) | ✅ (rate limited) | ✅ | ✅ |
| Register / login / refresh / forgot / reset password | ✅ | — | — |
| Cart, checkout, own orders, cancel own Pending/Processing order | — | ✅ | ✅ |
| Wishlist, address book, coupon validation, notifications | — | ✅ | ✅ |
| Submit/update/delete own review (verified purchase) | — | ✅ | ✅ |
| Create/update/delete products | — | — | ✅ |
| Admin summary, low-stock inventory | — | — | ✅ |
| All orders list, status transitions, admin cancel | — | — | ✅ |
| Users list, create admin, delete user (with self/last-admin safeguards) | — | — | ✅ |
| Coupon management (`/api/v1/admin/coupons`) | — | — | ✅ |
| AI diagnostics (`GET /api/v1/ai/diagnostics`) | — | — | ✅ |

Public product/review reads and AI chat are marked `[AllowAnonymous]`. `ReviewsController` is authenticated by default with `[AllowAnonymous]` only on the product read/summary actions.

---

## API endpoints

All routes are prefixed with `/api/v1`. Controllers also accept the unprefixed `/api/ai` alias for AI chat.

### Auth `/api/v1/auth`

| Method | Endpoint | Auth | Description |
|---|---|---|---|
| POST | `/register` | — | Register a customer; returns tokens |
| POST | `/login` | — | Login; returns tokens and user |
| POST | `/refresh` | — | Rotate access/refresh tokens |
| POST | `/logout` | Bearer | Revoke refresh token |
| GET | `/me` | Bearer | Current user (`UserDto` incl. `roles[]`) |
| POST | `/forgot-password` | — | Neutral response; token generated in-process (no email delivery yet) |
| POST | `/reset-password` | — | Reset with identity token; revokes refresh tokens |
| POST | `/change-password` | Bearer | Change password with current password |
| PUT | `/profile` | Bearer | Update first/last name / avatar URL |

### Products `/api/v1/products`

| Method | Endpoint | Auth | Description |
|---|---|---|---|
| GET | `/` | — | Paged list: `page`, `pageSize`, `category`, `search`, `brand`, `minPrice`, `maxPrice`, `inStock`, `sort` (`featured`, `price-low`, `price-high`, `rating`, `newest`, `title`) |
| GET | `/{id}` | — | Product detail incl. variants |
| GET | `/categories` | — | Categories |
| POST | `/` | Admin | Create product (title, description, price, stock, category, SKU, brand, compare price, images, variants) |
| PUT | `/{id}` | Admin | Update product |
| DELETE | `/{id}` | Admin | Soft-delete/remove product |

### Cart `/api/v1/cart` (Bearer)

| Method | Endpoint | Description |
|---|---|---|
| GET | `/` | Server cart with items and totals |
| POST | `/items` | Add item `{ productId, quantity }` |
| PUT | `/items/{cartItemId}` | Update quantity (stock validated) |
| DELETE | `/items/{cartItemId}` | Remove item |
| DELETE | `/` | Clear cart |

### Orders `/api/v1/orders` (Bearer)

| Method | Endpoint | Description |
|---|---|---|
| POST | `/` | Transactional checkout from cart (`shippingAddress`, `city`, `country`, `postalCode`, `paymentMethod`, `shippingMethod`, optional `couponCode`, `idempotencyKey`) |
| GET | `/` | Current user's orders |
| GET | `/{id}` | Own order (or any order for Admin) |
| POST | `/{id}/cancel` | Cancel own order while Pending/Processing |

### Reviews `/api/v1/reviews`

| Method | Endpoint | Auth | Description |
|---|---|---|---|
| GET | `/product/{productId}` | Public | Paged reviews |
| GET | `/product/{productId}/summary` | Public | Average rating + count |
| POST | `/` | Bearer | Add review (verified purchase required) |
| PUT | `/{reviewId}` | Bearer | Update own review |
| DELETE | `/{reviewId}` | Bearer | Delete own review |
| GET | `/my-reviews` | Bearer | Current user's reviews |

### Wishlist `/api/v1/wishlist` (Bearer)

| Method | Endpoint | Description |
|---|---|---|
| GET | `/` | List wishlist items |
| POST | `/{productId}` | Add product |
| DELETE | `/{productId}` | Remove product |

### Addresses `/api/v1/addresses` (Bearer)

| Method | Endpoint | Description |
|---|---|---|
| GET | `/` | List saved addresses |
| POST | `/` | Create address |
| PUT | `/{id}` | Update own address |
| DELETE | `/{id}` | Delete own address |
| POST | `/{id}/default` | Mark address as default |

### Coupons `/api/v1/coupons` (Bearer)

| Method | Endpoint | Description |
|---|---|---|
| POST | `/validate` | Validate `{ code, subtotal }` and return discount details |

### Notifications `/api/v1/notifications` (Bearer)

| Method | Endpoint | Description |
|---|---|---|
| GET | `/` | List notifications |
| POST | `/{id}/read` | Mark one read |
| POST | `/read-all` | Mark all read |

### Admin `/api/v1/admin` (Admin role)

| Method | Endpoint | Description |
|---|---|---|
| GET | `/summary` | Dashboard KPIs, status breakdown, recent orders, revenue series, top/low-stock products |
| GET | `/inventory/low-stock?threshold=10` | Low-stock products |
| GET | `/orders?page=&pageSize=&status=` | All orders, server-paginated, optional status filter |
| PUT | `/orders/{id}/status` | Transition status (`Pending`, `Processing`, `Shipped`, `Delivered`, `Cancelled`) with `INVALID_STATUS` / `INVALID_TRANSITION` errors |
| POST | `/orders/{id}/cancel` | Admin cancel (restores stock) |
| GET | `/users?page=&pageSize=` | Paged users with roles |
| POST | `/users` | Create admin user `{ email, password, firstName, lastName }` |
| DELETE | `/users/{id}` | Delete user (blocks self-delete and unsafe removals) |
| GET | `/coupons` | List coupons |
| POST | `/coupons` | Create coupon |
| DELETE | `/coupons/{id}` | Delete coupon |

### AI `/api/v1/ai` (alias `/api/ai`)

| Method | Endpoint | Auth | Description |
|---|---|---|---|
| POST | `/chat` | Public, rate limited `ai-chat` | `{ message, language? }` → `{ reply, source, language, provider, model, grounded, timestamp, suggestedQuestions }` |
| GET | `/diagnostics` | Admin | Provider/model discovery state, last source/fallback reason/timing. Never returns API keys or PII |

### Health

| Method | Endpoint | Description |
|---|---|---|
| GET | `/health` | DB-backed health check |
| GET | `/ping` | Liveness probe |
| GET | `/swagger` | Swagger UI (Development only) |

---

## AI assistant design

`Infrastructure/Services/Ai/SafiAiAssistantService.cs`:

1. Builds a **store snapshot** from the database (non-deleted products, categories, stock/prices, store policies and permitted facts). The snapshot provider excludes user PII, order customer details, secrets, and API keys.
2. If an OpenAI-compatible provider is configured (`AiAssistant:ApiKey` / `AiAssistant__ApiKey` / `AI_API_KEY` / `OPENAI_API_KEY`), calls `{BaseUrl}/chat/completions` with a grounded system prompt and the sanitized snapshot.
   - HTTP `404` on the configured model triggers automatic model discovery via `GET {BaseUrl}/models`, then one retry with the discovered model (optional `FallbackModel` preference).
   - HTTP `429`, timeouts, auth/network failures, or empty replies fall through gracefully.
3. Otherwise (or on provider failure) answers deterministically:
   - `source = "database"` when the reply is computed from the snapshot;
   - `source = "guide"` for curated policy/help guidance.
4. Every reply carries `source` (`ai` | `database` | `guide`), detected language, provider/model metadata, `grounded`, and suggested questions. Arabic messages switch the reply language automatically.
5. Diagnostics (`AiDiagnosticsState`) tracks effective/discovered model, last source/fallback reason, duration, and call timestamp; endpoint is Admin-only.

Configuration (`AiAssistant` section; env vars use `AiAssistant__*`):

| Key | Default | Notes |
|---|---|---|
| `Provider` | `OpenAI-Compatible` | Informational/provider label |
| `BaseUrl` | `https://api.openai.com/v1` | OpenAI-compatible chat completions endpoint |
| `Model` | `gpt-4o-mini` | Missing models are auto-discovered and retried once |
| `FallbackModel` | — | Preferred model id during discovery |
| `ApiKey` | — | Secret; set via env/User Secrets. Absent → deterministic fallback |
| `TimeoutSeconds` | `20` | Provider request timeout |
| `MaxTokens` | `500` | Response token cap |
| `Temperature` | `0.25` | Response randomness |

---

## Rate limiting and CORS

- `auth` policy: 10 requests/minute per client IP (applied to `AuthController`).
- `ai-chat` policy: 20 requests/minute per client IP (applied to AI chat).
- Rejected requests return `429` with a JSON envelope and `RATE_LIMITED` code.
- CORS policy `SafiStorePolicy` allows only explicit origins from `Cors:AllowedOrigins` (dev: `http://localhost:4200`, `https://safistore.vercel.app`; production config includes `https://safistore.vercel.app`). Override with env vars such as `Cors__AllowedOrigins__0=https://your-frontend.example.com`.

---

## Database and seeding

Key entities: `ApplicationUser`, `Category`, `Product`, `ProductVariant`, `Cart`, `CartItem`, `Order`, `OrderItem`, `Review`, `Coupon`, `UserAddress`, `WishlistItem`, `Notification`. Migration added for this iteration: `20261222125549_AddCatalogExtrasAndIdempotency` (catalog extras: SKU/brand/compare price/images/variants, coupon, address, wishlist, order idempotency).

On startup the app applies pending migrations and seeds:
- Roles `Admin`, `Customer`, `Vendor`
- Categories (Computers, Wearables, Phone, Audio, Gaming, Accessories) and sample products with generated SKUs/brands
- Demo coupons `WELCOME10` (10% percent, minimum order `$100`) and `SAVE20` (`$20` fixed, minimum order `$200`)
- An initial admin **only** when `SEED_ADMIN_EMAIL` + `SEED_ADMIN_PASSWORD` are set. Otherwise a log message explains how to create one, and no default password exists.

Seeding/migration failures are logged; a DB outage does not crash the process, so `/health` can report the problem.

---

## Getting started

### Prerequisites

- .NET 8 SDK
- SQL Server (LocalDB or full instance) for running the API
- `dotnet-ef` local tool (version 10.0.3 in `.config/dotnet-tools.json`)

### Local setup

```powershell
# From the repository root (SafiStore-Backend-API)
cd SafiStore.Api

# Restore tool + packages
dotnet tool restore
dotnet restore

# Optional but recommended: store secrets with User Secrets
dotnet user-secrets set "JwtSettings:SecretKey" "<random 48+ char secret>"
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=(localdb)\mssqllocaldb;Database=SafiStoreDb_Debug;Trusted_Connection=True;MultipleActiveResultSets=True;"
# First-run admin (pick your own strong password)
dotnet user-secrets set "SEED_ADMIN_EMAIL" "you@example.com"
dotnet user-secrets set "SEED_ADMIN_PASSWORD" "<strong-password>"

# Apply migrations with the local tool
dotnet dotnet-ef database update

# Run (launch profile: http)
dotnet run --launch-profile http
```

API URLs (Development):
- HTTP: `http://localhost:5084`
- Swagger: `http://localhost:5084/swagger`
- Health: `http://localhost:5084/health`

Environment variables can be used instead of User Secrets (see `.env.example`):

```bash
ASPNETCORE_ENVIRONMENT=Development
ConnectionStrings__DefaultConnection=Server=...;Database=...;User Id=...;Password=...;Encrypt=True;TrustServerCertificate=False;MultipleActiveResultSets=True;
JwtSettings__SecretKey=<random 32+ characters>
JwtSettings__Issuer=SafiStoreAPI
JwtSettings__Audience=SafiStoreClient
JwtSettings__AccessTokenExpiryMinutes=60
JwtSettings__RefreshTokenExpiryDays=7

SEED_ADMIN_EMAIL=you@example.com
SEED_ADMIN_PASSWORD=<strong-password>
SEED_ADMIN_FIRST_NAME=Store
SEED_ADMIN_LAST_NAME=Administrator

AiAssistant__Provider=OpenAI-Compatible
AiAssistant__BaseUrl=https://api.openai.com/v1
AiAssistant__Model=gpt-4o-mini
AiAssistant__ApiKey=<provider-api-key>

Cors__AllowedOrigins__0=https://your-frontend.example.com
```

Never commit `.env`, `appsettings.*.json` overrides with secrets, or publish profiles containing credentials. Previously committed secrets must be considered compromised and rotated.

---

## Tests and verification

```bash
# From repository root (SafiStore-Backend-API)
dotnet build SafiStore.Api/SafiStore.Api.csproj
dotnet test SafiStore.Api/SafiStore.Api.sln
```

- Test project: `SafiStore.Tests` (xUnit). Tests use EF Core SQLite in-memory with a shared open connection, so business rules can be verified without a local SQL Server service. Current suite: **20 passing tests** covering auth/JWT edge cases, cart/order pricing and stock, order lifecycle/idempotency, reviews verified purchase, coupons, wishlist/addresses, admin summary, and AI fallback/grounding behavior.

---

## Production checklist

- Set `ASPNETCORE_ENVIRONMENT=Production`.
- Provide `ConnectionStrings__DefaultConnection` and a long random `JwtSettings__SecretKey` (or `JWT_SECRET`). Production fails fast if the JWT key is absent or shorter than 32 characters.
- Configure `Cors__AllowedOrigins__*` for the real frontend domain; do not use wildcards with credentials.
- Configure `SEED_ADMIN_EMAIL` / `SEED_ADMIN_PASSWORD` only for initial provisioning, then remove them from runtime config.
- Optionally configure `AiAssistant__ApiKey` (or `OPENAI_API_KEY`); without a key the assistant still works with deterministic DB/guide answers.
- Keep Swagger disabled in production (it is Development-only in `Program.cs`).
- Ensure migrations are applied (startup runs `MigrateAsync`, or apply via CI/CD).
- Put the API behind HTTPS/reverse proxy and review log retention (logs are sanitized and never include tokens, passwords, or reset links).

---

## Known limitations / follow-ups

- Password-reset email delivery is not implemented: `/auth/forgot-password` returns a neutral response and generates a token in-process without sending or logging it. Wire an email provider before relying on self-service reset.
- No online card payment gateway is connected; only `cod` and `card_on_delivery` are supported.
- Legacy `ResponseFormattingMiddleware` / `ErrorHandlingMiddleware` files still exist alongside the newer exception/ProblemDetails handling and `ApiResponseResultFilter`; they can be retired in a cleanup pass.
- SQL Server is required to run the API against the configured provider; tests run on SQLite in-memory.
- AI answers depend on external provider availability; deterministic fallback keeps the assistant functional during outages.

---

## License

MIT
