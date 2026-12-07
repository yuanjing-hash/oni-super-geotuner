using System;
using System.Collections.Generic;
using KSerialization;
using UnityEngine;

using static OniSuperGeotuner.GeotunerText;

namespace OniSuperGeotuner
{
    [SerializationConfig(MemberSerialization.OptIn)]
    public sealed partial class SuperTuner : KMonoBehaviour, ISim200ms
    {
        private const string DeliveryReason = "Super Geotuner activation";
        private const string ResearchCancelled = "Super Geotuner commissioning requirements changed";

        [Serialize] private Ref<Geyser> target = new Ref<Geyser>();
        [Serialize] private Ref<KPrefabID> featureTarget = new Ref<KPrefabID>();
        [Serialize] private bool activated;
        // Retain the saved rating and flow for stations already commissioned by earlier versions.
        [Serialize] private SuperTuneMode mode;
        [Serialize] private Tag paidMaterial;
        [Serialize] private float paidMass;
        [Serialize] private BindingIssue bindingIssue;

        [MyCmpReq] private Storage storage = null;
        [MyCmpReq] private ManualDeliveryKG delivery = null;
        [MyCmpReq] private Operational operational = null;
        [MyCmpReq] private EnergyConsumer consumer = null;
        [MyCmpReq] private KSelectable selectable = null;
        [MyCmpReq] private KBatchedAnimController animationController = null;
        [MyCmpReq] private GeoTunerWorkable researchWorkable = null;
        [MyCmpReq] private SuperTunerTargetDisplay targetDisplay = null;

        private static readonly StatusItem BuildingStatus = CreateStatusItem();

        private GeyserTuningStatus targetStatus;
        private KPrefabID trackedTarget;
        private KPrefabID researchTarget;
        private Chore researchChore;
        private Tag material;
        private float materialMass;
        private bool ownsTarget;
        private bool deliveryOpen;
        private bool hasTargetReference;
        private bool legacyBinding;
        private bool simulationStarted;
        private int targetInstanceId = -1;
        private int spawnBindingId = -1;
        private Guid statusHandle;
        private Status status;

        private enum Status
        {
            NoTarget,
            RestoringTarget,
            MissingTarget,
            Taken,
            RuntimeUnavailable,
            UnavailableMaterial,
            InvalidOutput,
            AwaitingDelivery,
            WaitingToResearch,
            ResearchQueued,
            Researching,
            NoPower,
            NativeOperation,
            Resting,
            Emitting,
            WaitingToEmit
        }

        private enum BindingIssue
        {
            None,
            Missing,
            Contested
        }

        private KPrefabID Target => targetInstanceId < 0 ? null : KPrefabIDTracker.Get().GetInstance(targetInstanceId);
        internal bool Activated => activated;
        internal bool CanControlProgram => activated && PreviewTarget != null && !BindingNeedsRelease;
        internal bool CanSelectTarget => !activated && !BindingNeedsRelease;
        internal bool CanOpenTargetPicker => !BindingNeedsRelease;
        internal bool CanReleaseBinding => activated || BindingNeedsRelease || hasTargetReference;
        internal bool BindingNeedsRelease => bindingIssue != BindingIssue.None;
        internal KPrefabID PreviewTarget => !BindingNeedsRelease &&
            SuperTuningRuntime.IsBoundTo(this, trackedTarget) ? trackedTarget : null;

        internal string TargetName
        {
            get
            {
                var selected = PreviewTarget;
                if (BindingNeedsRelease)
                    return bindingIssue == BindingIssue.Contested ? Text("绑定冲突", "Binding conflict") : Text("目标已失效", "Target no longer available");
                return selected != null ? GetTargetName(selected) : Text("未选择", "None selected");
            }
        }

        internal float RequiredMass => materialMass;
        internal float DeliveredMass => material.IsValid ? storage.GetMassAvailable(material) : 0f;
        internal string MaterialName => GetMaterialName(material);
        // The fetch system cannot schedule a standalone delivery below its pickup minimum.
        private bool HasMaterials => materialMass > 0f &&
            DeliveredMass >= materialMass - PICKUPABLETUNING.MINIMUM_PICKABLE_AMOUNT;

