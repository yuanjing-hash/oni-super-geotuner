using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

using static OniSuperGeotuner.GeotunerText;

namespace OniSuperGeotuner
{
    internal static partial class NativeFeatureTuning
    {
        private static readonly Dictionary<KPrefabID, OilControl> OilByTarget =
            new Dictionary<KPrefabID, OilControl>(SuperTuningRuntime.TargetIdentity);
        private static readonly Dictionary<ElementConverter, OilControl> OilByConverter =
            new Dictionary<ElementConverter, OilControl>();
        private static readonly AccessTools.FieldRef<OilWellCap, OilWellCap.StatesInstance> OilState =
            AccessTools.FieldRefAccess<OilWellCap, OilWellCap.StatesInstance>("smi");

        internal static KPrefabID GetReservoir(OilWellCap cap)
        {
            if (cap == null || OilByConverter.Count == 0)
                return null;
            var converter = cap.GetComponent<ElementConverter>();
            return converter != null && OilByConverter.TryGetValue(converter, out OilControl control)
                ? control.Target
                : null;
        }

        private static void ApplyOil(KPrefabID target, SuperTuner owner)
        {
            OilWellCap cap = GetAttachedOilCap(target);
            if (OilByTarget.TryGetValue(target, out OilControl control) && control.Cap != cap)
            {
                RestoreOil(target, control.Cap != null);
                control = null;
            }

            if (cap == null)
                return;
            if (control == null)
            {
                var converter = cap.GetComponent<ElementConverter>();
                if (converter == null || OilByConverter.ContainsKey(converter))
                    return;
                control = new OilControl(target, cap, converter, owner);
                OilByTarget.Add(target, control);
                OilByConverter[converter] = control;
            }

            if (owner.ProgramWantsEmission)
                WakeOil(control);
            else
                RestOil(control);
        }

        private static void RestOil(OilControl control)
        {
            OilWellCap.StatesInstance state = OilState(control.Cap);
            if (state != null && state.IsRunning() && state.IsInsideState(state.sm.operational.active))
                state.GoTo(state.sm.operational.idle);
        }

        private static void WakeOil(OilControl control)
        {
            OilWellCap.StatesInstance state = control.Cap == null ? null : OilState(control.Cap);
            if (state == null || !state.IsRunning() || !state.IsInsideState(state.sm.operational.idle))
                return;
            // Supply may already be buffered from the rest interval, so do not wait for a new packet event.
            // Keep the native pre-animation, pressure transitions and worker's depressurization states.
            if (control.Operational != null && control.Operational.IsOperational &&
                state.GetPressurePercent() < 1f && control.Converter.HasEnoughMassToStartConverting(false))
                state.GoTo(state.sm.operational.active);
        }

        private static void RestoreOil(KPrefabID target, bool resume)
        {
            if (!OilByTarget.TryGetValue(target, out OilControl control))
                return;
            OilByTarget.Remove(target);
            if (OilByConverter.TryGetValue(control.Converter, out OilControl byConverter) &&
                ReferenceEquals(control, byConverter))
                OilByConverter.Remove(control.Converter);
            if (resume)
                WakeOil(control);
        }

        private static bool IsOilEmitting(KPrefabID target)
        {
            if (!OilByTarget.TryGetValue(target, out OilControl control) ||
                control.Cap == null || !control.Owner.ProgramWantsEmission ||
                control.Operational == null || !control.Operational.IsActive)
                return false;
            OilWellCap.StatesInstance state = OilState(control.Cap);
            return state != null && state.IsRunning() && state.IsInsideState(state.sm.operational.active) &&
                control.Converter.CanConvertAtAll() && control.Converter.HasEnoughMassToStartConverting(false);
        }

        private static string GetOilState(KPrefabID target)
        {
            OilWellCap cap = GetAttachedOilCap(target);
            if (cap == null)
                return Text("等待安装原版油井", "Waiting for an Oil Well");
            if (OilByTarget.TryGetValue(target, out OilControl control) && !control.Owner.ProgramWantsEmission)
                return Text("调谐休眠", "Dormant");
            var state = OilState(cap);
            if (state != null && state.IsRunning() &&
                (state.IsInsideState(state.sm.operational.overpressure) ||
                 state.IsInsideState(state.sm.operational.releasing_pressure)))
                return Text("等待泄压", "Waiting for pressure release");
            var operational = control?.Operational ?? cap.GetComponent<Operational>();
            if (operational != null && !operational.IsOperational)
                return Text("油井未运行", "Oil Well is idle");
            var converter = control?.Converter ?? cap.GetComponent<ElementConverter>();
            if (converter == null || !converter.HasEnoughMassToStartConverting(false))
                return Text("等待油井供水", "Waiting for water supply");
            return IsOilEmitting(target) ? Text("正在抽取", "Extracting") : Text("等待油井启动", "Waiting for Oil Well startup");
        }

        private static float GetOilAverage(KPrefabID target)
        {
            if (!OilByTarget.TryGetValue(target, out OilControl control) || Game.Instance == null ||
                !TryGetOilOutput(control.Converter, out var output) || !output.accumulator.IsValid())
                return -1f;
            // OilWellCap.AverageEmitRate reports pressure gas. The ground recipe has its own mass accumulator.
            return Game.Instance.accumulators.GetAverageRate(output.accumulator);
        }

