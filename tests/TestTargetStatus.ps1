param(
    [Parameter(Mandatory = $true)][string]$GameManaged,
    [Parameter(Mandatory = $true)][string]$ModAssembly,
    [Parameter(Mandatory = $true)][string]$CecilPath
)

$ErrorActionPreference = 'Stop'
Add-Type -LiteralPath (Resolve-Path -LiteralPath $CecilPath).Path
$mod = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Resolve-Path -LiteralPath $ModAssembly).Path)
$game = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $GameManaged 'Assembly-CSharp.dll'))

function Method($type, [string]$name) {
    $result = @($type.Methods | Where-Object Name -eq $name)
    if ($result.Count -ne 1 -or !$result[0].HasBody) {
        throw "Expected a managed body for $($type.FullName).$name"
    }
    return $result[0]
}

function Require-Call($method, [string]$callee) {
    $call = $method.Body.Instructions | Where-Object {
        $_.Operand -is [Mono.Cecil.MethodReference] -and
            $_.Operand.FullName.EndsWith($callee, [StringComparison]::Ordinal)
    } | Select-Object -First 1
    if (!$call) { throw "Missing $callee in $($method.Name)" }
    return $call
}

try {
    $tuner = $mod.MainModule.GetType('OniSuperGeotuner.SuperTuner')
    $status = $mod.MainModule.GetType('OniSuperGeotuner.GeyserTuningStatus')
    foreach ($name in 'UpdateActivation', 'CompleteCommissioning', 'OnOperationalChanged') {
        [void](Require-Call (Method $tuner $name) 'GeyserTuningStatus::Update(KPrefabID,System.Boolean,System.Boolean)')
    }
    [void](Require-Call (Method $tuner 'OnCleanUp') 'GeyserTuningStatus::Clear()')

    $update = Method $status 'Update'
    [void](Require-Call $update 'SuperTuningRuntime::TryGetProjectedFlow(KPrefabID,OniSuperGeotuner.SuperTuner,System.Single&)')
    [void](Require-Call $update 'NativeFeatureTuning::GetState(KPrefabID)')
    [void](Require-Call $update 'KSelectable::AddStatusItem(StatusItem,System.Object)')
    [void](Require-Call $update 'KSelectable::ReplaceStatusItem(System.Guid,StatusItem,System.Object)')
    [void](Require-Call $update 'GeyserTuningStatus::Clear()')
    [void](Require-Call (Method $status 'Clear') 'KSelectable::RemoveStatusItem(System.Guid,System.Boolean)')

    $state = Method $status 'GetState'
    [void](Require-Call $state 'SuperTuner::get_ProgramManualHold()')
    $active = Require-Call $state 'SimComponent::get_IsSimActive()'
    $blocked = Require-Call $state 'ElementEmitter::get_isEmitterBlocked()'
    $inState = Require-Call $state '::IsInsideState(StateMachine/BaseState)'
    if ($active.Offset -ge $blocked.Offset -or $blocked.Offset -ge $inState.Offset -or
        $inState.Previous.Operand.Name -ne 'erupt') {
        throw 'The target must have an active emitter in its native eruption state before showing pressure.'
    }
    $erupt = $game.MainModule.GetType('Geyser/States').Fields | Where-Object Name -eq 'erupt'
    if (!$erupt.IsPublic) { throw 'The verified native eruption state field is unavailable.' }

    $nativeEffects = Method ($mod.MainModule.GetType('OniSuperGeotuner.NativeFeatureDetails')) 'Postfix'
    [void](Require-Call $nativeEffects 'NativeFeatureTuning::GetReservoir(OilWellCap)')
    [void](Require-Call $nativeEffects 'SuperTuningRuntime::TryGetActiveProgram(KPrefabID,OniSuperGeotuner.SuperTuner&)')
    [void](Require-Call $nativeEffects 'NativeFeatureTuning::GetActualAverage(KPrefabID)')
    [void](Require-Call $nativeEffects 'SuperTuningRuntime::AppendProgramEffects(OniSuperGeotuner.SuperTuner,System.Single,System.Collections.Generic.List`1<Descriptor>)')

    Write-Output 'PASS: target status attaches to native selection, refreshes the projected rate, checks native pressure, and clears on release or cleanup.'
}
finally {
    $game.Dispose()
    $mod.Dispose()
}
