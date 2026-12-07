using System;
using System.Reflection;
using OniSuperGeotuner;

namespace KSerialization
{
    internal sealed class SerializeAttribute : Attribute { }
}

internal sealed class GameClock
{
    internal static readonly GameClock Instance = new GameClock();
    internal double Time;
    internal double GetTimeAsDouble() => Time;
}

internal sealed class Geyser
{
    internal GeyserConfiguration configuration = new GeyserConfiguration();
}

internal sealed class GeyserConfiguration
{
    internal float GetEmitRate() => 3f;
    internal float GetAverageEmission() => 0.3f;
}

internal sealed class FixtureTarget
{
    internal Geyser Geyser = new Geyser();
    internal T GetComponent<T>() where T : class => Geyser as T;
}

namespace OniSuperGeotuner
{
    public sealed partial class SuperTuner
    {
        [KSerialization.Serialize] private SuperTuneMode mode;
        internal SuperTuneMode SavedMode => mode;
        internal bool Activated = true;
        internal bool BindingNeedsRelease { get; set; }
        internal bool Ready = true;
        internal FixtureTarget PreviewTarget = new FixtureTarget();

        internal SuperTuner(bool overdrive = false)
        {
            mode = overdrive ? SuperTuneMode.Overdrive : SuperTuneMode.Steady;
        }

        private void UpdateActivation() => AdvanceProgram(Activated && Ready && !BindingNeedsRelease && !ProgramNative);
    }
}

internal static class TuningProgramTests
{
    private static int assertions;

