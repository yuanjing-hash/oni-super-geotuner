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

$calendarPatch = $runtime.GetNestedType('NativeCalendarPatch', $typeFlags).GetMethod('Transpiler', $methodFlags)
$alter = [HarmonyLib.AccessTools]::DeclaredMethod([Geyser], 'AlterTime')
$vanilla = $read.Invoke($null, @($alter, $null))
$calendarResult = Apply-Transpiler $calendarPatch $vanilla
$calendarCalls = @($calendarResult | Where-Object { $_.operand -is [Reflection.MethodInfo] -and
    $_.operand.Name -eq 'SelectNativeCalendarState' })
if ($calendarCalls.Count -ne 6 -or $calendarResult.Count -ne $vanilla.Count + 6 -or
    @($calendarResult | Where-Object { $_.operand -is [Reflection.MethodInfo] -and $_.operand.Name -eq 'set_timeShift' }).Count -ne 1) {
    throw 'Only the six state-routing calls may change; native time offset must still be written.'
}

$collectPatch = $runtime.GetNestedType('EffectiveDescriptorPatch', $typeFlags).GetMethod('Transpiler', $methodFlags)
$collect = [HarmonyLib.AccessTools]::DeclaredMethod([Geyser], 'CollectDescriptors')
$vanilla = $read.Invoke($null, @($collect, $null))
$effects = Apply-Transpiler $collectPatch $vanilla
$effective = @($effects | Where-Object { $_.operand -is [Reflection.MethodInfo] -and $_.operand.Name -eq 'GetEffectiveRate' })
$natural = @($effects | Where-Object { $_.operand -is [Reflection.MethodInfo] -and $_.operand.Name -eq 'AddNaturalEffect' })
if ($effects.Count -ne $vanilla.Count + 5 -or $effective.Count -ne 1 -or $natural.Count -ne 4 -or
    @($effects | Where-Object { $_.operand -is [Reflection.MethodInfo] -and $_.operand.Name -eq 'GetTemperature' }).Count -ne 1) {
    throw 'The Effects panel must preserve native production and temperature, changing exactly the four calendar and average rows.'
}

$rest = $runtime.GetNestedType('ControlledRestPatch', $typeFlags).GetMethod('Postfix', $methodFlags)
$restCalls = @($read.Invoke($null, @($rest, $null)) | Where-Object { $_.operand -is [Reflection.MethodInfo] } |
    ForEach-Object { $_.operand.Name })
if ($restCalls -notcontains 'BindState' -or $restCalls -notcontains 'PlayAnim' -or
    $restCalls -notcontains 'ToggleMainStatusItem' -or $restCalls -contains 'ScheduleGoTo') {
    throw 'The controlled rest state must have the native dormant presentation without a separate calendar.'
}
Write-Output 'PASS: active-program timing and Effects panel use scoped native call sites, with a timer-free rest state.'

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

$phaseType = [Geyser].GetNestedType('Phase', [Reflection.BindingFlags]'Public, NonPublic')
$prePhase = [Enum]::Parse($phaseType, 'Pre')
$eruptPhase = [Enum]::Parse($phaseType, 'On')
$offPhase = [Enum]::Parse($phaseType, 'Off')
$nativeGeyser = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([Geyser])
$resolve = $runtime.GetMethod('ResolveSavedPhase', $methodFlags)
function Verify-SavedCalendar([double]$time, [float]$activeLength, [float]$yearLength, [string]$expected) {
    $dormantLength = $yearLength - $activeLength
    $activeTime = $nativeGeyser.RemainingPhaseTimeFrom2($activeLength, $dormantLength, $time, $eruptPhase)
    $dormantTime = $nativeGeyser.RemainingPhaseTimeFrom2($activeLength, $dormantLength, $time, $offPhase)
    $seasonElapsed = if ($activeTime -gt 0) { $activeLength - $activeTime } else { $dormantLength - $dormantTime }
    $remainingPre = $nativeGeyser.RemainingPhaseTimeFrom4([float]20, [float]4, [float]68, [float]8, $time, $prePhase)
    $preElapsed = if ($remainingPre -gt 0) { [float](8 - $remainingPre) } else { $null }
    $nonErupt = $nativeGeyser.RemainingPhaseTimeFrom2([float]20, [float]80, $time, $offPhase)
    $eruptElapsed = if ($nonErupt -eq 0) {
        [float](20 - $nativeGeyser.RemainingPhaseTimeFrom2([float]20, [float]80, $time, $eruptPhase))
    } else { $null }
    $actual = $resolve.Invoke($null, @(($activeTime -gt 0), [float]$seasonElapsed, [float](100 - $nonErupt), $eruptElapsed, $preElapsed))
    if ($actual.ToString() -ne $expected) {
        throw "Calendar at time $time with active length $activeLength and year length $yearLength selected $actual, expected $expected."
    }
}

