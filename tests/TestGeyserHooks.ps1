param(
    [Parameter(Mandatory = $true)][string]$GameManaged,
    [Parameter(Mandatory = $true)][string]$ModAssembly,
    [string]$CustomizeGeyserHelper
)
$ErrorActionPreference = 'Stop'
foreach ($file in '0Harmony.dll', 'UnityEngine.CoreModule.dll', 'Assembly-CSharp-firstpass.dll', 'Assembly-CSharp.dll') {
    [Reflection.Assembly]::LoadFrom((Join-Path $GameManaged $file)) | Out-Null
}
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $ModAssembly).Path)
$runtime = $assembly.GetType('OniSuperGeotuner.SuperTuningRuntime', $true)
$methodFlags = [Reflection.BindingFlags]'Static, NonPublic'
$typeFlags = [Reflection.BindingFlags]'NonPublic'
$timerPatch = $runtime.GetNestedType('EruptionTimerPatch', $typeFlags).GetMethod('Transpiler', $methodFlags)
$ratePatch = $runtime.GetNestedType('EmissionRatePatch', $typeFlags).GetMethod('Transpiler', $methodFlags)
$savePatch = $runtime.GetNestedType('SaveStatePatch', $typeFlags)
$read = [HarmonyLib.PatchProcessor].GetMethod('GetOriginalInstructions',
    [type[]]@([Reflection.MethodBase], [Reflection.Emit.ILGenerator]))
$stateMethod = [HarmonyLib.AccessTools]::DeclaredMethod([Geyser+States], 'InitializeStates')
$rateMethod = [HarmonyLib.AccessTools]::DeclaredMethod([Geyser], 'ApplyConfigurationEmissionValues')

function Apply-Transpiler($transpiler, $instructions) {
    $args = [object[]]::new(1)
    $args[0] = $instructions
    return , $transpiler.Invoke($null, $args)
}

function Verify-TimerRewrite($instructions, [int]$unmodifiedTimers, [int]$companionTimers) {
    $actual = @($instructions | Where-Object { $_.operand -is [Reflection.MethodInfo] -and
        $_.operand.Name -eq 'RegisterEruptionTimer' })
    if ($actual.Count -ne 1 -or $actual[0].operand.DeclaringType -ne $runtime) {
        throw 'Expected exactly one Super Geotuner eruption timer registration.'
    }

    $index = $instructions.IndexOf($actual[0])
    if ($instructions[$index - 1].operand.Name -ne 'post_erupt') {
        throw 'The Super Geotuner timer must end in the native post-eruption state.'
    }

    $native = @($instructions | Where-Object { $_.operand -is [Reflection.MethodInfo] -and
        $_.operand.Name -eq 'ScheduleGoTo' })
    $companion = @($instructions | Where-Object { $_.operand -is [Reflection.MethodInfo] -and
        $_.operand.Name -eq 'RegisterWait' })
    if ($native.Count -ne $unmodifiedTimers -or $companion.Count -ne $companionTimers) {
        throw 'Unexpected changes to other geyser state timers.'
    }
}

$originalState = $read.Invoke($null, @($stateMethod, $null))
$stateResult = Apply-Transpiler $timerPatch $originalState
Verify-TimerRewrite $stateResult 4 0

$originalRate = $read.Invoke($null, @($rateMethod, $null))
$rateResult = Apply-Transpiler $ratePatch $originalRate
$reads = @($rateResult | Where-Object { $_.operand -is [Reflection.MethodInfo] -and $_.operand.Name -eq 'GetEffectiveRate' })
if ($reads.Count -ne 2 -or $rateResult.Count -ne $originalRate.Count + 2) {
    throw 'Both of the native rate reads must be replaced with calls receiving their owning geyser.'
}
foreach ($instruction in $reads) {
    $index = $rateResult.IndexOf($instruction)
    if ($instruction.operand.DeclaringType -ne $runtime -or $rateResult[$index - 1].opcode -ne [Reflection.Emit.OpCodes]::Ldarg_0) {
        throw 'An effective rate read needs the actual target geyser.'
    }
}
foreach ($name in 'GetMaxPressure', 'GetTemperature', 'GetElement', 'GetDiseaseIdx', 'GetDiseaseCount', 'SetSimActive') {
    if (@($rateResult | Where-Object { $_.operand -is [Reflection.MethodInfo] -and $_.operand.Name -eq $name }).Count -ne 1) {
        throw "The native emitter calculation for $name was changed."
    }
}
Write-Output 'PASS: actual game eruption timer and emitter rewrites preserve native pressure, animation state, and other wait transitions.'