    public static void Main()
    {
        var clock = GameClock.Instance;
        var station = new SuperTuner();
        Assert(station.ProgramContinuous && station.ProgramWantsEmission, "legacy infinite default");
        Near(station.ProgramFlow(3f, 0.3f), 0.6f, "legacy steady flow");
        Near(station.ProgramOutputMultiplier, 0.2f, "legacy steady slider readout");
        Near(new SuperTuner(true).ProgramFlow(3f, 0.3f), 3.75f, "legacy overdrive flow");
        Near(station.ProgramFlow(3f), 3f, "legacy mode steady for new native target");
        var oldOverdrive = Reload(new SuperTuner(true));
        Near(oldOverdrive.ProgramFlow(3f, 0.3f), 3.75f, "saved legacy overdrive remains unchanged");
        Near(oldOverdrive.ProgramFlow(3f), 3.75f, "saved legacy native target remains unchanged");
        Assert(oldOverdrive.SavedMode == SuperTuneMode.Overdrive, "preserve paid station power rating");
        oldOverdrive.Activated = false;
        Near(oldOverdrive.ProgramFlow(3f, 0.3f), 3f, "unpaid legacy target projects new default");
        oldOverdrive.ResetProgram();
        oldOverdrive.Activated = true;
        Assert(oldOverdrive.SavedMode == SuperTuneMode.Steady, "new commissioning uses standard power");
        Near(oldOverdrive.ProgramOutputMultiplier, 1f, "new commissioning displays 1x");
        Near(oldOverdrive.ProgramFlow(3f, 0.3f), 3f, "new ordinary binding uses native flow");
        Near(oldOverdrive.ProgramFlow(3f), 3f, "new reservoir and tidal binding use native flow");
        station.Activated = false;
        station.SetProgramOutputMultiplier(1000f);
        station.SetProgramRest(8f);
        Assert(station.ProgramContinuous && station.ProgramOutputMultiplier == 1f, "unpaid settings preview 1x");
        station.Activated = true;
        Near(station.ProgramOutputMultiplier, 0.2f, "unpaid slider edit cannot change saved multiplier");

        station.SetProgramOutputMultiplier(3000f);
        Near(station.ProgramOutputMultiplier, 1000f, "maximum multiplier");
        Near(station.ProgramFlow(3f, 0.3f), 3000f, "instantaneous rate only");
        Near(station.ProgramFlow(3f), 3000f, "native feature shares explicit instantaneous multiplier");
        station.SetProgramEruption(2f, false);
        station.SetProgramRest(8f);
        Near(station.ProgramAverage(30f), 6f, "scheduled average");

        station.SetProgramEruption(99f, true);
        Assert(station.ProgramContinuous && station.ProgramRestSeconds == 0f, "eruption continuous locks rest");
        station.SetProgramEruption(3f, false);
        Near(station.ProgramFiniteRestCycles, 8f, "leave continuous restores rest");
        station.SetProgramRest(0f);
        Assert(station.ProgramContinuous && float.IsPositiveInfinity(station.ProgramEruptionSeconds), "zero rest locks eruption");
        station.SetProgramRest(1f);
        Near(station.ProgramFiniteEruptionCycles, 3f, "leave zero rest restores eruption");

        station.ForceProgramPhase(true);
        clock.Time += 900d;
        station.AdvanceProgram(true);
        Near(station.ProgramSecondsRemaining, 900f, "phase tracks game seconds");
        station.Ready = false;
        station.AdvanceProgram(false);
        clock.Time += 6000d;
        station.AdvanceProgram(false);
        Near(station.ProgramSecondsRemaining, 900f, "power pause holds elapsed phase");
        station.Ready = true;
        station.AdvanceProgram(true);
        clock.Time += 900d;
        station.AdvanceProgram(true);
        Assert(!station.ProgramWantsEmission, "automatic rest at exact boundary");
        Near(station.ProgramSecondsRemaining, 600f, "rest uses selected duration");
        clock.Time += 2400d * 500d + 900d;
        station.AdvanceProgram(true);
        Near(station.ProgramSecondsRemaining, 1500f, "long tick skips full cycles");

        station.SetProgramEruption(0f, true);
        station.ForceProgramPhase(false);
        Assert(station.ProgramManualHold && !station.ProgramWantsEmission, "continuous manual hold");
        clock.Time += 123456d;
        station.AdvanceProgram(true);
        Assert(station.ProgramManualHold, "manual hold survives time");
        station = Reload(station);
        Assert(station.ProgramManualHold, "manual hold survives saving");
        station.ForceProgramPhase(true);
        Assert(station.ProgramWantsEmission && !station.ProgramManualHold, "manual resume");
        station.SetProgramRest(0.5f);
        Near(station.ProgramFiniteEruptionCycles, 3f, "finite duration survives saving");

        station.ForceProgramPhase(false);
        clock.Time += 75d;
        station.AdvanceProgram(true);
        Near(station.ProgramSecondsRemaining, 225f, "time before save");
        station = Reload(station);
        clock.Time += 500d;
        station.AdvanceProgram(true);
        Near(station.ProgramSecondsRemaining, 225f, "saved countdown resumes at first tick");
        station.ResetProgram();
        Assert(station.ProgramContinuous && station.ProgramWantsEmission, "explicit release resets program");
        Near(station.ProgramOutputMultiplier, 1f, "release restores 1x native flow");
        Near(station.ProgramFlow(3f, 0.3f), 3f, "released ordinary target is ready for new default");

        TestNativeRestore();
        TestInfiniteRest(clock);
        Console.WriteLine("PASS {0} output, phase, slider, power pause and save assertions.", assertions);
    }

    private static void TestNativeRestore()
    {
        var station = new SuperTuner(true);
        station.SetProgramOutputMultiplier(15f);
        station.SetProgramEruption(2f, false);
        station.SetProgramRest(8f);
        station.RestoreNativeProgram();
        Assert(station.ProgramNative && !station.ProgramWantsEmission && !station.ProgramContinuous,
            "restore-native releases the custom controls");
        Assert(station.Activated && station.SavedMode == SuperTuneMode.Overdrive,
            "restore-native keeps paid state and legacy power rating");
        Near(station.ProgramOutputMultiplier, 1f, "restored default multiplier");
        Near(station.ProgramFlow(3f, 0.3f), 3f, "restored geyser flow");
        Near(station.ProgramFlow(3f), 3f, "restored feature flow");
        station = Reload(station);
        Assert(station.ProgramNative && !station.ProgramWantsEmission, "restored native mode survives reload");

        station.SetProgramOutputMultiplier(1f);
        Assert(!station.ProgramNative && station.ProgramContinuous, "editing default multiplier resumes control");
        station.RestoreNativeProgram();
        station.SetProgramEruption(1f, false);
        Assert(!station.ProgramNative && !station.ProgramContinuous, "editing duration resumes control");
        station.RestoreNativeProgram();
        station.ForceProgramPhase(true);
        Assert(!station.ProgramNative && station.ProgramWantsEmission, "immediate eruption resumes control");
        station.RestoreNativeProgram();
        station.ForceProgramPhase(false);
        Assert(!station.ProgramNative && station.ProgramManualHold, "immediate rest resumes control");
    }

