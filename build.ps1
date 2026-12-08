param(
    [Parameter(Mandatory = $true)][string]$GameManaged,
    [string]$Compiler,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist/oni-super-geotuner')
)
$ErrorActionPreference = 'Stop'
if (!$Compiler) {
    $roslyn = Get-Command csc.exe -ErrorAction SilentlyContinue
    if ($roslyn) { $Compiler = $roslyn.Source }
    else {
        $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
        if (Test-Path -LiteralPath $vswhere) {
            $Compiler = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild `
                -find 'MSBuild\**\Bin\Roslyn\csc.exe' | Select-Object -First 1
        }
    }
}
if (!$Compiler -or !(Test-Path -LiteralPath $Compiler -PathType Leaf)) {
    throw 'Specify a valid Roslyn csc.exe with -Compiler.'
}
$GameManaged = (Resolve-Path -LiteralPath $GameManaged).Path
$assemblyNames = @(
    '0Harmony.dll', 'Assembly-CSharp.dll', 'Assembly-CSharp-firstpass.dll',
    'UnityEngine.CoreModule.dll', 'UnityEngine.UI.dll', 'UnityEngine.UIModule.dll',
    'UnityEngine.TextRenderingModule.dll', 'UnityEngine.AnimationModule.dll',
    'Unity.TextMeshPro.dll', 'netstandard.dll'
)
$references = foreach ($name in $assemblyNames) {
    $file = Join-Path $GameManaged $name
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing game assembly $file" }
    "/reference:$file"
}

$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'OutputDirectory must be fresh. Existing builds are preserved.' }
$versionLine = @(Get-Content -LiteralPath (Join-Path $PSScriptRoot 'mod_info.yaml') |
    Where-Object { $_ -match '^version: [0-9]+\.[0-9]+\.[0-9]+$' })
if ($versionLine.Count -ne 1) { throw 'mod_info.yaml must supply an unambiguous three-part version.' }
$version = $versionLine[0].Substring(9)
$animDirectory = 'anim/assets/oni_super_geotuner'
$animNames = @('oni_super_geotuner.png', 'oni_super_geotuner_build.bytes', 'oni_super_geotuner_anim.bytes')
$animPaths = @($animNames | ForEach-Object { "$animDirectory/$_" })
& python -X utf8 (Join-Path $PSScriptRoot 'art/build_station.py') verify
if ($LASTEXITCODE -ne 0) { throw 'Original station animation verification failed.' }

$copy = Join-Path $output 'copy'
$runtimePath = 'mods/local/OniSuperGeotuner'
$runtime = Join-Path $copy $runtimePath
$checks = Join-Path $output 'checks'
New-Item -ItemType Directory -Force -Path $runtime, $checks | Out-Null

$testExecutable = Join-Path $checks 'TuningRatesTests.exe'
& $Compiler /nologo /target:exe /langversion:7.3 /deterministic+ /warnaserror+ "/out:$testExecutable" `
    (Join-Path $PSScriptRoot 'src/TuningRates.cs') (Join-Path $PSScriptRoot 'tests/TuningRatesTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Rate fixture compilation failed.' }
& $testExecutable
if ($LASTEXITCODE -ne 0) { throw 'Rate fixture failed.' }

$programTest = Join-Path $checks 'TuningProgramTests.exe'
& $Compiler /nologo /target:exe /langversion:7.3 /deterministic+ /warnaserror+ "/out:$programTest" `
    (Join-Path $PSScriptRoot 'src/TuningRates.cs') (Join-Path $PSScriptRoot 'src/TuningProgramMath.cs') `
    (Join-Path $PSScriptRoot 'src/SuperTunerProgram.cs') (Join-Path $PSScriptRoot 'tests/TuningProgramTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Tuning program fixture compilation failed.' }
& $programTest
if ($LASTEXITCODE -ne 0) { throw 'Tuning program fixture failed.' }

$dll = Join-Path $runtime 'OniSuperGeotuner.dll'
$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' -File |
    Sort-Object Name | ForEach-Object FullName)
& $Compiler /nologo /target:library /langversion:7.3 /deterministic+ /optimize+ /warnaserror+ `
    "/out:$dll" @references @sources
if ($LASTEXITCODE -ne 0) { throw 'Super Geotuner compilation failed.' }
$runtimeFiles = @('OniSuperGeotuner.dll', 'mod.yaml', 'mod_info.yaml', 'LICENSE.txt', 'SOURCE-LICENSE.txt') + $animPaths
$textPaths = @{
    'mod.yaml' = "$runtimePath/mod.yaml"
    'mod_info.yaml' = "$runtimePath/mod_info.yaml"
    'LICENSE' = "$runtimePath/LICENSE.txt"
    'SOURCE-LICENSE.txt' = "$runtimePath/SOURCE-LICENSE.txt"
    'docs/install.txt' = '使用说明.txt'
}
$utf8 = [Text.UTF8Encoding]::new($false, $true)
foreach ($source in $textPaths.Keys) {
    $text = [IO.File]::ReadAllText((Join-Path $PSScriptRoot $source), $utf8)
    # Keep packaged text identical between a Git archive and a Windows checkout.
    [IO.File]::WriteAllText((Join-Path $copy $textPaths[$source]), ($text -replace '\r\n', "`n"), $utf8)
}
$runtimeAnimDirectory = Join-Path $runtime $animDirectory
New-Item -ItemType Directory -Force -Path $runtimeAnimDirectory | Out-Null
foreach ($path in $animPaths) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $path) -Destination $runtimeAnimDirectory
}
$archive = Join-Path $output "oni-super-geotuner-v$version.zip"
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($copy, $archive)
$expected = @($runtimeFiles | ForEach-Object { "$runtimePath/$_" }) + '使用说明.txt'
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    $actual = @($zip.Entries | ForEach-Object { $_.FullName.Replace('\','/') })
    if ($actual.Count -ne $expected.Count -or @(Compare-Object $expected $actual).Count -ne 0) {
        throw 'Unexpected installation package contents.'
    }
    foreach ($entry in $zip.Entries) {
        $stream = $entry.Open()
        try { $digest = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
        finally { $stream.Dispose() }
        if ($digest -ne (Get-FileHash -LiteralPath (Join-Path $copy $entry.FullName) -Algorithm SHA256).Hash) {
            throw "ZIP mismatch: $($entry.FullName)"
        }
    }
}
finally { $zip.Dispose() }
$digest = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -Encoding ASCII -LiteralPath "$archive.sha256" -Value ($digest + '  ' + [IO.Path]::GetFileName($archive))
Write-Output "$archive ($digest)"
