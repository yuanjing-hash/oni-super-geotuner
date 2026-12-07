using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

using static OniSuperGeotuner.GeotunerText;

namespace OniSuperGeotuner
{
    [HarmonyPatch(typeof(GameUtil), nameof(GameUtil.CollectAllDescriptors),
        new[] { typeof(GameObject), typeof(List<Descriptor>), typeof(bool) })]
    internal static class NativeFeatureDetails
    {
        private static void Postfix(GameObject __0, List<Descriptor> __1)
        {
            if (__0 == null || __0.GetComponent<Geyser>() != null)
                return;
            var cap = __0.GetComponent<OilWellCap>();
            var target = cap == null ? __0.GetComponent<KPrefabID>() : NativeFeatureTuning.GetReservoir(cap);
            if (!SuperTuningRuntime.TryGetActiveProgram(target, out SuperTuner owner) ||
                !SuperTuningRuntime.TryGetProjectedFlow(target, owner, out float flow))
                return;

            if (cap == null)
                AddFlow(__1, Text("目标出料量", "Target Output"), flow, Text("出口畅通且供给足够时的每秒目标流量。", "Target output per second with sufficient supply and a clear outlet."));
            SuperTuningRuntime.AppendProgramEffects(owner, flow, __1);
            float actual = NativeFeatureTuning.GetActualAverage(target);
            if (actual >= 0f)
                AddFlow(__1, Text("实测平均产量", "Measured Average Output"), actual, Text("按近期实际排出的物质质量计算。", "Average mass actually discharged recently."));
        }

        private static void AddFlow(List<Descriptor> into, string label, float rate, string tooltip)
        {
            string value = GameUtil.GetFormattedMass(rate, GameUtil.TimeSlice.PerSecond);
            into.Add(new Descriptor(label + " · " + value, tooltip, Descriptor.DescriptorType.Effect, false));
        }
    }
}
