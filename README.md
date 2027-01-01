# Boarding House API

[![CI](https://github.com/dothanhtien/boarding-house-be/actions/workflows/ci.yml/badge.svg)](https://github.com/dothanhtien/boarding-house-be/actions/workflows/ci.yml)
![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-17-4169E1?logo=postgresql&logoColor=white)
![Redis](https://img.shields.io/badge/Redis-7-DC382D?logo=redis&logoColor=white)
![Docker](https://img.shields.io/badge/Docker-ready-2496ED?logo=docker&logoColor=white)

Backend API for boarding house / room rental management (property, room, lease, invoice, payment, maintenance, vehicle, notification, expense...).

## Tech stack

| Category   | Choice                                                                                                        |
| ---------- | ------------------------------------------------------------------------------------------------------------- |
| Framework  | ASP.NET Core (.NET 10)                                                                                        |
| Database   | PostgreSQL 17                                                                                                 |
| ORM        | EF Core + Npgsql (snake_case naming convention)                                                               |
| Cache      | Redis 7 (distributed cache, e.g. user lookups)                                                                |
| Auth       | JWT bearer access tokens + rotating refresh tokens, RBAC (roles/permissions)                                  |
| Validation | FluentValidation                                                                                              |
| Logging    | Serilog (console + rolling file), request logging with correlation id                                         |
| API docs   | OpenAPI + [Scalar](https://github.com/scalar/scalar) UI (`Microsoft.AspNetCore.OpenApi`, `Scalar.AspNetCore`) |
| Container  | Docker + Docker Compose                                                                                       |

## Project structure

```text
BoardingHouse.slnx
docker-compose.yml                # Postgres + Redis + api (base, local Docker)
docker-compose.override.yml       # auto-merged on `docker compose up` — hot reload for api + pgAdmin (local dev only)
docker-compose.deploy.yml         # deployed environments (Coolify; dev server for now): CI-built image, migrate service
.env.dev.example                  # dev server variables (real values live in Coolify)
docker/
  pgadmin/                        # supporting config for the pgadmin service (servers.json, pgpass)
src/                              # dependencies point inward: Api → Application, Infrastructure → Application → Domain
  BoardingHouse.Domain/           # entities, enums, auditing base classes — no packages
  BoardingHouse.Application/      # use-case services, DTOs + validators, response mappings, read-model (Queries/)
                                  # + repository/cache/storage/token interfaces — no EF Core / ASP.NET Core
  BoardingHouse.Infrastructure/
    Persistence/                  # AppDbContext, EF Core configurations, migrations, audit interceptor, UnitOfWork,
                                  # DatabaseCommandHostExtensions (--migrate/--seed-* CLI + dev auto-migrate/seed)
      Seed/                       # RbacSeeder (default roles/permissions), AdminSeeder
    Queries/                      # read models: I<Area>Queries projecting straight into response DTOs
    Repositories/                 # EF Core repositories (writes)
    Services/                     # TokenService (JWT), BCrypt password hasher, Redis caches, Cloudinary storage
  BoardingHouse.Api/
    Controllers/                  # thin controllers calling I<Area>Service, wrapped in ApiResponse<T>
    Authorization/                # permission policy provider + handlers
    DTOs/                         # multipart form requests (IFormFile) + their validators
    Exceptions/                   # GlobalExceptionHandler (RFC 7807 problem details)
    Extensions/                   # DI registration grouped per area (*ServiceCollectionExtensions), JwtAuthenticationExtensions
    Middleware/                   # CorrelationIdMiddleware, CurrentOrganizationMiddleware
    OpenApi/                      # OpenAPI document transformers
    Program.cs                    # composition root — the only file that references Infrastructure
    Dockerfile                    # multi-stage: build → dev (hot reload) → final (runtime image)
tests/
  BoardingHouse.UnitTests/
  BoardingHouse.IntegrationTests/
```

## Requirements

- [.NET SDK 10](https://dotnet.microsoft.com/download)
- [Docker](https://www.docker.com/) + Docker Compose

## Running locally

### 1. Copy the sample env files

```bash
cp .env.example .env
cp docker/pgadmin/pgpass.example docker/pgadmin/pgpass
chmod 600 docker/pgadmin/pgpass
```

### 2. Start Postgres + Redis + pgAdmin

```bash
docker compose up -d postgres redis pgadmin
```

- **Postgres**: `localhost:5432` (user/password/db as set in `.env`).
- **Redis**: `localhost:6379` (password as set in `.env`) — used as the distributed cache (e.g. user lookups, see `IUserCache`).
- **pgAdmin**: [http://localhost:5050](http://localhost:5050) — log in with `PGADMIN_DEFAULT_EMAIL`/`PGADMIN_DEFAULT_PASSWORD` (from `.env`); the `postgres` server is already registered and auto-connected (via `docker/pgadmin/servers.json` + `pgpass`), no manual connection setup needed. Only defined in `docker-compose.override.yml` (local dev, see below) — neither the base `docker-compose.yml` nor `docker-compose.deploy.yml` has a pgAdmin service.

### 3. Run the API

Pick one of the two options:

- **Directly via the SDK** (no Docker needed for the api, Postgres + Redis from step 2 must be running):

  ```bash
  dotnet run --project src/BoardingHouse.Api
  ```

  Port comes from `src/BoardingHouse.Api/Properties/launchSettings.json` (defaults: `http://localhost:5066`, `https://localhost:7108`).

- **Via Docker** (hot reload included, see details below):

  ```bash
  docker compose up -d --build api
  ```

  API is exposed at `http://localhost:8080`.

### 4. Open the API docs

Open the Scalar UI at `/scalar/v1`:

- Via Docker: [http://localhost:8080/scalar/v1](http://localhost:8080/scalar/v1)
- Via `dotnet run`: use the port from step 3 (e.g. `http://localhost:5066/scalar/v1`)

The Scalar UI is only enabled in the `Development` environment (see `Program.cs`).

## Cloudinary (media storage)

Uploaded files are stored on [Cloudinary](https://cloudinary.com). The API **refuses to start** without credentials, so set them up before
running it. Get the _Cloud name_, _API key_ and _API secret_ from the Cloudinary dashboard (Settings → API Keys).

- **`dotnet run`**: store them in user-secrets (never in `appsettings*.json`):

  ```bash
  dotnet user-secrets init --project src/BoardingHouse.Api
  dotnet user-secrets set "Cloudinary:CloudName" "<cloud-name>" --project src/BoardingHouse.Api
  dotnet user-secrets set "Cloudinary:ApiKey" "<api-key>" --project src/BoardingHouse.Api
  dotnet user-secrets set "Cloudinary:ApiSecret" "<api-secret>" --project src/BoardingHouse.Api
  ```

- **Docker**: set `CLOUDINARY_CLOUD_NAME`, `CLOUDINARY_API_KEY`, `CLOUDINARY_API_SECRET` in `.env`
  (see `.env.example`); `docker-compose.yml` maps them to `Cloudinary__*`.

Files go under `{RootFolder}/<owner path>/` (e.g. `users/{userId}/` for avatars), where `RootFolder` is
`boarding-house-dev` in Development and `boarding-house` otherwise, so dev and prod can share one cloud.

Files never ride along in an entity's JSON body; each media slot has its own multipart endpoint. Room photos, for
example, take two requests from the frontend: `POST /api/rooms` (JSON) to create the room, then
`POST /api/rooms/{id}/media` (multipart, field `files`, at most `MediaLimits.MaxFilesPerRequest` = 5 files per request
and `Room.MaxMedia` = 20 photos per room). If the upload fails the room still exists without photos; retry the upload
from the edit screen. Reorder or change the cover with `PATCH /api/rooms/{id}/media`, remove one with
`DELETE /api/rooms/{id}/media/{mediaId}`.

## Authentication & RBAC

- **Login** (`POST /api/auth/login`) takes `{ identifier, password }`, where `identifier` is either an email (anything containing `@`) or a phone. Phones are stored and matched in normalized form (spaces/dots/dashes stripped, `+84` → `0`), so `+84 912.345.678` and `0912345678` log into the same account. Tenants created by organization staff (`POST /api/tenants`) may have no email and log in by phone.
- **JWT access tokens** are short-lived (`Jwt:AccessTokenExpirationMinutes` in `appsettings.json`, default 15 min), signed with `JWT_SECRET`.
- **Refresh tokens** are longer-lived (`Jwt:RefreshTokenExpirationDays`, default 7 days), stored in the `refresh_tokens` table, and rotated on each use (`POST /api/auth/refresh-token`); `POST /api/auth/logout` revokes one.
- **RBAC** (`Role`, `Permission`, `RolePermission`, `UserRole` entities) models user access; default roles/permissions are populated by `RbacSeeder`.
  - In `Development`, pending migrations are applied and the seed runs automatically on every app startup (see [Database migrations](#database-migrations)) — no manual step needed, including on the very first `docker compose up`.
  - In `Production`, neither runs automatically in the API process (avoids a race condition if multiple instances start at once). A server started from `docker-compose.deploy.yml` (see [Deploy](#deploy)) runs both through its one-off `migrate` service before `api` on every deploy, whatever its environment. By hand, migrate, then seed, with:

    ```bash
    dotnet BoardingHouse.Api.dll --migrate --seed-rbac
    ```

    Every flag passed runs, always in the order `--migrate`, `--seed-rbac`, `--seed-admin`, then the process exits without starting the web host (exit code 1 if one fails). Locally (no build/cd needed — `launchSettings.json` already sets `ASPNETCORE_ENVIRONMENT=Development`, which picks up the connection string from `appsettings.Development.json`), use `dotnet run` instead (see the note on the production image below):

    ```bash
    dotnet run --project src/BoardingHouse.Api -- --seed-rbac
    ```

- **Platform admin bootstrap** (`AdminSeeder`) creates the very first `platform_admin` account. Run manually, once, after `--seed-rbac`:

  ```bash
  ADMIN_EMAIL=admin@example.com ADMIN_PASSWORD='11111111' dotnet run --project src/BoardingHouse.Api -- --seed-admin
  ```

  In Docker (`docker-compose.override.yml` runs the `api` container on the `dev` stage via `dotnet watch run`, so there's no published `.dll` to invoke directly — use `dotnet run --` instead):

  ```bash
  docker compose exec api dotnet run --project src/BoardingHouse.Api/BoardingHouse.Api.csproj -- --seed-rbac
  docker compose exec -e ADMIN_EMAIL=admin@example.com -e ADMIN_PASSWORD='11111111' api \
    dotnet run --project src/BoardingHouse.Api/BoardingHouse.Api.csproj -- --seed-admin
  ```

  Against the production image (`final` stage, `WORKDIR /app`, already published), `dotnet BoardingHouse.Api.dll --seed-rbac` / `--seed-admin` works directly.

## Database migrations

Postgres from step 2 must be running. Generate a new migration with `dotnet ef migrations add`:

```bash
dotnet ef migrations add InitialCreate \
  --project src/BoardingHouse.Infrastructure --startup-project src/BoardingHouse.Api \
  --output-dir Persistence/Migrations
```

- **In `Development`** (local `dotnet run` or `docker compose up api`), pending migrations are applied automatically on every app startup — no manual step needed, including the first run against a fresh database.
- **In `Production`**, the API does **not** migrate on startup (same race-condition reason as RBAC seeding above); the `migrate` service of `docker-compose.deploy.yml` does it before `api` starts. By hand:

  ```bash
  dotnet BoardingHouse.Api.dll --migrate
  ```

  This runs the migration then exits without starting the web host — same pattern as `--seed-rbac`/`--seed-admin` above (production image runs the command directly; locally use `dotnet run --project src/BoardingHouse.Api -- --migrate`).

You can still apply migrations by hand any time with `dotnet ef database update`, e.g. right after generating one to sanity-check it:

```bash
dotnet ef database update \
  --project src/BoardingHouse.Infrastructure --startup-project src/BoardingHouse.Api
```

## Bank transfers (VietQR)

Invoices can show a [VietQR](https://vietqr.net/) code the tenant scans with any Vietnamese banking app. The code is
built by the API (NAPAS EMVCo payload): no outside service is called and nothing leaves the system.

1. Pick the receiving bank from `GET /api/vietqr/banks` and save it with the account in the organization settings:

   ```http
   PATCH /api/organizations/{organizationId}/settings
   { "bankBin": "970436", "bankAccountNumber": "0011001234567", "bankAccountName": "NGUYEN VAN A" }
   ```

   `bankBin` needs an account number of 1–19 letters or digits (no spaces or dashes).
2. `GET /api/invoices/{id}/payment-qr` returns the `payload` for the amount still to pay (rounded down to whole VND),
   with the invoice number as the transfer note (`INV-202611-0001` → `INV2026110001`). A paid or cancelled invoice,
   one with less than 1 VND left, an organization without a bank account and a currency other than VND get `409`.
3. The frontend renders `payload` as a QR image (any QR library). After the money arrives, staff record a
   `bankTransfer` payment (`POST /api/invoices/{id}/payments`).

The bank list is a constant (`Domain/VietQr/VietQrBanks.cs`, taken from `https://api.vietqr.io/v2/banks`): add a bank
there when NAPAS adds one. Do not remove a BIN an organization may have saved: its settings could no longer be
updated and its QR codes would return `409` until an admin picks another bank.

## Tenant portal

Tenants are ordinary users added to a lease (`lease_tenants.user_id`); they have no role. The endpoints under
`/api/me/...` only need a signed-in user and work on the caller's own data across every organization (all read-only
except starting an online payment):

| Endpoint | Returns |
| --- | --- |
| `GET /api/me/tenancy` | `activeLeaseCount`, `totalLeaseCount`: call it after login to decide whether to show the tenant space |
| `GET /api/me/leases`, `GET /api/me/leases/{id}` | the caller's leases (never drafts), with their stays and roommates' names |
| `GET /api/me/leases/{id}/utility-readings` | meter readings of the months the caller lived there (a move-out reading counts for the month it was taken) |
| `GET /api/me/invoices`, `GET /api/me/invoices/{id}` | invoices of those months (cancelled ones only with `status=cancelled`) |
| `GET /api/me/invoices/{id}/payment-qr` | the VietQR code for the amount left to pay |
| `GET /api/me/invoices/{id}/online-payment-gateways` | gateways the organization accepts online (e.g. `[{ "gateway": "momo" }, { "gateway": "vnPay" }]`) |
| `POST /api/me/invoices/{id}/online-payments` | `{ "gateway": "vnPay" }` or `{ "gateway": "momo" }` → a payment link for the amount left to pay (see [Online payments](#online-payments-vnpay) and [MoMo](#online-payments-momo)) |
| `GET /api/me/payments` | payments of those invoices |

A tenant sees a month when one of their stays (`joined_date`, or the lease start, to `left_date`) covers at least one
day of it. Anything else, including a lease or invoice id of someone else, is `404`. The `X-Organization-Id` header is
ignored here; a user who is also staff keeps their RBAC permissions on the management API.

## Dashboard

Staff with `dashboard:read` (every default role except tenants) get one organization at a time, from
`organizationId` or the `X-Organization-Id` header, optionally narrowed with `propertyId`:

| Endpoint | Returns |
| --- | --- |
| `GET /api/dashboard/summary?month=&expiringWithinDays=` | rooms by status and occupancy rate, active / draft leases and the ones ending soon, the month's invoices, confirmed payments dated in the month, payments awaiting confirmation, and what is owed today |
| `GET /api/dashboard/revenue?from=&to=` | invoiced, collected and still-owed amounts per month (6 months by default, at most 24) |

Months are the first day of a month, in UTC. Overdue counts use the stored invoice status, so they match
`GET /api/invoices?status=overdue`.

## Tasks

One to-do list per organization (`task:read`, from `organizationId` or the `X-Organization-Id` header):

| Endpoint | Does |
| --- | --- |
| `GET /api/tasks?kind=&status=&propertyId=&assigneeId=&assignedToMe=&includeSnoozed=&search=&sortBy=dueDate\|priority\|createdAt` | open tasks by due date (snoozed ones hidden) |
| `GET /api/tasks/summary` | open / overdue / due today / assigned to me, and open tasks per kind (menu badge = overdue + due today) |
| `GET /api/tasks/{id}` | one task with its status history |
| `POST /api/tasks`, `PATCH /api/tasks/{id}`, `POST /api/tasks/{id}/start\|complete\|cancel` | manual tasks; assign, re-prioritize and snooze any task (`task:create` / `task:update`) |

System tasks (`missing-utility-reading`, `overdue-invoice`, `expiring-lease`, `unactivated-lease`) come from the data:
the `sync-tasks` job (every 15 minutes) opens them and resolves them once the work is done or their source leaves the
sync window (a missing reading is only tracked for the previous, current and next month); they cannot be completed or
cancelled by hand. A write that changes a task's source (a reading, payment, invoice, lease or lease utility service)
also syncs that room's tasks right away, so they open or close without waiting for the job. Each kind is listed only to
callers who can read its source (`utility-reading:read`, `invoice:read`, `lease:read`).

## Online payments (VNPay)

Tenants can pay an invoice through [VNPay](https://vnpay.vn/); the money goes straight to the organization's own
VNPay merchant account. A payment is confirmed only by a result VNPay signed with the merchant's secret: mainly its
server-to-server call (IPN), or the same signed parameters the tenant's browser brings back from the return page.

1. **API config** — the payment page and the frontend page the tenant comes back to:

   | Setting | Env var (`docker-compose.yml`) | Value |
   | --- | --- | --- |
   | `VnPay:PaymentUrl` | `VNPAY_PAYMENT_URL` | sandbox `https://sandbox.vnpayment.vn/paymentv2/vpcpay.html`, production `https://pay.vnpay.vn/vpcpay.html` |
   | `VnPay:ReturnUrl` | `VNPAY_RETURN_URL` | e.g. `https://app.example.com/tenant-portal/payments/vnpay-return` (frontend, under the tenant portal) |

   `appsettings.Development.json` points to the sandbox. The API does not start without both values.
   Each payment link sends the tenant back to `ReturnUrl` with `invoiceId=<invoice id>` added to its query (`&` if
   `ReturnUrl` already has one); VNPay appends its own `vnp_*` parameters (see step 5).
2. **Merchant account per organization** (`organization-setting:update`):

   ```http
   PUT /api/organizations/{organizationId}/payment-gateways/vnpay
   { "merchantCode": "<vnp_TmnCode>", "secret": "<vnp_HashSecret>", "isActive": true }
   ```

   The secret is encrypted with ASP.NET Core Data Protection and never returned; omit `secret` later to keep it.
   Every change of `merchantCode` or `secret` keeps the replaced pair (`organization_payment_gateway_credential_histories`,
   one row per version) and each payment link records the version it was signed with, so a callback is accepted when
   signed with the current pair or with the one of its link, however many times they changed since. The
   Data Protection key ring is stored in the `data_protection_keys` table: **never delete those rows**, and restore
   them with the rest of the database, or every saved gateway secret becomes unreadable.
3. **IPN URL** — register `https://<api-host>/api/payment-gateways/vnpay/ipn` in the VNPay merchant portal. To test
   it locally, expose the API with a tunnel (`cloudflared tunnel --url http://localhost:5066` or
   `ngrok http 5066`) and register the tunnel URL in the
   [sandbox merchant portal](https://sandbox.vnpayment.vn/merchantv2/). Sandbox merchant accounts and test cards:
   <https://sandbox.vnpayment.vn/devreg/>.
4. **Flow** — `POST /api/me/invoices/{id}/online-payments` creates a `pending` payment for the amount left to pay
   and returns a link valid for 15 minutes (clicking again returns the same link while it has more than 2 minutes
   left and the invoice still asks for that amount; otherwise `409` until the job below voids it, since an old link
   can still be paid until then). It is `409` too while a cash or bank transfer of the invoice waits for
   staff confirmation. The IPN confirms it (invoice paid),
   or voids it when the tenant cancels; the `void-expired-online-payments` job voids payments still pending 30
   minutes after they were created.
   Staff cannot confirm a pending online payment, nor void it, by hand (`409`): only the gateway result or the job does.
5. **Return page** — a backup for an IPN that is late or never arrives (e.g. locally without a tunnel). The page
   posts every query parameter of its URL, as strings, to `POST /api/me/payments/vnpay/return`:

   ```json
   { "params": { "invoiceId": "d067cfa0-...", "vnp_Amount": "624000000", "vnp_TxnRef": "22473deb...", "vnp_SecureHash": "93d3..." } }
   ```

   The API checks the signature and handles it exactly like the IPN (same checks, same result; a transaction is
   applied once, whichever arrives first), then answers `{ paymentId, invoiceId, outcome, paymentStatus }` —
   `outcome` is `received`, `alreadyProcessed`, `invalidSignature`, `invalidAmount`, `paymentNotFound` or `error`,
   always with `200`. It is `404` only if the payment is not on one of the caller's invoices. The page then reads
   `GET /api/me/invoices/{invoiceId}` until it is `paid` (polling a few seconds); never show "paid" just because the
   URL says `vnp_ResponseCode=00`. Rows from this path are `payment_transactions.type = 'RETURN'`.

Every request to and callback from a gateway is kept in `payment_transactions` (signatures masked). Money that
arrives but cannot be applied — the payment had expired, the invoice was already paid, cancelled or deleted, or VNPay
debited the tenant but holds the transaction as suspicious (code `07`; the payment is voided) — is saved with
`needs_review = true` and logged as an error; refund or record it by hand. Only a correctly signed callback is ever
flagged:

```sql
SELECT created_at, gateway, gateway_transaction_id, amount, payment_id, error
FROM payment_transactions WHERE needs_review ORDER BY created_at DESC;
```

## Online payments (MoMo)

MoMo works like VNPay above (same flow, checks, `409` rules, expiry job, `payment_transactions`, `needs_review`);
only what differs is listed here.

1. **API config**:

   | Setting | Env var (`docker-compose.yml`) | Value |
   | --- | --- | --- |
   | `MoMo:BaseUrl` | `MOMO_BASE_URL` | sandbox `https://test-payment.momo.vn`, production `https://payment.momo.vn` |
   | `MoMo:RedirectUrl` | `MOMO_REDIRECT_URL` | e.g. `https://app.example.com/tenant-portal/payments/momo-return` (frontend) |
   | `MoMo:IpnUrl` | `MOMO_IPN_URL` | `https://<api-host>/api/payment-gateways/momo/ipn` — sent with every order, nothing to register in a portal |
   | `MoMo:RequestType` | `MOMO_REQUEST_TYPE` | what MoMo's page offers: `payWithMethod` (default: wallet and cards, the tenant picks), `captureWallet` (MoMo wallet only), `payWithATM` (Napas domestic cards / bank accounts) or `payWithCC` (Visa / Master / JCB). Cards only work once MoMo has enabled them in the merchant's contract: until then set `captureWallet` |

   The API does not start without the three URLs, with an `http` `BaseUrl`, or with an unknown `RequestType`.
   `appsettings.Development.json` points to the sandbox with an IPN URL on localhost, which MoMo cannot reach: set
   `MoMo__IpnUrl` to a tunnel URL to test the IPN (`cloudflared tunnel --url http://localhost:5066`), or rely on the
   return page.
2. **Merchant account per organization** — MoMo gives three credentials:

   ```http
   PUT /api/organizations/{organizationId}/payment-gateways/momo
   { "merchantCode": "<partnerCode>", "accessKey": "<accessKey>", "secret": "<secretKey>", "isActive": true }
   ```

   `accessKey` is required for MoMo (and refused for VNPay) and returned by `GET` (it is not a secret); changing it
   keeps the replaced credentials like a secret change does. Sandbox credentials and the MoMo UAT test app:
   <https://developers.momo.vn>.
3. **Flow** — starting a payment calls MoMo's create-order API (30 s timeout). MoMo refusing the order (or an amount
   outside 1,000–50,000,000 VND) voids the payment and answers `502`; a timeout answers `502` but keeps the payment
   pending, since MoMo may have the order (its IPN still confirms it, otherwise the expiry job voids it). The IPN is a
   JSON `POST` and always gets `204 No Content`; a "still processing" result (`7000`...) is recorded as `PENDING` and
   changes nothing.
4. **Return page** — MoMo sends the tenant back to `RedirectUrl?invoiceId=<id>&partnerCode=...&signature=...`; post
   every query parameter to `POST /api/me/payments/momo/return`, exactly like VNPay.

## Email

Every message goes through `IMessageDispatcher` (Application `Services/Messaging/`), which applies `Email:Mode` and the
development redirect, then writes one `message_deliveries` row per attempt: recipient, subject,
the **verbatim body** (verification links included), status `SENT` / `FAILED` / `SIMULATED`, provider message id,
error. The table is kept forever and has no API yet: query it in pgAdmin. Mail is sent after the business commit,
outside any transaction; a provider failure is logged, never thrown.

| Setting | Env var (`docker-compose.deploy.yml`) | Default | Meaning |
| --- | --- | --- | --- |
| `Email:Mode` | `EMAIL_MODE` | `Smtp` | `Disabled`: nothing sent or logged. `DryRun`: every flow runs and is logged as `SIMULATED`, no mail leaves the server (refused in `Production`). `Smtp`: sent. |
| `Email:From` / `FromName` | `EMAIL_FROM` / `EMAIL_FROM_NAME` | — (a placeholder in `Development`) / `Boarding House` | Sender. With Gmail: the account itself or a "Send mail as" alias. Required unless `Disabled`. |
| `Email:RedirectAllTo` | `EMAIL_REDIRECT_ALL_TO` | empty (off) | Sends every mail to this one inbox, subject prefixed `[DEV → <recipient>]`, header `X-Original-To`; the log keeps the real recipient. Refused in `Production`. Set it in Coolify only, never in a file. |
| `Email:Smtp:Host` / `Port` / `Security` | `EMAIL_SMTP_HOST` / `_PORT` / `_SECURITY` | `smtp.gmail.com` / `587` / `StartTls` (Gmail) | `Security`: `None`, `StartTls` or `SslOnConnect`. Checked at startup only when `Mode = Smtp`. |
| `Email:Smtp:Username` / `Password` | `EMAIL_SMTP_USERNAME` / `EMAIL_SMTP_PASSWORD` | empty (no login) | Gmail: the address and an **App Password** (2-Step Verification on, then Google Account → Security → App passwords). Secret: env var only. |

- **Local** (`docker compose up api`): Gmail, with the address, App Password and your own inbox in `.env` (see
  `.env.example`). Keep `ASPNETCORE_ENVIRONMENT=Development` and `EMAIL_REDIRECT_ALL_TO` set: test data must never
  mail real people.
- **Dev server**: `EMAIL_MODE=DryRun` (read the links in `message_deliveries.body`), or `Smtp` through Gmail with
  `EMAIL_REDIRECT_ALL_TO` set to your own inbox. Outside `Production`, `Smtp` with a login and no redirect logs a
  startup warning: test data would mail real people.
- **Gmail quota**: about 500 recipients a day for a personal account, 2,000 for Workspace; over it Google blocks
  sending for up to 24 hours (the mails fail and are logged `FAILED`).

### Notification emails

Notifications (`notifications`: one row per user and channel) are saved with the change they tell about; the
`dispatch-notifications` job mails the `EMAIL` ones within a minute, 30 per run. A failed mail is tried 5 times (after 1
minute, 5 minutes, 30 minutes, 2 hours), then marked `FAILED` with `last_error`. When no
mail can go out, every mail that is due waits and the attempt does not count: until the next day for the daily quota of
Gmail, 15 minutes when it throttles or cannot be reached. With `Email:Mode = Disabled` they stay `PENDING` and go out once
it is turned back on. Only a verified email, or one entered by staff, gets any; with `Auth:RequireEmailVerification =
false`, a self-registered email gets them without being verified.

Invoices and leases get a "View details" button that opens the frontend:

| Setting | Env var | Default | Notes |
| --- | --- | --- | --- |
| `App:PortalBaseUrl` | `APP_PORTAL_BASE_URL` | `http://localhost:3000` in `Development` | Root of the frontend: absolute `https` URL (`http` only on localhost). Required unless `Email:Mode = Disabled`. |

A user reads their in-app notifications, of every organization, through `/api/me/notifications` (`GET`, `GET
unread-count`, `POST {id}/read`, `POST read-all`).

### Realtime signal

`/hubs/notifications` is a SignalR hub that tells a signed-in user's open tabs that their notifications changed (a new
one, or one read in another tab). The message, `NotificationsChanged`, has no content: the client reads
`/api/me/notifications` again.

- WebSockets only: connect with `skipNegotiation: true` and the WebSockets transport. The browser sends the
  `accessToken` cookie; only the `Cors:AllowedOrigins` origins may connect (none when the list is empty).
- The connection closes when the access token expires (15 minutes): refresh the token, connect again, then read the
  notifications again, because signals sent in between are lost.
- Signals go out after the commit and are never retried, so a client also polls, only less often.
- It works for one API instance. A second one needs `Microsoft.AspNetCore.SignalR.StackExchangeRedis`, or a signal only
  reaches the tabs connected to the instance that sent it.

### Billing periods

Rent and the fixed / per-tenant services are paid in advance, from the day of the month the lease started: a lease that
starts on 16/06 pays 16/06 – 15/07 on 16/06, then 16/07 – 15/08 on 16/07, with the electricity and water read before that
day. A period is never prorated: one day in it is billed as a whole month (use the invoice discount to charge less).

- `billingMonth` is the month the period starts in: `2026-06-01` = 16/06 – 15/07. The readings on that invoice are the
  ones of the same `readingMonth`.
- A lease that starts on day 29–31 starts its period on the last day of a shorter month.
- The invoice of the first period is created right after the lease is activated, the next ones by `generate-due-invoices`
  (the first one too when the lease starts after today), both only with `auto_generate_invoices`.
- `endDate` cannot be the first day of a period (16/06/2026 – 16/06/2027 would bill 13 months: use 15/06/2027), and a
  renewal starts after the last period the previous lease paid or was invoiced for (cancel that invoice to start earlier).

### Sending invoices

An invoice is sent by hand (`POST /api/invoices/{id}/send`), for a property and month at once (`POST
/api/properties/{propertyId}/invoices/send`, only those never sent), or when it is created if the organization turned on
`autoSendInvoices`. It goes to the tenants who can open it in the portal and have not moved out, else to the last ones who
left (`GET /api/invoices/{id}/recipients`); when nobody can receive it, it stays unsent (`409` by hand). `sentAt` is the
first send; every send is in `GET /api/invoices/{id}/reminders`.

## Email verification

A user who registers with an email (`POST /api/auth/register`) cannot log in **with that email** until they open the
link mailed to them. Users created by an admin or staff, and users who registered with a phone only, are not affected.
A user created with an email by an admin (`POST /api/users`) or by staff (`POST /api/tenants`) gets a "Confirm your
email address" mail with the same kind of link: they can log in at once, and opening it only sets `emailVerifiedAt`
(`emailVerified` in the tenant lookup / detail). This mail is sent whatever `Auth:RequireEmailVerification` says.
An admin who changes a user's email (`PATCH /api/users/{id}`) mails a link to the new address the same way (a
self-registered user still waiting gets the "Verify" mail, and can log in with the new email once they open it).

| Endpoint | Body | Result |
| --- | --- | --- |
| `POST /api/auth/register` | as before | `200`, `awaitingEmailVerification: true`; mails `{EmailVerification:LinkUrl}?token=...` |
| `POST /api/auth/verify-email` | `{ "token": "..." }` | `204` (does not log in); `400` "Verification link is invalid or expired" for an unknown, used or expired token |
| `POST /api/auth/verify-email/resend` | `{ "email": "..." }` | always `204` (mail sent by a background job, only to an account whose email is not verified yet); `429` past the limits |
| `POST /api/auth/login` | as before | `403` with `errorCode: "email_not_verified"` when the password is right but the email is not verified yet |

- The link opens the **frontend** page, which shows a button that posts the token: the API has no `GET` that verifies
  (mail scanners open every link they see). A link works once, for 24 hours; a new one retires the previous one.
- Limits: one mail per address every 60 seconds and 5 per 24 hours, 20 per IP per hour. Resend counts the same for
  an address with or without an account; the mail sent at registration counts toward its address too, so right after
  registering a resend gets `429`. `429` carries `Retry-After` (seconds), `retryAfterSeconds` and
  `errorCode: "rate_limited"`. Registration over a limit still creates the account, without a mail.
- An account that registered itself and never verified its email is released
  `EmailVerification:UnverifiedAccountRetention` (7 days) after it was created or last edited by an admin, by the
  `release-unverified-accounts` job, unless it ever logged in (by phone) or is used by a lease, an organization, a
  role or a tenant profile: it is soft-deleted, so its email and phone can register again.

| Setting | Env var (`docker-compose.deploy.yml`) | Default | Meaning |
| --- | --- | --- | --- |
| `Auth:RequireEmailVerification` | `AUTH_REQUIRE_EMAIL_VERIFICATION` | `true` (`false` in `docker-compose.deploy.yml`) | Turns the rule on. Needs `Email:Mode` `DryRun` or `Smtp`, otherwise the API does not start. |
| `EmailVerification:LinkUrl` | `EMAIL_VERIFICATION_LINK_URL` | `http://localhost:3000/verify-email` in `Development` | Frontend verification page: absolute `https` URL (`http` only on localhost). Required unless `Email:Mode = Disabled`. |
| `EmailVerification:Limits:ResendCooldown` / `DailyPerEmail` / `HourlyPerIp` | — | `00:01:00` / `5` / `20` | The limits above. |
| `EmailVerification:UnverifiedAccountRetention` | — | `7.00:00:00` | How long an unverified self-registered account keeps its email / phone after its creation or last edit (at least 1 day). |

## Passwords and sign-in limits

| Endpoint | Body | Result |
| --- | --- | --- |
| `POST /api/auth/password/forgot` | `{ "email": "..." }` | always `204`; a background job mails `{PasswordReset:LinkUrl}?token=...` if an active account uses that email; `429` past the limits |
| `POST /api/auth/password/reset` | `{ "token": "...", "password": "...", "passwordConfirmation": "..." }` | `204` (does not log in); `400` "Password reset link is invalid or expired" for an unknown, used or expired token |
| `PUT /api/auth/me/password` | `{ "currentPassword": "...", "newPassword": "...", "newPasswordConfirmation": "..." }` | `204` with new auth cookies for this session; `400` with `errors.currentPassword` when the current password is wrong |
| `PATCH /api/auth/me` | `{ "fullName": "..." }` | `200` with the user; email and phone are changed by staff (`PATCH /api/users/{id}`) |

- A reset link works once, for 1 hour; a new one retires the previous one. It also verifies the email it was sent
  to, so a self-registered user who lost the verification mail can get in this way. Mails are limited like
  verification links (60 seconds per address, 5 per 24 hours, 20 per IP per hour, counted apart from them). The mail
  is logged whole in `message_deliveries`, link included, like every other mail.
- Changing or resetting a password signs out every other session at once: refresh tokens are revoked
  (`PASSWORD_CHANGED` / `PASSWORD_RESET`), and access tokens issued before the change are refused (claim `pwv`,
  `users.password_changed_at` to the millisecond).
- Sign-in: 5 wrong passwords in 15 minutes for one email or phone from one IP, 50 for it from every IP together, or
  20 from one IP, refuse the next attempts with `429` (`Retry-After`, `errorCode: "rate_limited"`), even with the
  right password; parallel attempts cannot get past them. Wrong passwords typed from another IP do not lock the owner
  out below 50. A successful sign-in clears the count of that email / phone for that IP; a password reset clears it
  for every email, phone and IP of the account. A right password never counts, even when the request then fails.
  Wrong current passwords on `PUT /api/auth/me/password` count the same.
- A refresh token used again within 30 seconds of its rotation (two tabs, a retry after a timeout) gets a new session
  while the token it was rotated to is still active; later, or once that session ended, it signs the user out
  everywhere.

| Setting | Env var (`docker-compose.deploy.yml`) | Default | Meaning |
| --- | --- | --- | --- |
| `PasswordReset:LinkUrl` | `PASSWORD_RESET_LINK_URL` | `http://localhost:3000/reset-password` in `Development` | Frontend page that sets the new password: absolute `https` URL (`http` only on localhost). Required unless `Email:Mode = Disabled`. |
| `PasswordReset:Limits:ResendCooldown` / `DailyPerEmail` / `HourlyPerIp` | — | `00:01:00` / `5` / `20` | Limits on reset mails. |
| `Auth:LoginLimits:FailuresPerIdentifierFromIp` / `FailuresPerIdentifier` / `FailuresPerIp` / `Window` | — | `5` / `50` / `20` / `00:15:00` | Limits on wrong passwords. |
| `Auth:RefreshTokenReuseGracePeriod` | — | `00:00:30` | How long a rotated refresh token sent again still gets another session (up to 5 times, e.g. tabs refreshing together). |

## Rate limiting

Every request counts against a limit, kept in memory (one API instance; a restart clears it). Requests come back one by
one (20 per minute: one every 3 seconds), so a client that saved up its whole limit can send almost twice that in its
first window. Over a limit: `429` with `Retry-After`, `retryAfterSeconds` and `errorCode: "rate_limited"`.

| Setting | Default | Counts |
| --- | --- | --- |
| `RateLimiting:Window` | `00:01:00` | Time in which a used-up limit comes back in full, for every limit below. |
| `RateLimiting:RequestsPerUser` | `300` | Requests of one signed-in user, whatever the address. |
| `RateLimiting:AnonymousRequestsPerIp` | `300` | Requests without a valid access token, per IP (IPv6: per /64). |
| `RateLimiting:AuthRequestsPerIp` | `20` | `register`, `login`, `verify-email`, `verify-email/resend`, `password/forgot` and `password/reset` together, per IP. |
| `RateLimiting:OnlinePaymentRequestsPerUser` | `10` | Online checkouts and gateway return pages together, per user. |

`GET /health`, `POST /api/auth/logout` and the payment gateway IPN are never limited. Wrong passwords and mailed links
have their own, stricter limits (see [Passwords and sign-in limits](#passwords-and-sign-in-limits)).

## Background jobs

Recurring jobs run on [Hangfire](https://www.hangfire.io/) inside the API process, with Postgres as storage. Hangfire
creates and upgrades its own tables in a separate `hangfire` schema on startup (same database, not part of the EF Core
migrations) — no `--migrate` step needed for it.

| Setting (`appsettings.json`) | Env var (`docker-compose.yml`) | Default | Meaning |
| --- | --- | --- | --- |
| `BackgroundJobs:Enabled` | `BACKGROUND_JOBS_ENABLED` | `true` | Run the Hangfire server (workers + recurring schedule) in this process. |
| `BackgroundJobs:DashboardEnabled` | `BACKGROUND_JOBS_DASHBOARD_ENABLED` | `false` (`true` in `Development`) | Map the dashboard at `/hangfire`. |
| `BackgroundJobs:WorkerCount` | `BACKGROUND_JOBS_WORKER_COUNT` (`docker-compose.deploy.yml` only, default `1`) | `2` | Number of Hangfire workers (1–50). |

Jobs (all cron expressions are in **UTC**, the same "today" as the rest of the backend):

| Job id | Schedule | What it does |
| --- | --- | --- |
| `expire-leases` | `5 0 * * *` (00:05 UTC daily) | Moves every `ACTIVE` lease whose `end_date` is before today to `EXPIRED`, moves its tenants out on `end_date` and frees the room. |
| `mark-overdue-invoices` | `15 0 * * *` (00:15 UTC daily) | Moves every `PENDING` / `PARTIAL` invoice whose `due_date` is before today to `OVERDUE` and adds its late fee once (property late fee, else organization). |
| `generate-due-invoices` | `30 0 * * *` (00:30 UTC daily) | In organizations with `auto_generate_invoices`, creates the invoice of every lease whose current period (see [Billing periods](#billing-periods)) has none yet; records one `invoice_generation_runs` row per organization and month with the leases it skipped and why. |
| `void-expired-online-payments` | `*/10 * * * *` (every 10 minutes) | Voids online gateway payments (VNPay, MoMo) still `PENDING` 30 minutes after they were created (15-minute link + 15 minutes for a late IPN), so the tenant can start a new one. |
| `sync-tasks` | `*/15 * * * *` (every 15 minutes) | Opens, refreshes and resolves every organization's system tasks (missing utility readings, overdue invoices, leases ending within 30 days). |
| `release-unverified-accounts` | `0 18 * * *` (18:00 UTC daily, 01:00 Vietnam time) | Soft-deletes self-registered accounts whose email was not verified within `EmailVerification:UnverifiedAccountRetention` of their creation or last edit and that nothing uses, so their email / phone can register again. |
| `dispatch-notifications` | `* * * * *` (every minute) | Mails the `EMAIL` notifications that are due (see [Notification emails](#notification-emails)). |
| `purge-notifications` | `30 18 * * *` (18:30 UTC daily, 01:30 Vietnam time) | Deletes in-app notifications read more than 90 days ago and email ones sent more than 30 days ago. |
| `remind-upcoming-invoices` | `45 0 * * *` (00:45 UTC daily) | In organizations with `invoiceReminderDaysBefore`, sends once more every invoice already sent and not paid in full that is due within that many days. |
| `notify-expiring-leases` | `50 0 * * *` (00:50 UTC daily) | Tells the organization's admins and the representative tenant about active leases without a renewal, 30 and 7 days before they end. |
| `notify-due-tasks` | `55 0 * * *` (00:55 UTC daily) | Tells the assignee (or the admins) about open tasks due today, and once more when overdue. |

- **Dashboard** (`/hangfire`) requires the `background-job:manage` permission — by default only `platform_admin` has
  it. Log in first (e.g. `POST /api/auth/login` from Scalar on the same host) so the browser sends the `accessToken`
  cookie; anonymous requests get 401, users without the permission 403. From there you can trigger a recurring job by
  hand (*Recurring Jobs* → *Trigger now*).
- **Turn jobs off while developing** (e.g. when debugging against a shared database):

  ```bash
  BackgroundJobs__Enabled=false dotnet run --project src/BoardingHouse.Api
  ```

- Failed runs are not retried automatically — jobs are idempotent and the next scheduled run picks up what was left.

## Deploy

A dev/test server (test data, payment sandboxes) runs on an Ubuntu VPS managed by [Coolify](https://coolify.io/), with
`ASPNETCORE_ENVIRONMENT=Development`, from `docker-compose.deploy.yml` (not `docker-compose.yml`, which is for local
Docker). Every push to the `dev` branch (a merge from `main` or another branch, or a direct commit) deploys: when the
tests pass, `.github/workflows/ci.yml` builds the image, pushes it to `ghcr.io/dothanhtien/boarding-house-api`
(`<sha>` + `latest`) and triggers the Coolify deploy; the VPS never builds. Pull requests and pushes to `main` only
run the tests. The one-off `migrate` service runs `--migrate --seed-rbac` before `api` starts, and `api` only starts
if it succeeds. Variables: see `.env.dev.example`; real values live in Coolify.

- Roll back: set `API_IMAGE_TAG` to an older commit SHA in Coolify and redeploy. Hangfire keeps the recurring jobs the
  older image does not know and logs a `JobLoadException` each time one is due (the other jobs still run): delete them
  on `/hangfire` (*Recurring Jobs*, needs `BACKGROUND_JOBS_DASHBOARD_ENABLED=true`); a newer image registers them again
  when it starts. Before notifications, these are `dispatch-notifications` and `purge-notifications`; `PENDING` emails
  wait for the newer image.
- Health: `GET /health` (anonymous, liveness only, not logged unless it fails).
- Behind Traefik, the client IP comes from `X-Forwarded-For`, trusted only from `ForwardedHeaders:KnownNetworks`
  (CIDR list; empty = loopback only).
- Migrations must be backward compatible with the previous release (add, then remove in a later release): the old
  `api` container may still be serving while `migrate` runs.
- Payment gateways (`VNPAY_PAYMENT_URL`, `MOMO_BASE_URL`...) and `ASPNETCORE_ENVIRONMENT` have no default in
  `docker-compose.deploy.yml`: every environment states them.
- `Development` exposes the Scalar UI (`/scalar/v1`) and puts the exception in 500 responses: test data only.

## Stop & clean up

```bash
docker compose down        # stop containers, keep data
docker compose down -v     # stop containers + delete Postgres/Redis/pgAdmin data volumes
```
