using Avalonia.Threading;

namespace BoardGame.Rendering;

/// <summary>Schedules presentation only. A busy window never queues missed frames for replay.</summary>
internal sealed class ViewportClock
{
    private readonly DispatcherTimer legacy = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Action draw;
    private Pulse? active;
    public int Rate { get; set; }

    public ViewportClock(Action render)
    {
        draw = render;
        legacy.Tick += (_, _) => draw();
    }

    public void Start()
    {
        if (Rate == 0) { legacy.Start(); return; }
        active ??= new Pulse(this, (int)Math.Round(1000d / Rate));
    }

    public void Stop()
    {
        legacy.Stop();
        var old = active;
        active = null;
        old?.Dispose();
    }

    // Each attachment has its own token. Work already in the UI queue after a resize,
    // close or backend change can never paint through a different device lifetime.
    private sealed class Pulse : IDisposable
    {
        private readonly ViewportClock owner;
        private readonly System.Threading.Timer timer;
        private readonly Action frame;
        private int queued;
        private volatile bool closed;

        public Pulse(ViewportClock clock, int interval)
        {
            owner = clock;
            frame = Present;
            timer = new(Tick, null, interval, interval);
        }

        private void Tick(object? state)
        {
            if (closed || Interlocked.Exchange(ref queued, 1) != 0) return;
            Dispatcher.UIThread.Post(frame, DispatcherPriority.Background);
        }

        private void Present()
        {
            if (closed || owner.active != this) return;
            Volatile.Write(ref queued, 0);
            owner.draw();
        }

        public void Dispose()
        {
            closed = true;
            timer.Dispose();
        }
    }
}