        protected override void OnSpawn()
        {
            base.OnSpawn();
            targetStatus = new GeyserTuningStatus(this);
            if (!BindingNeedsRelease)
            {
                targetInstanceId = SuperTuningRuntime.GetSavedTargetId(featureTarget);
                legacyBinding = targetInstanceId < 0;
                if (legacyBinding)
                    targetInstanceId = SuperTuningRuntime.GetSavedTargetId(target);
                spawnBindingId = targetInstanceId;
                hasTargetReference = spawnBindingId >= 0;
                SuperTuningRuntime.RegisterSpawnBinding(this, spawnBindingId);
            }
            UpdatePowerRating(activated && hasTargetReference);
            delivery.Pause(true, DeliveryReason);
            Subscribe((int)GameHashes.OperationalChanged, OnOperationalChanged);
            Subscribe((int)GameHashes.OnStorageChange, OnStorageChanged);
            statusHandle = selectable.AddStatusItem(BuildingStatus, this);
            researchWorkable.SetShouldShowSkillPerkStatusItem(false);
            UpdateAnimation(false);
        }

        protected override void OnCleanUp()
        {
            targetStatus?.Clear();
            CancelResearch();
            DiscardSpawnBinding();
            SuperTuningRuntime.Release(this);
            if (selectable != null)
                selectable.RemoveStatusItem(statusHandle, false);
            base.OnCleanUp();
        }

        public void Sim200ms(float dt)
        {
            simulationStarted = true;
            bool hadControls = CanControlProgram;
            Status previousStatus = status;
            UpdateActivation();
            if (hadControls != CanControlProgram ||
                previousStatus != status && (status == Status.ResearchQueued || BindingNeedsRelease))
                RefreshSelectedDetails();
        }

        internal static string GetTargetName(KPrefabID feature)
        {
            return STRINGS.UI.StripLinkFormatting(feature.GetProperName());
        }

        internal void GetTargetChoices(List<KPrefabID> choices)
        {
            // Reconcile this station while paused. Other stations' saved targets are already reserved by ID.
            UpdateActivation();
            choices.Clear();
            if (!CanSelectTarget)
            {
                var selected = PreviewTarget;
                if (selected != null)
                    choices.Add(selected);
                return;
            }

            int world = ClusterUtil.GetMyWorldId(gameObject);
            foreach (var geyser in Components.Geysers.GetItems(world))
            {
                if (geyser != null)
                    choices.Add(geyser.GetComponent<KPrefabID>());
            }
            NativeFeatureTuning.CollectTargets(world, choices);
            choices.RemoveAll(candidate => !IsEligible(candidate, world) ||
                !SuperTuningRuntime.IsAvailableFor(candidate) ||
                SuperTuningRuntime.IsOwnedByAnother(this, candidate) ||
                !ActivationMaterials.TryGet(candidate, out _, out _));
            choices.Sort((left, right) => Grid.PosToCell(left).CompareTo(Grid.PosToCell(right)));
        }

        internal bool TrySelectTarget(KPrefabID next)
        {
            if (next == null)
                return false;

            UpdateActivation();
            if (ReferenceEquals(next, PreviewTarget))
                return true;

            if (!SetTarget(next))
                return false;

            RefreshSelectedDetails();
            return true;
        }

        internal bool CanLocateTarget(KPrefabID feature)
        {
            var cluster = ClusterManager.Instance;
            return cluster != null && ReferenceEquals(feature, PreviewTarget) &&
                cluster.activeWorldId == ClusterUtil.GetMyWorldId(gameObject) && IsEligible(feature, cluster.activeWorldId);
        }

        internal void ReleaseBinding()
        {
            if (CanReleaseBinding && SetTarget(null))
                RefreshSelectedDetails();
        }

        internal string DescribeProjectedFlow()
        {
            if (ProgramNative)
                return Text("按游戏原版产量和周期运行。", "Using the natural output and schedule.");
            var selected = PreviewTarget;
            return selected != null && SuperTuningRuntime.TryGetProjectedFlow(selected, this, out float rate)
                ? FormatText("喷发流量 {0} · 计划平均 {1}", "Eruption Output: {0} · Scheduled Average: {1}", FlowText(rate), FlowText(ProgramAverage(rate)))
                : Text("选择一个可用的调谐目标以查看产量。", "Choose an eligible target to see projected output.");
        }

        internal string DescribeReceipt()
        {
            return paidMaterial.IsValid ? FormatText(
                "已一次性交付 {0:0.##} 千克{1}。",
                "One-time delivery complete: {0:0.##} kg of {1}.", paidMass, GetMaterialName(paidMaterial)) : string.Empty;
        }

