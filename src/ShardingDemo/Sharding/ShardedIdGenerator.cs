using System.Threading;

namespace ShardingDemo.Sharding;

/// <summary>
/// Generates Instagram-style 64-bit IDs that embed the shard number directly in the ID.
///
/// Layout (64 bits total):
///   [41 bits] timestamp in ms since custom epoch
///   [13 bits] shard ID (0–8191)
///   [10 bits] per-ms sequence number (0–1023)
///
/// This means any service can extract the shard from an ID using pure bit math —
/// no lookup table, no coordinator, no extra database query.
/// Instagram described this approach in their engineering blog circa 2012.
/// </summary>
public class ShardedIdGenerator
{
    // Custom epoch: 2024-01-01T00:00:00Z. Using a recent epoch gives us ~69 years
    // of headroom before the timestamp bits overflow.
    private static readonly long CustomEpoch =
        new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    private const int ShardBits = 13;
    private const int SequenceBits = 10;
    private const int MaxSequence = (1 << SequenceBits) - 1; // 1023

    private long _lastTimestamp = -1;
    private int _sequence;
    private readonly Lock _lock = new();

    /// <summary>
    /// Generate a new ID for the given shard. The shard ID is baked into the ID itself,
    /// so any reader can recover which shard owns this row without a lookup.
    /// </summary>
    public long NextId(int shardId)
    {
        lock (_lock)
        {
            var timestamp = CurrentTimestamp();

            if (timestamp == _lastTimestamp)
            {
                _sequence = (_sequence + 1) & MaxSequence;

                // If we've exhausted all 1024 sequences in this millisecond, spin-wait
                // until the next ms. In practice this almost never happens.
                if (_sequence == 0)
                {
                    while (timestamp <= _lastTimestamp)
                        timestamp = CurrentTimestamp();
                }
            }
            else
            {
                _sequence = 0;
            }

            _lastTimestamp = timestamp;

            // Pack the three components into a single 64-bit long:
            //   timestamp occupies the top 41 bits
            //   shard ID occupies the next 13 bits
            //   sequence occupies the bottom 10 bits
            return ((timestamp - CustomEpoch) << (ShardBits + SequenceBits))
                   | ((long)shardId << SequenceBits)
                   | (long)_sequence;
        }
    }

    /// <summary>
    /// Extract the shard ID from an Instagram-style ID. This is the whole point:
    /// given any ID, we know exactly which shard to query — no scatter-gather needed.
    /// </summary>
    public static int ExtractShardId(long id)
    {
        return (int)((id >> SequenceBits) & ((1 << ShardBits) - 1));
    }

    private static long CurrentTimestamp() =>
        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}
