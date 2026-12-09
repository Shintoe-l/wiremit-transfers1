# Wiremit — USD Transfers Service (Take-home)

A first version of a USD money-transfer service: customers send money to saved recipients.  
**Fee = 3% of amount, minimum USD 2.00.** The customer pays `amount + fee`.  
Amounts must be between **USD 10 and USD 1,000** inclusive.

Quality over size: the service runs, is tested, and is documented so every line can be explained in a live presentation.

---

## Stack

| Layer        | Choice |
|--------------|--------|
| API          | .NET 8 ASP.NET Core (minimal APIs) |
| Database     | PostgreSQL via Npgsql (plain SQL schema) |
| Tests        | xUnit + Testcontainers.PostgreSql |
| Front-end    | Angular 19 (standalone components, reactive forms) |
| Ops          | Docker / docker-compose, GitHub Actions |

---

## Quick start

```bash
# 1. Copy environment file
cp .env.example .env

# 2. Start everything (API + Postgres + Angular via nginx)
docker compose up --build

# API:  http://localhost:8080
# Web:  http://localhost:4200
# DB:   localhost:5432  (user/pass/db from .env)
```

API only (with local Postgres already running and schema applied):

```bash
export ConnectionStrings__Default="Host=localhost;Port=5432;Database=wiremit;Username=wiremit;Password=wiremit"
dotnet run --project src/Wiremit.Api
```

Angular dev server (API must be running on :8080):

```bash
cd web && npm install && npm start
# opens http://localhost:4200
```

---

## Running tests

```bash
dotnet test
```

- **FeeCalculatorTests** — pure unit tests, no database required.
- **TransferApiTests** — integration tests against a real Postgres started by **Testcontainers**. Docker must be available.

In CI the same `dotnet test` runs on every push (see `.github/workflows/ci.yml`).

---

## Example curl commands

```bash
# Health
curl -s http://localhost:8080/health

# List customers
curl -s http://localhost:8080/customers | jq

# Create a transfer (Alice → David, $100)
curl -s -X POST http://localhost:8080/transfers \
  -H 'Content-Type: application/json' \
  -d '{"customerId":1,"recipientId":1,"amount":100}' | jq

# Get transfer
curl -s http://localhost:8080/transfers/11 | jq

# Cancel a PENDING transfer
curl -s -X PATCH http://localhost:8080/transfers/11/cancel | jq

# Customer transfers filtered by status
curl -s 'http://localhost:8080/customers/1/transfers?status=PENDING' | jq
```

---

## Bugs found in the original fee function

Original (Python):

```python
def calculate_fee(amount):
    fee = amount * 0.3          # (1) wrong rate: 30% instead of 3%
    if fee < 2:
        fee == 2                # (2) comparison instead of assignment — min never applied
    return round(fee)           # (3) rounds to integer, drops cents
                                # (4) uses float arithmetic for money
```

Fixed in `FeeCalculator.Calculate(decimal amount)`:

1. Rate is `0.03m`.
2. Assignment `fee = MinimumFee` when below the floor.
3. `Math.Round(fee, 2, MidpointRounding.AwayFromZero)` keeps cents.
4. Entirely `decimal` — never `double`/`float`.

---

## Design focus

I focused on:

1. **Correct money handling** — decimal + NUMERIC(12,2) + AwayFromZero rounding, enforced by DB CHECKs.
2. **Safe cancel** — single `UPDATE … WHERE status = 'PENDING' RETURNING` so concurrent cancels cannot double-apply.
3. **Schema as source of truth** — `db/schema.sql` is loaded by Postgres on first start; no EF migrations.
4. **Clear validation** — ProblemDetails-style errors for every 400 path, including malformed JSON.
5. **Small surface** — minimal APIs, one repository class, DTOs only in responses.

---

## Supporting read endpoints (for the Angular UI)

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/customers` | Customer picker |
| GET | `/customers/{id}/recipients` | Recipient picker for that customer |

These are intentionally simple; they are documented here so reviewers know they exist.

---

## Unfinished / next steps

- **Authentication & authorization** — currently open; would add JWT or API keys.
- **Idempotency keys** on `POST /transfers` to protect against double-submit.
- **Pagination** on transfer lists.
- **Structured logging** (Serilog) and request correlation IDs.
- **Migrations tool** (e.g. Flyway/Liquibase or a simple versioned SQL runner) once schema evolves.
- **Full Angular e2e** and a locked `package-lock.json` for reproducible `npm ci` in CI.
- Integration tests currently require Docker (Testcontainers). A pure in-memory alternative could be added for offline runs.

---

## Project layout

```
wiremit/
├── db/
│   ├── schema.sql          # tables, constraints, indexes, sample data
│   └── queries.sql         # the three analytical queries
├── src/Wiremit.Api/
│   ├── Program.cs          # minimal API endpoints
│   ├── Data/TransferRepository.cs
│   ├── Services/FeeCalculator.cs
│   ├── Models/Dtos.cs
│   └── Dockerfile
├── tests/Wiremit.Api.Tests/
│   ├── FeeCalculatorTests.cs
│   └── TransferApiTests.cs
├── web/                    # Angular standalone app
├── docker-compose.yml
├── .env.example
├── .github/workflows/ci.yml
├── README.md
└── PRESENTING.md
```
