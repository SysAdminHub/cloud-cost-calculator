# Cloud Cost Calculator

Pick the cloud subscriptions you pay for, see what they cost per month, per year and over 5 years, and find a
self-hosted alternative for each one. Results can be shared anonymously; a public stats page shows the community results.

.NET 10 · Blazor WebAssembly (client) hosted by an ASP.NET Core Minimal API (server) · SQLite · one container

- No user accounts, no cookies for visitors, no tracking, no IP addresses stored.
- Everything public lives under `/calc`, the admin area under `/admin` (password + TOTP login).
- Imprint and privacy policy are entered in the admin area – they are not part of the code.

## Run your own instance

### 1. Start the container

```bash
git clone <this repository> cloud-cost-calculator
cd cloud-cost-calculator
docker compose up -d --build
```

This builds the image from the `Dockerfile` and starts it as described in [`docker-compose.yml`](docker-compose.yml)
(also works with `podman compose`). The app serves plain HTTP on port 8080, by default only on `127.0.0.1`.
Put a reverse proxy with HTTPS in front of it (Caddy, NGINX, Traefik, …) – the admin login cookie only works
over HTTPS (or on `localhost`). If your proxy always sets `X-Forwarded-For`, set `TRUST_FORWARDED_HEADERS: "true"`
in `docker-compose.yml` (see [Configuration](#configuration)).

All data lives in the volume `cloud-cost-calculator_calc-data` (`/data` inside the container) – include it in your backups.

**Update** to a newer version: `git pull`, then `docker compose up -d --build`. The data stays in the volume.

<details>
<summary>Without Compose</summary>

```bash
docker build -t cloud-cost-calculator .
docker run -d --name calc --restart unless-stopped -p 127.0.0.1:8080:8080 -v calc-data:/data cloud-cost-calculator
```
</details>

### 2. Create the admin account

1. As long as no admin account exists, the log shows a one-time setup token:
   ```bash
   docker compose logs calc
   ```
   `No admin account yet. Open /admin/setup and enter this one-time setup token: 3f9c…`
   (a new token on every start, until the setup is done)
2. Open `https://<your-host>/admin/setup`, enter the token and scan the QR code with an authenticator app
   (Aegis, 2FAS, Bitwarden Authenticator, …).
3. Choose a password (at least 12 characters) and confirm with the current code from the app.

From then on the setup page is disabled and `/admin` asks for password + code.

**Reset** (forgot password, lost phone): delete `admin.json` from the data folder and restart the app –
the setup starts again with a new token.

### 3. Enter imprint and privacy policy

1. Log in and open `/admin/legal` (link "Imprint & Privacy" on the admin page).
2. Click **Insert template** to get a starting text, replace the `[placeholders]` with your details and click **Save**.
   The text is live immediately on `/calc/imprint` and `/calc/privacy`.

The texts are written in Markdown (`# Heading`, `**bold**`, `[link](https://…)`, empty line = new paragraph).
Raw HTML is shown as plain text and only `http(s)`, `mailto:`, `tel:` and relative links are kept.
They are stored as `legal/imprint.md` and `legal/privacy.md` in the data folder – never in Git, so your personal
details stay out of the repository. Until a text is saved, the page shows "This page has not been set up yet".
Saving an empty text removes the page again.

The privacy template describes what this app stores. Your reverse proxy and hosting provider may log more
(for example IP addresses in access logs) – add that under "Hosting". The template is a starting point, not legal advice.

### 4. Optional: put a reverse proxy login in front of `/admin`

The admin area protects itself, so this is not required. If your platform can require its own login for some paths,
keep `/calc` and `/healthz` public and everything else behind it.

### Cloud in a Bottle

The repository contains a manifest (`cloudinabottle.toml`): the platform builds the image from the `Dockerfile`,
sets the data folder via `BOTTLE_APP_DATA_DIR`, makes only `/calc` public and uses `/healthz` as health check.
Steps 2 and 3 above work the same way; the setup token is in the app log of the platform.

## Configuration

| Variable | Default | Purpose |
|---|---|---|
| `BOTTLE_APP_DATA_DIR` | `/data` in the container, `./data` otherwise | Data folder: `calc.db` (database), `admin.json` (admin credentials), `keys/` (keys for the login cookie), `legal/` (imprint and privacy policy) |
| `TRUST_FORWARDED_HEADERS` | `false`, but `true` on Cloud in a Bottle | `true` = take the client IP from `X-Forwarded-For` (last entry). Set it only behind a reverse proxy that always sets this header, otherwise clients can fake their IP. Used for rate limiting only. If the variable is not set and `BOTTLE_APP_ID` exists (Cloud in a Bottle, whose router always sets the header), it counts as `true`. |
| `ASPNETCORE_HTTP_PORTS` | `8080` in the container | Listen port |

No secrets are passed in environment variables: the admin account and the legal texts are created in the browser.

## Run locally (development)

```powershell
dotnet run --project src/CloudCostCalculator.Server --launch-profile http
```

Then open http://localhost:5080/calc/ – the setup token for `/admin/setup` is in the console output.
Local data goes to `./data` (ignored by Git).

## Project structure

```
src/
  CloudCostCalculator.Shared   DTOs, pricing logic, subscription catalog (services, default prices, self-hosted alternatives),
                               self-hosting presets and the savings calculation (SelfHosting.cs)
  CloudCostCalculator.Client   Blazor WASM app, served under /calc (StaticWebAssetBasePath=calc, <base href="/calc/">)
    Components/                self-hosted setup card, feedback card, legal page
    Models/                    calculator rows and the self-hosted setup (state of the page)
    Services/                  money formatting, result link (#...), usage counter, theme
  CloudCostCalculator.Server   Minimal API, hosts the client
    Admin/                     admin login: password hashing, TOTP, admin.json
    AdminUi/                   admin pages (plain HTML + JS)
    Endpoints/                 public API (/calc/api) and admin API (/api/admin)
    Legal/                     imprint and privacy policy (Markdown files in the data folder)
    Storage/                   SQLite access
```

## Routes

| Path | What |
|---|---|
| `/calc/` | Calculator (Blazor) – also `/calc/stats`, `/calc/imprint`, `/calc/privacy` |
| `/calc/api/subscriptions` | GET catalog |
| `/calc/api/submissions` | POST anonymous submission incl. `currency` (`EUR` or `USD`, default `EUR`); rate limited: 10/min per IP, IP is not stored |
| `/calc/api/stats` | GET public stats |
| `/calc/api/events` | POST usage counter: `{ "kind": "PageView", "target": "/stats" }` or `ServiceSelected` / `ServiceDeselected` with a service id. Only whitelisted values are stored, counted per day. |
| `/calc/api/legal/{imprint\|privacy}` | GET the page as HTML (404 until it has been set up) |
| `/calc/api/feedback` | POST `{ "kind": "SuggestService", "serviceName": "…", "alternative": "…" }` or `{ "kind": "WrongPrice", "serviceId": "netflix", "currency": "EUR", "currentPrice": 14.99 }`; texts max. 80 characters, rate limited: 5 per 10 min per IP, IP is not stored |
| `/admin/setup` | One-time creation of the admin account (only until it exists) |
| `/admin/login` | Login: password + TOTP code |
| `/admin` | Admin page: submissions with delete button (login required) |
| `/admin/log` | Usage log: page views per day and page, ticked / unticked services (login required) |
| `/admin/legal` | Edit imprint and privacy policy (login required) |
| `/admin/feedback` | Suggested services and reported prices, with a "Done" button that deletes the entry (login required) |
| `/api/admin/setup/start`, `/api/admin/setup/complete` | Setup API (only until the admin account exists) |
| `/api/admin/login`, `/api/admin/logout` | POST, login rate limited: 5 attempts per 15 min per IP (shared with setup) |
| `/api/admin/submissions` | GET list, `DELETE /api/admin/submissions/{id}` (login required) |
| `/api/admin/log?days=30` | GET usage counters of the last n days (login required) |
| `/api/admin/legal/{imprint\|privacy}` | GET / PUT the Markdown text (login required) |
| `/api/admin/feedback` | GET list, `DELETE /api/admin/feedback/{id}` (login required) |
| `/healthz` | Health check (includes a DB ping) |

`/` and `/calc` redirect to `/calc/`.

## Security details

- Login cookie `__Host-ccc-admin` (HttpOnly, Secure, SameSite=Strict, 8 hours, only after login – visitors never get a cookie).
- The password is stored as a PBKDF2-SHA256 hash, together with the TOTP secret in `admin.json` (file mode 600).
- 5 attempts per 15 minutes per IP for login and setup; every TOTP code works only once.
- State-changing admin requests need the header `X-Admin-Request: 1`.
- Admin pages are sent with `Cache-Control: no-store`, a strict Content-Security-Policy and `X-Frame-Options: DENY`.

## Notes

- Default prices in `SubscriptionCatalog.cs` are example values (approximate German list prices in EUR, approximate US list prices in USD) – please verify them.
- Currency: users switch between EUR and USD. Prices they haven't edited switch to the example price of the other currency; edited prices keep their number. Amounts are never converted: each submission stores its currency, and the stats show averages per currency. Older databases get a `currency` column (default `EUR`) on startup.
- Money is stored as integer cents. Totals are recalculated on the server; the client total is only checked for consistency.
- Data stored per submission: date (no time), services, prices, billing cycle, totals. No IPs, user agents or cookies.
- Usage log (`usage_counts` table): one counter per day, event kind and page / service id. No amounts, no times, no IPs. An older `visits` table is migrated into it automatically on startup.

## License

MIT – see [LICENSE](LICENSE).
