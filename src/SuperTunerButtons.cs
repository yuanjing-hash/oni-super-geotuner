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
        public virtual bool SidescreenEnabled() => true;
        public virtual int HorizontalGroupID() => -1;
        public void SetButtonTextOverride(ButtonMenuTextOverride textOverride)
        {
        }
    }

    public sealed class SuperTunerTargetButton : SuperTunerButton
    {
        public override string SidescreenButtonText => "目标 · " + Tuner.TargetName;
        public override string SidescreenButtonTooltip => !Tuner.CanOpenTargetPicker
            ? "先解除当前绑定，再选择另一处目标。"
            : "打开调谐目标列表。双击目标可定位。";
        public override bool SidescreenButtonInteractable() => Tuner.CanOpenTargetPicker;
        public override void OnSidescreenButtonPressed() => SuperTunerTargetPicker.Toggle(Tuner);
        public override int ButtonSideScreenSortOrder() => 10;
    }

    public sealed class SuperTunerRestoreNativeButton : SuperTunerButton
    {
        public override string SidescreenButtonText => "恢复原版";
        public override string SidescreenButtonTooltip => "恢复目标的原版产量和周期，保留已付费绑定。调整滑条或手动喷发、休眠可继续调谐。";
        public override bool SidescreenButtonInteractable() => Tuner.CanControlProgram && !Tuner.ProgramNative;
        public override bool SidescreenEnabled() => Tuner.CanControlProgram;
        public override void OnSidescreenButtonPressed()
        {
            Tuner.RestoreNativeProgram();
            SuperTunerControls.RefreshProgramControls(Tuner);
        }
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
                    return $"{Tuner.DescribeReceipt()}\n解除后目标恢复原版运作。再次激活需要重新交付材料。";
                if (Tuner.RequiredMass <= 0f)
                    return "请先选择调谐目标。";
                return $"一次性消耗 {Tuner.RequiredMass:0.##} 千克{Tuner.MaterialName}。交付进度见设施状态。\n材料齐备后，具备实地研究技能的复制人会到设备旁进行研究。点击可解除当前绑定。";
            }
        }
        public override bool SidescreenButtonInteractable() => Tuner.CanReleaseBinding;
        public override void OnSidescreenButtonPressed() => Tuner.ReleaseBinding();
        public override int ButtonSideScreenSortOrder() => 30;
    }

    public sealed class SuperTunerForceEruptionButton : SuperTunerButton
    {
        public override string SidescreenButtonText => "立即喷发";
        public override string SidescreenButtonTooltip => "立即开始出料并重计喷发期。无限休眠时只喷发一次，然后继续休眠。";
        public override bool SidescreenButtonInteractable() => Tuner.CanControlProgram;
        public override bool SidescreenEnabled() => Tuner.CanControlProgram;
        public override void OnSidescreenButtonPressed()
        {
            Tuner.ForceProgramPhase(true);
            SuperTunerControls.RefreshProgramControls(Tuner);
        }
        public override int ButtonSideScreenSortOrder() => 40;
        public override int HorizontalGroupID() => 31;
    }

    public sealed class SuperTunerForceRestButton : SuperTunerButton
    {
        public override string SidescreenButtonText => "立即休眠";
        public override string SidescreenButtonTooltip => "停止出料并重计休眠期。无限休眠时可取消单次喷发。";
        public override bool SidescreenButtonInteractable() => Tuner.CanControlProgram;
        public override bool SidescreenEnabled() => Tuner.CanControlProgram;
        public override void OnSidescreenButtonPressed()
        {
            Tuner.ForceProgramPhase(false);
            SuperTunerControls.RefreshProgramControls(Tuner);
        }
        public override int ButtonSideScreenSortOrder() => 41;
        public override int HorizontalGroupID() => 31;
    }
}
