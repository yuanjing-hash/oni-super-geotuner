param(
    [Parameter(Mandatory = $true)][string]$GameManaged,
    [Parameter(Mandatory = $true)][string]$ModAssembly
)
$ErrorActionPreference = 'Stop'
foreach ($file in 'UnityEngine.CoreModule.dll', 'Assembly-CSharp-firstpass.dll', 'Assembly-CSharp.dll') {
    [Reflection.Assembly]::LoadFrom((Join-Path $GameManaged $file)) | Out-Null
}
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $ModAssembly).Path)
$display = $assembly.GetType('OniSuperGeotuner.SuperTunerTargetDisplay', $true)
$layout = $display.GetMethod('TryGetLayout', [Reflection.BindingFlags]'Static, NonPublic')
$includePoint = $display.GetMethod('IncludePoint', [Reflection.BindingFlags]'Static, NonPublic')

$rawPoint = @([Matrix2x3]::identity, [single]35, [single]92,
    [UnityEngine.Vector2]::new([single]::PositiveInfinity, [single]::PositiveInfinity),
    [UnityEngine.Vector2]::new([single]::NegativeInfinity, [single]::NegativeInfinity))
$includePoint.Invoke($null, $rawPoint)
if ($rawPoint[3].x -ne 35 -or $rawPoint[3].y -ne -92 -or $rawPoint[4] -ne $rawPoint[3]) {
    throw 'KAnim downward-positive Y must be converted before centering in the world.'
}

function Verify-Layout([UnityEngine.Vector2]$min, [UnityEngine.Vector2]$max, [bool]$flipX, [bool]$flipY) {
    $args = @($min, $max, $flipX, $flipY, [single]0, [UnityEngine.Vector2]::zero)
    if (!$layout.Invoke($null, $args)) {
        throw 'Expected an asymmetric visible sprite to fit.'
    }

    $scale = $args[4]
    $center = $args[5]
    $expectedWorldX = $center.x + $scale * ($min.x + $max.x) * $(if ($flipX) { -0.5 } else { 0.5 })
    $expectedWorldBase = $center.y + $scale * $(if ($flipY) { -$max.y } else { $min.y })
    if ([Math]::Abs($expectedWorldX) -gt 0.0001 -or [Math]::Abs($expectedWorldBase - 2.92) -gt 0.0001) {
        throw 'Mirroring or resizing moved the preview away from the top of the station.'
    }

    $width = $scale * ($max.x - $min.x)
    $height = $scale * ($max.y - $min.y)
    if ($width -gt 0.9601 -or $height -gt 0.7201) {
        throw 'Preview exceeds its display area.'
    }
}

$volcanoMin = [UnityEngine.Vector2]::new(-1.65, -0.35)
$volcanoMax = [UnityEngine.Vector2]::new(1.05, 2.75)
$ventMin = [UnityEngine.Vector2]::new(-2, 0)
$ventMax = [UnityEngine.Vector2]::new(4, 1)
Verify-Layout $volcanoMin $volcanoMax $false $false
Verify-Layout $volcanoMin $volcanoMax $true $true
Verify-Layout $ventMin $ventMax $true $false

$empty = [UnityEngine.Vector2]::zero
if ($layout.Invoke($null, @($empty, $empty, $false, $false, [single]0, $empty))) {
    throw 'Empty frame unexpectedly accepted.'
}
Write-Output 'PASS: actual Unity vectors preserve preview size, mount and centering across shapes and flips.'
