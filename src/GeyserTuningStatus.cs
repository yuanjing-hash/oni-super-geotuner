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
            Resting,
            InfiniteRest,
            ManualHold,
            NativeWaiting,
            PressureBlocked,
            StationPaused
        }

        private static readonly StatusItem Status = CreateStatusItem();

        private readonly SuperTuner owner;
        private KPrefabID target;
        private Geyser geyser;
        private KSelectable selectable;
        private ElementEmitter emitter;
        private Guid handle;
        private State shownState;
        private float shownFlow;
        private string label;
        private string shownReason;

        internal GeyserTuningStatus(SuperTuner owner)
        {
            this.owner = owner;
        }

        internal void Update(KPrefabID feature, bool runnable, bool emitting)
        {
            if (feature == null)
            {
                Clear();
                return;
            }

            if (!ReferenceEquals(target, feature))
            {
                Clear();
                target = feature;
                geyser = feature.GetComponent<Geyser>();
                selectable = feature.GetComponent<KSelectable>();
                emitter = feature.GetComponent<ElementEmitter>();
            }

            if (selectable == null)
                return;

            bool validFlow = SuperTuningRuntime.TryGetProjectedFlow(feature, owner, out float flow);
            State next = GetState(runnable, emitting, validFlow);
            string reason = next == State.NativeWaiting ? NativeFeatureTuning.GetState(feature) : null;
            bool changed = label == null || shownState != next || shownFlow != flow || shownReason != reason;
            if (changed)
            {
                shownState = next;
                shownFlow = flow;
                shownReason = reason;
                label = BuildLabel(next, flow, reason);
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
            geyser = null;
            selectable = null;
            emitter = null;
            handle = Guid.Empty;
            label = null;
            shownReason = null;
            if (previous != null && previousHandle != Guid.Empty)
                previous.RemoveStatusItem(previousHandle, false);
        }

        private State GetState(bool runnable, bool emitting, bool validFlow)
        {
            if (!runnable)
                return State.StationPaused;
            if (!owner.ProgramWantsEmission)
            {
                if (owner.ProgramInfiniteRest)
                    return State.InfiniteRest;
                return owner.ProgramManualHold ? State.ManualHold : State.Resting;
            }
            if (!validFlow)
                return State.Waiting;
            if (emitting)
                return State.Emitting;
            if (geyser == null)
                return State.NativeWaiting;

            var instance = geyser.smi;
            if (emitter != null && emitter.IsSimActive && emitter.isEmitterBlocked && instance != null && instance.IsRunning() &&
                instance.IsInsideState(instance.sm.erupt))
                return State.PressureBlocked;

            return State.Waiting;
        }

        private static string BuildLabel(State state, float flow, string reason)
        {
            string stateName;
            switch (state)
            {
                case State.Emitting: stateName = "出料中"; break;
                case State.Resting: stateName = "休眠中"; break;
                case State.InfiniteRest: stateName = "无限休眠"; break;
                case State.ManualHold: stateName = "手动休眠"; break;
                case State.NativeWaiting: stateName = string.IsNullOrEmpty(reason) ? "等待出流" : reason; break;
                case State.PressureBlocked: stateName = "超压暂停"; break;
                case State.StationPaused: stateName = "仪器停运"; break;
                default: stateName = "等待出流"; break;
            }

            if (flow <= 0f)
                return $"超级调谐 · {stateName}（当前无有效流量）";
            string rate = flow < 0.001f ? $"{flow * 1000f:0.###} 克/秒" : $"{flow:0.###} 千克/秒";
            return $"超级调谐 · {stateName}（目标 {rate}）";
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
            if (owner == null)
                return label;
            string text = $"{label}\n绑定设施 {station}\n计划平均 {owner.ProgramAverage(shownFlow):0.###} 千克/秒";
            if (geyser == null && target != null)
            {
                float actual = NativeFeatureTuning.GetActualAverage(target);
                if (actual >= 0f)
                    text += $"\n实测平均 {actual:0.###} 千克/秒";
            }
            return text;
        }
    }
}
