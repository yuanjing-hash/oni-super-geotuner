using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using GeyserInstance = Geyser.StatesInstance;

namespace OniSuperGeotuner
{
    internal static partial class SuperTuningRuntime
    {
        private static Func<Geyser, float> nativePreDuration;

        private enum SavedPhase
        {
            Dormant,
            Idle,
            PreErupt,
            Erupt
        }

        private static StateMachine.BaseState GetStateForSave(StateMachine.Instance instance)
        {
            StateMachine.BaseState current = instance.GetCurrentState();
            if (!(instance is GeyserInstance geyserState) ||
                !TryGetActiveGeyserClaim(geyserState.master, out _))
                return current;

            Geyser geyser = geyserState.master;
            Geyser.States states = geyserState.sm;
            var configuration = geyser.configuration;
            float active = geyser.RemainingActiveTime();
            bool activeSeason = active > 0f;
            float seasonElapsed = activeSeason ? configuration.GetYearOnDuration() - active :
                configuration.GetYearOffDuration() - geyser.RemainingDormantTime();
            float nonErupt = geyser.RemainingNonEruptTime();
            float preErupt = geyser.RemainingEruptPreTime();
            float? elapsedEruption = nonErupt == 0f
                ? (float?)(configuration.GetOnDuration() - geyser.RemainingEruptTime())
                : null;
            float? elapsedPreEruption = preErupt > 0f ? (float?)(nativePreDuration(geyser) - preErupt) : null;
            switch (ResolveSavedPhase(activeSeason, seasonElapsed, configuration.GetIterationLength() - nonErupt,
                elapsedEruption, elapsedPreEruption))
            {
                case SavedPhase.Dormant: return states.dormant;
                case SavedPhase.PreErupt: return states.pre_erupt;
                // Preserve either of the native erupting/overpressure leaves when the native calendar is erupting.
                case SavedPhase.Erupt:
                    return current == states.erupt.overpressure ? current : states.erupt.erupting;
                default: return states.idle;
            }
        }

        // Mirror the comparison in Geyser.AlterTime without changing its live state.
        // At the exact dormant boundary the pre-eruption comparator is strict, unlike the other phases.
        private static SavedPhase ResolveSavedPhase(bool activeSeason, float seasonElapsed, float nonEruptionElapsed,
            float? eruptionElapsed, float? preEruptionElapsed)
        {
            if (eruptionElapsed.HasValue)
                return (activeSeason ? seasonElapsed < eruptionElapsed.Value : seasonElapsed >= eruptionElapsed.Value)
                    ? SavedPhase.Dormant : SavedPhase.Erupt;
            if (preEruptionElapsed.HasValue)
                return (activeSeason ? seasonElapsed < preEruptionElapsed.Value : seasonElapsed > preEruptionElapsed.Value)
                    ? SavedPhase.Dormant : SavedPhase.PreErupt;
            return (activeSeason ? seasonElapsed < nonEruptionElapsed : seasonElapsed >= nonEruptionElapsed)
                ? SavedPhase.Dormant : SavedPhase.Idle;
        }

        [HarmonyPatch]
        internal static class SaveStatePatch
        {
            private static MethodBase TargetMethod()
            {
                Type entry = AccessTools.Inner(typeof(StateMachineSerializer), "Entry");
                return entry == null ? null : AccessTools.DeclaredMethod(entry, "TrySerialize",
                    new[] { typeof(StateMachine.Instance), typeof(BinaryWriter) });
            }

            private static bool Prepare()
            {
                if (TargetMethod() != null)
                    return true;

                saveHookInstalled = false;
                UnityEngine.Debug.LogWarning("[OniSuperGeotuner] The native state-machine serializer is unavailable.");
                return false;
            }

            internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var code = new List<CodeInstruction>(instructions);
                MethodInfo original = AccessTools.DeclaredMethod(typeof(StateMachine.Instance), nameof(StateMachine.Instance.GetCurrentState));
                FieldInfo stateName = AccessTools.DeclaredField(typeof(StateMachine.BaseState), nameof(StateMachine.BaseState.name));
                MethodInfo writeString = AccessTools.DeclaredMethod(typeof(KSerialization.IOHelper), "WriteKleiString",
                    new[] { typeof(BinaryWriter), typeof(string) });
                int match = -1;
                for (int index = 1; index < code.Count - 2; index++)
                {
                    if (code[index - 1].opcode != OpCodes.Ldarg_0 || !code[index].Calls(original) ||
                        !code[index + 1].LoadsField(stateName) || !code[index + 2].Calls(writeString))
                        continue;
                    if (match >= 0)
                        return Unsupported(code);
                    match = index;
                }
                MethodInfo preDuration = AccessTools.DeclaredMethod(typeof(Geyser), "PreDuration", Type.EmptyTypes);
                if (match < 0 || preDuration == null || preDuration.ReturnType != typeof(float))
                    return Unsupported(code);

                nativePreDuration = (Func<Geyser, float>)preDuration.CreateDelegate(typeof(Func<Geyser, float>));
                code[match].opcode = OpCodes.Call;
                code[match].operand = AccessTools.DeclaredMethod(typeof(SuperTuningRuntime), nameof(GetStateForSave));
                saveHookInstalled = true;
                return code;
            }

            private static IEnumerable<CodeInstruction> Unsupported(List<CodeInstruction> code)
            {
                saveHookInstalled = false;
                UnityEngine.Debug.LogWarning("[OniSuperGeotuner] The native serialized state name write was not recognized.");
                return code;
            }
        }
    }
}