        private bool SetTarget(KPrefabID next)
        {
            if (next != null)
            {
                if (!CanSelectTarget || !IsEligible(next, ClusterUtil.GetMyWorldId(gameObject)) ||
                    !SuperTuningRuntime.IsAvailableFor(next) ||
                    !ActivationMaterials.TryGet(next, out _, out _) ||
                    !SuperTuningRuntime.Refresh(this, next, false))
                    return false;
            }
            else
            {
                if (!CanReleaseBinding)
                    return false;
                SuperTuningRuntime.Release(this);
            }

            CancelResearch();
            researchWorkable.WorkTimeRemaining = researchWorkable.GetWorkTime();
            activated = false;
            paidMaterial = Tag.Invalid;
            paidMass = 0f;
            bindingIssue = BindingIssue.None;
            featureTarget.Set(next);
            target.Set(next == null ? null : next.GetComponent<Geyser>());
            targetInstanceId = next == null ? -1 : next.InstanceID;
            legacyBinding = false;
            ResetProgram();
            DiscardSpawnBinding();
            hasTargetReference = next != null;
            UpdateActivation();
            if (targetDisplay != null)
                targetDisplay.RefreshSelection();
            if (next == null)
                ReturnUnneededMaterials();
            return true;
        }

        private static bool IsEligible(KPrefabID feature, int world)
        {
            if (feature == null || feature.pendingDestruction || ClusterUtil.GetMyWorldId(feature.gameObject) != world)
                return false;
            if (feature.GetComponent<Geyser>() == null)
                return NativeFeatureTuning.IsEligible(feature);
            var study = feature.GetComponent<Studyable>();
            return study != null && study.Studied;
        }

        private void UpdateActivation()
        {
            // Ref.Get clears a missing ID. The tracker allows already-paid bindings to resolve after spawn.
            bool hadBinding = CanReleaseBinding;
            KPrefabID selected = BindingNeedsRelease ? null : Target;
            KPrefabID eligible = IsEligible(selected, ClusterUtil.GetMyWorldId(gameObject))
                ? selected
                : null;
            if (eligible == null && hadBinding && !BindingNeedsRelease &&
                (selected != null || simulationStarted || spawnBindingId < 0))
                bindingIssue = BindingIssue.Missing;
            if (eligible != null && legacyBinding)
            {
                featureTarget.Set(eligible);
                legacyBinding = false;
            }

            if (!ReferenceEquals(trackedTarget, eligible))
            {
                CancelResearch();
                trackedTarget = eligible;
                ConfigureDelivery(false);
                material = Tag.Invalid;
                materialMass = 0f;
                if (eligible != null && ActivationMaterials.TryGet(eligible, out Tag item, out float mass))
                {
                    material = item;
                    materialMass = mass;
                }
                ReturnUnneededMaterials();
            }

            bool runtimeAvailable = eligible != null && SuperTuningRuntime.IsAvailableFor(eligible);
            bool ready = runtimeAvailable && activated && !ProgramNative && operational.IsOperational &&
                !SuperTuningRuntime.IsOwnedByAnother(this, eligible);
            AdvanceProgram(ready);
            ownsTarget = SuperTuningRuntime.Refresh(this, eligible, ready);
            if (!ownsTarget && SuperTuningRuntime.IsOwnedByAnother(this, eligible))
                bindingIssue = BindingIssue.Contested;
            if (eligible != null || BindingNeedsRelease || !hadBinding)
                DiscardSpawnBinding();
            ConfigureDelivery(ownsTarget && !activated && materialMass > 0f);
            Status pending = !activated && ownsTarget ? GetPendingStatus(eligible) : Status.NoTarget;
            UpdateResearchChore(eligible, pending == Status.ResearchQueued);
            bool researching = researchChore != null && researchWorkable.GetWorker() != null;
            bool emitting = ready && ownsTarget && SuperTuningRuntime.IsEmitting(this, eligible);
            bool commissioned = activated && ownsTarget && !BindingNeedsRelease;
            UpdatePowerRating(commissioned);
            operational.SetActive(emitting || researching);
            UpdateAnimation(emitting);
            targetStatus.Update(commissioned && !ProgramNative ? eligible : null, ready, emitting);

            if (bindingIssue == BindingIssue.Contested)
                SetStatus(Status.Taken);
            else if (bindingIssue == BindingIssue.Missing)
                SetStatus(Status.MissingTarget);
            else if (eligible == null)
                SetStatus(spawnBindingId >= 0 ? Status.RestoringTarget : Status.NoTarget);
            else if (!runtimeAvailable)
                SetStatus(Status.RuntimeUnavailable);
            else if (!ownsTarget)
                SetStatus(Status.Taken);
            else if (!activated)
                SetStatus(researching ? Status.Researching : pending);
            else if (ProgramNative)
                SetStatus(Status.NativeOperation);
            else if (!operational.IsOperational)
                SetStatus(Status.NoPower);
            else if (!ProgramWantsEmission)
                SetStatus(Status.Resting);
            else
                SetStatus(emitting ? Status.Emitting : Status.WaitingToEmit);
        }

