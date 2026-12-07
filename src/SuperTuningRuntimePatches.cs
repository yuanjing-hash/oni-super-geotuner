using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Configuration = GeyserConfigurator.GeyserInstanceConfiguration;
using GeyserState = GameStateMachine<Geyser.States, Geyser.StatesInstance, Geyser, object>.State;
using GeyserInstance = Geyser.StatesInstance;

namespace OniSuperGeotuner
{
    internal static partial class SuperTuningRuntime
    {
        private static readonly ConditionalWeakTable<GeyserInstance, EruptionTimer> EruptionTimers =
            new ConditionalWeakTable<GeyserInstance, EruptionTimer>();

        private static readonly ConditionalWeakTable<Geyser.States, GeyserState> ControlledRestStates =
            new ConditionalWeakTable<Geyser.States, GeyserState>();
        private static bool calendarHookInstalled;

        private static void SetControlledPhase(GeyserInstance instance, bool wantsEmission)
        {
            if (EruptionTimers.TryGetValue(instance, out EruptionTimer timer))
                timer.Cancel();

            if (wantsEmission)
            {
                if (!instance.IsInsideState(instance.sm.erupt))
                    instance.GoTo(instance.sm.erupt);
            }
            else if (ControlledRestStates.TryGetValue(instance.sm, out GeyserState rest) &&
                !ReferenceEquals(instance.GetCurrentState(), rest))
            {
                instance.GoTo(rest);
            }
        }

        // A separate waiting state has no native timer. Leaving the original dormant/idle
        // states cancels their pending callbacks, including the companion mod's reschedulers.
        [HarmonyPatch(typeof(Geyser.States), nameof(Geyser.States.InitializeStates))]
        private static class ControlledRestPatch
        {
            private static void Postfix(Geyser.States __instance)
            {
                if (ControlledRestStates.TryGetValue(__instance, out _))
                    return;

                var rest = new GeyserState();
                __instance.BindState(__instance.root, rest, "oniSuperGeotunerRest");
                rest.PlayAnim("inactive").ToggleMainStatusItem(Db.Get().MiscStatusItems.SpoutDormant);
                ControlledRestStates.Add(__instance, rest);
            }
        }

        [HarmonyPatch(typeof(Geyser), nameof(Geyser.AlterTime))]
        internal static class NativeCalendarPatch
        {
            internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var code = new List<CodeInstruction>(instructions);
                MethodInfo original = AccessTools.DeclaredMethod(typeof(StateMachine.Instance),
                    nameof(StateMachine.Instance.GoTo), new[] { typeof(StateMachine.BaseState) });
                MethodInfo select = AccessTools.DeclaredMethod(typeof(SuperTuningRuntime), nameof(SelectNativeCalendarState));
                var calls = code.FindAll(instruction => instruction.Calls(original));

                calendarHookInstalled = calls.Count == 6 && calls.TrueForAll(instruction => instruction.blocks.Count == 0);
                if (!calendarHookInstalled)
                {
                    UnityEngine.Debug.LogWarning("[OniSuperGeotuner] The native geyser calendar transitions were not recognized.");
                    return code;
                }

                foreach (CodeInstruction instruction in calls)
                {
                    int index = code.IndexOf(instruction);
                    instruction.opcode = OpCodes.Ldarg_0;
                    instruction.operand = null;
                    code.Insert(index + 1, new CodeInstruction(OpCodes.Call, select));
                }
                return code;
            }
        }

        private static void SelectNativeCalendarState(StateMachine.Instance instance, StateMachine.BaseState destination,
            Geyser geyser)
        {
            // AlterTime still updates the game's clock offset and its save fields. The station owns
            // the active transition until release, when the normal calendar routing runs again.
            if (!TryGetActiveGeyserClaim(geyser, out _))
                instance.GoTo(destination);
        }

        [HarmonyPatch(typeof(Geyser), nameof(Geyser.ApplyConfigurationEmissionValues))]
        internal static class EmissionRatePatch
        {
            internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var code = new List<CodeInstruction>(instructions);
                MethodInfo original = AccessTools.DeclaredMethod(typeof(Configuration), nameof(Configuration.GetEmitRate));
                MethodInfo effective = AccessTools.DeclaredMethod(typeof(SuperTuningRuntime), nameof(GetEffectiveRate));
                var calls = code.FindAll(instruction => instruction.Calls(original));
                rateHookInstalled = calls.Count == 2 && calls.TrueForAll(instruction => instruction.blocks.Count == 0);
                if (!rateHookInstalled)
                {
                    UnityEngine.Debug.LogWarning("[OniSuperGeotuner] Emitter rate patch could not identify both native rate reads.");
                    return code;
                }

