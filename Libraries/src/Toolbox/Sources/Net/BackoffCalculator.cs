using System;

namespace Mis.Net;

/// <summary>
/// Computes exponential backoff delays with capping and jitter,
/// modeled after gRPC retry/reconnect policies.
/// </summary>
public sealed class BackoffCalculator
{
    private static readonly TimeSpan InitialBackoff = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(10);

    private readonly TimeSpan initialDelay;
    private readonly TimeSpan maxDelay;
    private readonly double multiplier;
    private readonly double jitterFactor;
    private readonly Random random;

    /// <summary>
    /// Initializes a new <see cref="BackoffCalculator"/> instance.
    /// </summary>
    /// <param name="initialDelay">Base delay before the first retry. Defaults to 250 ms.</param>
    /// <param name="maxDelay">Upper bound applied to computed delays. Defaults to 10 s.</param>
    /// <param name="multiplier">Exponential growth factor per attempt. Must be &gt;= 1.0.</param>
    /// <param name="jitterFactor">Symmetric jitter amplitude around the capped delay, in [0.0, 1.0].</param>
    /// <param name="random">Optional random source for deterministic tests. Defaults to <see cref="Random.Shared"/>.</param>
    public BackoffCalculator(
        TimeSpan? initialDelay = null,
        TimeSpan? maxDelay = null,
        double multiplier = 1.5,
        double jitterFactor = 0.2,
        Random? random = null)
    {
        var initial = initialDelay ?? InitialBackoff;
        var max = maxDelay ?? MaxBackoff;

        ArgumentOutOfRangeException.ThrowIfLessThan(initial, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(max, initial);

        if (!double.IsFinite(multiplier) || multiplier < 1.0)
        {
            throw new ArgumentOutOfRangeException(nameof(multiplier));
        }

        if (double.IsNaN(jitterFactor) || jitterFactor is < 0.0 or > 1.0)
        {
            throw new ArgumentOutOfRangeException(nameof(jitterFactor));
        }

        this.initialDelay = initial;
        this.maxDelay = max;
        this.multiplier = multiplier;
        this.jitterFactor = jitterFactor;

        this.random = random ?? Random.Shared;
    }

    /// <summary>
    /// Returns the delay before the given 1-based attempt number.
    /// </summary>
    public TimeSpan GetDelay(int attempt)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);

        var initialMs = initialDelay.TotalMilliseconds;
        var maxMs = maxDelay.TotalMilliseconds;

        if (initialMs <= 0.0 || maxMs <= 0.0)
        {
            return TimeSpan.Zero;
        }

        double cappedMs;
        if (initialMs >= maxMs)
        {
            cappedMs = maxMs;
        }
        else if (multiplier == 1.0)
        {
            cappedMs = initialMs;
        }
        else
        {
            int exponent = attempt - 1;
            double currentMs = initialMs * Math.Pow(multiplier, exponent);

            if (!double.IsFinite(currentMs) || currentMs >= maxMs)
            {
                cappedMs = maxMs;
            }
            else
            {
                cappedMs = currentMs;
            }
        }

        if (jitterFactor == 0.0 || cappedMs <= 0.0)
        {
            return TimeSpan.FromMilliseconds(cappedMs);
        }

        var offset = (random.NextDouble() * 2.0 - 1.0) * jitterFactor;
        var jitteredMs = Math.Clamp(cappedMs * (1.0 + offset), 0.0, maxMs);

        return TimeSpan.FromMilliseconds(jitteredMs);
    }
}
