-- Wiremit USD Transfers Service - Database Schema
-- Source of truth for the database structure. Loaded via docker-entrypoint-initdb.d.

-- Customers table
CREATE TABLE customers (
    id          BIGSERIAL PRIMARY KEY,
    name        TEXT NOT NULL,
    email       TEXT NOT NULL UNIQUE,
    created_at  TIMESTAMPTZ NOT NULL DEFAULT now()
);

-- Recipients: each belongs to exactly one customer
CREATE TABLE recipients (
    id          BIGSERIAL PRIMARY KEY,
    customer_id BIGINT NOT NULL REFERENCES customers(id),
    name        TEXT NOT NULL,
    account_number TEXT NOT NULL,
    created_at  TIMESTAMPTZ NOT NULL DEFAULT now(),
    -- Composite unique so we can reference (id, customer_id) from transfers
    UNIQUE (id, customer_id)
);

-- Transfers
CREATE TABLE transfers (
    id            BIGSERIAL PRIMARY KEY,
    customer_id   BIGINT NOT NULL REFERENCES customers(id),
    recipient_id  BIGINT NOT NULL,
    amount        NUMERIC(12,2) NOT NULL,
    fee           NUMERIC(12,2) NOT NULL,
    total         NUMERIC(12,2) NOT NULL,
    status        TEXT NOT NULL DEFAULT 'PENDING',
    created_at    TIMESTAMPTZ NOT NULL DEFAULT now(),

    -- Ensure recipient belongs to the same customer
    FOREIGN KEY (recipient_id, customer_id)
        REFERENCES recipients(id, customer_id),

    -- Constraints
    CONSTRAINT chk_status CHECK (status IN ('PENDING', 'PAID', 'FAILED', 'CANCELLED')),
    CONSTRAINT chk_amount CHECK (amount >= 10 AND amount <= 1000),
    CONSTRAINT chk_fee    CHECK (fee >= 2),
    CONSTRAINT chk_total  CHECK (total = amount + fee)
);

-- Indexes matching the queries in queries.sql
-- (a) PENDING transfers older than 1 hour
CREATE INDEX idx_transfers_pending_created
    ON transfers (status, created_at)
    WHERE status = 'PENDING';

-- (b) totals per customer for current month
CREATE INDEX idx_transfers_customer_created
    ON transfers (customer_id, created_at);

-- (c) customers with no transfers (NOT EXISTS) benefits from FK index
CREATE INDEX idx_transfers_customer_id
    ON transfers (customer_id);

-- Sample data (relative dates so queries remain meaningful)

-- 3 customers (one with no transfers)
INSERT INTO customers (id, name, email, created_at) VALUES
    (1, 'Alice Johnson',  'alice@example.com',  now() - interval '90 days'),
    (2, 'Bob Smith',      'bob@example.com',    now() - interval '60 days'),
    (3, 'Carol Williams', 'carol@example.com',  now() - interval '30 days');

-- Reset sequence after explicit IDs
SELECT setval('customers_id_seq', (SELECT MAX(id) FROM customers));

-- 4 recipients
INSERT INTO recipients (id, customer_id, name, account_number, created_at) VALUES
    (1, 1, 'David Chen',   'ACC-1001', now() - interval '80 days'),
    (2, 1, 'Eva Martinez', 'ACC-1002', now() - interval '70 days'),
    (3, 2, 'Frank Lee',    'ACC-2001', now() - interval '50 days'),
    (4, 2, 'Grace Kim',    'ACC-2002', now() - interval '40 days');

SELECT setval('recipients_id_seq', (SELECT MAX(id) FROM recipients));

-- 10 transfers with mix of statuses and dates
-- Include PENDING older and newer than 1 hour; current month and previous months
INSERT INTO transfers (customer_id, recipient_id, amount, fee, total, status, created_at) VALUES
    -- Alice (customer 1)
    (1, 1, 100.00,  3.00, 103.00, 'PAID',      now() - interval '45 days'),
    (1, 2,  50.00,  2.00,  52.00, 'PAID',      now() - interval '20 days'),
    (1, 1, 250.00,  7.50, 257.50, 'FAILED',    now() - interval '10 days'),
    (1, 2,  75.00,  2.25,  77.25, 'PENDING',   now() - interval '2 hours'),   -- older than 1h
    (1, 1, 200.00,  6.00, 206.00, 'PENDING',   now() - interval '15 minutes'), -- newer than 1h
    -- Bob (customer 2)
    (2, 3, 500.00, 15.00, 515.00, 'PAID',      now() - interval '35 days'),
    (2, 4,  30.00,  2.00,  32.00, 'CANCELLED', now() - interval '15 days'),
    (2, 3, 150.00,  4.50, 154.50, 'PENDING',   now() - interval '3 hours'),   -- older than 1h
    (2, 4, 999.99, 30.00,1029.99, 'PENDING',   now() - interval '30 minutes'),-- newer than 1h
    (2, 3,  66.67,  2.00,  68.67, 'PAID',      now() - interval '5 days');    -- current-month-ish

-- Ensure sequences are ready for future inserts
SELECT setval('transfers_id_seq', (SELECT MAX(id) FROM transfers));
