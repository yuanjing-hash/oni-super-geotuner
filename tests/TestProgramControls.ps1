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

function Require-Call($method, [string]$name) {
    $hit = $method.Body.Instructions | Where-Object {
        $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq $name
    } | Select-Object -First 1
    if (!$hit) { throw "Missing $name in $($method.FullName)" }
}

try {
    $module = $mod.MainModule
    $controls = $module.GetType('OniSuperGeotuner.SuperTunerControls')
    if ($controls.Interfaces.InterfaceType.FullName -notcontains 'IMultiSliderControl') { throw 'Expected native slider screen.' }
    Require-Call (Method $controls 'SidescreenEnabled') 'get_CanControlProgram'
    $factory = Method $controls 'get_sliderControls'
    $rows = @($factory.Body.Instructions | Where-Object {
        $_.OpCode.Code -eq [Mono.Cecil.Cil.Code]::Newobj -and $_.Operand.DeclaringType.Name -eq 'ProgramSlider'
    })
    if ($rows.Count -ne 3) { throw 'Expected one native row each for output, eruption and rest.' }

    $slider = $module.GetType('OniSuperGeotuner.SuperTunerControls/ProgramSlider')
    $nativeBind = Method ($game.MainModule.GetType('SliderSet')) 'SetTarget'
    Require-Call $nativeBind 'SetValue'
    if ((Method $slider 'SetSliderValue').Body.Instructions.Count -ne 1) { throw 'Native binding must not commit a value.' }

    $bind = $module.GetType('OniSuperGeotuner.SuperTunerControls/BindProgramSlider')
    Require-Call (Method $bind 'Prefix') 'Detach'
    Require-Call (Method $bind 'Prefix') 'BeginBinding'
    Require-Call (Method $bind 'Postfix') 'Bind'
    Require-Call (Method $bind 'Finalizer') 'EndBinding'
    Require-Call (Method $slider 'RefreshView') 'SetValueWithoutNotify'
    Require-Call (Method $slider 'RefreshView') 'get_ProgramNative'
    Require-Call (Method $slider 'GetSliderValue') 'get_ProgramInfiniteRest'
    Require-Call (Method $slider 'Bind') 'set_characterLimit'
    $commit = Method $slider 'CommitValue'
    if ($commit.Body.Instructions[1].Operand.Name -ne 'binding') { throw 'Input events must ignore row binding.' }
    foreach ($setter in 'SetProgramOutputMultiplier', 'SetProgramEruption', 'SetProgramRest', 'RefreshValues') {
        Require-Call $commit $setter
    }

    foreach ($button in 'SuperTunerForceEruptionButton', 'SuperTunerForceRestButton') {
        $type = $module.GetType("OniSuperGeotuner.$button")
        Require-Call (Method $type 'SidescreenEnabled') 'get_CanControlProgram'
        Require-Call (Method $type 'OnSidescreenButtonPressed') 'ForceProgramPhase'
    }

    $restore = Method ($module.GetType('OniSuperGeotuner.SuperTunerRestoreNativeButton')) 'OnSidescreenButtonPressed'
    Require-Call $restore 'RestoreNativeProgram'
    Require-Call $restore 'RefreshProgramControls'

    Write-Output 'PASS: three commissioned-only slider rows, guarded rebind, silent linked refresh, original restore and two immediate phase actions.'
}
finally {
    $game.Dispose()
    $mod.Dispose()
}

# Exercise both directions of the compiled track mapping without opening a game or creating Unity objects.
foreach ($file in 'UnityEngine.CoreModule.dll', 'UnityEngine.UI.dll', 'Unity.TextMeshPro.dll',
    'Assembly-CSharp-firstpass.dll', 'Assembly-CSharp.dll') {
    [Reflection.Assembly]::LoadFrom((Join-Path $GameManaged $file)) | Out-Null
}
$runtime = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $ModAssembly).Path)
$parameter = $runtime.GetType('OniSuperGeotuner.SuperTunerControls+Parameter', $true)
$adapter = $runtime.GetType('OniSuperGeotuner.SuperTunerControls+ProgramSlider', $true)
$privateInstance = [Reflection.BindingFlags]'Instance, NonPublic'
$construct = $adapter.GetConstructors($privateInstance) | Select-Object -First 1
$encode = $adapter.GetMethod('ToTrack', $privateInstance)
$decode = $adapter.GetMethod('FromTrack', $privateInstance)
$eruption = $construct.Invoke(@($null, [Enum]::Parse($parameter, 'Eruption')))
$rest = $construct.Invoke(@($null, [Enum]::Parse($parameter, 'Rest')))

function Expect-Mapping($slider, [single]$position, [single]$value) {
    $decoded = $decode.Invoke($slider, @($position))
    $encoded = $encode.Invoke($slider, @($value))
    if ([Math]::Abs($decoded - $value) -gt 0.0001 -or [Math]::Abs($encoded - $position) -gt 0.001) {
        throw "Slider mapping expected $position <-> $value, got $encoded and $decoded."
    }
}

Expect-Mapping $eruption 0 0
Expect-Mapping $eruption 15 (1 / 600)
Expect-Mapping $eruption 985 1000
Expect-Mapping $eruption 1000 1001
Expect-Mapping $rest 0 1001
Expect-Mapping $rest 15 1000
Expect-Mapping $rest 985 (1 / 600)
Expect-Mapping $rest 1000 0
Write-Output 'PASS: independent zero and infinite endpoints preserve one second and 1000 cycles as finite values on both tracks.'
