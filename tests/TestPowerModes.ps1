param(
    [Parameter(Mandatory = $true)][string]$GameManaged,
    [Parameter(Mandatory = $true)][string]$ModAssembly,
    [Parameter(Mandatory = $true)][string]$CecilPath
)

$ErrorActionPreference = 'Stop'
Add-Type -LiteralPath (Resolve-Path -LiteralPath $CecilPath).Path
$modPath = (Resolve-Path -LiteralPath $ModAssembly).Path
$gamePath = Join-Path $GameManaged 'Assembly-CSharp.dll'
$gameDef = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($gamePath)
$modDef = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($modPath)

function Require-Call($type, [string]$name, [string]$callee) {
    $method = $type.Methods | Where-Object Name -eq $name
    $call = $method.Body.Instructions | Where-Object {
        $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.FullName -like "*$callee"
    } | Select-Object -First 1
    if (!$call) { throw "Missing $callee in $($type.FullName).$name" }
    return $call
}

try {
    $tunerDef = $modDef.MainModule.GetType('OniSuperGeotuner.SuperTuner')
    $ratingCall = Require-Call $tunerDef 'UpdateActivation' 'SuperTuner::UpdatePowerRating(System.Boolean)'
    $activeCall = Require-Call $tunerDef 'UpdateActivation' 'Operational::SetActive(System.Boolean,System.Boolean)'
    if ($ratingCall.Offset -ge $activeCall.Offset) { throw 'Set the rating before marking a station active.' }
    [void](Require-Call $tunerDef 'OnSpawn' 'SuperTuner::UpdatePowerRating(System.Boolean)')
    if ($modDef.MainModule.GetType('OniSuperGeotuner.SuperTunerModeButton') -or
        ($tunerDef.Methods | Where-Object Name -eq 'ChangeMode')) {
        throw 'The preset control must be absent instead of disabled in the native details screen.'
    }
    [void](Require-Call $tunerDef 'UpdateActivation' 'SuperTuner::get_ProgramNative()')
    [void](Require-Call ($modDef.MainModule.GetType('OniSuperGeotuner.SuperTunerRestoreNativeButton')) 'OnSidescreenButtonPressed' 'SuperTuner::RestoreNativeProgram()')
    $defaultsCall = Require-Call $tunerDef 'CompleteCommissioning' 'SuperTuner::ResetProgram()'
    $debitCall = Require-Call $tunerDef 'CompleteCommissioning' 'Storage::ConsumeIgnoringDisease(Tag,System.Single)'
    if ($defaultsCall.Offset -le $debitCall.Offset) { throw 'Set new-binding defaults after material debit.' }
    [void](Require-Call $tunerDef 'SetTarget' 'SuperTuner::ResetProgram()')
    [void](Require-Call $tunerDef 'SetTarget' 'SuperTuner::UpdateActivation()')
    [void](Require-Call $tunerDef 'UpdatePowerRating' 'EnergyConsumer::set_BaseWattageRating(System.Single)')
    [void](Require-Call ($gameDef.MainModule.GetType('CircuitManager')) 'Sim200msLast' 'IEnergyConsumer::get_WattsUsed()')
}
finally {
    $modDef.Dispose()
    $gameDef.Dispose()
}

foreach ($file in 'UnityEngine.SharedInternalsModule.dll', 'UnityEngine.CoreModule.dll', 'Assembly-CSharp-firstpass.dll') {
    [Reflection.Assembly]::LoadFrom((Join-Path $GameManaged $file)) | Out-Null
}
[Reflection.Assembly]::LoadFrom($gamePath) | Out-Null
$mod = [Reflection.Assembly]::LoadFrom($modPath)
$tuner = $mod.GetType('OniSuperGeotuner.SuperTuner', $true)
$mode = $mod.GetType('OniSuperGeotuner.SuperTuneMode', $true)
$fields = [Reflection.BindingFlags]'Instance,NonPublic'
$consumerField = $tuner.GetField('consumer', $fields)
$modeField = $tuner.GetField('mode', $fields)
$nativeField = $tuner.GetField('programNative', $fields)
$apply = $tuner.GetMethod('UpdatePowerRating', $fields)
$reset = $tuner.GetMethod('ResetProgram', $fields)
$operationalField = [EnergyConsumer].GetField('operational', $fields)
$activeField = [Operational].GetField('<IsActive>k__BackingField', $fields)
$wattsNeeded = [EnergyConsumer].GetProperty('WattsNeededWhenActive')
$wattsUsed = [EnergyConsumer].GetProperty('WattsUsed')

function New-Station {
    $station = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($tuner)
    $consumer = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([EnergyConsumer])
    $operational = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([Operational])
    $consumerField.SetValue($station, $consumer)
    $operationalField.SetValue($consumer, $operational)
    return @{ Station = $station; Consumer = $consumer; Operational = $operational }
}

function Assert-Rating($fixture, [string]$selectedMode, [bool]$commissioned, [bool]$active,
    [single]$ratedWatts, [single]$usedWatts) {
    $modeField.SetValue($fixture.Station, [Enum]::Parse($mode, $selectedMode))
    $apply.Invoke($fixture.Station, [object[]]@($commissioned))
    $activeField.SetValue($fixture.Operational, $active)
    if ($wattsNeeded.GetValue($fixture.Consumer) -ne $ratedWatts -or $wattsUsed.GetValue($fixture.Consumer) -ne $usedWatts) {
        throw "Unexpected native draw in $selectedMode, commissioned=$commissioned, active=$active."
    }
}

$first = New-Station
$second = New-Station
Assert-Rating $second Steady $true $true 1200 1200
Assert-Rating $first Overdrive $false $true 1200 1200
Assert-Rating $first Overdrive $true $true 2400 2400
if ($wattsUsed.GetValue($second.Consumer) -ne 1200) { throw 'The other station changed power rating.' }
Assert-Rating $first Overdrive $true $false 2400 0
Assert-Rating $first Steady $true $true 1200 1200
Assert-Rating $first Overdrive $false $false 1200 0
$reset.Invoke($first.Station, $null)
$apply.Invoke($first.Station, [object[]]@($true))
if ($wattsNeeded.GetValue($first.Consumer) -ne 1200) { throw 'New bindings must use 1.2 kW after release.' }
$nativeField.SetValue($first.Station, $true)
Assert-Rating $first Overdrive $true $false 2400 0
$nativeField.SetValue($first.Station, $false)
$apply.Invoke($first.Station, [object[]]@($true))
if ($wattsNeeded.GetValue($first.Consumer) -ne 2400) { throw 'Restoring native operation must preserve the paid power setting for later resumption.' }
Write-Output 'PASS: restore-native row, per-station circuit draw, 1.2 kW new bindings, saved 2.4 kW overdrive, and zero draw while restored.'
