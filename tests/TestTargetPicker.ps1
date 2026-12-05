param(
    [Parameter(Mandatory = $true)][string]$GameManaged,
    [Parameter(Mandatory = $true)][string]$ModAssembly,
    [Parameter(Mandatory = $true)][string]$CecilPath
)

$ErrorActionPreference = 'Stop'
Add-Type -LiteralPath (Resolve-Path -LiteralPath $CecilPath).Path
$game = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $GameManaged 'Assembly-CSharp.dll'))
$mod = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Resolve-Path -LiteralPath $ModAssembly).Path)

function Find-Call($method, [string]$name) {
    $method.Body.Instructions | Where-Object {
        $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -like "*$name"
    } | Select-Object -First 1
}

try {
    $tuner = $mod.MainModule.GetType('OniSuperGeotuner.SuperTuner')
    $picker = $mod.MainModule.GetType('OniSuperGeotuner.SuperTunerTargetPicker')
    $toggle = $picker.Methods | Where-Object Name -eq 'Toggle'
    $close = $picker.Methods | Where-Object Name -eq 'Close'
    if ($picker.BaseType.FullName -ne 'KScreen' -or
        !(Find-Call $toggle 'DetailsScreen::SetSecondarySideScreen(KScreen,System.String)') -or
        !(Find-Call $close 'DetailsScreen::ClearSecondarySideScreen()')) {
        throw 'The target list must use the native secondary side-screen lifecycle.'
    }
    $currentStation = $picker.Methods | Where-Object Name -eq 'HasCurrentStation'
    if (!(Find-Call $currentStation 'DetailsScreen::get_target()') -or
        !(Find-Call $currentStation '::get_CanOpenTargetPicker()')) {
        throw 'The picker must close when the selected station or its binding stops allowing the list.'
    }

    $choices = $tuner.Methods | Where-Object Name -eq 'GetTargetChoices'
    if (!(Find-Call $choices '::IsEligible(Geyser,System.Int32)') -or
        !(Find-Call $choices '::IsOwnedByAnother(OniSuperGeotuner.SuperTuner,Geyser)') -or
        !(Find-Call $choices '::TryGet(Geyser,Tag&,System.Single&)')) {
        throw 'Target enumeration bypasses the existing world, ownership or material checks.'
    }

    $select = $tuner.Methods | Where-Object Name -eq 'TrySelectTarget'
    $current = Find-Call $select 'OniSuperGeotuner.SuperTuner::get_PreviewTarget()'
    $comparison = $current.Next
    $change = Find-Call $select 'OniSuperGeotuner.SuperTuner::SetTarget(Geyser)'
    if (!$current -or !$change -or $comparison.Offset -ge $change.Offset -or
        $comparison.OpCode.Code -notin 'Bne_Un', 'Bne_Un_S' -or
        $comparison.Next.OpCode.Code -ne 'Ldc_I4_1' -or $comparison.Next.Next.OpCode.Code -ne 'Ret') {
        throw 'Reselecting the existing target must return before resetting delivery or research.'
    }

    $click = $picker.Methods | Where-Object Name -eq 'ClickTarget'
    if (!(Find-Call $click '::TrySelectTarget(Geyser)') -or
        !(Find-Call $click 'UnityEngine.Time::get_unscaledTime()') -or !(Find-Call $click '::LocateSelected()')) {
        throw 'Row clicks must share binding checks and support quick repeated clicks while paused.'
    }

    $locate = $picker.Methods | Where-Object Name -eq 'LocateSelected'
    $focus = Find-Call $locate 'GameUtil::FocusCamera(UnityEngine.Vector3,System.Single,System.Boolean,System.Boolean)'
    if (!$focus -or $focus.Previous.OpCode.Code -ne 'Ldc_I4_1' -or
        $focus.Previous.Previous.OpCode.Code -ne 'Ldc_I4_1' -or
        $focus.Previous.Previous.Previous.Operand -ne 2.0 -or
        !(Find-Call $locate '::CanLocateTarget(Geyser)')) {
        throw 'Location requires the current valid target and the stock camera return action.'
    }

    $gameUtil = $game.MainModule.GetType('GameUtil')
    $nativeFocus = $gameUtil.Methods | Where-Object { $_.Name -eq 'FocusCamera' -and $_.Parameters.Count -eq 4 }
    if (!(Find-Call $nativeFocus 'NotificationScreen_TemporaryActions::CreateCameraReturnActionButton(UnityEngine.Vector3)')) {
        throw 'The installed game focus path no longer registers a temporary return button.'
    }

    Write-Output 'PASS: native secondary target list, checked choices, idempotent binding, quick-repeat location and native return action.'
}
finally {
    $mod.Dispose()
    $game.Dispose()
}
