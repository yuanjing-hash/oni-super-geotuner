using static OniSuperGeotuner.GeotunerText;

namespace OniSuperGeotuner
{
    public abstract class SuperTunerButton : KMonoBehaviour, ISidescreenButtonControl
    {
        [MyCmpReq] protected SuperTuner Tuner = null;

        public abstract string SidescreenButtonText { get; }
        public abstract string SidescreenButtonTooltip { get; }
        public string SidescreenTitle => TuningTitle;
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
        public override string SidescreenButtonText => Text("目标 · ", "Target · ") + Tuner.TargetName;
        public override string SidescreenButtonTooltip => !Tuner.CanOpenTargetPicker
            ? Text("先解除当前绑定，再选择另一处目标。", "Release the current binding before choosing another target.")
            : Text("打开调谐目标列表。双击目标可定位。", "Open the target list. Double-click a target to locate it.");
        public override bool SidescreenButtonInteractable() => Tuner.CanOpenTargetPicker;
        public override void OnSidescreenButtonPressed() => SuperTunerTargetPicker.Toggle(Tuner);
        public override int ButtonSideScreenSortOrder() => 10;
    }

    public sealed class SuperTunerRestoreNativeButton : SuperTunerButton
    {
        public override string SidescreenButtonText => Text("恢复原版", "Restore Natural Operation");
        public override string SidescreenButtonTooltip => Text("恢复目标的原版产量和周期，保留已付费绑定。调整滑条或手动喷发、休眠可继续调谐。", "Restore the target’s natural output and schedule. The paid binding is retained. Adjust a slider or start a phase to resume tuning.");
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
        public override string SidescreenButtonText => Tuner.BindingNeedsRelease ? Text("解除失效绑定", "Release Invalid Binding") :
            Tuner.CanReleaseBinding ? Text("解除调谐绑定", "Release Binding") : Text("调谐研究", "Commission Tuning");
        public override string SidescreenButtonTooltip
        {
            get
            {
                if (Tuner.BindingNeedsRelease)
                    return FormatText(
                        "{0}\n解除旧绑定后可选择新目标并重新研究。",
                        "{0}\nRelease the old binding to choose and commission another target.", Tuner.DescribeReceipt());
                if (Tuner.Activated)
                    return FormatText(
                        "{0}\n解除后目标恢复原版运作。再次激活需要重新交付材料。",
                        "{0}\nReleasing restores natural operation. Commissioning again requires a new material delivery.", Tuner.DescribeReceipt());
                if (Tuner.RequiredMass <= 0f)
                    return Text("请先选择调谐目标。", "Select a tuning target first.");
                return FormatText(
                    "一次性消耗 {0:0.##} 千克{1}。交付进度见设施状态。\n材料齐备后，具备实地研究技能的复制人会到设备旁进行研究。点击可解除当前绑定。",
                    "One-time cost: {0:0.##} kg of {1}. See the building status for delivery progress.\nOnce supplied, a Duplicant with Field Research will commission the station. Click to release the binding.", Tuner.RequiredMass, Tuner.MaterialName);
            }
        }
        public override bool SidescreenButtonInteractable() => Tuner.CanReleaseBinding;
        public override void OnSidescreenButtonPressed() => Tuner.ReleaseBinding();
        public override int ButtonSideScreenSortOrder() => 30;
    }

    public sealed class SuperTunerForceEruptionButton : SuperTunerButton
    {
        public override string SidescreenButtonText => Text("立即喷发", "Erupt Now");
        public override string SidescreenButtonTooltip => Text("立即开始出料并重计喷发期。无限休眠时只喷发一次，然后继续休眠。", "Start output now and reset the eruption timer. During indefinite dormancy, erupt once and then go dormant again.");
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
        public override string SidescreenButtonText => Text("立即休眠", "Go Dormant");
        public override string SidescreenButtonTooltip => Text("停止出料并重计休眠期。无限休眠时可取消单次喷发。", "Stop output and reset the dormancy timer. This also cancels a one-time eruption during indefinite dormancy.");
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