        private static OilWellCap GetAttachedOilCap(KPrefabID target)
        {
            var attach = target.GetComponent<BuildingAttachPoint>();
            if (attach == null || attach.points == null)
                return null;
            foreach (BuildingAttachPoint.HardPoint point in attach.points)
            {
                if (point.attachableType != GameTags.OilWell || point.attachedBuilding == null)
                    continue;
                var cap = point.attachedBuilding.GetComponent<OilWellCap>();
                if (cap != null)
                    return cap;
            }
            return null;
        }

        private static bool TryGetOilOutput(ElementConverter converter, out ElementConverter.OutputElement ground)
        {
            ground = default;
            if (converter == null || converter.outputElements == null)
                return false;
            foreach (ElementConverter.OutputElement output in converter.outputElements)
                if (IsGroundLiquid(output))
                {
                    ground = output;
                    return true;
                }
            return false;
        }

        private static bool IsGroundLiquid(ElementConverter.OutputElement output)
        {
            return !output.storeOutput && ElementLoader.FindElementByHash(output.elementHash)?.IsLiquid == true;
        }

        private static float GetBaseOilRate(ElementConverter converter, ElementConverter.OutputElement output)
        {
            return output.massGenerationRate * converter.OutputMultiplier * converter.GetTotalRateBoost();
        }

        [HarmonyPatch(typeof(ElementConverter), nameof(ElementConverter.GetMassGenerationRateWithModifiers))]
        private static class TunedGroundLiquid
        {
            private static void Postfix(ElementConverter __instance, ElementConverter.OutputElement __0, ref float __result)
            {
                // In ConvertMass this is the native kg/s read after any reservoir recipe replacement.
                if (OilByConverter.TryGetValue(__instance, out OilControl control) && IsGroundLiquid(__0))
                    __result = control.Owner.ProgramFlow(__result);
            }
        }


        [HarmonyPatch(typeof(ElementConverter), nameof(ElementConverter.CollectDescriptors))]
        private static class TuneNativeOilEffects
        {
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var code = new List<CodeInstruction>(instructions);
                int index = code.FindIndex(IsOutputMemoizer);
                if (index < 0 || code.FindLastIndex(IsOutputMemoizer) != index || code[index].blocks.Count != 0)
                    return code;

                var source = new CodeInstruction(OpCodes.Ldarg_0);
                source.labels.AddRange(code[index].labels);
                code[index].labels.Clear();
                code.Insert(index, source);
                code.Insert(index + 1, new CodeInstruction(OpCodes.Call,
                    AccessTools.DeclaredMethod(typeof(NativeFeatureTuning), nameof(GetOilDisplayedOutput))));
                return code;
            }

            private static bool IsOutputMemoizer(CodeInstruction instruction)
            {
                if (!(instruction.operand is MethodInfo method) || method.Name != "GetValue")
                    return false;
                var arguments = method.GetParameters();
                return arguments.Length == 1 && arguments[0].ParameterType == typeof(ElementConverter.OutputElement);
            }
        }

        private static ElementConverter.OutputElement GetOilDisplayedOutput(ElementConverter.OutputElement output,
            ElementConverter converter)
        {
            // The description memoizer receives a copy. Its comparison includes massGenerationRate,
            // so changing a slider invalidates the displayed number without editing the actual recipe.
            if (OilByConverter.TryGetValue(converter, out OilControl control) && IsGroundLiquid(output))
                output.massGenerationRate = control.Owner.ProgramFlow(GetBaseOilRate(converter, output));
            return output;
        }

        [HarmonyPatch(typeof(ElementConverter), "ConvertMass")]
        private static class PauseGroundConversion
        {
            private static bool Prefix(ElementConverter __instance)
            {
                return !OilByConverter.TryGetValue(__instance, out OilControl control) || control.Owner.ProgramWantsEmission;
            }
        }

        [HarmonyPatch(typeof(OilWellCap.States), "IsAbleToPump")]
        private static class RespectOilRest
        {
            private static void Postfix(OilWellCap.StatesInstance __0, ref bool __result)
            {
                if (!__result || OilByConverter.Count == 0)
                    return;
                var converter = __0.GetComponent<ElementConverter>();
                if (converter != null && OilByConverter.TryGetValue(converter, out OilControl control) &&
                    !control.Owner.ProgramWantsEmission)
                    __result = false;
            }
        }

        [HarmonyPatch(typeof(OilWellCap), "OnCleanUp")]
        private static class ReleaseOilConverter
        {
            private static void Prefix(OilWellCap __instance)
            {
                var reservoir = GetReservoir(__instance);
                if (reservoir != null)
                    RestoreOil(reservoir, false);
            }
        }

        private sealed class OilControl
        {
            internal readonly KPrefabID Target;
            internal readonly OilWellCap Cap;
            internal readonly ElementConverter Converter;
            internal readonly SuperTuner Owner;
            internal readonly Operational Operational;

            internal OilControl(KPrefabID target, OilWellCap cap, ElementConverter converter, SuperTuner owner)
            {
                Target = target;
                Cap = cap;
                Converter = converter;
                Owner = owner;
                Operational = cap.GetComponent<Operational>();
            }
        }
    }
}
