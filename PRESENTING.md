# Presentation support — Wiremit take-home

## Demo script (≈ 8–10 minutes)

### 1. Start from scratch

```bash
cp .env.example .env
docker compose up --build
```

Wait until the API healthcheck is green:

```bash
curl -s http://localhost:8080/health
# → {"status":"ok"}
```

Open the web UI at http://localhost:4200 (or keep using curl).

### 2. Create a transfer

```bash
curl -s -X POST http://localhost:8080/transfers \
  -H 'Content-Type: application/json' \
  -d '{"customerId":1,"recipientId":1,"amount":100}' | jq
```

Point out:

- Fee is **3.00** (3% of 100).
- Status is **PENDING**.
- Response is **201** with a `Location` header.
- DB CHECK constraints guarantee `total = amount + fee` and `fee >= 2`.

### 3. Try an invalid transfer

```bash
# Amount too low
curl -s -X POST http://localhost:8080/transfers \
  -H 'Content-Type: application/json' \
  -d '{"customerId":1,"recipientId":1,"amount":5}' | jq

# Recipient belongs to a different customer
curl -s -X POST http://localhost:8080/transfers \
  -H 'Content-Type: application/json' \
  -d '{"customerId":1,"recipientId":3,"amount":50}' | jq
```

Show the ProblemDetails body and the clear messages.

### 4. Cancel a PENDING transfer

```bash
# Use the id returned from step 2
curl -s -X PATCH http://localhost:8080/transfers/<id>/cancel | jq

# Cancel again → 409 Conflict
curl -s -o /dev/null -w "%{http_code}\n" -X PATCH http://localhost:8080/transfers/<id>/cancel
```

Explain the atomic `UPDATE … WHERE status='PENDING' RETURNING` that makes concurrent cancels safe.

### 5. Run the three analytical queries

```bash
docker compose exec db psql -U wiremit -d wiremit -f /docker-entrypoint-initdb.d/01-schema.sql
# (schema already loaded; instead run the queries file)
docker compose exec -T db psql -U wiremit -d wiremit < db/queries.sql
```

Walk through:

- **(a)** PENDING older than 1 hour (sample data contains both older and newer).
- **(b)** Current-month totals per customer, highest first.
- **(c)** Customers with no transfers (Carol) via `NOT EXISTS`.

### 6. (Optional) UI walkthrough

Select Alice → David, type 66.67, show fee preview = 2.00, create, then cancel from the list.

---

## One design decision to be proud of

**Composite foreign key `(recipient_id, customer_id) → recipients(id, customer_id)`**  
combined with the explicit application check.  
This makes it *impossible* at the database level for a transfer to reference a recipient that belongs to a different customer, even if application code is later changed or bypassed. The UNIQUE on `(id, customer_id)` is the minimal extra index needed to support that FK.

---

## One thing to improve with more time

**Idempotency keys on `POST /transfers`.**  
Clients (especially mobile) retry; without an idempotency key a network blip can create duplicate PENDING transfers. A short-lived unique constraint on `(customer_id, idempotency_key)` plus a lookup before insert would close that gap cleanly and is the highest-value hardening step after authentication.
