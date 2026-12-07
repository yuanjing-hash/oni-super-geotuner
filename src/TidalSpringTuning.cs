using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

using static OniSuperGeotuner.GeotunerText;

namespace OniSuperGeotuner
{
    internal static partial class NativeFeatureTuning
    {
        private static readonly Dictionary<KPrefabID, TideControl> TideByTarget =
            new Dictionary<KPrefabID, TideControl>(SuperTuningRuntime.TargetIdentity);
        private static readonly Dictionary<BreathingGeyser.Instance, TideControl> TideByInstance =
            new Dictionary<BreathingGeyser.Instance, TideControl>();

        private static bool tidalPulseHookReady;

        private static bool IsTideAvailable()
        {
            // Entitlement alone does not mean this save enabled or loaded the optional feature.
            return tidalPulseHookReady && Game.Instance != null && DlcManager.IsContentSubscribed(DlcManager.DLC5_ID) &&
                Game.IsDlcActiveForCurrentSave(DlcManager.DLC5_ID) && Assets.GetPrefab(TideTag) != null;
        }

        private static void ApplyTide(KPrefabID target, SuperTuner owner)
        {
            if (!TideByTarget.TryGetValue(target, out TideControl control))
            {
                var state = target.gameObject.GetSMI<BreathingGeyser.Instance>();
                var storage = target.GetComponent<Storage>();
                var consumer = target.GetComponent<ElementConsumer>();
                if (state == null || !state.IsRunning() || storage == null || consumer == null || Game.Instance == null)
                    return;
                control = new TideControl(owner, state, storage, consumer);
                TideByTarget.Add(target, control);
                TideByInstance.Add(state, control);
            }

            var tide = control.State;
            if (!tide.IsRunning())
                return;
            control.RefreshBuffer();

            bool submerged = tide.IsSubmerged;
            float stored = tide.GetStoredMass();
            bool wasExhaling = tide.IsInsideState(tide.sm.active.exhale.loop);
            // The original consumer and outlet share a cell. Alternate intake and exhale so we
            // never immediately suck back what this same spring is discharging.
            bool canExhale = owner.ProgramWantsEmission && stored > 0f &&
                (wasExhaling || !submerged || stored >= control.RefillThreshold);
            SelectTideState(tide, canExhale, submerged);
            if (tide.IsInsideState(tide.sm.active.inhale.loop))
                control.RefreshIntake();
        }

        private static void SelectTideState(BreathingGeyser.Instance tide, bool exhale, bool submerged)
        {
            var next = exhale ? tide.sm.active.exhale.loop :
                submerged ? tide.sm.active.inhale.loop : tide.sm.inactive;
            if (tide.IsInsideState(next))
                return;
            tide.sm.exhaleFlowDirection.Set(exhale, tide, false);
            if (!tide.IsInsideState(next))
                tide.GoTo(next);
        }

        private static void RestoreTide(KPrefabID target, bool resume)
        {
            if (!TideByTarget.TryGetValue(target, out TideControl control))
                return;
            TideByTarget.Remove(target);
            TideByInstance.Remove(control.State);
            control.ReleaseAccumulator();
            if (!resume || control.Consumer == null || control.Storage == null)
                return;
            control.RestoreBuffer();
            if (!control.State.IsRunning())
                return;
            var tide = control.State;
            bool submerged = tide.IsSubmerged;
            bool hasStored = !tide.IsStorageEmpty;
            // Keep any already absorbed water. A full buffer can continue discharging at
            // native rate even if its temporary tuning capacity was larger.
            bool exhale = hasStored && (tide.IsExhaling || !submerged || tide.IsStorageFull);
            SelectTideState(tide, exhale, submerged);
            if (tide.IsInsideState(tide.sm.active.inhale.loop))
            {
                tide.UnrestrictElementConsumerState();
                tide.SetElementConsumerState(submerged && !tide.IsStorageFull);
            }
            control.RefreshConsumerCapacity();
        }

        private static bool IsTideEmitting(KPrefabID target)
        {
            return TideByTarget.TryGetValue(target, out TideControl control) &&
                control.Owner.ProgramWantsEmission && control.State.IsRunning() &&
                control.State.IsInsideState(control.State.sm.active.exhale.loop) &&
                control.State.GetStoredMass() > 0f;
        }