# Cross the season in each direction during a pre-eruption, including the native tie rule.
Verify-SavedCalendar 15095 15094 24000 'PreErupt'
Verify-SavedCalendar 15095 15092 24000 'PreErupt'
Verify-SavedCalendar 15095 15091 24000 'Dormant'
Verify-SavedCalendar 24095 15094 24094 'Dormant'
Verify-SavedCalendar 24095 15094 24092 'PreErupt'
# Repeat for a native eruption, whose dormant-side tie rule differs from pre-eruption.
Verify-SavedCalendar 15105 15104 24000 'Erupt'
Verify-SavedCalendar 15105 15100 24000 'Dormant'
Verify-SavedCalendar 24105 15094 24104 'Dormant'
Verify-SavedCalendar 24105 15094 24100 'Erupt'
Verify-SavedCalendar 15050 15094 24000 'Idle'
Write-Output 'PASS: native calendar save phase agrees with season-boundary rules in both directions.'

# Real game object identities with managed-only fake liveness let us exercise the registry
# without a colony or an emitter. Never call a Unity native method on these fixture objects.
$pointerField = [UnityEngine.Object].GetField('m_CachedPtr', $stateFlags)
$pointerSetter = [Reflection.Emit.DynamicMethod]::new(
    'SetFixtureUnityPtr', [void], [type[]]@([UnityEngine.Object], [IntPtr]), $true)
$il = $pointerSetter.GetILGenerator()
$il.Emit([Reflection.Emit.OpCodes]::Ldarg_0)
$il.Emit([Reflection.Emit.OpCodes]::Ldarg_1)
$il.Emit([Reflection.Emit.OpCodes]::Stfld, $pointerField)
$il.Emit([Reflection.Emit.OpCodes]::Ret)
function New-FixtureObject([Type]$type) {
    $object = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($type)
    $pointerSetter.Invoke($null, @($object, [IntPtr]1)) | Out-Null
    return $object
}

$tuner = $assembly.GetType('OniSuperGeotuner.SuperTuner', $true)
$refresh = $runtime.GetMethod('Refresh', $methodFlags)
$isBound = $runtime.GetMethod('IsBoundTo', $methodFlags)
$release = $runtime.GetMethod('Release', $methodFlags)
$suspend = $runtime.GetMethod('Suspend', $methodFlags)
$reserve = $runtime.GetMethod('TryReserve', $methodFlags)
$getSavedId = $runtime.GetMethod('GetSavedTargetId', $methodFlags)
$stageSpawn = $runtime.GetMethod('RegisterSpawnBinding', $methodFlags)
$discardSpawn = $runtime.GetMethod('DiscardSpawnBinding', $methodFlags)
$cleanup = $runtime.GetNestedType('TargetCleanupPatch', $typeFlags).GetMethod('Prefix', $methodFlags)
# The actual game sets this when it initializes the patched state machine.
$runtime.GetField('eruptionHookInstalled', $methodFlags).SetValue($null, $true)
$first = New-FixtureObject $tuner
$second = New-FixtureObject $tuner
$sourceA = New-FixtureObject ([KPrefabID])
$sourceB = New-FixtureObject ([KPrefabID])
if ([object]::ReferenceEquals($sourceA, $sourceB) -or ![object]::Equals($sourceA, $sourceB)) {
    throw 'The target fixture must exercise two different objects with a shared native prefab tag.'
}

$buildingSpawn = $read.Invoke($null, @($tuner.GetMethod('OnSpawn', $stateFlags), $null))
$spawnCalls = @($buildingSpawn | Where-Object { $_.operand -is [Reflection.MethodInfo] } | ForEach-Object { $_.operand.Name })
if ($spawnCalls -notcontains 'GetSavedTargetId' -or $spawnCalls -notcontains 'RegisterSpawnBinding' -or
    $spawnCalls -contains 'GetId' -or $spawnCalls -contains 'get_Target' -or $spawnCalls -contains 'UpdateActivation') {
    throw 'Station spawn must reserve by its native saved ID before any target resolution or activation.'
}
$refreshCalls = @($read.Invoke($null, @($refresh, $null)) | Where-Object { $_.operand -is [Reflection.MethodInfo] } |
    ForEach-Object { $_.operand.Name })
if ($refreshCalls -notcontains 'GetSpawnTargetId' -or $refreshCalls -notcontains 'TryReserve') {
    throw 'Runtime reservations must pass the native saved ID to the reservation gate.'
}

