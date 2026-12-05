using System;

namespace OniSuperGeotuner
{
    internal static class TuningRatesTests
    {
        private static void Equal(float expected, float actual)
        {
            if (float.IsNaN(actual) || Math.Abs(expected - actual) > 0.0001f)
                throw new InvalidOperationException("Expected " + expected + ", got " + actual);
        }

        private static void Flow(SuperTuneMode mode, float eruption, float average, float expected)
        {
            if (!TuningRates.TryGetFlow(mode, eruption, average, out float flow))
                throw new InvalidOperationException("A valid flow was rejected.");
            Equal(expected, flow);
        }

        public static void Main()
        {
            Flow(SuperTuneMode.Steady, 15.5f, 0.4991f, 0.9982f);
            Flow(SuperTuneMode.Overdrive, 15.5f, 0.4991f, 19.375f);
            foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, 0f, -1f, float.MaxValue })
            {
                if (TuningRates.TryGetFlow(SuperTuneMode.Steady, 15.5f, invalid, out float flow) || flow != 0f)
                    throw new InvalidOperationException("Accepted an invalid native rate.");
                if (TuningRates.TryGetFlow(SuperTuneMode.Overdrive, invalid, 0.4991f, out flow) || flow != 0f)
                    throw new InvalidOperationException("Accepted an invalid native rate.");
            }
            Console.WriteLine("PASS: steady and overdrive rates and invalid-flow guards.");
        }
    }
}
