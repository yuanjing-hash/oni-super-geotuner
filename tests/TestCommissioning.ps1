param(
    [Parameter(Mandatory = $true)][string]$GameManaged,
    [Parameter(Mandatory = $true)][string]$ModAssembly,
    [Parameter(Mandatory = $true)][string]$CecilPath
)
$ErrorActionPreference = 'Stop'
Add-Type -Path (Resolve-Path -LiteralPath $CecilPath).Path
$game = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $GameManaged 'Assembly-CSharp.dll'))
$mod = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Resolve-Path -LiteralPath $ModAssembly).Path)
try {
    $worker = $game.MainModule.GetType('GeoTunerWorkable')
    $nativeConfig = $game.MainModule.GetType('GeoTunerConfig')
    $config = $mod.MainModule.GetType('OniSuperGeotuner.SuperTunerConfig')
    $tuner = $mod.MainModule.GetType('OniSuperGeotuner.SuperTuner')
    $nativeWorkSettings = ($worker.Methods | Where-Object Name -eq 'OnPrefabInit').Body.Instructions
    if (!($nativeWorkSettings | Where-Object { $_.Operand.FullName -match 'SkillPerks::AllowGeyserTuning$' }) -or
        !($nativeWorkSettings | Where-Object { $_.Operand -eq 'anim_interacts_geotuner_kanim' })) {
        throw 'The installed Geotuner has different research requirements or animations.'
    }

    foreach ($buildingType in @($nativeConfig, $config)) {
        $definition = ($buildingType.Methods | Where-Object Name -eq 'CreateBuildingDef').Body.Instructions
        if (!($definition | Where-Object { $_.Operand.FullName -match 'SkillPerks::AllowGeyserTuning$' }) -or
            !($definition | Where-Object { $_.Operand.FullName -match 'BuildingDef::RequiredSkillPerkID$' })) {
            throw "$($buildingType.Name) does not advertise the native Geotuner skill."
        }
    }

    $components = ($config.Methods | Where-Object Name -eq 'DoPostConfigureComplete').Body.Instructions
    foreach ($component in 'GeoTunerWorkable', 'ManualDeliveryKG', 'OniSuperGeotuner.SuperTunerTargetDisplay') {
        $argument = [regex]::Escape($component)
        if (!($components | Where-Object { $_.Operand.FullName -match "AddOrGet<$argument>" })) {
            throw "Expected the building component $component."
        }
    }
    $superDefinition = ($config.Methods | Where-Object Name -eq 'CreateBuildingDef').Body.Instructions
    if (!($superDefinition | Where-Object { $_.Operand -eq 'oni_super_geotuner_kanim' })) {
        throw 'Expected the packaged original Super Geotuner animation.'
    }

    $methods = @($tuner.Methods | Where-Object HasBody)
    $job = @($methods | Where-Object {
        $_.Body.Instructions | Where-Object { $_.Operand.FullName -match 'WorkChore`1<GeoTunerWorkable>::\.ctor' }
    })
    if ($job.Count -ne 1 -or
        !($job[0].Body.Instructions | Where-Object { $_.Operand.FullName -match 'ChoreTypes::Research$' })) {
        throw 'The station must schedule one real Research work chore using GeoTunerWorkable.'
    }

    $payment = @($methods | Where-Object {
        $_.Body.Instructions | Where-Object { $_.Operand.FullName -match 'Storage::ConsumeIgnoringDisease\(' }
    })
    if ($payment.Count -ne 1 -or $payment[0].Name -notmatch 'Comple') {
        throw 'The one-time payment must be made by the research completion path.'
    }
    if (!($job[0].Body.Instructions | Where-Object {
        $_.OpCode.Code -eq [Mono.Cecil.Cil.Code]::Ldftn -and $_.Operand.Name -match 'Comple'
    })) {
        throw 'The Research work chore needs a completion callback.'
    }

    Write-Output 'PASS: original skill, work animation, research job type, delivery component and single commissioning payment path.'
}
finally {
    $mod.Dispose()
    $game.Dispose()
}
