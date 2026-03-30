-- This script runs on every shard during docker compose startup.
-- Each shard gets an identical schema but will hold different data
-- based on the hash of the user's shard key.

CREATE TABLE IF NOT EXISTS users (
    id BIGINT PRIMARY KEY,
    username VARCHAR(100) NOT NULL,
    email VARCHAR(255) NOT NULL,
    created_at TIMESTAMP DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS orders (
    id BIGINT PRIMARY KEY,
    user_id BIGINT NOT NULL,
    product_name VARCHAR(255) NOT NULL,
    amount DECIMAL(10,2) NOT NULL,
    created_at TIMESTAMP DEFAULT NOW()
);

-- We intentionally do NOT add a foreign key from orders.user_id -> users.id.
-- In a sharded system, both tables use the same shard key (user_id), so
-- referential integrity is guaranteed by the routing layer, not the database.
-- Cross-shard foreign keys are impossible anyway.
