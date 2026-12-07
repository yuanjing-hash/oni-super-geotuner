using System;

using static OniSuperGeotuner.GeotunerText;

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
                case State.Emitting: stateName = Text("出料中", "Producing"); break;
                case State.Resting: stateName = Text("休眠中", "Dormant"); break;
                case State.InfiniteRest: stateName = Text("无限休眠", "Indefinitely Dormant"); break;
                case State.ManualHold: stateName = Text("手动休眠", "Manually Dormant"); break;
                case State.NativeWaiting: stateName = string.IsNullOrEmpty(reason) ? Text("等待出流", "Waiting for output") : reason; break;
                case State.PressureBlocked: stateName = Text("超压暂停", "Overpressurized"); break;
                case State.StationPaused: stateName = Text("仪器停运", "Station inactive"); break;
                default: stateName = Text("等待出流", "Waiting for output"); break;
            }

            if (flow <= 0f)
                return FormatText("{0} · {1}（当前无有效流量）", "{0} · {1} (no valid output)", TuningTitle, stateName);
            string rate = FlowText(flow);
            return FormatText("{0} · {1}（目标 {2}）", "{0} · {1} (target {2})", TuningTitle, stateName, rate);
        }

        private static StatusItem CreateStatusItem()
        {
            var item = new StatusItem("OniSuperGeotunerTarget", TuningTitle, TuningTitle,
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
            string station = owner == null ? Text("超级调谐仪", "Super Geotuner") : STRINGS.UI.StripLinkFormatting(owner.GetProperName());
            if (owner == null)
                return label;
            string text = FormatText(
                "{0}\n绑定设施 {1}\n计划平均 {2}",
                "{0}\nBound Station: {1}\nScheduled Average: {2}", label, station, FlowText(owner.ProgramAverage(shownFlow)));
            if (geyser == null && target != null)
            {
                float actual = NativeFeatureTuning.GetActualAverage(target);
                if (actual >= 0f)
                    text += FormatText("\n实测平均 {0}", "\nMeasured Average: {0}", FlowText(actual));
            }
            return text;
        }
    }
}
