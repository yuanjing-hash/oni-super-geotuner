namespace OniSuperGeotuner
{
    internal static class ActivationMaterials
    {
        internal static bool TryGet(KPrefabID target, out Tag material, out float mass)
        {
            var geyser = target == null ? null : target.GetComponent<Geyser>();
            if (geyser != null)
                return TryGet(geyser, out material, out mass);
            if (target != null && NativeFeatureTuning.TryGetProduct(target, out SimHashes product))
            {
                Resolve(product, target.PrefabID().Name, out material, out mass);
                return true;
            }
            material = default(Tag);
            mass = 0f;
            return false;
        }

        internal static bool TryGet(Geyser geyser, out Tag material, out float mass)
        {
            material = default(Tag);
            mass = 0f;
            var configuration = geyser == null ? null : geyser.configuration;
            var type = configuration?.geyserType;
            if (type == null)
                return false;

            Resolve(type.element, configuration.typeId, out material, out mass);
            return true;
        }

        private static void Resolve(SimHashes product, HashedString typeId, out Tag material, out float mass)
        {
            if (TryGetFixedRecipe(product, out var ingredient, out mass))
            {
                material = ingredient.CreateTag();
                return;
            }

            var output = ElementLoader.FindElementByHash(product);
            var solid = output != null && output.IsLiquid && output.lowTemp >= 323.15f
                ? output.lowTempTransition
                : output;
            if (CanDeliver(solid))
            {
                material = solid.tag;
                switch (product)
                {
                    case SimHashes.MoltenTungsten:
                    case SimHashes.MoltenNiobium:
                    case SimHashes.MoltenIridium:
                    case SimHashes.MoltenUranium:
                        mass = 200f;
                        break;
                    case SimHashes.MoltenGlass:
                    case SimHashes.MoltenSalt:
                    case SimHashes.MoltenSucrose:
                        mass = 600f;
                        break;
                    default:
                        mass = 400f;
                        break;
                }
                return;
            }

            if (GeoTunerConfig.geotunerGeyserSettings != null &&
                GeoTunerConfig.geotunerGeyserSettings.TryGetValue(typeId, out var native) &&
                native.material != SimHashes.Dirt.CreateTag() &&
                CanDeliver(ElementLoader.FindElementByTag(native.material)))
            {
                material = native.material;
                mass = 400f;
                return;
            }

            material = SimHashes.Ceramic.CreateTag();
            mass = 500f;
        }

        private static bool CanDeliver(Element element)
        {
            return element != null && element.IsSolid && !element.disabled && element.tag.IsValid &&
                element.id != SimHashes.Unobtanium &&
                !element.HasTag(GameTags.HideFromSpawnTool);
        }

        private static bool TryGetFixedRecipe(SimHashes product, out SimHashes material, out float mass)
        {
            switch (product)
            {
                case SimHashes.Steam:
                case SimHashes.Water:
                    material = SimHashes.BleachStone;
                    mass = 300f;
                    return true;
                case SimHashes.SaltWater:
                case SimHashes.Brine:
                case SimHashes.MurkyBrine:
                    material = SimHashes.Salt;
                    mass = 600f;
                    return true;
                case SimHashes.DirtyWater:
                case SimHashes.ContaminatedOxygen:
                    material = SimHashes.Ceramic;
                    mass = 400f;
                    return true;
                case SimHashes.Magma:
                    material = SimHashes.Ceramic;
                    mass = 500f;
                    return true;
                case SimHashes.ChlorineGas:
                    material = SimHashes.BleachStone;
                    mass = 400f;
                    return true;
                case SimHashes.CarbonDioxide:
                case SimHashes.LiquidCarbonDioxide:
                    material = SimHashes.RefinedCarbon;
                    mass = 350f;
                    return true;
                case SimHashes.Methane:
                case SimHashes.LiquidMethane:
                    material = SimHashes.Polypropylene;
                    mass = 400f;
                    return true;
                case SimHashes.Hydrogen:
                case SimHashes.LiquidHydrogen:
                    material = SimHashes.Diamond;
                    mass = 150f;
                    return true;
                case SimHashes.Oxygen:
                case SimHashes.LiquidOxygen:
                    material = SimHashes.OxyRock;
                    mass = 300f;
                    return true;
                case SimHashes.CrudeOil:
                case SimHashes.Petroleum:
                case SimHashes.SourGas:
                    material = SimHashes.RefinedCarbon;
                    mass = 500f;
                    return true;
                case SimHashes.Ethanol:
                case SimHashes.EthanolGas:
                    material = SimHashes.Polypropylene;
                    mass = 250f;
                    return true;
                case SimHashes.SuperCoolant:
                case SimHashes.SuperCoolantGas:
                    material = SimHashes.Diamond;
                    mass = 250f;
                    return true;
                case SimHashes.LiquidPhosphorus:
                    material = SimHashes.Phosphorite;
                    mass = 400f;
                    return true;
                default:
                    material = default(SimHashes);
                    mass = 0f;
                    return false;
            }
        }
    }
}
