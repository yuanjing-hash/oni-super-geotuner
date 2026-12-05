namespace OniSuperGeotuner
{
    internal enum SuperTuneMode
    {
        Steady,
        Overdrive
    }

    internal static class TuningRates
    {
        internal const float SteadyFactor = 2f;
        internal const float OverdriveFactor = 1.25f;

        internal static bool TryGetFlow(SuperTuneMode mode, float nativeEruptionRate,
            float nativeAverageRate, out float flow)
        {
            flow = mode == SuperTuneMode.Overdrive
                ? OverdriveFactor * nativeEruptionRate
                : SteadyFactor * nativeAverageRate;
            if (flow > 0f && !float.IsInfinity(flow))
                return true;

            flow = 0f;
            return false;
        }
    }
}
