using System.Diagnostics;
using Dapper;
using ShardingDemo.Sharding;

namespace ShardingDemo.Endpoints;

public static class UserEndpoints
{
    public record CreateUserRequest(string Username, string Email);

    public record UserResponse(long Id, string Username, string Email, DateTime CreatedAt);

    public record SearchResponse(
        List<UserResponse> Results,
        ShardingInfo ShardingInfo);

    public record ShardingInfo(
        int ShardsQueried,
        Dictionary<string, double> ShardTimingsMs,
        double TotalMs);

    public static void MapUserEndpoints(this WebApplication app)
    {
        // POST /api/users — Create a user on the shard determined by hashing the username.
        //
        // Why hash the username? Because it's the natural lookup key. When someone logs in
        // with their username, we can hash it to find the right shard without querying all of them.
        app.MapPost("/api/users", async (CreateUserRequest request, ShardRouter router, ShardedIdGenerator idGenerator) =>
        {
            // Step 1: Hash the username to pick a shard.
            int shardIndex = router.GetShardIndex(request.Username);

            // Step 2: Generate an ID that embeds the shard number.
            // Anyone who sees this ID can extract the shard — no lookup needed.
            long id = idGenerator.NextId(shardIndex);

            await using var conn = router.GetConnection(shardIndex);
            await conn.ExecuteAsync(
                "INSERT INTO users (id, username, email) VALUES (@Id, @Username, @Email)",
                new { Id = id, request.Username, request.Email });

            var user = await conn.QuerySingleAsync<UserResponse>(
                "SELECT id, username, email, created_at AS CreatedAt FROM users WHERE id = @Id",
                new { Id = id });

            return Results.Created($"/api/users/{id}", user);
        });

        // GET /api/users/{id} — Look up a user by their Instagram-style ID.
        //
        // This is the payoff of embedding the shard in the ID: we extract the shard
        // with pure bit math and query exactly one database. No scatter-gather.
        // Compare this to the search endpoint below, which must query ALL shards.
        app.MapGet("/api/users/{id:long}", async (long id, ShardRouter router) =>
        {
            // Extract the shard directly from the ID — this is O(1) bit math.
            int shardIndex = router.GetShardIndexFromId(id);

            await using var conn = router.GetConnection(shardIndex);
            var user = await conn.QuerySingleOrDefaultAsync<UserResponse>(
                "SELECT id, username, email, created_at AS CreatedAt FROM users WHERE id = @Id",
                new { Id = id });

            return user is null ? Results.NotFound() : Results.Ok(user);
        });

        // GET /api/users?search={term} — Search for users across ALL shards.
        //
        // This is a scatter-gather query: we fan out to every shard in parallel,
        // collect results, and merge them. It's expensive — O(shard_count) database
        // queries instead of O(1). This is why choosing the right shard key matters:
        // queries that can't use the shard key always pay this penalty.
        app.MapGet("/api/users", async (string search, ShardRouter router) =>
        {
            var totalSw = Stopwatch.StartNew();
            var shardTimings = new Dictionary<string, double>();
            var allResults = new List<UserResponse>();

            // Fan out to all shards in parallel. Each task hits one shard independently.
            var tasks = router.GetAllConnections().Select(async shard =>
            {
                var sw = Stopwatch.StartNew();
                await using var conn = shard.Connection;

                var results = await conn.QueryAsync<UserResponse>(
                    "SELECT id, username, email, created_at AS CreatedAt FROM users WHERE username ILIKE @Search",
                    new { Search = $"%{search}%" });

                sw.Stop();
                return (shard.ShardIndex, Results: results.ToList(), ElapsedMs: sw.Elapsed.TotalMilliseconds);
            }).ToList();

            var completed = await Task.WhenAll(tasks);

            // Merge results from all shards into one response.
            foreach (var result in completed)
            {
                shardTimings[$"shard-{result.ShardIndex}"] = Math.Round(result.ElapsedMs, 1);
                allResults.AddRange(result.Results);
            }

            totalSw.Stop();

            // The X-Shards-Queried header makes the cost visible in curl output.
            // In production you'd track this metric to find queries that need optimization.
            var response = new SearchResponse(
                allResults,
                new ShardingInfo(
                    router.ShardCount,
                    shardTimings,
                    Math.Round(totalSw.Elapsed.TotalMilliseconds, 1)));

            return Results.Ok(response);
        })
        .AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            context.HttpContext.Response.Headers["X-Shards-Queried"] = "3";
            return result;
        });
    }
}
