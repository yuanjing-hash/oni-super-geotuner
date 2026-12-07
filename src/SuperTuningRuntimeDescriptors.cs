using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Configuration = GeyserConfigurator.GeyserInstanceConfiguration;

using static OniSuperGeotuner.GeotunerText;

namespace OniSuperGeotuner
{
    internal static partial class SuperTuningRuntime
    {
        private static readonly string[] NativeCalendarDescriptors =
        {
            "periodDescriptorMemoizer",
            "yearPeriodDescriptorMemoizer",
            "dormancyDescriptorMemoizer",
            "averageOutputDescriptorMemoizer"
        };

        [HarmonyPatch(typeof(Geyser), nameof(Geyser.CollectDescriptors))]
        internal static class EffectiveDescriptorPatch
        {
            internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var code = new List<CodeInstruction>(instructions);
                MethodInfo originalRate = AccessTools.DeclaredMethod(typeof(Configuration), nameof(Configuration.GetEmitRate));
                MethodInfo add = AccessTools.DeclaredMethod(typeof(List<Descriptor>), nameof(List<Descriptor>.Add));
                MethodInfo effectiveRate = AccessTools.DeclaredMethod(typeof(SuperTuningRuntime), nameof(GetEffectiveRate));
                MethodInfo addNaturalEffect = AccessTools.DeclaredMethod(typeof(SuperTuningRuntime), nameof(AddNaturalEffect));
                var rateReads = code.FindAll(instruction => instruction.Calls(originalRate));
                var naturalRows = new List<CodeInstruction>();
                foreach (string fieldName in NativeCalendarDescriptors)
                {
                    FieldInfo field = AccessTools.DeclaredField(typeof(Geyser), fieldName);
                    var reads = code.FindAll(instruction => Equals(instruction.operand, field));
                    if (reads.Count != 1)
                        return Unsupported(code);

                    int producer = code.IndexOf(reads[0]);
                    int item = code.FindIndex(producer + 1, instruction => instruction.Calls(add));
                    if (item < 0 || !IsMemoizerRow(code, producer, item) || naturalRows.Contains(code[item]))
                        return Unsupported(code);
                    naturalRows.Add(code[item]);
                }
                if (rateReads.Count != 1 || rateReads[0].blocks.Count != 0)
                    return Unsupported(code);

                ReplaceWithTargetCall(code, rateReads[0], effectiveRate);
                foreach (CodeInstruction instruction in naturalRows)
                    ReplaceWithTargetCall(code, instruction, addNaturalEffect);

                descriptorHookInstalled = true;
                return code;
            }

            private static bool IsMemoizerRow(List<CodeInstruction> code, int producer, int item)
            {
                if (code[producer].opcode != OpCodes.Ldflda || code[item].blocks.Count != 0)
                    return false;
                return code[item - 1].operand is MethodInfo method && method.Name == "GetValue" &&
                    method.DeclaringType == ((FieldInfo)code[producer].operand).FieldType;
            }

            private static void ReplaceWithTargetCall(List<CodeInstruction> code, CodeInstruction instruction, MethodInfo method)
            {
                int index = code.IndexOf(instruction);
                instruction.opcode = OpCodes.Ldarg_0;
                instruction.operand = null;
                code.Insert(index + 1, new CodeInstruction(OpCodes.Call, method));
            }

            private static IEnumerable<CodeInstruction> Unsupported(List<CodeInstruction> code)
            {
                descriptorHookInstalled = false;
                UnityEngine.Debug.LogWarning("[OniSuperGeotuner] The native geyser effects display was not recognized.");
                return code;
            }

            internal static void Postfix(Geyser __instance, List<Descriptor> descriptors)
            {
                if (TryGetActiveGeyserClaim(__instance, out Claim claim))
                    AppendProgramEffects(claim.Owner, GetEffectiveRate(__instance.configuration, __instance), descriptors);
            }
        }

        private static void AddNaturalEffect(List<Descriptor> descriptors, Descriptor descriptor, Geyser geyser)
        {
            if (!TryGetActiveGeyserClaim(geyser, out _))
                descriptors.Add(descriptor);
        }

        // Native oil and tide have no geyser calendar rows. Add the same effective rows through
        // their own details instead of displaying a second, independent copy of the program.
        internal static void AppendProgramEffects(SuperTuner owner, float flow, List<Descriptor> descriptors)
        {
            string eruption = owner.ProgramInfiniteRest ? Text("0 秒", "0 s") :
                owner.ProgramContinuous ? Text("无限", "Unlimited") : FormatDuration(owner.ProgramEruptionSeconds);
            string rest = owner.ProgramInfiniteRest ? Text("无限", "Unlimited") :
                owner.ProgramContinuous ? Text("0 秒", "0 s") : FormatDuration(owner.ProgramRestSeconds);
            AddEffect(descriptors, Text("喷发期 · ", "Eruption · ") + eruption, Text("超级调谐设定的持续出料时间。", "Time spent producing during each tuned eruption."));
            AddEffect(descriptors, Text("休眠期 · ", "Dormancy · ") + rest, Text("超级调谐设定的停止出料时间。", "Time spent dormant between tuned eruptions."));

            string transition;
            if (owner.ProgramManualHold || (owner.ProgramInfiniteRest && !owner.ProgramWantsEmission))
                transition = Text("下次喷发 · 等待手动恢复", "Next Eruption · Awaiting manual restart");
            else if (owner.ProgramContinuous)
                transition = Text("下次休眠 · 不自动休眠", "Next Dormancy · No automatic dormancy");
            else
                transition = (owner.ProgramWantsEmission ? Text("下次休眠 · ", "Next Dormancy · ") : Text("下次喷发 · ", "Next Eruption · ")) +
                    FormatDuration(owner.ProgramSecondsRemaining);
            AddEffect(descriptors, transition, Text("超级调谐当前阶段的倒计时。", "Time until the current tuning phase ends."));

            string average = GameUtil.GetFormattedMass(owner.ProgramAverage(flow), GameUtil.TimeSlice.PerSecond);
            AddEffect(descriptors, Text("计划平均产量 · ", "Scheduled Average Output · ") + average, Text("按设定流量和喷发／休眠时间计算。超压、供给不足等可减少实际出料。", "Calculated from the configured output, eruption and dormancy. Overpressure and supply shortages may lower actual output."));
        }

        private static string FormatDuration(double seconds)
        {
            return seconds < TuningProgramMath.SecondsPerCycle
                ? FormatText("{0:0.#} 秒", "{0:0.#} s", seconds)
                : GameUtil.GetFormattedCycles((float)seconds, "0.##", false);
        }

        private static void AddEffect(List<Descriptor> descriptors, string text, string tooltip)
        {
            descriptors.Add(new Descriptor(text, tooltip, Descriptor.DescriptorType.Effect, false));
        }
    }
}
