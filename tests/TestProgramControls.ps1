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

    Write-Output 'PASS: three native commissioned-only slider rows, guarded rebind, silent linked refresh and two immediate phase actions.'
}
finally {
    $game.Dispose()
    $mod.Dispose()
}