    private static void TestInfiniteRest(GameClock clock)
    {
        var station = new SuperTuner();
        station.SetProgramEruption(2f, false);
        station.SetProgramRest(8f);
        station.SetProgramRest(0f, true);
        Assert(station.ProgramInfiniteRest && !station.ProgramContinuous && !station.ProgramWantsEmission,
            "infinite rest suppresses automatic emission");
        Near(station.ProgramEruptionSeconds, 0f, "infinite rest selects zero scheduled eruption");
        Assert(float.IsPositiveInfinity(station.ProgramRestSeconds) &&
            float.IsPositiveInfinity(station.ProgramSecondsRemaining), "infinite rest has no automatic transition");
        Near(station.ProgramAverage(30f), 0f, "infinite rest schedules no output");
        station = Reload(station);
        Assert(station.ProgramInfiniteRest && !station.ProgramWantsEmission, "infinite rest survives reload");

        station.ForceProgramPhase(true);
        Assert(station.ProgramInfiniteRest && station.ProgramWantsEmission,
            "immediate eruption is a pulse without modifying the infinite-rest setting");
        Near(station.ProgramSecondsRemaining, 1200f, "pulse uses remembered finite eruption duration");
        clock.Time += 300d;
        station.AdvanceProgram(true);
        Near(station.ProgramSecondsRemaining, 900f, "pulse advances in simulation seconds");
        station.AdvanceProgram(false);
        clock.Time += 500d;
        station.AdvanceProgram(false);
        Near(station.ProgramSecondsRemaining, 900f, "pulse clock holds through outage");
        station = Reload(station);
        clock.Time += 300d;
        station.AdvanceProgram(true);
        Near(station.ProgramSecondsRemaining, 900f, "partial pulse survives reload without advancing while closed");
        clock.Time += 900d;
        station.AdvanceProgram(true);
        Assert(station.ProgramInfiniteRest && !station.ProgramWantsEmission &&
            float.IsPositiveInfinity(station.ProgramSecondsRemaining), "pulse ends in infinite rest without cycling");
        station.ForceProgramPhase(true);
        station.ForceProgramPhase(false);
        Assert(station.ProgramInfiniteRest && !station.ProgramWantsEmission &&
            float.IsPositiveInfinity(station.ProgramSecondsRemaining), "immediate rest cancels a pulse");

        station.SetProgramEruption(3f, false);
        Assert(!station.ProgramInfiniteRest && !station.ProgramContinuous, "positive eruption exits infinite rest");
        Near(station.ProgramFiniteRestCycles, 8f, "positive eruption restores saved finite rest");
        station.SetProgramEruption(0f, false);
        Assert(station.ProgramInfiniteRest, "zero eruption selects infinite rest");
        station.SetProgramRest(5f);
        Assert(!station.ProgramInfiniteRest && !station.ProgramContinuous, "positive rest exits infinite rest");
        Near(station.ProgramFiniteEruptionCycles, 3f, "positive rest restores saved finite eruption");
        station.SetProgramRest(0f, true);
        station.SetProgramRest(0f);
        Assert(!station.ProgramInfiniteRest && station.ProgramContinuous && station.ProgramWantsEmission,
            "zero rest still selects continuous eruption");
    }

    private static SuperTuner Reload(SuperTuner source)
    {
        var copy = new SuperTuner();
        foreach (FieldInfo field in typeof(SuperTuner).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
            if (field.IsDefined(typeof(KSerialization.SerializeAttribute), false))
                field.SetValue(copy, field.GetValue(source));
        return copy;
    }

    private static void Near(float actual, float expected, string message)
    {
        Assert(Math.Abs(actual - expected) < 0.001f, message + " actual=" + actual);
    }

    private static void Assert(bool valid, string message)
    {
        assertions++;
        if (!valid)
            throw new InvalidOperationException(message);
    }
}
