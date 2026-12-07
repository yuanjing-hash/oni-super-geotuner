using System.Collections.Generic;
using HarmonyLib;

using static OniSuperGeotuner.GeotunerText;

namespace OniSuperGeotuner
{
    internal static partial class NativeFeatureTuning
    {
        private const float StockOilRate = 10f / 3f;

        private static readonly Tag StockOilTag = new Tag(OilWellConfig.ID);
        private static readonly Tag TideTag = new Tag("SmallReefGeyser");
        private static readonly HashSet<KPrefabID> Features = new HashSet<KPrefabID>(SuperTuningRuntime.TargetIdentity);

        private static readonly Dictionary<Tag, SimHashes> CompanionGroundProducts = new Dictionary<Tag, SimHashes>
        {
            { new Tag("OniReservoirPetroleum"), SimHashes.Petroleum },
            { new Tag("OniReservoirMagma"), SimHashes.Magma },
            { new Tag("OniReservoirMoltenCopper"), SimHashes.MoltenCopper },
            { new Tag("OniReservoirMoltenIron"), SimHashes.MoltenIron },
            { new Tag("OniReservoirWater"), SimHashes.Water },
            { new Tag("OniReservoirPollutedWater"), SimHashes.DirtyWater },
            { new Tag("OniReservoirBrine"), SimHashes.Brine },
            { new Tag("OniReservoirHydrogen"), SimHashes.Water },
            { new Tag("OniReservoirCarbonDioxide"), SimHashes.Water },
            { new Tag("OniReservoirOxygen"), SimHashes.Water }
        };

        internal static void CollectTargets(int world, List<KPrefabID> targets)
        {
            foreach (KPrefabID target in Features)
                if (IsEligible(target) && ClusterUtil.GetMyWorldId(target.gameObject) == world)
                    targets.Add(target);
        }

        internal static bool IsEligible(KPrefabID target)
        {
            if (target == null || !Features.Contains(target))
                return false;
            int cell = Grid.PosToCell(target);
            return Grid.IsValidCell(cell) && Grid.IsVisible(cell) &&
                (target.PrefabID() != TideTag || IsTideAvailable());
        }

        internal static bool TryGetBaseFlow(KPrefabID target, out float rate)
        {
            rate = 0f;
            if (!IsEligible(target))
                return false;
            if (target.PrefabID() == TideTag)
            {
                var tide = target.gameObject.GetSMI<BreathingGeyser.Instance>();
                if (tide == null)
                    return false;
                rate = tide.def.exhaleRate;
            }
            else
            {
                var converter = GetAttachedOilCap(target)?.GetComponent<ElementConverter>();
                rate = TryGetOilOutput(converter, out var output) ? GetBaseOilRate(converter, output) : StockOilRate;
            }
            return rate > 0f && !float.IsInfinity(rate);
        }

        internal static bool TryGetProduct(KPrefabID target, out SimHashes product)
        {
            product = default;
            if (!IsEligible(target))
                return false;
            if (target.PrefabID() == TideTag)
            {
                // Use a stable commissioning recipe even if the tide holds a different liquid now.
                product = SimHashes.Water;
                return true;
            }

            var converter = GetAttachedOilCap(target)?.GetComponent<ElementConverter>();
            if (CompanionGroundProducts.TryGetValue(target.PrefabID(), out product))
                return true;
            product = TryGetOilOutput(converter, out var output) ? output.elementHash : SimHashes.CrudeOil;
            return true;
        }

        internal static void Apply(KPrefabID target, SuperTuner owner)
        {
            if (!IsEligible(target) || owner == null)
                return;
            if (target.PrefabID() == TideTag)
                ApplyTide(target, owner);
            else
                ApplyOil(target, owner);
        }

        internal static void Restore(KPrefabID target)
        {
            if (ReferenceEquals(target, null))
                return;
            RestoreOil(target, target != null && !App.IsExiting);
            RestoreTide(target, target != null && !App.IsExiting);
        }

        internal static bool IsEmitting(KPrefabID target)
        {
            if (target == null)
                return false;
            return target.PrefabID() == TideTag ? IsTideEmitting(target) : IsOilEmitting(target);
        }

        internal static string GetState(KPrefabID target)
        {
            if (target == null)
                return Text("目标已失效", "Target no longer available");
            return target.PrefabID() == TideTag ? GetTideState(target) : GetOilState(target);
        }

        internal static float GetActualAverage(KPrefabID target)
        {
            if (target == null)
                return -1f;
            return target.PrefabID() == TideTag ? GetTideAverage(target) : GetOilAverage(target);
        }

        private static bool IsOilAttachment(KPrefabID target, BuildingAttachPoint hardpoint)
        {
            if (target.PrefabID() == StockOilTag || CompanionGroundProducts.ContainsKey(target.PrefabID()))
                return true;
            // Accept other native oil attachments without a dependency when their output is on the ground.
            return hardpoint.points != null && System.Array.Exists(hardpoint.points,
                point => point.attachableType == GameTags.OilWell);
        }

        [HarmonyPatch(typeof(BuildingAttachPoint), "OnSpawn")]
        private static class DiscoverFeature
        {
            private static void Postfix(BuildingAttachPoint __instance)
            {
                var target = __instance.GetComponent<KPrefabID>();
                if (target == null)
                    return;
                if (target.PrefabID() == TideTag || IsOilAttachment(target, __instance))
                    Features.Add(target);
            }
        }

        [HarmonyPatch(typeof(BuildingAttachPoint), "OnCleanUp")]
        private static class ForgetFeature
        {
            private static void Prefix(BuildingAttachPoint __instance)
            {
                var target = __instance.GetComponent<KPrefabID>();
                if (ReferenceEquals(target, null) || !Features.Remove(target))
                    return;
                RestoreOil(target, false);
                RestoreTide(target, false);
            }
        }
    }
}
