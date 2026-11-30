using System;
using System.Runtime.InteropServices;

namespace ForestFocus.Core
{
    /// <summary>Monotonic time source. Never goes backwards and never includes suspended (sleep/hibernate) time.</summary>
    public interface IClock
    {
        TimeSpan Now { get; }
    }

    /// <summary>
    /// Uses QueryUnbiasedInterruptTime: a monotonic counter (100 ns units) that does NOT advance
    /// while the computer is asleep or hibernating, so suspended time can never be counted as study time.
    /// </summary>
    public sealed class UnbiasedClock : IClock
    {
        [DllImport("kernel32.dll")]
        private static extern bool QueryUnbiasedInterruptTime(out ulong unbiasedTime);

        public TimeSpan Now
        {
            get
            {
                ulong t;
                QueryUnbiasedInterruptTime(out t);
                return TimeSpan.FromTicks((long)t);
            }
        }
    }

    /// <summary>Test clock that only moves when told to.</summary>
    public sealed class ManualClock : IClock
    {
        private TimeSpan _now = TimeSpan.FromHours(1);
        public TimeSpan Now { get { return _now; } set { _now = value; } }
        public void Advance(TimeSpan by) { _now += by; }
        public void AdvanceSeconds(double s) { _now += TimeSpan.FromTicks((long)(s * TimeSpan.TicksPerSecond)); }
    }
}
