using System.Diagnostics;

namespace Ocs.Lcd;

// Schedule against a fixed start, never against the last callback. After a
// delayed update submit only the frame due now, without queuing a catch-up burst.
internal sealed class LcdPlaybackClock(int rate, int frames)
{
    private long start, previous = -1;
    internal int Frame(long now, bool redraw, out int missed)
    {
        if (previous < 0) start = now;
        long ordinal = (now - start) * rate / Stopwatch.Frequency;
        missed = (int)Math.Max(0, ordinal - previous - 1);
        if (!redraw && ordinal == previous) return -1;
        previous = ordinal;
        return (int)(ordinal % frames);
    }
}
