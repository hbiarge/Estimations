using System.Collections.Concurrent;

namespace Acheve.External.Shared
{
    /// <summary>
    /// Remembers the Idempotency-Key of the requests a fake accepted, so the same request sent again
    /// (an HTTP retry, a redelivered message) is accepted without doing the work twice.
    /// </summary>
    public sealed class SeenRequests(TimeProvider timeProvider)
    {
        // Longer than the callers' retries; short enough to keep the memory small.
        private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

        // Expired keys are removed every so often, not on every request: a sweep looks at all of them.
        private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(1);

        private readonly ConcurrentDictionary<string, DateTimeOffset> _seen = new();

        // UTC ticks of the time from which the next request sweeps.
        private long _nextSweep;

        /// <summary>The keys held, including expired ones that no sweep has removed yet.</summary>
        public int Count => _seen.Count;

        /// <summary>
        /// True when the request is new and must be processed; false when a request with the same key
        /// was accepted in the last minutes. A request without a key is always new.
        /// </summary>
        public bool IsNew(string? idempotencyKey)
        {
            if (string.IsNullOrEmpty(idempotencyKey))
            {
                return true;
            }

            var now = timeProvider.GetUtcNow();

            SweepWhenDue(now);

            while (true)
            {
                if (_seen.TryAdd(idempotencyKey, now))
                {
                    return true;
                }

                if (_seen.TryGetValue(idempotencyKey, out var seenAt))
                {
                    if (!HasExpired(seenAt, now))
                    {
                        return false;
                    }

                    // Expired but not swept yet. Of the requests that find it so, only one replaces it.
                    if (_seen.TryUpdate(idempotencyKey, now, seenAt))
                    {
                        return true;
                    }
                }

                // Another request changed or removed the key in between: look again.
            }
        }

        private static bool HasExpired(DateTimeOffset seenAt, DateTimeOffset now) => now - seenAt > Lifetime;

        private void SweepWhenDue(DateTimeOffset now)
        {
            var due = Interlocked.Read(ref _nextSweep);

            // Of the requests that arrive when a sweep is due, the one that moves the time forward does it.
            if (now.UtcTicks < due
                || Interlocked.CompareExchange(ref _nextSweep, (now + SweepInterval).UtcTicks, due) != due)
            {
                return;
            }

            foreach (var (key, seenAt) in _seen)
            {
                if (HasExpired(seenAt, now))
                {
                    _seen.TryRemove(new KeyValuePair<string, DateTimeOffset>(key, seenAt));
                }
            }
        }
    }
}
