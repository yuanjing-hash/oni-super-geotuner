using System;

namespace OniSuperGeotuner
{
    internal static class TuningProgramMath
    {
        internal const float SecondsPerCycle = 600f;
        internal const float MinimumCycles = 1f / SecondsPerCycle;
        internal const float MaximumCycles = 1000f;
        internal const float MinimumMultiplier = 0.01f;
        internal const float MaximumMultiplier = 1000f;

        internal static float ClampCycles(float cycles)
        {
            return IsFinite(cycles) ? Math.Max(MinimumCycles, Math.Min(MaximumCycles, cycles)) : 1f;
        }

        internal static float ClampMultiplier(float multiplier)
        {
            return IsFinite(multiplier) ? Math.Max(MinimumMultiplier, Math.Min(MaximumMultiplier, multiplier)) : 1f;
        }

        internal static float Flow(float rate, float multiplier)
        {
            float result = rate * multiplier;
            return result > 0f && IsFinite(result) ? result : 0f;
        }

        internal static float Average(float flow, float eruption, float rest)
        {
            if (!(flow > 0f) || !IsFinite(flow) || !(eruption > 0f))
                return 0f;
            return rest > 0f ? (float)(flow * ((double)eruption / ((double)eruption + rest))) : flow;
        }

        // Skip any whole cycles in constant time if the simulation advances by several phases at once.
        internal static void Advance(ref bool resting, ref double remaining,
            double elapsed, double eruption, double rest)
        {
            if (elapsed < remaining)
            {
                remaining -= elapsed;
                return;
            }

            elapsed = (elapsed - remaining) % (eruption + rest);
            resting = !resting;
            double duration = resting ? rest : eruption;
            if (elapsed >= duration)
            {
                elapsed -= duration;
                resting = !resting;
                duration = resting ? rest : eruption;
            }
            remaining = duration - elapsed;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
