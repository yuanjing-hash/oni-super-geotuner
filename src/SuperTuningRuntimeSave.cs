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
        private static StateMachine.BaseState GetStateForSave(StateMachine.Instance instance)
        {
            StateMachine.BaseState current = instance.GetCurrentState();
            if (!(instance is GeyserInstance geyserState) ||
                !EruptionTimers.TryGetValue(geyserState, out EruptionTimer timer) ||
                !TryGetActiveClaim(geyserState.master, out Claim claim))
                return current;

            Geyser geyser = claim.Target;
            Geyser.States states = geyserState.sm;
            float active = geyser.RemainingActiveTime();
            if (timer.GetRemainingTime() > 0f)
            {
                // Match AlterTime's season boundary rule: a native burst belongs to
                // the season it started in, even if it crosses into the next one.
                var configuration = geyser.configuration;
                float eruptionElapsed = configuration.GetOnDuration() - geyser.RemainingEruptTime();
                float seasonElapsed = active > 0f
                    ? configuration.GetYearOnDuration() - active
                    : configuration.GetYearOffDuration() - geyser.RemainingDormantTime();
                if ((active > 0f && seasonElapsed >= eruptionElapsed) ||
                    (active == 0f && seasonElapsed < eruptionElapsed))
                    return current;
                return states.dormant;
            }

            // Write one of the existing native wait phases. A powered station will
            // reacquire its saved target on spawn and enter the real eruption phase.
            if (geyser.ShouldGoDormant())
                return states.dormant;
            if (geyser.RemainingEruptPreTime() > 0f)
                return states.pre_erupt;
            if (geyser.RemainingEruptPostTime() > 0f)
                return states.post_erupt;
            return states.idle;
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
                if (match < 0)
                    return Unsupported(code);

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
