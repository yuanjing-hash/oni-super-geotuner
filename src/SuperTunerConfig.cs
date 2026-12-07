using HarmonyLib;
using TUNING;
using UnityEngine;

namespace OniSuperGeotuner
{
    public sealed class SuperTunerConfig : IBuildingConfig
    {
        public const string ID = "OniSuperGeotuner";
        internal const float StandardWatts = 1200f;
        internal const float OverdriveWatts = 2400f;
        private const string StationAnimation = "oni_super_geotuner_kanim";
        private const string PrefabStrings = "STRINGS.BUILDINGS.PREFABS.ONISUPERGEOTUNER.";

        internal static float GetPowerRating(SuperTuneMode mode, bool commissioned)
        {
            return commissioned && mode == SuperTuneMode.Overdrive ? OverdriveWatts : StandardWatts;
        }

        public override BuildingDef CreateBuildingDef()
        {
            var definition = BuildingTemplates.CreateBuildingDef(
                ID, 4, 3, StationAnimation, 30, 120f,
                new[] { 400f, 100f }, new[] { nameof(SimHashes.Steel), nameof(SimHashes.Diamond) },
                2400f, BuildLocationRule.OnFloor, BUILDINGS.DECOR.NONE, NOISE_POLLUTION.NONE);
            definition.Floodable = true;
            definition.Entombable = true;
            definition.Overheatable = false;
            definition.RequiresPowerInput = true;
            definition.PowerInputOffset = new CellOffset(1, 0);
            definition.EnergyConsumptionWhenActive = StandardWatts;
            definition.SelfHeatKilowattsWhenActive = 4f;
            definition.ViewMode = OverlayModes.Power.ID;
            definition.AudioCategory = "Metal";
            definition.PermittedRotations = PermittedRotations.FlipH;
            definition.RequiredSkillPerkID = Db.Get().SkillPerks.AllowGeyserTuning.Id;
            return definition;
        }

        public override void ConfigureBuildingTemplate(GameObject building, Tag prefabTag)
        {
        }

        public override void DoPostConfigureComplete(GameObject building)
        {
            var storage = building.AddOrGet<Storage>();
            storage.capacityKg = 0f;
            storage.showInUI = true;
            storage.allowUIItemRemoval = true;
            storage.SetDefaultStoredItemModifiers(Storage.StandardSealedStorage);

            var delivery = building.AddOrGet<ManualDeliveryKG>();
            delivery.capacity = 0f;
            delivery.refillMass = 0f;
            delivery.MinimumMass = 0f;
            delivery.operationalRequirement = Operational.State.None;
            delivery.choreTypeIDHash = Db.Get().ChoreTypes.ResearchFetch.IdHash;
            delivery.SetStorage(storage);

            building.AddOrGet<GeoTunerWorkable>();
            building.AddOrGet<SuperTuner>();
            building.AddOrGet<SuperTunerTargetDisplay>();
            building.AddOrGet<SuperTunerTargetButton>();
            building.AddOrGet<SuperTunerRestoreNativeButton>();
            building.AddOrGet<SuperTunerActivationButton>();
            building.AddOrGet<SuperTunerControls>();
            building.AddOrGet<SuperTunerForceEruptionButton>();
            building.AddOrGet<SuperTunerForceRestButton>();
        }

        [HarmonyPatch(typeof(GeneratedBuildings), nameof(GeneratedBuildings.LoadGeneratedBuildings))]
        private static class PlanMenuPatch
        {
            private static void Prefix()
            {
                Strings.Add(PrefabStrings + "NAME", "超级调谐仪");
                Strings.Add(PrefabStrings + "DESC", "交付一次性调谐材料后，由具备实地研究技能的复制人完成实验，控制同一星球上的一座可用间歇泉、储石或潮汐泉。");
                Strings.Add(PrefabStrings + "EFFECT", "激活后可调整瞬时产量、喷发期和休眠期，也可立即喷发或休眠。调谐运行需要供电。");
                SuperTunerControls.RegisterStrings();

                const string category = "Equipment";
                if (!BUILDINGS.PLANSUBCATEGORYSORTING.TryGetValue(GeoTunerConfig.ID, out string subcategory))
                    subcategory = "research";
                BUILDINGS.PLANSUBCATEGORYSORTING[ID] = subcategory;

                var plan = BUILDINGS.PLANORDER.Find(item => item.category == new HashedString(category));
                if (plan.buildingAndSubcategoryData?.Exists(item => item.Key == ID) != true)
                    ModUtil.AddBuildingToPlanScreen(category, ID, subcategory, GeoTunerConfig.ID, ModUtil.BuildingOrdering.After);
            }
        }

        [HarmonyPatch(typeof(Database.Techs), "Load")]
        private static class ResearchPatch
        {
            private static void Postfix(Database.Techs __instance)
            {
                var tech = __instance.TryGetTechForTechItem(GeoTunerConfig.ID);
                if (tech != null && !tech.unlockedItemIDs.Contains(ID))
                    tech.AddUnlockedItemIDs(new[] { ID });
            }
        }
    }
}
