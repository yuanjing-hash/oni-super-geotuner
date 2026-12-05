namespace OniSuperGeotuner
{
    public abstract class SuperTunerButton : KMonoBehaviour, ISidescreenButtonControl
    {
        [MyCmpReq] protected SuperTuner Tuner = null;

        public abstract string SidescreenButtonText { get; }
        public abstract string SidescreenButtonTooltip { get; }
        public string SidescreenTitle => "超级调谐";
        public abstract bool SidescreenButtonInteractable();
        public abstract void OnSidescreenButtonPressed();
        public abstract int ButtonSideScreenSortOrder();
        public bool SidescreenEnabled() => true;
        public int HorizontalGroupID() => -1;
        public void SetButtonTextOverride(ButtonMenuTextOverride textOverride)
        {
        }
    }

    public sealed class SuperTunerTargetButton : SuperTunerButton
    {
        public override string SidescreenButtonText => "目标 · " + Tuner.TargetName;
        public override string SidescreenButtonTooltip => !Tuner.CanSelectTarget
            ? "先解除当前绑定，再选择另一座间歇泉。"
            : "按地图位置依次切换同一星球上可用的已分析间歇泉。切换过最后一座可清除目标。";
        public override bool SidescreenButtonInteractable() => Tuner.CanSelectTarget;
        public override void OnSidescreenButtonPressed() => Tuner.SelectNextTarget();
        public override int ButtonSideScreenSortOrder() => 10;
    }

    public sealed class SuperTunerModeButton : SuperTunerButton
    {
        public override string SidescreenButtonText => "模式 · " + Tuner.ModeName;
        public override string SidescreenButtonTooltip =>
            "稳流以两倍长期平均产量喷发。超载以原喷发流量的 125% 喷发。\n" + Tuner.DescribeProjectedFlow();
        public override bool SidescreenButtonInteractable() => true;
        public override void OnSidescreenButtonPressed() => Tuner.ChangeMode();
        public override int ButtonSideScreenSortOrder() => 20;
    }

    public sealed class SuperTunerActivationButton : SuperTunerButton
    {
        public override string SidescreenButtonText => Tuner.BindingNeedsRelease ? "解除失效绑定" :
            Tuner.CanReleaseBinding ? "解除调谐绑定" : "调谐研究";
        public override string SidescreenButtonTooltip
        {
            get
            {
                if (Tuner.BindingNeedsRelease)
                    return $"{Tuner.DescribeReceipt()}\n解除旧绑定后可选择新目标并重新研究。";
                if (Tuner.Activated)
                    return $"{Tuner.DescribeReceipt()}\n解除绑定会停止连续喷发。再次激活需要重新交付材料。";
                if (Tuner.RequiredMass <= 0f)
                    return "请先选择间歇泉。";
                return $"一次性消耗 {Tuner.RequiredMass:0.##} 千克{Tuner.MaterialName}。交付进度见设施状态。\n材料齐备后，具备实地研究技能的复制人会到设备旁进行研究。点击可解除当前绑定。";
            }
        }
        public override bool SidescreenButtonInteractable() => Tuner.CanReleaseBinding;
        public override void OnSidescreenButtonPressed() => Tuner.ReleaseBinding();
        public override int ButtonSideScreenSortOrder() => 30;
    }
}
