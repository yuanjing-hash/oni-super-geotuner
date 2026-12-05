using System;
using System.Collections.Generic;
using KSerialization;
using UnityEngine;

namespace OniSuperGeotuner
{
    [SerializationConfig(MemberSerialization.OptIn)]
    public sealed class SuperTuner : KMonoBehaviour, ISim200ms
    {
        private const string DeliveryReason = "Super Geotuner activation";
        private const string ResearchCancelled = "Super Geotuner commissioning requirements changed";

        [Serialize] private Ref<Geyser> target = new Ref<Geyser>();
        [Serialize] private bool activated;
        [Serialize] private SuperTuneMode mode;
        [Serialize] private Tag paidMaterial;
        [Serialize] private float paidMass;

        [MyCmpReq] private Storage storage = null;
        [MyCmpReq] private ManualDeliveryKG delivery = null;
        [MyCmpReq] private Operational operational = null;
        [MyCmpReq] private KSelectable selectable = null;
        [MyCmpReq] private KBatchedAnimController animationController = null;
        [MyCmpReq] private GeoTunerWorkable researchWorkable = null;

        private static readonly StatusItem BuildingStatus = CreateStatusItem();

        private Geyser trackedTarget;
        private Geyser researchTarget;
        private Chore researchChore;
        private Tag material;
        private float materialMass;
        private bool ownsTarget;
        private bool deliveryOpen;
        private string currentAnimation;
        private Guid statusHandle;
        private Status status;

        private enum Status
        {
            NoTarget,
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
            Emitting,
            WaitingToEmit
        }

        private Geyser Target => target.Get();
        internal bool Activated => activated;
        internal string ModeName => mode == SuperTuneMode.Overdrive ? "超载" : "稳流";

        internal string TargetName
        {
            get
            {
                var selected = Target;
                return selected != null ? STRINGS.UI.StripLinkFormatting(selected.GetProperName()) : "未选择";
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
            delivery.Pause(true, DeliveryReason);
            Subscribe((int)GameHashes.OperationalChanged, OnOperationalChanged);
            Subscribe((int)GameHashes.OnStorageChange, OnStorageChanged);
            statusHandle = selectable.AddStatusItem(BuildingStatus, this);
            researchWorkable.SetShouldShowSkillPerkStatusItem(false);
            UpdateAnimation(false);
        }

        protected override void OnCleanUp()
        {
            CancelResearch();
            SuperTuningRuntime.Release(this);
            if (selectable != null)
                selectable.RemoveStatusItem(statusHandle, false);
            base.OnCleanUp();
        }

        public void Sim200ms(float dt)
        {
            Status previousStatus = status;
            UpdateActivation();
            if (previousStatus != status && (status == Status.ResearchQueued || status == Status.MissingTarget))
                RefreshSelectedDetails();
        }

        internal void SelectNextTarget()
        {
            if (activated)
                return;

            int world = ClusterUtil.GetMyWorldId(gameObject);
            var candidates = new List<Geyser>();
            foreach (var geyser in Components.Geysers.GetItems(world))
            {
                if (IsEligible(geyser, world) &&
                    !SuperTuningRuntime.IsOwnedByAnother(this, geyser) &&
                    ActivationMaterials.TryGet(geyser, out _, out _))
                    candidates.Add(geyser);
            }

            candidates.Sort((left, right) => Grid.PosToCell(left).CompareTo(Grid.PosToCell(right)));
            int selectedIndex = candidates.IndexOf(Target);
            int next = selectedIndex + 1;
            SetTarget(next < candidates.Count ? candidates[next] : null);
        }

        internal void ChangeMode()
        {
            mode = mode == SuperTuneMode.Overdrive ? SuperTuneMode.Steady : SuperTuneMode.Overdrive;
            UpdateActivation();
        }

        internal void ReleaseBinding()
        {
            if (activated)
                SetTarget(null);
        }

        internal string DescribeProjectedFlow()
        {
            var selected = Target;
            return selected != null && SuperTuningRuntime.TryGetProjectedFlow(selected, mode, out float rate)
                ? $"预计连续流量 {rate:0.###} 千克/秒"
                : "选择一座已分析的间歇泉可查看预计流量。";
        }

        internal string DescribeReceipt()
        {
            return paidMaterial.IsValid ? $"已一次性交付 {paidMass:0.##} 千克{GetMaterialName(paidMaterial)}。" : string.Empty;
        }

        private void SetTarget(Geyser next)
        {
            if (Target == next && !activated && target.GetId() < 0)
                return;

            CancelResearch();
            researchWorkable.WorkTimeRemaining = researchWorkable.GetWorkTime();
            SuperTuningRuntime.Release(this);
            activated = false;
            paidMaterial = Tag.Invalid;
            paidMass = 0f;
            target.Set(next);
            UpdateActivation();
            if (next == null)
                ReturnUnneededMaterials();
        }

        private static bool IsEligible(Geyser geyser, int world)
        {
            if (geyser == null || ClusterUtil.GetMyWorldId(geyser.gameObject) != world)
                return false;
            var study = geyser.GetComponent<Studyable>();
            return study != null && study.Studied;
        }

        private void UpdateActivation()
        {
            Geyser selected = Target;
            Geyser eligible = selected != null && IsEligible(selected, ClusterUtil.GetMyWorldId(gameObject))
                ? selected
                : null;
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

            bool ready = eligible != null && activated && operational.IsOperational;
            ownsTarget = SuperTuningRuntime.Refresh(this, eligible, mode, ready);
            ConfigureDelivery(ownsTarget && !activated && materialMass > 0f);
            Status pending = !activated && ownsTarget ? GetPendingStatus(eligible) : Status.NoTarget;
            UpdateResearchChore(eligible, pending == Status.ResearchQueued);
            bool researching = researchChore != null && researchWorkable.GetWorker() != null;
            bool emitting = ready && ownsTarget && SuperTuningRuntime.IsEmitting(this, eligible);
            operational.SetActive(emitting || researching);
            UpdateAnimation(emitting);

            if (selected == null)
                SetStatus(target.GetId() >= 0 ? Status.MissingTarget : Status.NoTarget);
            else if (eligible == null)
                SetStatus(Status.MissingTarget);
            else if (!SuperTuningRuntime.IsAvailable)
                SetStatus(Status.RuntimeUnavailable);
            else if (!ownsTarget)
                SetStatus(Status.Taken);
            else if (!activated)
                SetStatus(researching ? Status.Researching : pending);
            else if (!operational.IsOperational)
                SetStatus(Status.NoPower);
            else
                SetStatus(emitting ? Status.Emitting : Status.WaitingToEmit);
        }

        private Status GetPendingStatus(Geyser selected)
        {
            if (materialMass <= 0f)
                return Status.UnavailableMaterial;
            if (!HasMaterials)
                return Status.AwaitingDelivery;
            if (!HasUsableFlow(selected))
                return Status.InvalidOutput;
            return operational.IsOperational ? Status.ResearchQueued : Status.WaitingToResearch;
        }

        private void UpdateResearchChore(Geyser selected, bool canResearch)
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

            Geyser selected = researchTarget;
            researchChore = null;
            researchTarget = null;
            researchWorkable.SetShouldShowSkillPerkStatusItem(false);
            if (activated || !ReferenceEquals(selected, Target) ||
                !IsEligible(selected, ClusterUtil.GetMyWorldId(gameObject)) ||
                GetPendingStatus(selected) != Status.ResearchQueued ||
                !SuperTuningRuntime.Refresh(this, selected, mode, false))
                return;

            // Stop the fetch job before storage changes, so spending cannot order another batch.
            float receiptMass = Math.Min(DeliveredMass, materialMass);
            ConfigureDelivery(false);
            storage.ConsumeIgnoringDisease(material, receiptMass);
            paidMaterial = material;
            paidMass = receiptMass;
            activated = true;
            // The simulation tick starts emission after the native worker has finished its chore.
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
                CancelResearch();
                SuperTuningRuntime.Refresh(this, trackedTarget, mode, false);
                operational.SetActive(false);
                UpdateAnimation(false);
            }
        }