        private void UpdatePowerRating(bool commissioned)
        {
            float rating = SuperTunerConfig.GetPowerRating(mode, commissioned);
            if (consumer.BaseWattageRating != rating)
                consumer.BaseWattageRating = rating;
        }

        private void DiscardSpawnBinding()
        {
            if (spawnBindingId < 0)
                return;
            SuperTuningRuntime.DiscardSpawnBinding(this, spawnBindingId);
            spawnBindingId = -1;
        }

        private Status GetPendingStatus(KPrefabID selected)
        {
            if (materialMass <= 0f)
                return Status.UnavailableMaterial;
            if (!HasMaterials)
                return Status.AwaitingDelivery;
            if (!HasUsableFlow(selected))
                return Status.InvalidOutput;
            return operational.IsOperational ? Status.ResearchQueued : Status.WaitingToResearch;
        }

        private void UpdateResearchChore(KPrefabID selected, bool canResearch)
        {
            if (researchChore != null && (!canResearch || !ReferenceEquals(researchTarget, selected) ||
                researchChore.isComplete || !researchChore.IsValid()))
                CancelResearch();

            if (!canResearch || researchChore != null)
                return;

            researchTarget = selected;
            researchChore = new WorkChore<GeoTunerWorkable>(
                Db.Get().ChoreTypes.Research, researchWorkable, on_complete: CompleteCommissioning);
            researchWorkable.SetShouldShowSkillPerkStatusItem(true);
        }

        private void CancelResearch()
        {
            Chore cancelled = researchChore;
            researchChore = null;
            researchTarget = null;
            if (cancelled == null)
                return;

            // Invalidate ownership before cancelling the native worker or its queued task.
            cancelled.onComplete -= CompleteCommissioning;
            if (!cancelled.isComplete)
                cancelled.Cancel(ResearchCancelled);
            if (researchWorkable != null)
                researchWorkable.SetShouldShowSkillPerkStatusItem(false);
        }

        private void CompleteCommissioning(Chore completed)
        {
            if (!ReferenceEquals(completed, researchChore) || !completed.isComplete)
                return;

            KPrefabID selected = researchTarget;
            researchChore = null;
            researchTarget = null;
            researchWorkable.SetShouldShowSkillPerkStatusItem(false);
            if (activated || BindingNeedsRelease || !IsEligible(selected, ClusterUtil.GetMyWorldId(gameObject)) ||
                !ReferenceEquals(selected, Target) ||
                GetPendingStatus(selected) != Status.ResearchQueued ||
                !SuperTuningRuntime.IsAvailableFor(selected) || !SuperTuningRuntime.IsBoundTo(this, selected))
                return;

            // Stop the fetch job before storage changes, so spending cannot order another batch.
            float receiptMass = Math.Min(DeliveredMass, materialMass);
            ConfigureDelivery(false);
            storage.ConsumeIgnoringDisease(material, receiptMass);
            paidMaterial = material;
            paidMass = receiptMass;
            ResetProgram();
            activated = true;
            // The simulation tick starts emission after the native worker has finished its chore.
            targetStatus.Update(selected, operational.IsOperational, false);
            RefreshSelectedDetails();
        }

        private void ConfigureDelivery(bool enabled)
        {
            if (deliveryOpen == enabled)
                return;
            deliveryOpen = enabled;
            delivery.Pause(true, DeliveryReason);
            delivery.AbortDelivery(DeliveryReason);
            delivery.RequestedItemTag = enabled ? material : Tag.Invalid;
            delivery.capacity = enabled ? materialMass : 0f;
            delivery.refillMass = delivery.capacity;
            storage.capacityKg = delivery.capacity;
            storage.storageFilters = enabled ? new List<Tag> { material } : null;
            if (enabled)
            {
                delivery.Pause(false, DeliveryReason);
                delivery.UpdateDeliveryState();
            }
        }

        private void ReturnUnneededMaterials()
        {
            // Iterate a snapshot because Storage.Drop removes the item from the list.
            foreach (GameObject item in storage.items.ToArray())
            {
                if (item != null && (!material.IsValid || item.GetComponent<KPrefabID>()?.HasTag(material) != true))
                    storage.Drop(item, true);
            }
        }

