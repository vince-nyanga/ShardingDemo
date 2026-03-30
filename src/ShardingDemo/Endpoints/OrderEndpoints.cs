using Dapper;
using ShardingDemo.Sharding;

namespace ShardingDemo.Endpoints;

public static class OrderEndpoints
{
    public record CreateOrderRequest(string ProductName, decimal Amount);

    public record OrderResponse(long Id, long UserId, string ProductName, decimal Amount, DateTime CreatedAt);

    public static void MapOrderEndpoints(this WebApplication app)
    {
        // POST /api/users/{userId}/orders — Create an order colocated with its user.
        //
        // Colocation is a key sharding concept: we store the order on the SAME shard
        // as the user. This means "get user + all their orders" is a single-shard query.
        // If orders were sharded independently, fetching a user's orders would require
        // scatter-gather across all shards.
        app.MapPost("/api/users/{userId:long}/orders", async (long userId, CreateOrderRequest request, ShardRouter router, ShardedIdGenerator idGenerator) =>
        {
            // Route to the user's shard — the order lives with its parent user.
            int shardIndex = router.GetShardIndexFromId(userId);
            long orderId = idGenerator.NextId(shardIndex);

            await using var conn = router.GetConnection(shardIndex);
            await conn.ExecuteAsync(
                "INSERT INTO orders (id, user_id, product_name, amount) VALUES (@Id, @UserId, @ProductName, @Amount)",
                new { Id = orderId, UserId = userId, request.ProductName, request.Amount });

            var order = await conn.QuerySingleAsync<OrderResponse>(
                "SELECT id, user_id AS UserId, product_name AS ProductName, amount, created_at AS CreatedAt FROM orders WHERE id = @Id",
                new { Id = orderId });

            return Results.Created($"/api/users/{userId}/orders/{orderId}", order);
        });

        // GET /api/users/{userId}/orders — Get all orders for a user.
        //
        // Because orders are colocated with users, this hits exactly one shard.
        // No scatter-gather needed. This is the reward for choosing user_id as
        // the shard key for both tables.
        app.MapGet("/api/users/{userId:long}/orders", async (long userId, ShardRouter router) =>
        {
            int shardIndex = router.GetShardIndexFromId(userId);

            await using var conn = router.GetConnection(shardIndex);
            var orders = await conn.QueryAsync<OrderResponse>(
                "SELECT id, user_id AS UserId, product_name AS ProductName, amount, created_at AS CreatedAt FROM orders WHERE user_id = @UserId",
                new { UserId = userId });

            return Results.Ok(orders);
        });
    }
}
