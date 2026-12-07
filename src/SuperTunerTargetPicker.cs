using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

using static OniSuperGeotuner.GeotunerText;

namespace OniSuperGeotuner
{
    public sealed class SuperTunerTargetPicker : KScreen
    {
        private const float RowHeight = 32f;
        private const float PanelHeight = 270f;
        private const float DoubleClickSeconds = 0.4f;
        private static readonly Color32 ButtonColor = new Color32(217, 220, 226, 255);
        private static readonly Color32 SelectedColor = new Color32(177, 201, 202, 255);
        private static readonly Color32 FallbackText = new Color32(39, 43, 53, 255);
        private static SuperTunerTargetPicker template;
        private static SuperTunerTargetPicker current;

        private readonly List<KPrefabID> choices = new List<KPrefabID>();
        private readonly List<TargetRow> rows = new List<TargetRow>();
        private SuperTuner tuner;
        private bool canChoose;
        private RectTransform rowContainer;
        private GameObject nativeRowPrefab;
        private Button locate;
        private TextMeshProUGUI hint;
        private KPrefabID lastClick;
        private float lastClickTime;

        internal static void Toggle(SuperTuner station)
        {
            var details = DetailsScreen.Instance;
            if (details == null || station == null || details.target != station.gameObject || !station.CanOpenTargetPicker)
                return;

            if (current != null && current.isActiveAndEnabled && current.tuner == station)
            {
                current.Close();
                return;
            }

            if (template == null || template.transform.parent != details.transform)
            {
                var root = CreateRect(details.transform, "Super Geotuner target list template");
                root.gameObject.SetActive(false);
                template = root.gameObject.AddComponent<SuperTunerTargetPicker>();
            }

            current = details.SetSecondarySideScreen(template, Text("选择调谐目标", "Select Tuning Target")) as SuperTunerTargetPicker;
            if (current != null)
                current.Bind(station);
        }

        private void Bind(SuperTuner station)
        {
            tuner = station;
            lastClick = null;
            if (rowContainer == null)
                BuildControls();
            RefreshRows();
            // Register the scroll view with KScreen's game input handler after creating it.
            Show(true);
        }

        private void Update()
        {
            if (!HasCurrentStation())
            {
                Close();
                return;
            }

            if (canChoose != tuner.CanSelectTarget)
                RefreshRows();
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            if (ReferenceEquals(current, this))
                current = null;
            tuner = null;
            lastClick = null;
            choices.Clear();
            foreach (var row in rows)
                row.SetTarget(null);
        }

        public override void OnKeyDown(KButtonEvent e)
        {
            if (HasCurrentStation() && e.TryConsume(global::Action.Escape))
                Close();
            else
                base.OnKeyDown(e);
        }

        private bool HasCurrentStation()
        {
            var details = DetailsScreen.Instance;
            return tuner != null && tuner.CanOpenTargetPicker && details != null && details.target == tuner.gameObject;
        }

        private void Close()
        {
            var details = DetailsScreen.Instance;
            if (details != null)
                details.ClearSecondarySideScreen();
            else
                gameObject.SetActive(false);
        }

        private void ClickTarget(KPrefabID target, bool locateImmediately = false)
        {
            if (!HasCurrentStation())
                return;

            if (!tuner.TrySelectTarget(target))
            {
                RefreshRows();
                hint.text = Text("这个目标已不可用", "This target is no longer available");
                return;
            }

            if (!HasCurrentStation())
                return;

            // Touch-generated clicks can arrive without a native click count.
            float now = Time.unscaledTime;
            bool doubleClick = locateImmediately || ReferenceEquals(lastClick, target) && now - lastClickTime <= DoubleClickSeconds;
            lastClick = doubleClick ? null : target;
            lastClickTime = now;
            RefreshSelection();
            if (doubleClick)
                LocateSelected();
        }

        private void LocateSelected()
        {
            if (!HasCurrentStation())
                return;
            var target = tuner.PreviewTarget;
            if (tuner.CanLocateTarget(target) && CameraController.Instance != null)
                GameUtil.FocusCamera(target.transform.position, 2f, true, true);
        }

