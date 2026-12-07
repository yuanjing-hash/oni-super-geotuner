param(
    [Parameter(Mandatory = $true)][string]$GameManaged,
    [Parameter(Mandatory = $true)][string]$ModAssembly,
    [Parameter(Mandatory = $true)][string]$CecilPath
)

$ErrorActionPreference = 'Stop'
Add-Type -LiteralPath (Resolve-Path -LiteralPath $CecilPath).Path
$modPath = (Resolve-Path -LiteralPath $ModAssembly).Path
$gamePath = Join-Path $GameManaged 'Assembly-CSharp.dll'

function Find-Reference($type, [string]$name, [string]$reference, [int]$after = -1) {
    $method = $type.Methods | Where-Object Name -eq $name
    $instruction = $method.Body.Instructions | Where-Object {
        $_.Operand -is [Mono.Cecil.MemberReference] -and $_.Offset -gt $after -and $_.Operand.FullName.EndsWith($reference, [StringComparison]::Ordinal)
    } | Select-Object -First 1
    if (!$instruction) { throw "Missing $reference in $($type.FullName).$name" }
    return $instruction
}

$gameDefinition = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($gamePath)
$modDefinition = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($modPath)
try {
    $native = $modDefinition.MainModule.GetType('OniSuperGeotuner.NativeFeatureTuning')
    $oilOutput = $native.NestedTypes | Where-Object Name -eq 'TunedGroundLiquid'
    [void](Find-Reference $oilOutput 'Postfix' 'SuperTuner::ProgramFlow(System.Single)')
    [void](Find-Reference $native 'GetOilAverage' 'ElementConverter/OutputElement::accumulator')
    [void](Find-Reference $native 'RestoreOil' 'NativeFeatureTuning::WakeOil(OniSuperGeotuner.NativeFeatureTuning/OilControl)')
    [void](Find-Reference $native 'IsGroundLiquid' 'ElementConverter/OutputElement::storeOutput')
    $converter = $gameDefinition.MainModule.GetType('ElementConverter')
    $rateRead = Find-Reference $converter 'ConvertMass' 'ElementConverter::GetMassGenerationRateWithModifiers(ElementConverter/OutputElement)'
    $outputAccumulated = Find-Reference $converter 'ConvertMass' 'Accumulators::Accumulate(HandleVector`1/Handle<System.Int32>,System.Single)' $rateRead.Offset
    if ($rateRead.Offset -ge $outputAccumulated.Offset) {
        throw 'Expected oil rate read before native output accumulation.'
    }

    $stockOil = $gameDefinition.MainModule.GetType('OilWellCapConfig')
    $stockRate = $stockOil.Methods | Where-Object Name -eq 'ConfigureBuildingTemplate'
    if (!($stockRate.Body.Instructions | Where-Object { $_.Operand -is [single] -and
                    [Math]::Abs($_.Operand - 10.0 / 3.0) -lt 0.00001 })) {
        throw 'The unbuilt reservoir quote no longer matches the original cap recipe.'
    }
    $dlcOwnership = Find-Reference $native 'IsTideAvailable' 'DlcManager::IsContentSubscribed(System.String)'
    $dlcActive = Find-Reference $native 'IsTideAvailable' 'Game::IsDlcActiveForCurrentSave(System.String)'
    $tidePrefab = Find-Reference $native 'IsTideAvailable' 'Assets::GetPrefab(Tag)'
    if ($dlcOwnership.Offset -ge $dlcActive.Offset -or $dlcActive.Offset -ge $tidePrefab.Offset) {
        throw 'Gate entitlement and save content before looking up the tidal prefab.'
    }
    $tideBinding = $native.NestedTypes | Where-Object Name -eq 'TideControl'
    [void](Find-Reference $tideBinding 'RefreshIntake' 'BreathingGeyser/Def::inhaleRate')
    [void](Find-Reference $tideBinding 'RefreshIntake' 'SuperTuner::ProgramFlow(System.Single)')
    [void](Find-Reference $tideBinding 'RefreshIntake' 'ElementConsumer::RefreshConsumptionRate()')
    [void](Find-Reference $native 'ConsumeTidalWater' 'NativeFeatureTuning/TideControl::Accumulate(System.Single)')
    if (@($modDefinition.MainModule.AssemblyReferences | Where-Object Name -match 'CustomizeGeyser|DLC5|Aquatic').Count) {
        throw 'Native feature control has an external companion or DLC assembly dependency.'
    }
}
finally {
    $modDefinition.Dispose()
    $gameDefinition.Dispose()
}
Write-Output 'PASS: oil per-output scope, native accounting and recipe, intake refresh, and DLC guard order.'

foreach ($file in '0Harmony.dll', 'UnityEngine.CoreModule.dll', 'Assembly-CSharp-firstpass.dll', 'Assembly-CSharp.dll') {
    [Reflection.Assembly]::LoadFrom((Join-Path $GameManaged $file)) | Out-Null
}
$assembly = [Reflection.Assembly]::LoadFrom($modPath)
$nativeRuntime = $assembly.GetType('OniSuperGeotuner.NativeFeatureTuning', $true)
$internal = [Reflection.BindingFlags]'Static, NonPublic'
$nested = [Reflection.BindingFlags]'NonPublic'
$originalInstructions = [HarmonyLib.PatchProcessor].GetMethod('GetOriginalInstructions',
    [type[]]@([Reflection.MethodBase], [Reflection.Emit.ILGenerator]))