        private void OnOperationalChanged(object _)
        {
            if (!operational.IsOperational)
            {
                AdvanceProgram(false);
                CancelResearch();
                SuperTuningRuntime.Suspend(this);
                operational.SetActive(false);
                UpdateAnimation(false);
                targetStatus.Update(activated && !ProgramNative ? PreviewTarget : null, false, false);
            }
        }

        private void OnStorageChanged(object _)
        {
            if (researchChore != null && !HasMaterials)
                CancelResearch();
        }

        private void UpdateAnimation(bool emitting)
        {
            if (researchWorkable.GetWorker() != null ||
                (animationController.currentAnim == (HashedString)"working_pst" &&
                 animationController.PlayMode == KAnim.PlayMode.Once && !animationController.IsStopped()))
                return;

            string clip = emitting ? "broadcasting" : operational.IsOperational ? "on" : "off";
            if (animationController.currentAnim != (HashedString)clip)
                animationController.Play(clip, KAnim.PlayMode.Loop);
        }

        private void RefreshSelectedDetails()
        {
            var details = DetailsScreen.Instance;
            if (details != null && details.target == gameObject)
                details.Refresh(gameObject);
        }

        private static string GetMaterialName(Tag tag)
        {
            return tag.IsValid ? STRINGS.UI.StripLinkFormatting(TagManager.GetProperName(tag)) : string.Empty;
        }

        private bool HasUsableFlow(KPrefabID selected)
        {
            return selected != null && SuperTuningRuntime.TryGetProjectedFlow(selected, this, out _);
        }

        private static StatusItem CreateStatusItem()
        {
            var item = new StatusItem("OniSuperGeotuner", TuningTitle, TuningTitle,
                "", StatusItem.IconType.Info, NotificationType.Neutral, false,
                HashedString.Invalid, StatusItem.ALL_OVERLAYS, false,
                (text, data) => data is SuperTuner tuner ? tuner.StatusText() : text);
            item.resolveTooltipCallback = (text, data) => data is SuperTuner tuner
                ? $"{tuner.StatusText()}\n{tuner.DescribeProjectedFlow()}\n{tuner.DescribeReceipt()}"
                : text;
            return item;
        }

        private void SetStatus(Status next)
        {
            if (status == next)
                return;
            status = next;
            statusHandle = selectable.ReplaceStatusItem(statusHandle, BuildingStatus, this);
        }

        private string StatusText() => TuningTitle + " · " + DescribeStatus();

        private string DescribeStatus()
        {
            switch (status)
            {
                case Status.MissingTarget: return Text("原目标已失效，请解除旧绑定后重新选择", "Release the invalid binding and select another target");
                case Status.RestoringTarget: return Text("正在恢复已保存的目标", "Restoring saved target");
                case Status.Taken: return Text("目标已被另一台调谐仪绑定，请解除冲突绑定后重新选择", "Target is bound to another Super Geotuner. Release the conflicting binding and select again");
                case Status.RuntimeUnavailable: return Text("当前游戏版本的喷发控制不可用", "Eruption control is unavailable in this game version");
                case Status.UnavailableMaterial: return Text("此目标没有可交付的激活材料", "No deliverable commissioning material for this target");
                case Status.InvalidOutput: return Text("当前模式没有可用流量", "No valid output for the current program");
                case Status.AwaitingDelivery: return FormatText(
                    "等待交付 {0}（{1:0.##}/{2:0.##} 千克）",
                    "Waiting for {0} ({1:0.##}/{2:0.##} kg)", MaterialName, DeliveredMass, materialMass);
                case Status.WaitingToResearch: return Text("材料已齐，等待供电或设施启用", "Supplied. Waiting for power or for the station to be enabled");
                case Status.ResearchQueued: return Text("等待具备实地研究技能的复制人", "Waiting for a Duplicant with Field Research");
                case Status.Researching: return Text("正在编写调谐数据", "Commissioning in progress");
                case Status.NoPower: return Text("已激活，等待供电或设施启用", "Commissioned. Waiting for power or for the station to be enabled");
                case Status.NativeOperation: return Text("原版运行", "Natural operation");
                case Status.Emitting: return Text("出料中", "Producing");
                case Status.Resting: return ProgramInfiniteRest ? Text("无限休眠", "Indefinitely dormant") :
                    ProgramManualHold ? Text("手动休眠", "Manually dormant") : Text("休眠中", "Dormant");
                case Status.WaitingToEmit: return Text("等待目标出料", "Waiting for target output");
                default: return Text("请选择调谐目标", "Select a tuning target");
            }
        }
    }
}
