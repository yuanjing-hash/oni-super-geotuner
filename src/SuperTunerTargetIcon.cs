using UnityEngine;

namespace OniSuperGeotuner
{
    internal static class SuperTunerTargetIcon
    {
        internal static bool TryGet(KPrefabID target, out Sprite sprite, out Color tint)
        {
            sprite = null;
            tint = Color.white;
            if (target == null)
                return false;

            var controller = target.GetComponent<KBatchedAnimController>();
            if (controller != null && controller.AnimFiles != null)
            {
                foreach (var file in controller.AnimFiles)
                {
                    sprite = GetAnimationSprite(file);
                    if (sprite != null)
                        return true;
                }
            }

            var geyser = target.GetComponent<Geyser>();
            var geyserType = geyser == null ? null : geyser.configuration?.geyserType;
            SimHashes product;
            if (geyserType != null)
                product = geyserType.element;
            else if (!NativeFeatureTuning.TryGetProduct(target, out product))
                return false;

            var element = ElementLoader.FindElementByHash(product);
            if (element == null || element.substance == null)
                return false;

            var icon = Def.GetUISprite(element, "ui", true);
            if (!IsUsable(icon.first))
                return false;

            sprite = icon.first;
            tint = icon.second;
            return true;
        }

        private static Sprite GetAnimationSprite(KAnimFile file)
        {
            if (file == null || !file.IsBuildLoaded)
                return null;

            var build = file.GetData()?.build;
            // The game's icon factory crops atlas zero. A multi-atlas target can use its product icon.
            if (build == null || build.textureCount != 1)
                return null;

            // The companion geysers have a ui clip but draw the body symbol inside it.
            return GetSymbolSprite(file, build, "ui") ?? GetSymbolSprite(file, build, "body");
        }

        private static Sprite GetSymbolSprite(KAnimFile file, KAnim.Build build, string symbolName)
        {
            var symbol = build.GetSymbol(symbolName);
            var manager = KAnimBatchManager.Instance();
            if (symbol == null || symbol.frameLookup == null || manager == null || !manager.isReady)
                return null;

            var batch = manager.GetBatchGroupData(build.batchTag);
            int frameIndex = symbol.GetFrameIdx(0);
            if (batch == null || frameIndex < 0 || frameIndex >= batch.GetBuildSymbolFrameCount() ||
                build.GetTexture(0, batch) == null)
                return null;

            var frame = batch.GetSymbolFrameInstance(frameIndex);
            if (frame.uvMax.x == frame.uvMin.x || frame.uvMax.y == frame.uvMin.y)
                return null;

            // Klei caches successful sprites by file and symbol, including across reopened lists.
            var sprite = Def.GetUISpriteFromMultiObjectAnim(file, symbolName, true, symbolName);
            return IsUsable(sprite) ? sprite : null;
        }

        private static bool IsUsable(Sprite sprite)
        {
            return sprite != null && sprite != Assets.GetSprite("unknown") && sprite != Assets.GetSprite("unknown_far");
        }
    }
}