function Invoke-Rewrite([string]$patchName, [Reflection.MethodBase]$nativeMethod, [string[]]$expectedCalls) {
    $original = $originalInstructions.Invoke($null, @($nativeMethod, $null))
    $originalCount = $original.Count
    $transpiler = $nativeRuntime.GetNestedType($patchName, $nested).GetMethod('Transpiler', $internal)
    $arguments = [object[]]::new(1)
    $arguments[0] = $original
    $changed = $transpiler.Invoke($null, $arguments)
    if ($changed.Count -ne ($originalCount + 2)) {
        throw "$patchName changed unexpected instructions on the installed game."
    }
    foreach ($name in $expectedCalls) {
        $matches = @($changed | Where-Object { $_.operand -is [Reflection.MethodInfo] -and $_.operand.Name -eq $name })
        if ($matches.Count -ne 1 -or $matches[0].operand.DeclaringType -ne $nativeRuntime) {
            throw "$patchName did not route exactly one call through $name."
        }
        $index = $changed.IndexOf($matches[0])
        if ($changed[$index - 1].opcode -ne [Reflection.Emit.OpCodes]::Ldarg_0) {
            throw "$name was not passed the actual native instance."
        }
    }
    return , $changed
}

$tidalMethod = [HarmonyLib.AccessTools]::DeclaredMethod([BreathingGeyser+Instance], 'ExhaleUpdate')
$tidal = Invoke-Rewrite 'TunedTidePulse' $tidalMethod @('GetTidalPulseRate', 'ConsumeTidalWater')
if (@($tidal | Where-Object { $_.operand -is [Reflection.MethodInfo] -and $_.operand.Name -eq 'AddRemoveSubstance' }).Count -ne 1) {
    throw 'Tidal discharge lost its native simulation cell output.'
}
$descriptorMethod = [HarmonyLib.AccessTools]::DeclaredMethod([ElementConverter], 'CollectDescriptors')
$descriptors = Invoke-Rewrite 'TuneNativeOilEffects' $descriptorMethod @('GetOilDisplayedOutput')
if (@($descriptors | Where-Object { $_.operand -is [Reflection.MethodInfo] -and $_.operand.Name -eq 'GetValue' }).Count -ne 2) {
    throw 'Oil effect UI must preserve both native descriptor memoizers.'
}
if ($nativeRuntime.GetMethod('IsTideAvailable', $internal).Invoke($null, @())) {
    throw 'Tidal feature leaked into the no-save process.'
}
Write-Output 'PASS: live managed Tide and Oil UI IL rewrites preserve native output and skip optional tide without a save.'



# KPrefabID compares by PrefabTag. Two reservoirs of one type still need independent claims.
$first = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([KPrefabID])
$second = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([KPrefabID])
$pointerField = [UnityEngine.Object].GetField('m_CachedPtr', [Reflection.BindingFlags]'Instance,NonPublic')
$pointerSetter = [Reflection.Emit.DynamicMethod]::new(
    'SetNativeResourceFixturePointer', [void], [type[]]@([UnityEngine.Object], [IntPtr]), $true)
$pointerIl = $pointerSetter.GetILGenerator()
$pointerIl.Emit([Reflection.Emit.OpCodes]::Ldarg_0)
$pointerIl.Emit([Reflection.Emit.OpCodes]::Ldarg_1)
$pointerIl.Emit([Reflection.Emit.OpCodes]::Stfld, $pointerField)
$pointerIl.Emit([Reflection.Emit.OpCodes]::Ret)
$pointerSetter.Invoke($null, @($first, [IntPtr]1))
$pointerSetter.Invoke($null, @($second, [IntPtr]2))
$first.PrefabTag = [Tag]::new('OilWell')
$second.PrefabTag = $first.PrefabTag
if (![object]::Equals($first, $second) -or [object]::ReferenceEquals($first, $second)) {
    throw 'The target fixture does not distinguish prefab identity from reference identity.'
}
$features = $nativeRuntime.GetField('Features', $internal).GetValue($null)
if (!$features.Add($first) -or !$features.Add($second) -or $features.Count -ne 2) {
    throw 'Two instances of one prefab collided in feature discovery.'
}
[void]$features.Remove($first)
if (!$features.Contains($second)) { throw 'Cleanup removed the other instance from discovery.' }
[void]$features.Remove($second)
foreach ($name in 'OilByTarget', 'TideByTarget') {
    $bindings = $nativeRuntime.GetField($name, $internal).GetValue($null)
    $bindings.Add($first, $null)
    $bindings.Add($second, $null)
    [void]$bindings.Remove($first)
    if ($bindings.Count -ne 1 -or !$bindings.ContainsKey($second)) {
        throw "$name leaked a claim between two features of the same prefab."
    }
    [void]$bindings.Remove($second)
}
Write-Output 'PASS: discovery and both native resource maps keep same-prefab instances independent.'
