using System;
using HarmonyLib;
using UnityEngine;

namespace OniSuperGeotuner
{
    public sealed class SuperTunerControls : KMonoBehaviour, IMultiSliderControl
    {
        private const string Prefix = "STRINGS.UI.SIDESCREENS.ONISUPERGEOTUNER.";
        private const string Title = Prefix + "PROGRAM";
        private const float SliderTravel = 1000f;
        private const float MaximumFiniteTravel = 985f;
        private const float InfiniteInput = TuningProgramMath.MaximumCycles + 1f;

        [MyCmpReq] private SuperTuner tuner = null;

        private ISliderControl[] controls;

        public string SidescreenTitleKey => Title;
        public bool SidescreenEnabled() => tuner != null && tuner.CanControlProgram;

        public ISliderControl[] sliderControls => controls ?? (controls = new ISliderControl[]
        {
            new ProgramSlider(this, Parameter.Output),
            new ProgramSlider(this, Parameter.Eruption),
            new ProgramSlider(this, Parameter.Rest)
        });

        internal static void RegisterStrings()
        {
            Strings.Add(Title, "喷发控制");
            Strings.Add(Prefix + nameof(Parameter.Output), "产量");
            Strings.Add(Prefix + nameof(Parameter.Eruption), "喷发期");
            Strings.Add(Prefix + nameof(Parameter.Rest), "休眠期");
        }

        private enum Parameter
        {
            Output,
            Eruption,
            Rest
        }

        private void RefreshValues()
        {
            foreach (ProgramSlider slider in sliderControls)
                slider.RefreshView();
        }

        private sealed class ProgramSlider : ISliderControl
        {
            private readonly SuperTunerControls owner;
            private readonly Parameter parameter;
            private SliderSet view;
            private bool binding;

            internal ProgramSlider(SuperTunerControls owner, Parameter parameter)
            {
                this.owner = owner;
                this.parameter = parameter;
            }

            public string SliderTitleKey => Prefix + parameter;
            public string SliderUnits => parameter == Parameter.Output ? "倍" : "周期";
            public int SliderDecimalPlaces(int index) => 3;
            public float GetSliderMin(int index) => parameter == Parameter.Output ? TuningProgramMath.MinimumMultiplier :
                parameter == Parameter.Rest ? 0f : TuningProgramMath.MinimumCycles;
            public float GetSliderMax(int index) => parameter == Parameter.Output ? TuningProgramMath.MaximumMultiplier :
                parameter == Parameter.Eruption ? InfiniteInput : TuningProgramMath.MaximumCycles;

            public float GetSliderValue(int index)
            {
                SuperTuner tuner = owner.tuner;
                if (parameter == Parameter.Output)
                    return tuner.ProgramOutputMultiplier;
                if (parameter == Parameter.Eruption)
                    return tuner.ProgramContinuous ? InfiniteInput : tuner.ProgramFiniteEruptionCycles;
                return tuner.ProgramContinuous ? 0f : tuner.ProgramFiniteRestCycles;
            }

            public string GetSliderTooltipKey(int index) => null;

            public string GetSliderTooltip(int index)
            {
                if (parameter == Parameter.Output)
                    return "倍率乘以目标原本喷发时的每秒流量。可直接输入倍率。";
                if (parameter == Parameter.Eruption)
                    return "连续出料时长。滑条最右侧为无限。输入 1001 也可切到无限。";
                return "两次喷发之间的时长。最左侧为 1000 周期，最右侧为 0 周期。";
            }

            // The native row calls this during SetTarget. Input paths below commit only real user edits.
            public void SetSliderValue(float value, int index) { }

            internal void BeginBinding() => binding = true;
            internal void EndBinding() => binding = false;

            internal void Detach(SliderSet row)
            {
                if (ReferenceEquals(view, row))
                    view = null;
            }

            internal void Bind(SliderSet row)
            {
                view = row;
                row.valueSlider.minValue = 0f;
                row.valueSlider.maxValue = SliderTravel;
                row.numberInput.field.characterLimit = 8;
                if (row.minLabel != null)
                    row.minLabel.text = parameter == Parameter.Output ? "0.01 倍" :
                        parameter == Parameter.Rest ? "1000 周期" : "1 秒";
                if (row.maxLabel != null)
                    row.maxLabel.text = parameter == Parameter.Output ? "1000 倍" :
                        parameter == Parameter.Rest ? "0 周期" : "无限";
                RefreshView();
            }

