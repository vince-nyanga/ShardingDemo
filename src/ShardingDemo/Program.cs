using ShardingDemo.Endpoints;
using ShardingDemo.Sharding;

var builder = WebApplication.CreateBuilder(args);

// Register our sharding infrastructure as singletons.
// The ShardRouter holds connection strings for all 3 PostgreSQL instances.
// The ShardedIdGenerator is thread-safe and shared across all requests.
builder.Services.AddSingleton(new ShardRouter([
    "Host=localhost;Port=54781;Database=sharddb;Username=postgres;Password=postgres",
    "Host=localhost;Port=54782;Database=sharddb;Username=postgres;Password=postgres",
    "Host=localhost;Port=54783;Database=sharddb;Username=postgres;Password=postgres"
]));
builder.Services.AddSingleton<ShardedIdGenerator>();

var app = builder.Build();

// Map all endpoints — see Endpoints/ folder for the sharding logic.
app.MapUserEndpoints();
app.MapOrderEndpoints();

app.Run();
