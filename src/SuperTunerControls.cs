using System;
using HarmonyLib;
using UnityEngine;

using static OniSuperGeotuner.GeotunerText;

namespace OniSuperGeotuner
{
    public sealed class SuperTunerControls : KMonoBehaviour, IMultiSliderControl
    {
        private const string Prefix = "STRINGS.UI.SIDESCREENS.ONISUPERGEOTUNER.";
        private const string Title = Prefix + "PROGRAM";
        private const float SliderTravel = 1000f;
        private const float MinimumFiniteTravel = 15f;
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
            Strings.Add(Title, Text("喷发控制", "Eruption Controls"));
            Strings.Add(Prefix + nameof(Parameter.Output), Text("产量", "Output"));
            Strings.Add(Prefix + nameof(Parameter.Eruption), Text("喷发期", "Eruption"));
            Strings.Add(Prefix + nameof(Parameter.Rest), Text("休眠期", "Dormancy"));
        }

        internal static void RefreshProgramControls(SuperTuner station)
        {
            if (station != null && DetailsScreen.Instance?.target == station.gameObject)
                station.GetComponent<SuperTunerControls>()?.RefreshValues();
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
            public string SliderUnits => parameter == Parameter.Output ? Text("倍", "×") : Text("周期", "cycles");
            public int SliderDecimalPlaces(int index) => 3;
            public float GetSliderMin(int index) => parameter == Parameter.Output ? TuningProgramMath.MinimumMultiplier : 0f;
            public float GetSliderMax(int index) => parameter == Parameter.Output ? TuningProgramMath.MaximumMultiplier : InfiniteInput;

            public float GetSliderValue(int index)
            {
                SuperTuner tuner = owner.tuner;
                if (parameter == Parameter.Output)
                    return tuner.ProgramOutputMultiplier;
                float finite = parameter == Parameter.Eruption ? tuner.ProgramFiniteEruptionCycles : tuner.ProgramFiniteRestCycles;
                if (tuner.ProgramNative)
                    return finite;
                if (tuner.ProgramContinuous)
                    return parameter == Parameter.Eruption ? InfiniteInput : 0f;
                if (tuner.ProgramInfiniteRest)
                    return parameter == Parameter.Rest ? InfiniteInput : 0f;
                return finite;
            }

            public string GetSliderTooltipKey(int index) => null;

            public string GetSliderTooltip(int index)
            {
                if (parameter == Parameter.Output)
                    return Text("倍率乘以目标原本喷发时的每秒流量。可直接输入倍率。", "Multiply the target’s natural output per second while erupting. You can enter the multiplier directly.");
                if (parameter == Parameter.Eruption)
                    return Text("最左侧 0 表示无限休眠，最右侧为无限喷发。中间可设 1 秒至 1000 周期。输入 1001 可选无限喷发。", "Far left: no eruption. Far right: continuous eruption. Choose between 1 second and 1,000 cycles, or enter 1001 for continuous eruption.");
                return Text("最左侧为无限休眠，最右侧 0 表示无限喷发。中间可设 1 秒至 1000 周期。输入 1001 可选无限休眠。", "Far left: indefinite dormancy. Far right: no dormancy. Choose between 1 second and 1,000 cycles, or enter 1001 for indefinite dormancy.");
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
                    row.minLabel.text = parameter == Parameter.Output ? Text("0.01 倍", "0.01×") :
                        parameter == Parameter.Rest ? Text("无限", "Unlimited") : Text("0 周期", "0 cycles");
                if (row.maxLabel != null)
                    row.maxLabel.text = parameter == Parameter.Output ? Text("1000 倍", "1000×") :
                        parameter == Parameter.Rest ? Text("0 周期", "0 cycles") : Text("无限", "Unlimited");
                RefreshView();
            }

            internal void RefreshView()
            {
                if (view == null || view.valueSlider == null || view.numberInput == null)
                    return;
                float current = GetSliderValue(0);
                view.valueSlider.SetValueWithoutNotify(ToTrack(current));
                view.numberInput.currentValue = current;
                view.numberInput.SetDisplayValue(parameter != Parameter.Output && owner.tuner.ProgramNative
                    ? Text("原版", "Natural") : current == InfiniteInput ? "∞" : current.ToString("0.###"));
            }

            private float ToTrack(float value)
            {
                if (parameter == Parameter.Output)
                    return SliderTravel * LogPosition(value, TuningProgramMath.MinimumMultiplier, TuningProgramMath.MaximumMultiplier);
                if ((parameter == Parameter.Eruption && value == InfiniteInput) || (parameter == Parameter.Rest && value == 0f))
                    return SliderTravel;
                if ((parameter == Parameter.Eruption && value == 0f) || (parameter == Parameter.Rest && value == InfiniteInput))
                    return 0f;
                float finite = LogPosition(value, TuningProgramMath.MinimumCycles, TuningProgramMath.MaximumCycles);
                float fraction = parameter == Parameter.Rest ? 1f - finite : finite;
                return MinimumFiniteTravel + (MaximumFiniteTravel - MinimumFiniteTravel) * fraction;
            }

            internal void CommitTrack(float position) => CommitValue(FromTrack(position));

            private float FromTrack(float position)
            {
                if (parameter == Parameter.Output)
                    return LogValue(position / SliderTravel, TuningProgramMath.MinimumMultiplier, TuningProgramMath.MaximumMultiplier);
                if (position <= 0f)
                    return parameter == Parameter.Rest ? InfiniteInput : 0f;
                if (position >= SliderTravel)
                    return parameter == Parameter.Rest ? 0f : InfiniteInput;
                float progress = Mathf.Clamp01((position - MinimumFiniteTravel) / (MaximumFiniteTravel - MinimumFiniteTravel));
                return LogValue(parameter == Parameter.Rest ? 1f - progress : progress,
                    TuningProgramMath.MinimumCycles, TuningProgramMath.MaximumCycles);
            }

            internal void CommitInput(KNumberInputField input)
            {
                if (binding || !owner.SidescreenEnabled())
                    return;
                // Focusing and leaving a restored value does not opt the station back in.
                bool unchanged = parameter == Parameter.Output ? input.currentValue == GetSliderValue(0) :
                    !float.TryParse(input.field.text, out _);
                if (owner.tuner.ProgramNative && unchanged)
                    return;
                CommitValue(input.currentValue);
            }

            internal void CommitValue(float value)
            {
                if (binding || !owner.SidescreenEnabled())
                    return;
                value = Mathf.Clamp(value, GetSliderMin(0), GetSliderMax(0));
                SuperTuner tuner = owner.tuner;
                if (tuner.ProgramNative || value != GetSliderValue(0))
                {
                    switch (parameter)
                    {
                        case Parameter.Output: tuner.SetProgramOutputMultiplier(value); break;
                        case Parameter.Eruption: tuner.SetProgramEruption(value, value >= InfiniteInput); break;
                        case Parameter.Rest: tuner.SetProgramRest(value, value >= InfiniteInput); break;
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
                slider.CommitInput(__instance.numberInput);
                return false;
            }
        }
    }
}
