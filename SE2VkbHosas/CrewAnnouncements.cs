namespace Ocs.Flight;

// One FIFO for every autopilot event and every speaker. Called only from the
// simulation update queue. Manual playback on unrelated blocks is independent.
internal sealed class CrewAnnouncements
{
    private sealed record Cue(Func<bool> Valid, Func<bool> Playing, Func<bool> Start);
    private readonly Queue<Cue> waiting = new();
    private Cue? current;
    private long checkAfter;
    internal bool Pending => current != null || waiting.Count > 0;

    internal void Add(Func<bool> valid, Func<bool> playing, Func<bool> start) =>
        waiting.Enqueue(new(valid, playing, start));

    internal void Tick(long now)
    {
        if (current != null)
        {
            if (now < checkAfter || current.Playing()) return;
            current = null;
        }
        while (waiting.TryPeek(out var next))
        {
            if (!next.Valid()) { waiting.Dequeue(); continue; }
            if (next.Playing()) return; // Let a manually started clip finish.
            waiting.Dequeue();
            if (!next.Start()) continue;
            current = next;
            // SE2 may not expose the playing flag until the next simulation tick.
            checkAfter = now + 200;
            return;
        }
    }
}
