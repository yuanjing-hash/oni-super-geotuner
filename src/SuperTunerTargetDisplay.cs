using UnityEngine;

namespace OniSuperGeotuner
{
    public sealed class SuperTunerTargetDisplay : KMonoBehaviour, ISim200ms
    {
        private const float DisplayWidth = 0.96f;
        private const float DisplayHeight = 0.72f;
        private const float DisplayX = 0f;
        private const float DisplayBaseY = 2.92f;
        private static readonly string[] DisplayClips = { "ui", "inactive", "idle" };
        private static readonly KAnimHashedString TrackerAnchor = "geotracker_target";

        [MyCmpReq] private SuperTuner tuner = null;

        private KPrefabID trackedTarget;
        private KBatchedAnimController source;
        private KAnimFile[] sourceFiles;
        private KBatchedAnimController preview;
        private Vector2 boundsMin;
        private Vector2 boundsMax;

        internal void RefreshSelection()
        {
            Refresh();
        }

        public void Sim200ms(float dt)
        {
            Refresh();
        }

        protected override void OnCleanUp()
        {
            ClearPreview();
            base.OnCleanUp();
        }

        private void Refresh()
        {
            KPrefabID target = tuner.PreviewTarget;
            if (!ReferenceEquals(target, trackedTarget))
            {
                trackedTarget = target;
                source = target != null ? target.GetComponent<KBatchedAnimController>() : null;
                sourceFiles = null;
                ClearPreview();
            }

            var files = source != null ? source.AnimFiles : null;
            if (!ReferenceEquals(files, sourceFiles))
            {
                ClearPreview();
                var manager = KAnimBatchManager.Instance();
                // Retain a ready array even if it has no usable clip, but retry a build still loading.
                bool loading = files != null && files.Length > 0 && files[0] != null &&
                    (manager == null || !manager.isReady || !files[0].IsBuildLoaded);
                sourceFiles = loading ? null : files;
                if (!loading && TryFindFrame(manager, files, out string clip))
                    CreatePreview(files, clip);
            }

            if (preview != null && (preview.FlipX != source.FlipX || preview.FlipY != source.FlipY))
                PositionPreview();
        }

        private bool TryFindFrame(KAnimBatchManager manager, KAnimFile[] files, out string clip)
        {
            clip = null;
            if (files == null || files.Length == 0 || files[0] == null || !files[0].IsBuildLoaded)
                return false;

            foreach (KAnimFile file in files)
            {
                if (file == null)
                    return false;
            }

            var build = files[0].GetData()?.build;
            if (manager == null || build == null)
                return false;

            var symbolBatch = manager.GetBatchGroupData(build.batchTag);
            if (symbolBatch == null)
                return false;

            foreach (string preferred in DisplayClips)
            {
                for (int fileIndex = files.Length - 1; fileIndex >= 0; fileIndex--)
                {
                    if (TryMeasureFrame(manager, build, symbolBatch, files[fileIndex].GetData()?.GetAnim(preferred)))
                    {
                        clip = preferred;
                        return true;
                    }
                }
            }

            var data = files[0].GetData();
            if (data == null || data.animCount == 0)
                return false;

            var first = data.GetAnim(0);
            if (!TryMeasureFrame(manager, build, symbolBatch, first))
                return false;

            clip = first.name;
            return true;
        }

        private bool TryMeasureFrame(KAnimBatchManager manager, KAnim.Build build, KBatchGroupData symbolBatch,
            KAnim.Anim animation)
        {
            if (animation == null || animation.numFrames <= 0)
                return false;

            var frames = manager.GetBatchGroupData(animation.animFile.animBatchTag);
            if (frames == null || !frames.TryGetFrame(animation.firstFrameIdx, out KAnim.Anim.Frame frame))
                return false;

            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            for (int index = 0; index < frame.numElements; index++)
            {
                var element = frames.GetFrameElement(frame.firstElementIdx + index);
                if (element.multAlpha <= 0f || element.symbol == TrackerAnchor)
                    continue;

                var symbol = build.GetSymbol(element.symbol);
                if (symbol == null)
                    continue;

                int symbolFrame = symbol.GetFrameIdx(element.frame);
                if (symbolFrame < 0 || symbolFrame >= symbolBatch.GetBuildSymbolFrameCount())
                    continue;

                var picture = symbolBatch.GetSymbolFrameInstance(symbolFrame);
                var bottomLeft = picture.bboxMin;
                var topRight = picture.bboxMax;
                IncludePoint(element.transform, bottomLeft.x, bottomLeft.y, ref min, ref max);
                IncludePoint(element.transform, bottomLeft.x, topRight.y, ref min, ref max);
                IncludePoint(element.transform, topRight.x, bottomLeft.y, ref min, ref max);
                IncludePoint(element.transform, topRight.x, topRight.y, ref min, ref max);
            }

            if (!TryGetLayout(min, max, false, false, out _, out _))
                return false;

            boundsMin = min;
            boundsMax = max;
            return true;
        }

        private static void IncludePoint(Matrix2x3 matrix, float x, float y, ref Vector2 min, ref Vector2 max)
        {
            var point = matrix.MultiplyPoint(new Vector3(x, y));
            // Native KAnim geometry is stored with downward-positive Y, unlike its world placement.
            point.y = -point.y;
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }

        private static bool TryGetLayout(Vector2 min, Vector2 max, bool flipX, bool flipY,
            out float scale, out Vector2 position)
        {
            Vector2 size = max - min;
            scale = 0f;
            position = default(Vector2);
            if (!(size.x > 0f && size.y > 0f) || float.IsInfinity(size.x) || float.IsInfinity(size.y))
                return false;

            float fit = Mathf.Min(DisplayWidth / size.x, DisplayHeight / size.y);
            if (float.IsInfinity(fit))
                return false;

            scale = fit;
            float centerX = (min.x + size.x * 0.5f) * (flipX ? -1f : 1f);
            float bottom = flipY ? -max.y : min.y;
            position = new Vector2(DisplayX - scale * centerX, DisplayBaseY - scale * bottom);
            return true;
        }

        private void CreatePreview(KAnimFile[] files, string clip)
        {
            var display = new GameObject("Super Geotuner target miniature");
            display.SetActive(false);
            display.transform.SetParent(transform, false);
            preview = display.AddComponent<KBatchedAnimController>();
            preview.AnimFiles = files;
            preview.initialAnim = clip;
            preview.defaultAnim = clip;
            preview.initialMode = KAnim.PlayMode.Paused;
            preview.setScaleFromAnim = false;
            preview.sceneLayer = Grid.SceneLayer.BuildingFront;
            preview.fgLayer = Grid.SceneLayer.NoLayer;
            PositionPreview();
            display.SetActive(true);
        }

        private void PositionPreview()
        {
            bool flipX = source.FlipX;
            bool flipY = source.FlipY;
            if (!TryGetLayout(boundsMin, boundsMax, flipX, flipY, out float scale, out Vector2 position))
                return;

            preview.FlipX = flipX;
            preview.FlipY = flipY;
            preview.animScale = scale;
            var world = transform.TransformPoint(new Vector3(position.x, position.y));
            world.z = Grid.GetLayerZ(Grid.SceneLayer.BuildingFront);
            preview.transform.position = world;
        }

        private void ClearPreview()
        {
            if (preview == null)
                return;

            preview.gameObject.SetActive(false);
            Destroy(preview.gameObject);
            preview = null;
        }
    }
}