# The native saved reference has an ID before any target object has been registered.
$unresolved = [Ref[Geyser]]::new()
$rawId = $unresolved.GetType().GetField('id', $stateFlags)
$rawId.SetValue($unresolved, 101)
$savedId = $getSavedId.MakeGenericMethod([type[]]@([Geyser])).Invoke($null, @($unresolved))
$featureRef = [Ref[KPrefabID]]::new()
$featureId = $featureRef.GetType().GetField('id', $stateFlags)
$featureId.SetValue($featureRef, 321)
$resolvedFeatureId = $getSavedId.MakeGenericMethod([type[]]@([KPrefabID])).Invoke($null, @($featureRef))
if ($savedId -ne 101 -or $rawId.GetValue($unresolved) -ne 101 -or
    $resolvedFeatureId -ne 321 -or $featureId.GetValue($featureRef) -ne 321) {
    throw 'Reading a legacy or new target reference must preserve its unresolved native ID.'
}
# Station one loaded a saved binding, but neither station has simulated a frame yet.
$stageSpawn.Invoke($null, @($first, $savedId)) | Out-Null
$stageSpawn.Invoke($null, @($second, 101)) | Out-Null
if ($reserve.Invoke($null, @($second, $sourceA, 101, $null)) -or
    !$reserve.Invoke($null, @($first, $sourceA, 101, $null))) {
    throw 'A paused manual selection or duplicate restored ID overrode the saved binding.'
}
$discardSpawn.Invoke($null, @($first, 101)) | Out-Null
if ($reserve.Invoke($null, @($second, $sourceA, 101, $null))) {
    throw 'Reconciling a saved ID must leave the existing real target reservation in place.'
}
$release.Invoke($null, @($first)) | Out-Null
if (!$reserve.Invoke($null, @($second, $sourceA, 101, $null))) {
    throw 'A consumed saved ID must not leave a lock after its real reservation is released.'
}
$release.Invoke($null, @($second)) | Out-Null
$stageSpawn.Invoke($null, @($first, 102)) | Out-Null
$discardSpawn.Invoke($null, @($second, 102)) | Out-Null
if ($reserve.Invoke($null, @($second, $sourceB, 102, $null))) {
    throw 'Only the owning station may discard a pending saved reservation.'
}
$discardSpawn.Invoke($null, @($first, 102)) | Out-Null
if (!$reserve.Invoke($null, @($second, $sourceB, 102, $null))) {
    throw 'Dropping an unreconciled or missing-target binding must release the pending saved ID.'
}
$release.Invoke($null, @($second)) | Out-Null
Write-Output 'PASS: loading while paused reserves saved target IDs before the first simulation tick and releases them on reconciliation or cleanup.'

if (!$reserve.Invoke($null, @($first, $sourceA, 101, $null)) -or
    $reserve.Invoke($null, @($second, $sourceA, 101, $null))) {
    throw 'An unpaid target must be reserved by only one station.'
}
$suspend.Invoke($null, @($first)) | Out-Null
if (!$reserve.Invoke($null, @($first, $sourceA, 101, $null)) -or
    $reserve.Invoke($null, @($second, $sourceA, 101, $null)) -or
    !$isBound.Invoke($null, @($first, $sourceA))) {
    throw 'A mode change or power interruption lost an exclusive reservation.'
}
if (!$reserve.Invoke($null, @($second, $sourceB, 102, $null)) -or
    $reserve.Invoke($null, @($second, $sourceA, 101, $null)) -or
    !$isBound.Invoke($null, @($second, $sourceB))) {
    throw 'A failed retarget must preserve the prior station reservation.'
}
$release.Invoke($null, @($first)) | Out-Null
if (!$reserve.Invoke($null, @($second, $sourceA, 101, $null)) -or
    $isBound.Invoke($null, @($second, $sourceB)) -or
    !$reserve.Invoke($null, @($first, $sourceB, 102, $null))) {
    throw 'A release and successful retarget must both make old targets available again.'
}
$cleanup.Invoke($null, @($sourceA)) | Out-Null
$replacement = New-FixtureObject ([KPrefabID])
if ($isBound.Invoke($null, @($second, $sourceA)) -or $isBound.Invoke($null, @($second, $replacement)) -or
    !$reserve.Invoke($null, @($first, $replacement, 103, $null))) {
    throw 'The removal of a geyser must clear its ownership and leave a new entity independently available.'
}
Write-Output 'PASS: exclusive reservation, mode/power pause, duplicate claims, atomic retarget, explicit release, and replacement identity.'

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
