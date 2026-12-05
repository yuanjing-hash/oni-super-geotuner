using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Configuration = GeyserConfigurator.GeyserInstanceConfiguration;

namespace OniSuperGeotuner
{
    internal static partial class SuperTuningRuntime
    {
        private static readonly Dictionary<SuperTuner, Claim> ClaimsByOwner = new Dictionary<SuperTuner, Claim>();
        private static readonly Dictionary<Geyser, Claim> ClaimsByTarget = new Dictionary<Geyser, Claim>();
        private static readonly Dictionary<int, SuperTuner> SpawnBindings = new Dictionary<int, SuperTuner>();
        private static readonly FieldInfo SavedReferenceId = AccessTools.DeclaredField(typeof(Ref<Geyser>), "id");

        private static bool rateHookInstalled;
        private static bool eruptionHookInstalled;
        private static bool saveHookInstalled;

        internal static bool IsAvailable => rateHookInstalled && eruptionHookInstalled && saveHookInstalled &&
            SavedReferenceId?.FieldType == typeof(int);

        internal static int GetSavedTargetId(Ref<Geyser> target)
        {
            // Ref.GetId updates the reference, which can discard an ID before its object is registered.
            return target != null && SavedReferenceId?.FieldType == typeof(int)
                ? (int)SavedReferenceId.GetValue(target)
                : -1;
        }

        internal static void RegisterSpawnBinding(SuperTuner owner, int targetId)
        {
            if (targetId >= 0 && !SpawnBindingOwnedByAnother(owner, targetId))
                SpawnBindings[targetId] = owner;
        }

        internal static void DiscardSpawnBinding(SuperTuner owner, int targetId)
        {
            if (SpawnBindings.TryGetValue(targetId, out SuperTuner reserved) && ReferenceEquals(reserved, owner))
                SpawnBindings.Remove(targetId);
        }

        private static bool SpawnBindingOwnedByAnother(SuperTuner owner, int targetId)
        {
            if (!SpawnBindings.TryGetValue(targetId, out SuperTuner reserved))
                return false;
            if (reserved != null)
                return !ReferenceEquals(reserved, owner);

            SpawnBindings.Remove(targetId);
            return false;
        }

        private static int GetSpawnTargetId(Geyser target)
        {
            // Ref<Geyser>.Set stores this native prefab ID. No object lookup is needed before spawn finishes.
            return SpawnBindings.Count == 0 ? -1 : target.GetComponent<KPrefabID>()?.InstanceID ?? -1;
        }

        internal static bool Refresh(SuperTuner owner, Geyser target, SuperTuneMode mode, bool runnable)
        {
            if (owner == null || target == null || !IsAvailable)
            {
                Release(owner);
                return false;
            }

            if (!TryReserve(owner, target, GetSpawnTargetId(target), out Claim claim))
                return false;

            if (!runnable)
            {
                Deactivate(claim);
                return true;
            }

            Geyser.StatesInstance instance = target.smi;
            if (instance == null || !instance.IsRunning())
                return true;

            if (!claim.Active || claim.Mode != mode)
            {
                if (!TryGetProjectedFlow(target, mode, out float _))
                {
                    Deactivate(claim);
                    return true;
                }

                claim.Mode = mode;
                claim.Active = true;
                claim.Emitter = target.GetComponent<ElementEmitter>();
                target.ApplyConfigurationEmissionValues(target.configuration);
            }

            if (EruptionTimers.TryGetValue(instance, out EruptionTimer timer))
                timer.Cancel();
            if (!instance.IsInsideState(instance.sm.erupt))
                instance.GoTo(instance.sm.erupt);

            return true;
        }

        private static bool TryReserve(SuperTuner owner, Geyser target, int targetId, out Claim claim)
        {
            ClaimsByOwner.TryGetValue(owner, out Claim previous);
            if (previous != null && ReferenceEquals(previous.Target, target))
            {
                claim = previous;
                return true;
            }

            if (SpawnBindingOwnedByAnother(owner, targetId) ||
                (ClaimsByTarget.TryGetValue(target, out Claim occupied) && occupied.Owner != null))
            {
                claim = null;
                return false;
            }

            // Validate the new destination before touching the owner's prior reservation.
            if (occupied != null)
                RemoveClaim(occupied);
            if (previous != null)
                RemoveClaim(previous);

            claim = new Claim(owner, target);
            ClaimsByOwner.Add(owner, claim);
            ClaimsByTarget.Add(target, claim);

            if (occupied != null)
                Deactivate(occupied);
            if (previous != null)
                Deactivate(previous);

            return true;
        }