        private void RefreshRows()
        {
            tuner.GetTargetChoices(choices);
            canChoose = tuner.CanSelectTarget;
            lastClick = null;
            while (rows.Count < choices.Count)
                AddRow(rows.Count);

            for (int i = 0; i < rows.Count; ++i)
            {
                var row = rows[i];
                KPrefabID target = i < choices.Count ? choices[i] : null;
                if (!ReferenceEquals(row.Target, target))
                    row.SetTarget(target);
                row.Root.SetActive(target != null);
            }

            rowContainer.sizeDelta = new Vector2(0f, RowHeight * choices.Count);
            rowContainer.anchoredPosition = Vector2.zero;
            RefreshSelection();
        }

        private void RefreshSelection()
        {
            var selected = tuner.PreviewTarget;
            foreach (var row in rows)
            {
                if (row.Target == null)
                    continue;
                bool chosen = ReferenceEquals(row.Target, selected);
                row.ApplySelection(chosen);
                row.Label.text = SuperTuner.GetTargetName(row.Target);
            }

            locate.interactable = selected != null;
            hint.text = choices.Count == 0 ? Text("这颗星球没有可用的调谐目标", "No eligible targets on this asteroid")
                : canChoose ? Text("双击定位", "Double-click to locate") : Text("已绑定", "Bound");
        }

        private void BuildControls()
        {
            var frame = (RectTransform)transform;
            frame.anchorMin = new Vector2(0f, 1f);
            frame.anchorMax = Vector2.one;
            frame.pivot = new Vector2(0.5f, 1f);
            frame.anchoredPosition = Vector2.zero;
            frame.sizeDelta = new Vector2(0f, PanelHeight);
            var layout = gameObject.AddComponent<LayoutElement>();
            layout.minHeight = 176f;
            layout.preferredHeight = PanelHeight;
            ConsumeMouseScroll = true;
            nativeRowPrefab = FindNativeRowPrefab(DetailsScreen.Instance);

            var panel = CreateRect(frame, "Target controls");
            Stretch(panel, 0, 0, 0, 0);
            var close = MakeButton(panel, Text("关闭", "Close"), Close, out _);
            Place(close.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-5f, 4f), new Vector2(48f, 29f));

            locate = MakeButton(panel, Text("定位", "Locate"), LocateSelected, out _);
            Place(locate.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-58f, 4f), new Vector2(48f, 29f));

            var view = CreateRect(panel, "Target list viewport");
            Stretch(view, 5, 37, 5, 4);
            view.gameObject.AddComponent<Image>().color = Color.clear;
            view.gameObject.AddComponent<RectMask2D>();
            rowContainer = CreateRect(view, "Target rows");
            rowContainer.anchorMin = new Vector2(0f, 1f);
            rowContainer.anchorMax = Vector2.one;
            rowContainer.pivot = new Vector2(0.5f, 1f);
            rowContainer.anchoredPosition = Vector2.zero;
            rowContainer.sizeDelta = Vector2.zero;

            var scroll = view.gameObject.AddComponent<KScrollRect>();
            scroll.viewport = view;
            scroll.content = rowContainer;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.allowHorizontalScrollWheel = false;
            scroll.allowVerticalScrollWheel = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;