        private static string GetTideState(KPrefabID target)
        {
            if (!IsTideAvailable())
                return Text("当前存档未启用潮汐泉", "Tidal Spring is unavailable in this save");
            if (!TideByTarget.TryGetValue(target, out TideControl control))
                return Text("等待潮汐泉启动", "Waiting for Tidal Spring startup");
            if (IsTideEmitting(target))
                return Text("正在吐水", "Discharging water");
            if (!control.Owner.ProgramWantsEmission)
                return control.State.IsSubmerged && !control.State.IsStorageFull ? Text("调谐休眠 · 蓄水", "Dormant · Refilling") : Text("调谐休眠", "Dormant");
            return control.State.IsSubmerged ? Text("正在补充蓄水", "Refilling") : Text("等待周围液体", "Waiting for surrounding liquid");
        }

        private static float GetTideAverage(KPrefabID target)
        {
            return TideByTarget.TryGetValue(target, out TideControl control) ? control.ActualAverage : -1f;
        }

        private static bool IsTideResting(BreathingGeyser.Instance tide)
        {
            return TideByInstance.TryGetValue(tide, out TideControl control) && !control.Owner.ProgramWantsEmission;
        }

        [HarmonyPatch(typeof(BreathingGeyser), nameof(BreathingGeyser.IsStorageFull))]
        private static class TideRefill
        {
            private static void Postfix(BreathingGeyser.Instance __0, ref bool __result)
            {
                if (__result && IsTideResting(__0))
                    __result = false;
            }
        }

        [HarmonyPatch(typeof(BreathingGeyser), nameof(BreathingGeyser.IsNotSubmergedWithStorage))]
        private static class KeepTideResting
        {
            private static void Postfix(BreathingGeyser.Instance __0, ref bool __result)
            {
                if (__result && IsTideResting(__0))
                    __result = false;
            }
        }

        [HarmonyPatch(typeof(BreathingGeyser.Instance), nameof(BreathingGeyser.Instance.UnrestrictElementConsumerState))]
        private static class SetTidalInhaleRate
        {
            private static void Postfix(BreathingGeyser.Instance __instance)
            {
                if (TideByInstance.TryGetValue(__instance, out TideControl control))
                    control.RefreshIntake();
            }
        }

        [HarmonyPatch(typeof(BreathingGeyser.Instance), nameof(BreathingGeyser.Instance.ExhaleUpdate))]
        private static class TunedTidePulse
        {
            private static bool Prefix(BreathingGeyser.Instance __instance)
            {
                return !IsTideResting(__instance);
            }

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var code = new List<CodeInstruction>(instructions);
                FieldInfo rate = AccessTools.DeclaredField(typeof(BreathingGeyser.Def), nameof(BreathingGeyser.Def.exhaleRate));
                var consume = AccessTools.DeclaredMethod(typeof(Storage), nameof(Storage.ConsumeAndGetDisease), new[]
                {
                    typeof(Tag), typeof(float), typeof(float).MakeByRefType(),
                    typeof(Klei.SimUtil.DiseaseInfo).MakeByRefType(), typeof(float).MakeByRefType()
                });
                int rateIndex = code.FindIndex(instruction => instruction.LoadsField(rate));
                int consumeIndex = code.FindIndex(instruction => instruction.Calls(consume));
                if (rateIndex < 0 || consumeIndex <= rateIndex || code[rateIndex].blocks.Count != 0 ||
                    code[consumeIndex].blocks.Count != 0 || code.FindLastIndex(i => i.LoadsField(rate)) != rateIndex ||
                    code.FindLastIndex(i => i.Calls(consume)) != consumeIndex)
                {
                    UnityEngine.Debug.LogWarning("[OniSuperGeotuner] The native tidal output hooks were not recognized.");
                    return code;
                }

                MethodInfo getRate = AccessTools.DeclaredMethod(typeof(NativeFeatureTuning), nameof(GetTidalPulseRate));
                MethodInfo debit = AccessTools.DeclaredMethod(typeof(NativeFeatureTuning), nameof(ConsumeTidalWater));
                // Keep the original argument list and append the instance on both call sites.
                // Insert the later call first so the earlier instruction offset stays stable.
                code[consumeIndex].opcode = OpCodes.Ldarg_0;
                code[consumeIndex].operand = null;
                code.Insert(consumeIndex + 1, new CodeInstruction(OpCodes.Call, debit));
                code[rateIndex].opcode = OpCodes.Ldarg_0;
                code[rateIndex].operand = null;
                code.Insert(rateIndex + 1, new CodeInstruction(OpCodes.Call, getRate));
                tidalPulseHookReady = true;
                return code;
            }
        }

