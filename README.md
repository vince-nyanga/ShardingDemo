# ShardingDemo

A minimal ASP.NET Core Web API demonstrating hash-based database sharding across 3 PostgreSQL instances. Built as a companion to the [database sharding blog post](../newsletter.md).

## How It Works

**Three PostgreSQL instances** each hold an identical schema (`users` and `orders` tables) but different data. A `ShardRouter` decides where data lives using two strategies:

1. **Hash-based routing** — `FNV-1a(username) % 3` determines which shard stores a new user
2. **ID-based routing** — Instagram-style 64-bit IDs embed the shard number in the bits, so lookups by ID never need to query more than one shard

## Running It

Start the 3 PostgreSQL shards:

```bash
docker compose up -d
```

Run the API (from the `src/ShardingDemo` directory):

```bash
dotnet run
```

The API starts on `http://localhost:5000` by default.

## Example Requests

### Create a user

The router hashes the username to pick a shard. The returned ID has the shard baked in.

```bash
curl -s -X POST http://localhost:5000/api/users \
  -H "Content-Type: application/json" \
  -d '{"username": "alice", "email": "alice@example.com"}' | jq
```

### Get a user by ID (single-shard lookup)

The shard is extracted from the ID — no scatter-gather needed.

```bash
curl -s http://localhost:5000/api/users/YOUR_USER_ID | jq
```

### Create an order (colocated with user)

Orders live on the same shard as their user. This keeps "user + orders" queries cheap.

```bash
curl -s -X POST http://localhost:5000/api/users/YOUR_USER_ID/orders \
  -H "Content-Type: application/json" \
  -d '{"productName": "Mechanical Keyboard", "amount": 149.99}' | jq
```

### Get a user's orders (single-shard query)

Because orders are colocated, this hits exactly one shard.

```bash
curl -s http://localhost:5000/api/users/YOUR_USER_ID/orders | jq
```

### Search users (scatter-gather across all shards)

This fans out to all 3 shards in parallel — check `X-Shards-Queried` header and `sharding_info` in the response to see the cost.

```bash
curl -s "http://localhost:5000/api/users?search=ali" | jq
```

## Sharding Concepts Demonstrated

| Concept | Where to Look |
|---|---|
| **Instagram-style IDs** | `Sharding/ShardedIdGenerator.cs` — 41-bit timestamp + 13-bit shard + 10-bit sequence |
| **Hash-based routing** | `Sharding/ShardRouter.cs` — FNV-1a hash mod shard count |
| **ID-based routing** | `ShardRouter.GetShardIndexFromId()` — extract shard from ID bits |
| **Data colocation** | `Endpoints/OrderEndpoints.cs` — orders placed on same shard as user |
| **Scatter-gather** | `Endpoints/UserEndpoints.cs` search endpoint — parallel fan-out to all shards |
| **Timing visibility** | Search response includes per-shard timing in `sharding_info` |

## What This Doesn't Cover

This is an educational demo. Production sharding systems also need:

- **Resharding / rebalancing** — what happens when you need to add a 4th shard? This demo uses simple modulo, which requires moving most data. Production systems use consistent hashing or virtual shards to minimize data movement.
- **Replication** — each shard here is a single PostgreSQL instance with no replicas. Production shards need read replicas and failover.
- **Cross-shard transactions** — this demo doesn't support transactions that span multiple shards. In practice, you'd need two-phase commit (2PC) or saga patterns.
- **Cross-shard joins** — there's no way to JOIN data across shards. Queries that need data from multiple shards must use scatter-gather.
- **Connection pooling** — we create a new connection per request. Production systems use PgBouncer or similar poolers.
- **Monitoring and observability** — tracking per-shard latency, connection counts, data distribution skew.
- **Schema migrations** — DDL changes must be coordinated across all shards simultaneously.
- **Shard map management** — this demo hardcodes 3 shards. Production systems store the shard map in a metadata database or service like ZooKeeper / etcd.