            hint = MakeLabel(panel);
            hint.alignment = TextAlignmentOptions.MidlineLeft;
            hint.rectTransform.anchorMin = Vector2.zero;
            hint.rectTransform.anchorMax = new Vector2(1f, 0f);
            hint.rectTransform.offsetMin = new Vector2(8f, 4f);
            hint.rectTransform.offsetMax = new Vector2(-111f, 33f);
        }

        private void AddRow(int index)
        {
            var row = TryMakeNativeRow() ?? new TargetRow();
            if (row.Root == null)
            {
                row.Button = MakeButton(rowContainer, string.Empty, () => ClickTarget(row.Target), out row.Label);
                row.Root = row.Button.gameObject;
                Stretch(row.Label.rectTransform, 8, 0, 6, 0);
            }
            row.Label.alignment = TextAlignmentOptions.MidlineLeft;
            var rect = (RectTransform)row.Root.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -index * RowHeight);
            rect.sizeDelta = new Vector2(0f, RowHeight - 2f);
            rows.Add(row);
        }

        private static GameObject FindNativeRowPrefab(DetailsScreen details)
        {
            if (details == null)
                return null;
            for (int i = 0; i < details.SideScreensCount; i++)
            {
                var existing = details.GetSideScreen(i);
                var geotuner = existing.screenPrefab as GeoTunerSideScreen ?? existing.screenInstance as GeoTunerSideScreen;
                if (geotuner != null && geotuner.rowPrefab != null)
                    return geotuner.rowPrefab;
            }
            return null;
        }

        private TargetRow TryMakeNativeRow()
        {
            if (nativeRowPrefab == null)
                return null;
            var item = Util.KInstantiateUI(nativeRowPrefab, rowContainer.gameObject, true);
            var hierarchy = item.GetComponent<HierarchyReferences>();
            var toggle = item.GetComponent<MultiToggle>();
            var label = hierarchy?.TryGetReference<LocText>("label");
            if (label == null || toggle == null)
            {
                item.SetActive(false);
                Destroy(item);
                return null;
            }

            var amount = hierarchy.TryGetReference<LocText>("amount");
            if (amount != null)
                amount.transform.parent.gameObject.SetActive(false);
            label.fontSize = Mathf.Min(label.fontSize, 14f);
            var row = new TargetRow
            {
                Root = item,
                Toggle = toggle,
                Label = label,
                Icon = hierarchy.TryGetReference<Image>("icon")
            };
            toggle.onClick = () => ClickTarget(row.Target);
            toggle.onDoubleClick = () =>
            {
                ClickTarget(row.Target, true);
                return true;
            };
            return row;
        }

        private static Button MakeButton(RectTransform parent, string text, System.Action action, out TextMeshProUGUI label)
        {
            var rect = CreateRect(parent, "Target list button");
            var fill = rect.gameObject.AddComponent<Image>();
            fill.color = ButtonColor;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = fill;
            button.onClick.AddListener(() => action());
            label = MakeLabel(rect);
            label.text = text;
            Stretch(label.rectTransform, 4, 0, 4, 0);
            return button;
        }

        private static TextMeshProUGUI MakeLabel(Transform parent)
        {
            var label = CreateRect(parent, "Label").gameObject.AddComponent<TextMeshProUGUI>();
            if (Localization.FontAsset != null)
                label.font = Localization.FontAsset;
            label.fontSize = 14f;
            label.color = FallbackText;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.richText = false;
            label.raycastTarget = false;
            return label;
        }

        private static RectTransform CreateRect(Transform parent, string name)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            return rect;
        }

        private static void Stretch(RectTransform rect, float left, float bottom, float right, float top)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
        }

        private static void Place(RectTransform rect, Vector2 anchor, Vector2 pivot, Vector2 offset, Vector2 size)
        {
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = offset;
            rect.sizeDelta = size;
        }

        private sealed class TargetRow
        {
            internal KPrefabID Target;
            internal GameObject Root;
            internal MultiToggle Toggle;
            internal Button Button;
            internal TextMeshProUGUI Label;
            internal Image Icon;

            internal void SetTarget(KPrefabID next)
            {
                Target = next;
                if (Icon == null)
                    return;
                bool hasIcon = SuperTunerTargetIcon.TryGet(next, out var sprite, out var tint);
                Icon.overrideSprite = null;
                Icon.sprite = sprite;
                Icon.color = tint;
                Icon.preserveAspect = true;
                Icon.gameObject.SetActive(hasIcon);
            }

            internal void ApplySelection(bool selected)
            {
                if (Toggle != null)
                    Toggle.ChangeState(selected ? 1 : 0);
                else
                    Button.image.color = selected ? SelectedColor : ButtonColor;
            }
        }
    }
}
