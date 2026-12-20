using System;
using System.Threading;

namespace BlueprintTweaks
{
    /// <summary>
    /// A thread-safe switch that stays on while at least one lease obtained
    /// from <see cref="On()"/> is alive. Leases can be nested and disposed in
    /// any order; the switch turns off when the last one is released.
    /// </summary>
    public sealed class ToggleSwitch
    {
        private int activeLeases;

        public bool Value => Volatile.Read(ref activeLeases) > 0;

        public static implicit operator bool(ToggleSwitch toggle) => toggle.Value;

        public Toggle On(bool conditional) => new Toggle(this, conditional ? 1 : 0);

        public IDisposable On() => new Toggle(this, 1);

        public readonly struct Toggle : IDisposable
        {
            private readonly ToggleSwitch owner;
            private readonly int weight;

            public Toggle(ToggleSwitch value, int count)
            {
                owner = value;
                weight = count;

                if (value != null && count != 0)
                    Interlocked.Add(ref value.activeLeases, count);
            }

            public void Dispose()
            {
                if (owner != null && weight != 0)
                    Interlocked.Add(ref owner.activeLeases, -weight);
            }
        }
    }
}