$saveMethod = $savePatch.GetMethod('TargetMethod', $methodFlags).Invoke($null, @())
$originalSave = $read.Invoke($null, @($saveMethod, $null))
$saveResult = Apply-Transpiler $savePatch.GetMethod('Transpiler', $methodFlags) $originalSave
$stateRead = @($saveResult | Where-Object { $_.operand -is [Reflection.MethodInfo] -and
    $_.operand.Name -eq 'GetStateForSave' })
if ($stateRead.Count -ne 1 -or $stateRead[0].operand.DeclaringType -ne $runtime -or
    $saveResult.Count -ne $originalSave.Count) {
    throw 'Only the native state read may be replaced during serialization.'
}
$saveIndex = $saveResult.IndexOf($stateRead[0])
if ($saveResult[$saveIndex + 1].operand.Name -ne 'name' -or
    $saveResult[$saveIndex + 2].operand.Name -ne 'WriteKleiString') {
    throw 'Expected the original state-name field and save writer.'
}

# Create real game state-machine instances without invoking Unity's native lifecycle.
# Each gets a one-element stack whose actual state getter returns this known native state.
$stateFlags = [Reflection.BindingFlags]'Instance, NonPublic, Public'
$sizeField = [StateMachine+Instance].GetField('stackSize', $stateFlags)
$sentinel = [Geyser+States+EruptState]::new()
foreach ($type in @([Overheatable+StatesInstance], [Geyser+StatesInstance])) {
    $instance = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($type)
    $ownerType = $type
    $stackField = $null
    while ($ownerType -and !$stackField) {
        $stackField = $ownerType.GetField('stateStack', $stateFlags)
        $ownerType = $ownerType.BaseType
    }
    if (!$stackField) { throw "Expected a state stack on $type." }
    $itemType = $stackField.FieldType.GetElementType()
    $item = [Activator]::CreateInstance($itemType)
    $itemType.GetField('state', $stateFlags).SetValue($item, $sentinel)
    $stack = [Array]::CreateInstance($itemType, 1)
    $stack.SetValue($item, 0)
    $stackField.SetValue($instance, $stack)
    $sizeField.SetValue($instance, 1)
    $native = $instance.GetCurrentState()
    $actual = $stateRead[0].operand.Invoke($null, @($instance))
    if (![object]::ReferenceEquals($native, $sentinel) -or ![object]::ReferenceEquals($native, $actual)) {
        throw "The serializer changed the state of $type with no active Super Geotuner."
    }
}
Write-Output 'PASS: native serialization writes the same state for ordinary geysers and other state machines.'

if ($CustomizeGeyserHelper) {
    $companion = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $CustomizeGeyserHelper).Path)
    $otherTimerPatch = $companion.GetType('CustomizeGeyserPortable.GeyserDormancySchedule', $true).
        GetMethod('ReplaceWaitingTransitions', $methodFlags)
    $vanilla = $read.Invoke($null, @($stateMethod, $null))
    Verify-TimerRewrite (Apply-Transpiler $timerPatch (Apply-Transpiler $otherTimerPatch $vanilla)) 2 2
    $vanilla = $read.Invoke($null, @($stateMethod, $null))
    Verify-TimerRewrite (Apply-Transpiler $otherTimerPatch (Apply-Transpiler $timerPatch $vanilla)) 2 2
    Write-Output 'PASS: both transpiler orders with the Customize Geyser geyser timing repair.'
}