                foreach (CodeInstruction instruction in calls)
                {
                    int index = code.IndexOf(instruction);
                    // Keep the original label on the first new instruction so every branch loads both arguments.
                    instruction.opcode = OpCodes.Ldarg_0;
                    instruction.operand = null;
                    code.Insert(index + 1, new CodeInstruction(OpCodes.Call, effective));
                }
                return code;
            }
        }

        [HarmonyPatch(typeof(Geyser.States), nameof(Geyser.States.InitializeStates))]
        internal static class EruptionTimerPatch
        {
            internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var code = new List<CodeInstruction>(instructions);
                Type states = typeof(Geyser.States);
                FieldInfo postErupt = AccessTools.DeclaredField(states, nameof(Geyser.States.post_erupt));
                FieldInfo erupting = AccessTools.DeclaredField(typeof(Geyser.States.EruptState), nameof(Geyser.States.EruptState.erupting));
                MethodInfo defaultState = AccessTools.DeclaredMethod(typeof(GeyserState), nameof(GeyserState.DefaultState),
                    new[] { typeof(GeyserState) });
                MethodInfo schedule = AccessTools.DeclaredMethod(typeof(GeyserState), nameof(GeyserState.ScheduleGoTo),
                    new[] { typeof(Func<GeyserInstance, float>), typeof(StateMachine.BaseState) });
                MethodInfo register = AccessTools.DeclaredMethod(typeof(SuperTuningRuntime), nameof(RegisterEruptionTimer));

                int match = -1;
                for (int index = 2; index < code.Count; index++)
                {
                    if (!code[index].Calls(schedule) || !code[index - 1].LoadsField(postErupt))
                        continue;

                    for (int receiver = index - 2; receiver > 0; receiver--)
                    {
                        if (code[receiver].opcode != OpCodes.Call && code[receiver].opcode != OpCodes.Callvirt)
                            continue;

                        if (code[receiver].Calls(defaultState) && code[receiver - 1].LoadsField(erupting))
                        {
                            if (match >= 0)
                                return Unsupported(code);
                            match = index;
                        }
                        break;
                    }
                }
                if (match < 0)
                    return Unsupported(code);

                code[match].opcode = OpCodes.Call;
                code[match].operand = register;
                return code;
            }

            private static IEnumerable<CodeInstruction> Unsupported(List<CodeInstruction> code)
            {
                eruptionHookInstalled = false;
                UnityEngine.Debug.LogWarning("[OniSuperGeotuner] The native eruption-end state transition was not recognized.");
                return code;
            }
        }

        private static GeyserState RegisterEruptionTimer(GeyserState source, Func<GeyserInstance, float> remaining,
            StateMachine.BaseState destination)
        {
            source.Enter("Super Geotuner eruption timer", instance =>
            {
                if (!instance.IsInsideState(source))
                    return;

                RemoveEruptionTimer(instance);
                var timer = new EruptionTimer(instance, source, remaining, destination);
                EruptionTimers.Add(instance, timer);
                timer.Schedule(true);
            });
            source.Exit("Clear Super Geotuner eruption timer", RemoveEruptionTimer);
            eruptionHookInstalled = true;
            return source;
        }

        private static void RemoveEruptionTimer(GeyserInstance instance)
        {
            if (EruptionTimers.TryGetValue(instance, out EruptionTimer timer))
            {
                EruptionTimers.Remove(instance);
                timer.Cancel();
            }
        }

        private sealed class EruptionTimer
        {
            private static readonly Action<object> FireTicket = context =>
            {
                var fired = (Ticket)context;
                fired.Timer.Fire(fired);
            };

            private readonly GeyserInstance instance;
            private readonly GeyserState source;
            private readonly Func<GeyserInstance, float> remaining;
            private readonly StateMachine.BaseState destination;
            private SchedulerHandle handle;
            private Ticket pending;

            internal EruptionTimer(GeyserInstance instance, GeyserState source, Func<GeyserInstance, float> remaining,
                StateMachine.BaseState destination)
            {
                this.instance = instance;
                this.source = source;
                this.remaining = remaining;
                this.destination = destination;
            }

            internal void Schedule(bool insideEnter)
            {
                if (pending != null || TryGetActiveGeyserClaim(instance.master, out Claim _))
                    return;

                float delay = remaining(instance);
                if (float.IsNaN(delay) || float.IsInfinity(delay) || delay < 0f)
                    delay = 0f;

                pending = new Ticket(this);
                // The native scheduler group is correct during Enter. On release the last child
                // group may belong to overpressure, so leave ownership to the explicit Exit callback.
                handle = insideEnter
                    ? instance.Schedule(delay, FireTicket, pending)
                    : StateMachineManager.Instance.Schedule(null, delay, FireTicket, pending, null);
            }

            internal void Cancel()
            {
                pending = null;
                handle.ClearScheduler();
            }

            private void Fire(Ticket ticket)
            {
                if (!ReferenceEquals(pending, ticket))
                    return;

                pending = null;
                handle = default;
                if (instance.IsInsideState(source) && !TryGetActiveGeyserClaim(instance.master, out Claim _))
                    instance.GoTo(destination);
            }

            private sealed class Ticket
            {
                internal readonly EruptionTimer Timer;

                internal Ticket(EruptionTimer timer)
                {
                    Timer = timer;
                }
            }
        }
    }
}
