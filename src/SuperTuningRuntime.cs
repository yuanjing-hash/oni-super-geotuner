using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Configuration = GeyserConfigurator.GeyserInstanceConfiguration;

namespace OniSuperGeotuner
{
    internal static partial class SuperTuningRuntime
    {
        private static readonly Dictionary<SuperTuner, Claim> ClaimsByOwner = new Dictionary<SuperTuner, Claim>();
        // KPrefabID.Equals compares prefab tags. Different instances of the same geyser must
        // remain independently tunable, including during save restoration or replacement.
        internal static IEqualityComparer<KPrefabID> TargetIdentity { get; } = new TargetReferenceComparer();
        private static readonly Dictionary<KPrefabID, Claim> ClaimsByTarget =
            new Dictionary<KPrefabID, Claim>(TargetIdentity);
        private static readonly Dictionary<int, SuperTuner> SpawnBindings = new Dictionary<int, SuperTuner>();

        private static bool rateHookInstalled;
        private static bool eruptionHookInstalled;
        private static bool saveHookInstalled;
        private static bool descriptorHookInstalled;

        internal static bool IsAvailable => rateHookInstalled && eruptionHookInstalled && saveHookInstalled &&
            calendarHookInstalled && descriptorHookInstalled && SavedReference<KPrefabID>.Id?.FieldType == typeof(int);

        internal static bool IsAvailableFor(KPrefabID target)
        {
            if (target == null)
                return false;
            return target.GetComponent<Geyser>() != null ? IsAvailable :
                SavedReference<KPrefabID>.Id?.FieldType == typeof(int) && NativeFeatureTuning.IsEligible(target);
        }

        private sealed class TargetReferenceComparer : IEqualityComparer<KPrefabID>
        {
            public bool Equals(KPrefabID first, KPrefabID second) => ReferenceEquals(first, second);

            public int GetHashCode(KPrefabID target) => RuntimeHelpers.GetHashCode(target);
        }

        private static class SavedReference<T> where T : KMonoBehaviour
        {
            internal static readonly FieldInfo Id = AccessTools.DeclaredField(typeof(Ref<T>), "id");
        }

