using SE2Core;

namespace SE2DamageMfd.Game;

// Simulation-thread only. A failing reader must not consume the shared
// feature's error budget or stall unrelated feeds. No work is queued or
// replayed: each attempt polls current game state on its normal tick.
internal sealed class TelemetryFeed(string name)
{
    private long retryAt;
    private long healthySince;
    private int failures;
    private bool resetPending;

    internal bool Ready(long now) => now >= retryAt;

    internal static bool Recoverable(Exception error) => error is
        NullReferenceException or InvalidOperationException or KeyNotFoundException or
        IndexOutOfRangeException or ArgumentException or IOException or UnauthorizedAccessException or
        TimeoutException or System.Text.Json.JsonException;

    internal void Failed(long now, Exception error)
    {
        failures = Math.Min(failures+1,8);
        long wait = Math.Min(30000,250 << (failures-1));
        healthySince = 0;
        retryAt = now+wait;
        resetPending = true;
        if (failures == 1 || wait == 30000)
            Log.Write($"{name} interrupted. Retrying in {wait} ms. {error}");
    }

    internal void Begin(Action? reset)
    {
        if (resetPending) reset?.Invoke();
        resetPending=false;
    }

    internal void Succeeded(long now)
    {
        if (failures==0) return;
        if (retryAt!=0)
        {
            healthySince=now;
            Log.Write($"{name} polling resumed.");
        }
        retryAt=0;
        // A no-work tick after an exception is not proof of a healthy stream.
        if (now-healthySince>=10000) failures=0;
    }

    internal bool Poll(long now, Action<long> read, Action? reset=null)
    {
        if (!Ready(now)) return false;
        try
        {
            Begin(reset);
            read(now);
            Succeeded(now);
            return true;
        }
        catch (Exception error) when (Recoverable(error))
        {
            Failed(now,error);
            return false;
        }
    }
}