        private static float GetTidalPulseRate(BreathingGeyser.Def def, BreathingGeyser.Instance tide)
        {
            return TideByInstance.TryGetValue(tide, out TideControl control)
                ? control.Owner.ProgramFlow(def.exhaleRate)
                : def.exhaleRate;
        }

        private static void ConsumeTidalWater(Storage storage, Tag product, float requested,
            out float consumed, out Klei.SimUtil.DiseaseInfo disease, out float temperature,
            BreathingGeyser.Instance tide)
        {
            storage.ConsumeAndGetDisease(product, requested, out consumed, out disease, out temperature);
            if (consumed > 0f && TideByInstance.TryGetValue(tide, out TideControl control))
                control.Accumulate(consumed);
        }

        private sealed class TideControl
        {
            // The native discharge updates once per simulation second. Hold two output packets
            // at high settings without requiring a 1,000x increase to the whole stock reservoir.
            private const float BufferSeconds = 2f;

            private static readonly Action<ElementConsumer, object> OnStorageChanged =
                AccessTools.MethodDelegate<Action<ElementConsumer, object>>(
                    AccessTools.DeclaredMethod(typeof(ElementConsumer), "OnStorageChange"));

            internal readonly SuperTuner Owner;
            internal readonly BreathingGeyser.Instance State;
            internal readonly Storage Storage;
            internal readonly ElementConsumer Consumer;

            private readonly float stockStorageCapacity;
            private readonly float stockConsumerCapacity;
            private readonly Accumulators accumulators;
            private HandleVector<int>.Handle outputAccumulator;

            internal TideControl(SuperTuner owner, BreathingGeyser.Instance state, Storage storage, ElementConsumer consumer)
            {
                Owner = owner;
                State = state;
                Storage = storage;
                Consumer = consumer;
                stockStorageCapacity = storage.capacityKg;
                stockConsumerCapacity = consumer.capacityKG;
                accumulators = Game.Instance.accumulators;
                outputAccumulator = accumulators.Add("supergeotuner_tidal_output", consumer);
            }

            internal float ActualAverage => outputAccumulator.IsValid() ? accumulators.GetAverageRate(outputAccumulator) : -1f;
            internal float RefillThreshold => Math.Min(Storage.capacityKg, Owner.ProgramFlow(State.def.exhaleRate));

            internal void Accumulate(float mass)
            {
                if (outputAccumulator.IsValid())
                    accumulators.Accumulate(outputAccumulator, mass);
            }

            internal void ReleaseAccumulator()
            {
                if (outputAccumulator.IsValid())
                    outputAccumulator = accumulators.Remove(outputAccumulator);
            }

            internal void RefreshBuffer()
            {
                float buffer = Owner.ProgramFlow(State.def.exhaleRate) * BufferSeconds;
                float storageCapacity = Math.Max(stockStorageCapacity, buffer);
                float consumerCapacity = Math.Max(stockConsumerCapacity, buffer);
                if (Storage.capacityKg == storageCapacity && Consumer.capacityKG == consumerCapacity)
                    return;
                Storage.capacityKg = storageCapacity;
                Consumer.capacityKG = consumerCapacity;
                RefreshConsumerCapacity();
            }

            internal void RestoreBuffer()
            {
                Storage.capacityKg = stockStorageCapacity;
                Consumer.capacityKG = stockConsumerCapacity;
            }

            internal void RefreshIntake()
            {
                float rate = Owner.ProgramFlow(State.def.inhaleRate);
                if (Consumer.consumptionRate != rate)
                {
                    Consumer.consumptionRate = rate;
                    Consumer.RefreshConsumptionRate();
                }
                State.SetElementConsumerState(State.IsSubmerged && !State.IsStorageFull);
            }

            internal void RefreshConsumerCapacity()
            {
                // ElementConsumer caches available storage. Recompute that flag immediately
                // after capacity changes, without broadcasting a fake storage or state event.
                OnStorageChanged(Consumer, null);
                Consumer.RefreshConsumptionRate();
            }
        }
    }
}