        internal static int GetSavedTargetId<T>(Ref<T> target) where T : KMonoBehaviour
        {
            // Ref.GetId updates the reference, which can discard an ID before its object is registered.
            FieldInfo id = SavedReference<T>.Id;
            return target != null && id?.FieldType == typeof(int) ? (int)id.GetValue(target) : -1;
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

        private static int GetSpawnTargetId(KPrefabID target)
        {
            // Ref<T>.Set stores this native prefab ID. Resolving it is unnecessary before spawn finishes.
            return SpawnBindings.Count == 0 ? -1 : target.InstanceID;
        }

        internal static bool Refresh(SuperTuner owner, KPrefabID target, bool runnable)
        {
            if (owner == null || !IsAvailableFor(target))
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

            Geyser geyser = claim.Geyser;
            if (geyser == null)
            {
                claim.Active = true;
                NativeFeatureTuning.Apply(target, owner);
                return true;
            }

            Geyser.StatesInstance instance = geyser.smi;
            if (instance == null || !instance.IsRunning() || !ControlledRestStates.TryGetValue(instance.sm, out _))
                return true;

            Configuration configuration = geyser.configuration;
            if (configuration == null ||
                !TryProgramRate(owner, configuration.GetEmitRate(), configuration.GetAverageEmission(), out float rate))
            {
                Deactivate(claim);
                return true;
            }

            if (!claim.Active || claim.AppliedRate != rate)
            {
                claim.Active = true;
                claim.AppliedRate = rate;
                geyser.ApplyConfigurationEmissionValues(configuration);
            }

            SetControlledPhase(instance, owner.ProgramWantsEmission);
            return true;
        }

        private static bool TryReserve(SuperTuner owner, KPrefabID target, int targetId, out Claim claim)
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

        internal static bool IsBoundTo(SuperTuner owner, KPrefabID target)
        {
            return target != null && ClaimsByTarget.TryGetValue(target, out Claim claim) &&
                ReferenceEquals(owner, claim.Owner);
        }

        internal static bool IsOwnedByAnother(SuperTuner owner, KPrefabID target)
        {
            return target != null && (SpawnBindingOwnedByAnother(owner, GetSpawnTargetId(target)) ||
                (ClaimsByTarget.TryGetValue(target, out Claim claim) &&
                 claim.Owner != null && !ReferenceEquals(claim.Owner, owner)));
        }

        internal static bool IsEmitting(SuperTuner owner, KPrefabID target)
        {
            if (!TryGetActiveClaim(target, out Claim claim) || !ReferenceEquals(claim.Owner, owner) ||
                !owner.ProgramWantsEmission)
                return false;
            if (claim.Geyser == null)
                return NativeFeatureTuning.IsEmitting(target);

            Geyser.StatesInstance instance = claim.Geyser.smi;
            ElementEmitter emitter = claim.Emitter;
            return instance != null && instance.IsInsideState(instance.sm.erupt) &&
                emitter != null && emitter.IsSimActive && !emitter.isEmitterBlocked;
        }

        internal static bool TryGetProjectedFlow(KPrefabID target, SuperTuner owner, out float kgPerSecond)
        {
            kgPerSecond = 0f;
            if (owner == null || !TryGetRateInputs(target, out float rate, out float average))
                return false;
            if (target.GetComponent<Geyser>() != null)
                return TryProgramRate(owner, rate, average, out kgPerSecond);
            kgPerSecond = owner.ProgramFlow(rate);
            return kgPerSecond > 0f && !float.IsInfinity(kgPerSecond);
        }

        private static bool TryGetRateInputs(KPrefabID target, out float rate, out float average)
        {
            rate = 0f;
            average = 0f;
            if (target == null)
                return false;

            var geyser = target.GetComponent<Geyser>();
            if (geyser != null)
            {
                Configuration configuration = geyser.configuration;
                if (configuration == null)
                    return false;
                rate = configuration.GetEmitRate();
                average = configuration.GetAverageEmission();
                return true;
            }

            if (!NativeFeatureTuning.TryGetBaseFlow(target, out rate))
                return false;
            // Reservoirs have no natural duty cycle. The legacy Steady preset grants their base rate.
            average = rate / TuningRates.SteadyFactor;
            return true;
        }

        private static bool TryProgramRate(SuperTuner owner, float rate, float average, out float tuned)
        {
            tuned = owner.ProgramFlow(rate, average);
            return tuned > 0f && !float.IsInfinity(tuned);
        }

        internal static bool TryGetActiveProgram(KPrefabID target, out SuperTuner owner)
        {
            bool active = TryGetActiveClaim(target, out Claim claim);
            owner = active ? claim.Owner : null;
            return active;
        }

        private static bool TryGetActiveClaim(KPrefabID target, out Claim claim)
        {
            claim = null;
            return ClaimsByTarget.Count != 0 && target != null && ClaimsByTarget.TryGetValue(target, out claim) &&
                claim.Active && claim.Owner != null;
        }

        private static bool TryGetActiveGeyserClaim(Geyser geyser, out Claim claim)
        {
            claim = null;
            return ClaimsByTarget.Count != 0 && geyser != null && TryGetActiveClaim(geyser.GetComponent<KPrefabID>(), out claim);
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
            KPrefabID target = claim.Target;
            if (target == null || App.IsExiting)
                return;

            Geyser geyser = claim.Geyser;
            if (geyser == null)
            {
                NativeFeatureTuning.Restore(target);
                return;
            }

            Geyser.StatesInstance instance = geyser.smi;
            if (instance == null || !instance.IsRunning() || geyser.configuration == null || GameClock.Instance == null)
                return;

            geyser.ApplyConfigurationEmissionValues(geyser.configuration);
            // Re-evaluate the ordinary phase at the unchanged calendar offset.
            geyser.AlterTime(geyser.timeShift, false);
            if (instance.IsInsideState(instance.sm.erupt) && EruptionTimers.TryGetValue(instance, out EruptionTimer timer))
                timer.Schedule(false);
        }

        private static float GetEffectiveRate(Configuration configuration, Geyser target)
        {
            float rate = configuration.GetEmitRate();
            return TryGetActiveGeyserClaim(target, out Claim claim) &&
                TryProgramRate(claim.Owner, rate, configuration.GetAverageEmission(), out float tunedRate) ? tunedRate : rate;
        }

        private sealed class Claim
        {
            internal readonly SuperTuner Owner;
            internal readonly KPrefabID Target;
            internal float AppliedRate;
            internal bool Active;
            private Geyser geyser;
            private ElementEmitter emitter;
            private bool resolvedGeyser;

            internal Claim(SuperTuner owner, KPrefabID target)
            {
                Owner = owner;
                Target = target;
            }

            internal Geyser Geyser
            {
                get
                {
                    if (!resolvedGeyser)
                    {
                        geyser = Target.GetComponent<Geyser>();
                        resolvedGeyser = true;
                    }
                    return geyser;
                }
            }

            internal ElementEmitter Emitter => emitter != null ? emitter :
                (emitter = Target.GetComponent<ElementEmitter>());
        }

        [HarmonyPatch(typeof(KPrefabID), "OnCleanUp")]
        private static class TargetCleanupPatch
        {
            private static void Prefix(KPrefabID __instance)
            {
                // Native cleanup owns its emitter and state machine. Never transition a retiring target.
                if (SpawnBindings.Count != 0)
                    SpawnBindings.Remove(GetSpawnTargetId(__instance));
                if (ClaimsByTarget.TryGetValue(__instance, out Claim claim))
                    RemoveClaim(claim);
            }
        }
    }
}
