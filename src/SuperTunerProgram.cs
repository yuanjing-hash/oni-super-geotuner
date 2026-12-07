using System;
using KSerialization;

namespace OniSuperGeotuner
{
    public sealed partial class SuperTuner
    {
        // Zero in older saves retains their original Steady or Overdrive flow calculation.
        [Serialize] private float programMultiplier;
        [Serialize] private float programFiniteEruptionCycles = 1f;
        [Serialize] private float programFiniteRestCycles = 1f;
        [Serialize] private bool programFiniteSchedule;
        [Serialize] private bool programResting;
        [Serialize] private double programRemaining;

        private double programClock;
        private bool programClockRunning;

        internal bool ProgramContinuous => !programFiniteSchedule;
        internal bool ProgramWantsEmission => !programResting;
        internal bool ProgramManualHold => ProgramContinuous && programResting;
        internal float ProgramFiniteEruptionCycles => TuningProgramMath.ClampCycles(
            programFiniteEruptionCycles > 0f ? programFiniteEruptionCycles : 1f);
        internal float ProgramFiniteRestCycles => TuningProgramMath.ClampCycles(
            programFiniteRestCycles > 0f ? programFiniteRestCycles : 1f);
        internal float ProgramEruptionSeconds => ProgramContinuous
            ? float.PositiveInfinity : ProgramFiniteEruptionCycles * TuningProgramMath.SecondsPerCycle;
        internal float ProgramRestSeconds => ProgramContinuous
            ? 0f : ProgramFiniteRestCycles * TuningProgramMath.SecondsPerCycle;
        internal float ProgramSecondsRemaining => ProgramContinuous ? float.PositiveInfinity : (float)CurrentRemaining;

        internal float ProgramOutputMultiplier
        {
            get
            {
                if (programMultiplier > 0f)
                    return TuningProgramMath.ClampMultiplier(programMultiplier);

                var selected = PreviewTarget;
                var geyser = selected == null ? null : selected.GetComponent<Geyser>();
                var configuration = geyser == null ? null : geyser.configuration;
                if (configuration != null)
                {
                    float rate = configuration.GetEmitRate();
                    if (rate > 0f && !float.IsInfinity(rate))
                        return ProgramFlow(rate, configuration.GetAverageEmission()) / rate;
                }
                return mode == SuperTuneMode.Overdrive ? TuningRates.OverdriveFactor : 1f;
            }
        }

        private double CurrentDuration => programResting ? ProgramRestSeconds : ProgramEruptionSeconds;
        private double CurrentRemaining => programRemaining > 0d && !double.IsInfinity(programRemaining)
            ? Math.Min(programRemaining, CurrentDuration) : CurrentDuration;

        internal float ProgramFlow(float nativeRate, float nativeAverage)
        {
            if (programMultiplier > 0f)
                return TuningProgramMath.Flow(nativeRate, TuningProgramMath.ClampMultiplier(programMultiplier));
            return TuningRates.TryGetFlow(mode, nativeRate, nativeAverage, out float value) ? value : 0f;
        }

        internal float ProgramFlow(float nativeRate)
        {
            float multiplier = programMultiplier > 0f ? TuningProgramMath.ClampMultiplier(programMultiplier)
                : mode == SuperTuneMode.Overdrive ? TuningRates.OverdriveFactor : 1f;
            return TuningProgramMath.Flow(nativeRate, multiplier);
        }

        internal float ProgramAverage(float instantaneous)
        {
            return TuningProgramMath.Average(instantaneous, ProgramEruptionSeconds, ProgramRestSeconds);
        }

        internal void SetProgramOutputMultiplier(float multiplier)
        {
            if (!Activated || BindingNeedsRelease)
                return;
            multiplier = TuningProgramMath.ClampMultiplier(multiplier);
            if (programMultiplier == multiplier)
                return;
            programMultiplier = multiplier;
            UpdateActivation();
        }

        internal void SetProgramEruption(float finiteCycles, bool continuous)
        {
            if (!Activated || BindingNeedsRelease)
                return;
            if (continuous)
            {
                EnterContinuous();
                return;
            }

            AdvanceProgram(programClockRunning);
            double progress = GetPhaseProgress();
            programFiniteEruptionCycles = TuningProgramMath.ClampCycles(finiteCycles);
            SetFinite(progress);
        }

        internal void SetProgramRest(float cycles)
        {
            if (!Activated || BindingNeedsRelease)
                return;
            if (cycles <= 0f)
            {
                EnterContinuous();
                return;
            }

            AdvanceProgram(programClockRunning);
            double progress = GetPhaseProgress();
            programFiniteRestCycles = TuningProgramMath.ClampCycles(cycles);
            SetFinite(progress);
        }

        private double GetPhaseProgress()
        {
            return programFiniteSchedule ? CurrentDuration - CurrentRemaining : 0d;
        }

        private void SetFinite(double phaseProgress)
        {
            programFiniteSchedule = true;
            programRemaining = CurrentDuration;
            TuningProgramMath.Advance(ref programResting, ref programRemaining, phaseProgress,
                ProgramEruptionSeconds, ProgramRestSeconds);
            UpdateActivation();
        }

        private void EnterContinuous()
        {
            if (!programFiniteSchedule)
                return;
            programFiniteSchedule = false;
            programResting = false;
            programRemaining = 0d;
            UpdateActivation();
        }

        internal void ForceProgramPhase(bool emitting)
        {
            if (!Activated || BindingNeedsRelease)
                return;
            AdvanceProgram(programClockRunning);
            programResting = !emitting;
            programRemaining = programFiniteSchedule ? CurrentDuration : 0d;
            UpdateActivation();
        }

        internal void ResetProgram()
        {
            programMultiplier = 0f;
            programFiniteEruptionCycles = 1f;
            programFiniteRestCycles = 1f;
            programFiniteSchedule = false;
            programResting = false;
            programRemaining = 0d;
            programClockRunning = false;
            programClock = 0d;
        }

        internal void AdvanceProgram(bool running)
        {
            var clock = GameClock.Instance;
            if (clock == null)
            {
                programClockRunning = false;
                return;
            }

            double now = clock.GetTimeAsDouble();
            if (programClockRunning && programFiniteSchedule && now > programClock)
            {
                programRemaining = CurrentRemaining;
                TuningProgramMath.Advance(ref programResting, ref programRemaining, now - programClock,
                    ProgramEruptionSeconds, ProgramRestSeconds);
            }
            programClock = now;
            programClockRunning = running;
        }
    }
}
