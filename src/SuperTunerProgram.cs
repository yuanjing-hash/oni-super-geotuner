using System;
using KSerialization;

namespace OniSuperGeotuner
{
    public sealed partial class SuperTuner
    {
        // A missing multiplier in an already commissioned save retains its original flow.
        [Serialize] private float programMultiplier;
        [Serialize] private float programFiniteEruptionCycles = 1f;
        [Serialize] private float programFiniteRestCycles = 1f;
        [Serialize] private bool programFiniteSchedule;
        [Serialize] private bool programInfiniteRest;
        [Serialize] private bool programNative;
        [Serialize] private bool programResting;
        [Serialize] private double programRemaining;

        private double programClock;
        private bool programClockRunning;

        internal bool ProgramNative => programNative;
        internal bool ProgramInfiniteRest => programInfiniteRest;
        internal bool ProgramContinuous => !programFiniteSchedule && !programInfiniteRest && !programNative;
        internal bool ProgramWantsEmission => !programNative && !programResting;
        internal bool ProgramManualHold => ProgramContinuous && programResting;
        internal float ProgramFiniteEruptionCycles => TuningProgramMath.ClampCycles(
            programFiniteEruptionCycles > 0f ? programFiniteEruptionCycles : 1f);
        internal float ProgramFiniteRestCycles => TuningProgramMath.ClampCycles(
            programFiniteRestCycles > 0f ? programFiniteRestCycles : 1f);
        private float FiniteEruptionSeconds => ProgramFiniteEruptionCycles * TuningProgramMath.SecondsPerCycle;
        internal float ProgramEruptionSeconds => programInfiniteRest ? 0f :
            ProgramContinuous ? float.PositiveInfinity : FiniteEruptionSeconds;
        internal float ProgramRestSeconds => programInfiniteRest ? float.PositiveInfinity :
            ProgramContinuous ? 0f : ProgramFiniteRestCycles * TuningProgramMath.SecondsPerCycle;
        internal float ProgramSecondsRemaining => ProgramNative || ProgramContinuous
            ? float.PositiveInfinity : (float)CurrentRemaining;

        internal float ProgramOutputMultiplier
        {
            get
            {
                float multiplier = EffectiveProgramMultiplier;
                if (multiplier > 0f)
                    return multiplier;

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

        private float EffectiveProgramMultiplier
        {
            get
            {
                if (!Activated || ProgramNative)
                    return 1f;
                return programMultiplier > 0f ? TuningProgramMath.ClampMultiplier(programMultiplier) : 0f;
            }
        }

        private double CurrentDuration => programResting ? ProgramRestSeconds :
            programInfiniteRest ? FiniteEruptionSeconds : ProgramEruptionSeconds;
        private double CurrentRemaining => programRemaining > 0d && !double.IsInfinity(programRemaining)
            ? Math.Min(programRemaining, CurrentDuration) : CurrentDuration;

        internal float ProgramFlow(float nativeRate, float nativeAverage)
        {
            float multiplier = EffectiveProgramMultiplier;
            if (multiplier > 0f)
                return TuningProgramMath.Flow(nativeRate, multiplier);
            return TuningRates.TryGetFlow(mode, nativeRate, nativeAverage, out float value) ? value : 0f;
        }

        internal float ProgramFlow(float nativeRate)
        {
            float multiplier = EffectiveProgramMultiplier;
            if (multiplier == 0f)
                multiplier = mode == SuperTuneMode.Overdrive ? TuningRates.OverdriveFactor : 1f;
            return TuningProgramMath.Flow(nativeRate, multiplier);
        }

        internal float ProgramAverage(float instantaneous)
        {
            return ProgramNative || ProgramInfiniteRest ? 0f :
                TuningProgramMath.Average(instantaneous, ProgramEruptionSeconds, ProgramRestSeconds);
        }

        internal void SetProgramOutputMultiplier(float multiplier)
        {
            if (!Activated || BindingNeedsRelease)
                return;
            multiplier = TuningProgramMath.ClampMultiplier(multiplier);
            if (!ProgramNative && programMultiplier == multiplier)
                return;
            programNative = false;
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
            if (finiteCycles <= 0f)
            {
                EnterInfiniteRest();
                return;
            }

            AdvanceProgram(programClockRunning);
            double progress = GetPhaseProgress();
            programFiniteEruptionCycles = TuningProgramMath.ClampCycles(finiteCycles);
            SetFinite(progress);
        }

        internal void SetProgramRest(float cycles, bool infinite = false)
        {
            if (!Activated || BindingNeedsRelease)
                return;
            if (infinite)
            {
                EnterInfiniteRest();
                return;
            }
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
            programNative = false;
            programInfiniteRest = false;
            programFiniteSchedule = true;
            programRemaining = CurrentDuration;
            TuningProgramMath.Advance(ref programResting, ref programRemaining, phaseProgress,
                ProgramEruptionSeconds, ProgramRestSeconds);
            UpdateActivation();
        }

        private void EnterContinuous()
        {
            if (ProgramContinuous)
                return;
            programNative = false;
            programInfiniteRest = false;
            programFiniteSchedule = false;
            programResting = false;
            programRemaining = 0d;
            UpdateActivation();
        }

        private void EnterInfiniteRest()
        {
            if (ProgramInfiniteRest)
                return;
            programNative = false;
            programInfiniteRest = true;
            programFiniteSchedule = false;
            programResting = true;
            programRemaining = 0d;
            UpdateActivation();
        }

        internal void ForceProgramPhase(bool emitting)
        {
            if (!Activated || BindingNeedsRelease)
                return;
            AdvanceProgram(programClockRunning);
            programNative = false;
            programResting = !emitting;
            programRemaining = programFiniteSchedule || (programInfiniteRest && emitting) ? CurrentDuration : 0d;
            UpdateActivation();
        }

        internal void RestoreNativeProgram()
        {
            if (!Activated || BindingNeedsRelease || ProgramNative)
                return;
            ResetProgramSettings();
            programNative = true;
            UpdateActivation();
        }

        internal void ResetProgram()
        {
            mode = SuperTuneMode.Steady;
            ResetProgramSettings();
        }

        private void ResetProgramSettings()
        {
            programMultiplier = 1f;
            programFiniteEruptionCycles = 1f;
            programFiniteRestCycles = 1f;
            programFiniteSchedule = false;
            programInfiniteRest = false;
            programNative = false;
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
            if (programClockRunning && now > programClock)
            {
                double elapsed = now - programClock;
                if (programInfiniteRest && !programResting)
                {
                    programRemaining = CurrentRemaining - elapsed;
                    if (programRemaining <= 0d)
                    {
                        programResting = true;
                        programRemaining = 0d;
                    }
                }
                else if (programFiniteSchedule)
                {
                    programRemaining = CurrentRemaining;
                    TuningProgramMath.Advance(ref programResting, ref programRemaining, elapsed,
                        ProgramEruptionSeconds, ProgramRestSeconds);
                }
            }
            programClock = now;
            programClockRunning = running;
        }
    }
}