        internal static void Release(SuperTuner owner)
        {
            if (ReferenceEquals(owner, null) || !ClaimsByOwner.TryGetValue(owner, out Claim claim))
                return;

            RemoveClaim(claim);
            Deactivate(claim);
        }

        internal static void Suspend(SuperTuner owner)
        {
            if (owner != null && ClaimsByOwner.TryGetValue(owner, out Claim claim))
                Deactivate(claim);
        }

        internal static bool IsBoundTo(SuperTuner owner, Geyser target)
        {
            return target != null && ClaimsByTarget.TryGetValue(target, out Claim claim) &&
                ReferenceEquals(owner, claim.Owner);
        }

        internal static bool IsOwnedByAnother(SuperTuner owner, Geyser target)
        {
            return target != null && (SpawnBindingOwnedByAnother(owner, GetSpawnTargetId(target)) ||
                (ClaimsByTarget.TryGetValue(target, out Claim claim) &&
                 claim.Owner != null && !ReferenceEquals(claim.Owner, owner)));
        }

        internal static bool IsEmitting(SuperTuner owner, Geyser target)
        {
            if (!TryGetActiveClaim(target, out Claim claim) || !ReferenceEquals(claim.Owner, owner))
                return false;

            Geyser.StatesInstance instance = target.smi;
            return instance != null && instance.IsInsideState(instance.sm.erupt) &&
                claim.Emitter != null && claim.Emitter.IsSimActive && !claim.Emitter.isEmitterBlocked;
        }

        internal static bool TryGetProjectedFlow(Geyser target, SuperTuneMode mode, out float kgPerSecond)
        {
            Configuration configuration = target == null ? null : target.configuration;
            if (configuration == null)
            {
                kgPerSecond = 0f;
                return false;
            }

            return TuningRates.TryGetFlow(mode, configuration.GetEmitRate(), configuration.GetAverageEmission(), out kgPerSecond);
        }

        private static bool TryGetActiveClaim(Geyser target, out Claim claim)
        {
            claim = null;
            return target != null && ClaimsByTarget.TryGetValue(target, out claim) && claim.Active && claim.Owner != null;
        }

        private static void RemoveClaim(Claim claim)
        {
            ClaimsByOwner.Remove(claim.Owner);
            ClaimsByTarget.Remove(claim.Target);
        }

        private static void Deactivate(Claim claim)
        {
            if (!claim.Active)
                return;

            claim.Active = false;
            Geyser target = claim.Target;
            if (target == null || App.IsExiting)
                return;

            Geyser.StatesInstance instance = target.smi;
            if (instance == null || !instance.IsRunning() || target.configuration == null || GameClock.Instance == null)
                return;

            target.ApplyConfigurationEmissionValues(target.configuration);
            // Re-evaluate the ordinary phase at the unchanged calendar offset.
            target.AlterTime(target.timeShift, false);
            if (instance.IsInsideState(instance.sm.erupt) && EruptionTimers.TryGetValue(instance, out EruptionTimer timer))
                timer.Schedule(false);
        }

        private static float GetEffectiveRate(Configuration configuration, Geyser target)
        {
            float rate = configuration.GetEmitRate();
            if (!TryGetActiveClaim(target, out Claim claim))
                return rate;

            return TuningRates.TryGetFlow(claim.Mode, rate, configuration.GetAverageEmission(), out float tunedRate)
                ? tunedRate
                : rate;
        }

        private sealed class Claim
        {
            internal readonly SuperTuner Owner;
            internal readonly Geyser Target;
            internal ElementEmitter Emitter;
            internal SuperTuneMode Mode;
            internal bool Active;

            internal Claim(SuperTuner owner, Geyser target)
            {
                Owner = owner;
                Target = target;
            }
        }

        [HarmonyPatch(typeof(Geyser), "OnCleanUp")]
        private static class GeyserCleanupPatch
        {
            private static void Prefix(Geyser __instance)
            {
                // Native cleanup stops the state machine and its emitter. Do not start a state on a retiring target.
                if (SpawnBindings.Count != 0)
                    SpawnBindings.Remove(GetSpawnTargetId(__instance));
                if (ClaimsByTarget.TryGetValue(__instance, out Claim claim))
                    RemoveClaim(claim);
            }
        }
    }
}
