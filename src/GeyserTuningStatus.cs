using System;

namespace OniSuperGeotuner
{
    // Presents the station's paid binding as a separate entry on the target's native status panel.
    internal sealed class GeyserTuningStatus
    {
        private enum State
        {
            Waiting,
            Emitting,
            PressureBlocked,
            StationPaused
        }

        private static readonly StatusItem Status = CreateStatusItem();

        private readonly SuperTuner owner;
        private Geyser target;
        private KSelectable selectable;
        private ElementEmitter emitter;
        private Guid handle;
        private SuperTuneMode shownMode;
        private State shownState;
        private float shownFlow;
        private string label;

        internal GeyserTuningStatus(SuperTuner owner)
        {
            this.owner = owner;
        }

        internal void Update(Geyser geyser, SuperTuneMode mode, bool runnable, bool emitting)
        {
            if (geyser == null)
            {
                Clear();
                return;
            }

            if (!ReferenceEquals(target, geyser))
            {
                Clear();
                target = geyser;
                selectable = geyser.GetComponent<KSelectable>();
                emitter = geyser.GetComponent<ElementEmitter>();
            }

            if (selectable == null)
                return;

            bool validFlow = SuperTuningRuntime.TryGetProjectedFlow(geyser, mode, out float flow);
            State next = GetState(geyser, runnable, emitting, validFlow);
            bool changed = label == null || shownMode != mode || shownState != next || shownFlow != flow;
            if (changed)
            {
                shownMode = mode;
                shownState = next;
                shownFlow = flow;
                label = BuildLabel(mode, next, flow);
            }

            if (handle == Guid.Empty)
                handle = selectable.AddStatusItem(Status, this);
            else if (changed)
                handle = selectable.ReplaceStatusItem(handle, Status, this);
        }

        internal void Clear()
        {
            var previous = selectable;
            var previousHandle = handle;
            target = null;
            selectable = null;
            emitter = null;
            handle = Guid.Empty;
            label = null;
            if (previous != null && previousHandle != Guid.Empty)
                previous.RemoveStatusItem(previousHandle, false);
        }

        private State GetState(Geyser geyser, bool runnable, bool emitting, bool validFlow)
        {
            if (!runnable)
                return State.StationPaused;
            if (!validFlow)
                return State.Waiting;
            if (emitting)
                return State.Emitting;

            var instance = geyser.smi;
            if (emitter != null && emitter.IsSimActive && emitter.isEmitterBlocked && instance != null && instance.IsRunning() &&
                instance.IsInsideState(instance.sm.erupt))
                return State.PressureBlocked;

            return State.Waiting;
        }

        private static string BuildLabel(SuperTuneMode mode, State state, float flow)
        {
            string modeName = mode == SuperTuneMode.Overdrive ? "超载" : "稳流";
            string stateName;
            switch (state)
            {
                case State.Emitting: stateName = "喷发中"; break;
                case State.PressureBlocked: stateName = "超压暂停"; break;
                case State.StationPaused: stateName = "仪器停运"; break;
                default: stateName = "等待出流"; break;
            }

            if (flow <= 0f)
                return $"超级调谐 · {modeName} · {stateName}（当前模式无有效流量）";
            string rate = flow < 0.001f ? $"{flow * 1000f:0.###} 克/秒" : $"{flow:0.###} 千克/秒";
            return $"超级调谐 · {modeName} · {stateName}（预计 {rate}）";
        }

        private static StatusItem CreateStatusItem()
        {
            var item = new StatusItem("OniSuperGeotunerTarget", "超级调谐", "超级调谐",
                "", StatusItem.IconType.Info, NotificationType.Neutral, false,
                HashedString.Invalid, StatusItem.ALL_OVERLAYS, false,
                (text, data) => (data as GeyserTuningStatus)?.label ?? text);
            item.resolveTooltipCallback = (text, data) => data is GeyserTuningStatus status
                ? status.BuildTooltip()
                : text;
            return item;
        }

        private string BuildTooltip()
        {
            string station = owner == null ? "超级调谐仪" : STRINGS.UI.StripLinkFormatting(owner.GetProperName());
            return $"{label}\n绑定设施 {station}\n预计流量按出口畅通时计算。\n「效果」中的周期和产量为泉的自然数据。";
        }
    }
}