            internal void RefreshView()
            {
                if (view == null || view.valueSlider == null || view.numberInput == null)
                    return;
                float current = GetSliderValue(0);
                view.valueSlider.SetValueWithoutNotify(ToTrack(current));
                view.numberInput.currentValue = current;
                view.numberInput.SetDisplayValue(parameter == Parameter.Eruption && current == InfiniteInput
                    ? "∞" : current.ToString("0.###"));
            }

            private float ToTrack(float value)
            {
                if (parameter == Parameter.Output)
                    return SliderTravel * LogPosition(value, TuningProgramMath.MinimumMultiplier, TuningProgramMath.MaximumMultiplier);
                if ((parameter == Parameter.Eruption && value == InfiniteInput) || (parameter == Parameter.Rest && value == 0f))
                    return SliderTravel;
                float finite = LogPosition(value, TuningProgramMath.MinimumCycles, TuningProgramMath.MaximumCycles);
                return MaximumFiniteTravel * (parameter == Parameter.Rest ? 1f - finite : finite);
            }

            internal void CommitTrack(float position)
            {
                if (parameter == Parameter.Output)
                {
                    CommitValue(LogValue(position / SliderTravel, TuningProgramMath.MinimumMultiplier,
                        TuningProgramMath.MaximumMultiplier));
                    return;
                }
                if (position >= SliderTravel)
                {
                    CommitValue(parameter == Parameter.Rest ? 0f : InfiniteInput);
                    return;
                }
                float progress = Mathf.Clamp01(position / MaximumFiniteTravel);
                if (parameter == Parameter.Rest)
                    progress = 1f - progress;
                CommitValue(LogValue(progress, TuningProgramMath.MinimumCycles, TuningProgramMath.MaximumCycles));
            }

            internal void CommitValue(float value)
            {
                if (binding || !owner.SidescreenEnabled())
                    return;
                value = Mathf.Clamp(value, GetSliderMin(0), GetSliderMax(0));
                SuperTuner tuner = owner.tuner;
                if (value != GetSliderValue(0))
                {
                    switch (parameter)
                    {
                        case Parameter.Output: tuner.SetProgramOutputMultiplier(value); break;
                        case Parameter.Eruption: tuner.SetProgramEruption(value, value >= InfiniteInput); break;
                        case Parameter.Rest: tuner.SetProgramRest(value); break;
                    }
                }
                owner.RefreshValues();
            }

            private static float LogPosition(float value, float min, float max)
            {
                return (float)(Math.Log(Mathf.Clamp(value, min, max) / min) / Math.Log(max / min));
            }

            private static float LogValue(float fraction, float min, float max)
            {
                if (fraction <= 0f)
                    return min;
                if (fraction >= 1f)
                    return max;
                return (float)(min * Math.Pow(max / min, fraction));
            }
        }

        [HarmonyPatch(typeof(SliderSet), nameof(SliderSet.SetTarget))]
        private static class BindProgramSlider
        {
            private static void Prefix(SliderSet __instance, ISliderControl ___target, ISliderControl __0)
            {
                if (___target is ProgramSlider prior && !ReferenceEquals(prior, __0))
                    prior.Detach(__instance);
                if (__0 is ProgramSlider slider)
                    slider.BeginBinding();
            }

            private static void Postfix(SliderSet __instance, ISliderControl __0)
            {
                if (__0 is ProgramSlider slider)
                    slider.Bind(__instance);
            }

            private static void Finalizer(ISliderControl __0)
            {
                if (__0 is ProgramSlider slider)
                    slider.EndBinding();
            }
        }

        [HarmonyPatch(typeof(SliderSet), "ReceiveValueFromSlider")]
        private static class DragProgramSlider
        {
            private static bool Prefix(SliderSet __instance, ISliderControl ___target)
            {
                if (!(___target is ProgramSlider slider))
                    return true;
                slider.CommitTrack(__instance.valueSlider.value);
                return false;
            }
        }

        [HarmonyPatch(typeof(SliderSet), "ReceiveValueFromInput")]
        private static class EditProgramSlider
        {
            private static bool Prefix(SliderSet __instance, ISliderControl ___target)
            {
                if (!(___target is ProgramSlider slider))
                    return true;
                slider.CommitValue(__instance.numberInput.currentValue);
                return false;
            }
        }
    }
}
