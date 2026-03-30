using System.Data;
using Npgsql;

namespace ShardingDemo.Sharding;

/// <summary>
/// The shard router is the single source of truth for "where does this data live?"
///
/// It supports two routing strategies:
///   1. Hash-based: hash(key) % shard_count — used when creating new data
///   2. ID-based:   extract shard from the Instagram-style ID — used when reading by ID
///
/// In a production system this would also handle connection pooling, health checks,
/// and failover. Here we keep it simple.
/// </summary>
public class ShardRouter
{
    private readonly string[] _connectionStrings;

    public int ShardCount => _connectionStrings.Length;

    public ShardRouter(string[] connectionStrings)
    {
        _connectionStrings = connectionStrings;
    }

    /// <summary>
    /// Determine which shard a key hashes to. We use a simple modulo of the
    /// string's hash code. In production you'd want a consistent hashing scheme
    /// to make resharding less painful, but modulo is easy to reason about for a demo.
    /// </summary>
    public int GetShardIndex(string key)
    {
        // Use a stable hash — we need the same key to always land on the same shard.
        // .NET's string.GetHashCode() is randomized per-process, so we use a
        // deterministic alternative.
        var hash = StableHash(key);
        return (int)(hash % (uint)_connectionStrings.Length);
    }

    /// <summary>
    /// Given an Instagram-style ID, extract the shard directly from the ID's bits.
    /// This is O(1) — no hash table, no database lookup, just bit shifting.
    /// </summary>
    public int GetShardIndexFromId(long id)
    {
        return ShardedIdGenerator.ExtractShardId(id);
    }

    /// <summary>
    /// Get a connection to a specific shard by index.
    /// </summary>
    public NpgsqlConnection GetConnection(int shardIndex)
    {
        return new NpgsqlConnection(_connectionStrings[shardIndex]);
    }

    /// <summary>
    /// Get connections to ALL shards — needed for scatter-gather queries
    /// like searching by username (which isn't the shard key).
    /// This is intentionally explicit to make the cost visible.
    /// </summary>
    public IEnumerable<(int ShardIndex, NpgsqlConnection Connection)> GetAllConnections()
    {
        for (int i = 0; i < _connectionStrings.Length; i++)
            yield return (i, new NpgsqlConnection(_connectionStrings[i]));
    }

    /// <summary>
    /// FNV-1a hash — simple, fast, deterministic across processes and restarts.
    /// We need stability because the hash determines which shard owns a piece of data.
    /// If the hash changed between restarts, we'd route to the wrong shard.
    /// </summary>
    private static uint StableHash(string input)
    {
        const uint fnvOffsetBasis = 2166136261;
        const uint fnvPrime = 16777619;

        uint hash = fnvOffsetBasis;
        foreach (char c in input)
        {
            hash ^= c;
            hash *= fnvPrime;
        }
        return hash;
    }
}