        private void OnStorageChanged(object _)
        {
            if (researchChore != null && !HasMaterials)
                CancelResearch();
        }

        private void UpdateAnimation(bool emitting)
        {
            string clip = emitting ? "broadcasting" : operational.IsOperational ? "on" : "off";
            if (currentAnimation == clip)
                return;
            currentAnimation = clip;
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

        private bool HasUsableFlow(Geyser selected)
        {
            return selected != null && SuperTuningRuntime.TryGetProjectedFlow(selected, mode, out _);
        }

        private static StatusItem CreateStatusItem()
        {
            var item = new StatusItem("OniSuperGeotuner", "超级调谐", "超级调谐",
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

        private string StatusText()
        {
            switch (status)
            {
                case Status.MissingTarget: return "超级调谐 · 目标不可用";
                case Status.Taken: return "超级调谐 · 目标已被另一台调谐仪绑定";
                case Status.RuntimeUnavailable: return "超级调谐 · 当前游戏版本的喷发控制不可用";
                case Status.UnavailableMaterial: return "超级调谐 · 此目标没有可交付的激活材料";
                case Status.InvalidOutput: return "超级调谐 · 当前模式没有可用流量";
                case Status.AwaitingDelivery: return $"超级调谐 · 等待交付 {MaterialName}（{DeliveredMass:0.##}/{materialMass:0.##} 千克）";
                case Status.WaitingToResearch: return "超级调谐 · 材料已齐，等待供电或设施启用";
                case Status.ResearchQueued: return "超级调谐 · 等待具备实地研究技能的复制人";
                case Status.Researching: return "超级调谐 · 正在编写调谐数据";
                case Status.NoPower: return "超级调谐 · 已激活，等待供电或设施启用";
                case Status.Emitting: return $"超级调谐 · {ModeName}喷发中";
                case Status.WaitingToEmit: return $"超级调谐 · {ModeName}待喷发（检查出口压力）";
                default: return "超级调谐 · 请选择已分析的间歇泉";
            }
        }
    }
}
