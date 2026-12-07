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
        $_.Operand -is [Mono.Cecil.MethodReference] -and
            $_.Operand.FullName.EndsWith($name, [StringComparison]::Ordinal)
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
    $filter = $choices.Body.Instructions | Where-Object {
        $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -like '<GetTargetChoices>*' -and
        $_.Operand.ReturnType.FullName -eq 'System.Boolean'
    } | ForEach-Object { $_.Operand.Resolve() } | Select-Object -First 1
    if (!$filter -or !(Find-Call $choices '::GetItems(System.Int32)') -or
        !(Find-Call $choices 'NativeFeatureTuning::CollectTargets(System.Int32,System.Collections.Generic.List`1<KPrefabID>)') -or
        !(Find-Call $filter '::IsEligible(KPrefabID,System.Int32)') -or
        !(Find-Call $filter '::IsOwnedByAnother(OniSuperGeotuner.SuperTuner,KPrefabID)') -or
        !(Find-Call $filter '::TryGet(KPrefabID,Tag&,System.Single&)')) {
        throw 'Target enumeration bypasses the existing world, ownership or material checks.'
    }

    $resolve = $tuner.Methods | Where-Object Name -eq 'get_Target'
    if (!(Find-Call $resolve 'KPrefabIDTracker::GetInstance(System.Int32)') -or
        ($resolve.Body.Instructions | Where-Object { $_.Operand.DeclaringType.Name -like 'Ref*' })) {
        throw 'A target must resolve by its instance ID without clearing pending native save references.'
    }

    $select = $tuner.Methods | Where-Object Name -eq 'TrySelectTarget'
    $current = Find-Call $select 'OniSuperGeotuner.SuperTuner::get_PreviewTarget()'
    $comparison = $current.Next
    $change = Find-Call $select 'OniSuperGeotuner.SuperTuner::SetTarget(KPrefabID)'
    if (!$current -or !$change -or $comparison.Offset -ge $change.Offset -or
        $comparison.OpCode.Code -notin 'Bne_Un', 'Bne_Un_S' -or
        $comparison.Next.OpCode.Code -ne 'Ldc_I4_1' -or $comparison.Next.Next.OpCode.Code -ne 'Ret') {
        throw 'Reselecting the existing target must return before resetting delivery or research.'
    }

    $click = $picker.Methods | Where-Object Name -eq 'ClickTarget'
    if (!(Find-Call $click '::TrySelectTarget(KPrefabID)') -or
        !(Find-Call $click 'UnityEngine.Time::get_unscaledTime()') -or !(Find-Call $click '::LocateSelected()')) {
        throw 'Row clicks must share binding checks and support quick repeated clicks while paused.'
    }

    $locate = $picker.Methods | Where-Object Name -eq 'LocateSelected'
    $focus = Find-Call $locate 'GameUtil::FocusCamera(UnityEngine.Vector3,System.Single,System.Boolean,System.Boolean)'
    if (!$focus -or $focus.Previous.OpCode.Code -ne 'Ldc_I4_1' -or
        $focus.Previous.Previous.OpCode.Code -ne 'Ldc_I4_1' -or
        $focus.Previous.Previous.Previous.Operand -ne 2.0 -or
        !(Find-Call $locate '::CanLocateTarget(KPrefabID)')) {
        throw 'Location requires the current valid target and the stock camera return action.'
    }

    $gameUtil = $game.MainModule.GetType('GameUtil')
    $nativeFocus = $gameUtil.Methods | Where-Object { $_.Name -eq 'FocusCamera' -and $_.Parameters.Count -eq 4 }
    if (!(Find-Call $nativeFocus 'NotificationScreen_TemporaryActions::CreateCameraReturnActionButton(UnityEngine.Vector3)')) {
        throw 'The installed game focus path no longer registers a temporary return button.'
    }

    $findRow = $picker.Methods | Where-Object Name -eq 'FindNativeRowPrefab'
    $makeRow = $picker.Methods | Where-Object Name -eq 'TryMakeNativeRow'
    if (!(Find-Call $findRow 'DetailsScreen::GetSideScreen(System.Int32)') -or
        !(Find-Call $makeRow 'Util::KInstantiateUI(UnityEngine.GameObject,UnityEngine.GameObject,System.Boolean)')) {
        throw 'Target rows must prefer the original game Geotuner prefab.'
    }
    $panelHeight = ($picker.Fields | Where-Object Name -eq 'PanelHeight').Constant
    $rowHeight = ($picker.Fields | Where-Object Name -eq 'RowHeight').Constant
    if ($panelHeight -ne 270 -or $rowHeight -ne 32) {
        throw 'Unexpected target list size. Keep the compact panel and full-height touch rows.'
    }

    $icon = $mod.MainModule.GetType('OniSuperGeotuner.SuperTunerTargetIcon')
    $iconLookup = $icon.Methods | Where-Object Name -eq 'TryGet'
    $getAnimation = $icon.Methods | Where-Object Name -eq 'GetAnimationSprite'
    $getSymbol = $icon.Methods | Where-Object Name -eq 'GetSymbolSprite'
    $usable = $icon.Methods | Where-Object Name -eq 'IsUsable'
    $setTarget = ($picker.NestedTypes | Where-Object Name -eq 'TargetRow').Methods | Where-Object Name -eq 'SetTarget'
    $nativeFactory = $game.MainModule.GetType('Def').Methods |
        Where-Object Name -eq 'GetUISpriteFromMultiObjectAnim'
    if (!($nativeFactory.Body.Instructions | Where-Object { $_.Operand -ceq 'unknown' }) -or
        !($getAnimation.Body.Instructions | Where-Object { $_.Operand -ceq 'body' }) -or
        !(Find-Call $getSymbol 'KAnim/Build::GetSymbol(KAnimHashedString)') -or
        !(Find-Call $getSymbol 'Def::GetUISpriteFromMultiObjectAnim(KAnimFile,System.String,System.Boolean,System.String)') -or
        !(Find-Call $getSymbol 'SuperTunerTargetIcon::IsUsable(UnityEngine.Sprite)') -or
        !($usable.Body.Instructions | Where-Object { $_.Operand -ceq 'unknown' }) -or
        !($usable.Body.Instructions | Where-Object { $_.Operand -ceq 'unknown_far' })) {
        throw 'Use an available KAnim symbol and reject both native question-mark fallbacks.'
    }
    if (!(Find-Call $iconLookup 'ElementLoader::FindElementByHash(SimHashes)') -or
        !(Find-Call $iconLookup 'SuperTunerTargetIcon::IsUsable(UnityEngine.Sprite)') -or
        !(Find-Call $setTarget 'SuperTunerTargetIcon::TryGet(KPrefabID,UnityEngine.Sprite&,UnityEngine.Color&)') -or
        !(Find-Call $setTarget 'UnityEngine.UI.Image::set_overrideSprite(UnityEngine.Sprite)') -or
        !(Find-Call $setTarget 'UnityEngine.GameObject::SetActive(System.Boolean)')) {
        throw 'Use a real product fallback or hide the image, clearing recycled native row graphics.'
    }

    Write-Output 'PASS: native secondary target list, checked choices, idempotent binding, quick-repeat location and native return action.'
}
finally {
    $mod.Dispose()
    $game.Dispose()
}
