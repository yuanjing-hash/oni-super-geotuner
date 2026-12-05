using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OniSuperGeotuner
{
    public sealed class SuperTunerTargetPicker : KScreen
    {
        private const float RowHeight = 38f;
        private const float DoubleClickSeconds = 0.4f;
        private static readonly Color32 PanelColor = new Color32(38, 42, 55, 255);
        private static readonly Color32 ButtonColor = new Color32(61, 68, 87, 255);
        private static readonly Color32 SelectedColor = new Color32(46, 105, 117, 255);
        private static SuperTunerTargetPicker template;
        private static SuperTunerTargetPicker current;

        private readonly List<Geyser> choices = new List<Geyser>();
        private readonly List<TargetRow> rows = new List<TargetRow>();
        private SuperTuner tuner;
        private bool canChoose;
        private RectTransform rowContainer;
        private Button locate;
        private TextMeshProUGUI hint;
        private Geyser lastClick;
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

            current = details.SetSecondarySideScreen(template, "选择调谐目标") as SuperTunerTargetPicker;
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
                row.Geyser = null;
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

        private void ClickTarget(Geyser geyser)
        {
            if (!HasCurrentStation())
                return;

            if (!tuner.TrySelectTarget(geyser))
            {
                RefreshRows();
                hint.text = "这个目标已不可用";
                return;
            }

            if (!HasCurrentStation())
                return;

            // Touch-generated clicks can arrive without a native click count.
            float now = Time.unscaledTime;
            bool doubleClick = ReferenceEquals(lastClick, geyser) && now - lastClickTime <= DoubleClickSeconds;
            lastClick = doubleClick ? null : geyser;
            lastClickTime = now;
            RefreshSelection();
            if (doubleClick)
                LocateSelected();
        }

        private void LocateSelected()
        {
            if (!HasCurrentStation())
                return;
            var geyser = tuner.PreviewTarget;
            if (tuner.CanLocateTarget(geyser) && CameraController.Instance != null)
                GameUtil.FocusCamera(geyser.transform.position, 2f, true, true);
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
                row.Geyser = i < choices.Count ? choices[i] : null;
                row.Button.gameObject.SetActive(row.Geyser != null);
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
                if (row.Geyser == null)
                    continue;
                bool chosen = ReferenceEquals(row.Geyser, selected);
                row.Button.image.color = chosen ? SelectedColor : ButtonColor;
                row.Label.text = SuperTuner.GetTargetName(row.Geyser) + (chosen ? " · 已选" : string.Empty);
            }

            locate.interactable = selected != null;
            hint.text = choices.Count == 0 ? "这颗星球没有可用的已分析间歇泉"
                : canChoose ? "双击目标可定位" : "已完成调谐 · 解除绑定后可更换";
        }

        private void BuildControls()
        {
            var frame = (RectTransform)transform;
            frame.anchorMin = new Vector2(0f, 1f);
            frame.anchorMax = Vector2.one;
            frame.pivot = new Vector2(0.5f, 1f);
            frame.anchoredPosition = Vector2.zero;
            frame.sizeDelta = new Vector2(0f, 354f);
            var layout = gameObject.AddComponent<LayoutElement>();
            layout.minHeight = 200f;
            layout.preferredHeight = 354f;
            ConsumeMouseScroll = true;

            var panel = CreateRect(frame, "Target controls");
            Stretch(panel, 0, 0, 0, 0);
            panel.gameObject.AddComponent<Image>().color = PanelColor;

            var close = MakeButton(panel, "关闭", Close, out _);
            Place(close.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-8f, -8f), new Vector2(62f, 32f));

            locate = MakeButton(panel, "定位已选目标", LocateSelected, out _);
            Place(locate.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(8f, -8f), new Vector2(112f, 32f));

            var view = CreateRect(panel, "Target list viewport");
            Stretch(view, 8, 32, 8, 48);
            view.gameObject.AddComponent<Image>().color = PanelColor;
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
            hint.rectTransform.anchorMin = Vector2.zero;
            hint.rectTransform.anchorMax = new Vector2(1f, 0f);
            hint.rectTransform.offsetMin = new Vector2(8f, 4f);
            hint.rectTransform.offsetMax = new Vector2(-8f, 28f);
            hint.color = new Color32(201, 210, 221, 255);
        }

        private void AddRow(int index)
        {
            var row = new TargetRow();
            row.Button = MakeButton(rowContainer, string.Empty, () => ClickTarget(row.Geyser), out row.Label);
            row.Label.alignment = TextAlignmentOptions.MidlineLeft;
            Stretch(row.Label.rectTransform, 10, 0, 8, 0);
            var rect = row.Button.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -index * RowHeight);
            rect.sizeDelta = new Vector2(0f, RowHeight - 3f);
            rows.Add(row);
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
            internal Geyser Geyser;
            internal Button Button;
            internal TextMeshProUGUI Label;
        }
    }
}
