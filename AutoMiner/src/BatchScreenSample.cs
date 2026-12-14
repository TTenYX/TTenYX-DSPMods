namespace AutoMiner;

// Idle presentation sampling. A real click and an active batch do not rely on
// this cached overlay state for permission to modify the factory.
internal struct BatchScreenSample
{
    internal const float Interval = 0.2f;
    private float next;
    internal bool Blocked { get; private set; }

    internal bool Due(float now, bool invalidated) => invalidated || now >= next;

    internal void Set(float now, bool blocked)
    {
        Blocked = blocked;
        next = now + Interval;
    }
}
