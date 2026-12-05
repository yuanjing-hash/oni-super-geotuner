param(
    [Parameter(Mandatory = $true)][string]$GameManaged,
    [Parameter(Mandatory = $true)][string]$ModAssembly
)
$ErrorActionPreference = 'Stop'
foreach ($file in 'UnityEngine.SharedInternalsModule.dll', 'UnityEngine.CoreModule.dll',
    'Assembly-CSharp-firstpass.dll', 'Assembly-CSharp.dll') {
    [Reflection.Assembly]::LoadFrom((Join-Path $GameManaged $file)) | Out-Null
}
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $ModAssembly).Path)
$recipes = $assembly.GetType('OniSuperGeotuner.ActivationMaterials', $true)
$fixed = $recipes.GetMethod('TryGetFixedRecipe', [Reflection.BindingFlags]'Static, NonPublic')
foreach ($row in @(
    @([SimHashes]::Magma, [SimHashes]::Ceramic, 500),
    @([SimHashes]::Steam, [SimHashes]::BleachStone, 300),
    @([SimHashes]::SaltWater, [SimHashes]::Salt, 600),
    @([SimHashes]::Hydrogen, [SimHashes]::Diamond, 150),
    @([SimHashes]::Methane, [SimHashes]::Polypropylene, 400),
    @([SimHashes]::SuperCoolant, [SimHashes]::Diamond, 250)
)) {
    $args = [object[]]@($row[0], [SimHashes]0, [single]0)
    if (!$fixed.Invoke($null, $args) -or $args[1] -ne $row[1] -or $args[2] -ne $row[2]) {
        throw "Unexpected activation recipe for $($row[0])."
    }
}

$assets = Join-Path (Split-Path -Parent $GameManaged) 'StreamingAssets/elements'
$liquids = Get-Content -LiteralPath (Join-Path $assets 'liquid.yaml') -Raw
$solids = Get-Content -LiteralPath (Join-Path $assets 'solid.yaml') -Raw
foreach ($pair in @(
    @('MoltenAluminum', 'Aluminum'),
    @('MoltenSteel', 'Steel'),
    @('MoltenGlass', 'Glass'),
    @('MoltenNiobium', 'Niobium'),
    @('LiquidSulfur', 'Sulfur')
)) {
    $product = [Enum]::Parse([SimHashes], $pair[0])
    $args = [object[]]@($product, [SimHashes]0, [single]0)
    if ($fixed.Invoke($null, $args)) { throw "A fixed recipe masks the cold form of $product." }
    $liquid = [regex]::Match($liquids, "(?ms)^  - elementId: $product\r?\n.*?(?=^  - elementId: |\z)").Value
    $solid = [regex]::Match($solids, "(?ms)^  - elementId: $($pair[1])\r?\n.*?(?=^  - elementId: |\z)").Value
    $temperature = [regex]::Match($liquid, '(?m)^    lowTemp: (\d+(?:\.\d+)?)\s*$')
    if (!$temperature.Success -or [double]$temperature.Groups[1].Value -lt 323.15 -or
        $liquid -notmatch "(?m)^    lowTempTransitionTarget: $($pair[1])\s*$" -or
        $solid -notmatch '(?m)^    state: Solid\s*$' -or $solid -match 'HideFromSpawnTool') {
        throw "Installed element data does not supply a deliverable cooled form of $product."
    }
}
Write-Output 'PASS: six compiled fixed activation recipes and five cooled products against actual game data.'
