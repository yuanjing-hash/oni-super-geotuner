param(
    [Parameter(Mandatory = $true)][string]$GameManaged,
    [Parameter(Mandatory = $true)][string]$ModAssembly
)

$ErrorActionPreference = 'Stop'
foreach ($name in '0Harmony', 'UnityEngine.CoreModule', 'UnityEngine.SharedInternalsModule',
    'UnityEngine.UI', 'UnityEngine.UIModule', 'UnityEngine.TextRenderingModule', 'UnityEngine.AnimationModule',
    'Unity.TextMeshPro', 'Assembly-CSharp-firstpass', 'Assembly-CSharp') {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $GameManaged "$name.dll"))
}
$mod = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $ModAssembly).Path)
$nonPublicStatic = [Reflection.BindingFlags]'Static, NonPublic'
$nonPublicInstance = [Reflection.BindingFlags]'Instance, NonPublic'
$localeField = [Localization].GetField('sLocale', $nonPublicStatic)
$codeField = [Localization+Locale].GetField('mCode', $nonPublicInstance)
$locale = [Runtime.Serialization.FormatterServices]::GetUninitializedObject([Localization+Locale])
$savedLocale = $localeField.GetValue($null)
$text = $mod.GetType('OniSuperGeotuner.GeotunerText', $true)
$selectChinese = $text.GetMethod('IsChineseLocale', $nonPublicStatic)
$textPicker = $text.GetMethod('Text', $nonPublicStatic)
$config = $mod.GetType('OniSuperGeotuner.SuperTunerConfig', $true)
$registerStrings = $config.GetMethod('RegisterStrings', $nonPublicStatic)
$status = $mod.GetType('OniSuperGeotuner.GeyserTuningStatus', $true)
$buildLabel = $status.GetMethod('BuildLabel', $nonPublicStatic)
$statusEnum = $status.GetNestedType('State', [Reflection.BindingFlags]::NonPublic)
$restore = [Runtime.Serialization.FormatterServices]::GetUninitializedObject(
    $mod.GetType('OniSuperGeotuner.SuperTunerRestoreNativeButton', $true))
$erupt = [Runtime.Serialization.FormatterServices]::GetUninitializedObject(
    $mod.GetType('OniSuperGeotuner.SuperTunerForceEruptionButton', $true))
$controls = $mod.GetType('OniSuperGeotuner.SuperTunerControls', $true)
$parameter = $controls.GetNestedType('Parameter', [Reflection.BindingFlags]::NonPublic)
$sliderType = $controls.GetNestedType('ProgramSlider', [Reflection.BindingFlags]::NonPublic)
$sliderCtor = $sliderType.GetConstructors($nonPublicInstance) | Select-Object -First 1
$rest = $sliderCtor.Invoke(@($null, [Enum]::Parse($parameter, 'Rest')))

function Expect($actual, $expected, [string]$label) {
    if ($actual -cne $expected) {
        throw "$label should be '$expected', got '$actual'."
    }
}

try {
    foreach ($code in @($null, '', 'en', 'fr-CA', 'zhang')) {
        Expect ($selectChinese.Invoke($null, @($code))) $false "English fallback for '$code'"
    }
    foreach ($code in 'zh', 'zh_klei', 'ZH-cn', 'zh-Hant') {
        Expect ($selectChinese.Invoke($null, @($code))) $true "Chinese locale '$code'"
    }

    $localeField.SetValue($null, $locale)
    foreach ($language in @(
        @{Code='en'; Name='Super Geotuner'; Effect='Once commissioned'; Slider='Eruption Controls';
            Restore='Restore Natural Operation'; Erupt='Erupt Now'; Rest='indefinite dormancy'; Status='Indefinitely Dormant'; Unit='kg/s'},
        @{Code='zh_klei'; Name='超级调谐仪'; Effect='激活后'; Slider='喷发控制';
            Restore='恢复原版'; Erupt='立即喷发'; Rest='无限休眠'; Status='无限休眠'; Unit='千克/秒'},
        @{Code='fr-CA'; Name='Super Geotuner'; Effect='Once commissioned'; Slider='Eruption Controls';
            Restore='Restore Natural Operation'; Erupt='Erupt Now'; Rest='indefinite dormancy'; Status='Indefinitely Dormant'; Unit='kg/s'}
    )) {
        $codeField.SetValue($locale, $language.Code)
        [void]$registerStrings.Invoke($null, @())
        Expect ([string][Strings]::Get('STRINGS.BUILDINGS.PREFABS.ONISUPERGEOTUNER.NAME')) (
            $language.Name) "Building name for $($language.Code)"
        if (![string]::IsNullOrEmpty($language.Effect) -and
            -not ([string][Strings]::Get('STRINGS.BUILDINGS.PREFABS.ONISUPERGEOTUNER.EFFECT')).StartsWith($language.Effect)) {
            throw "Unexpected building effect for $($language.Code)."
        }
        Expect ([string][Strings]::Get('STRINGS.UI.SIDESCREENS.ONISUPERGEOTUNER.PROGRAM')) (
            $language.Slider) "Slider section for $($language.Code)"
        Expect $restore.SidescreenButtonText $language.Restore "Restore action for $($language.Code)"
        Expect $erupt.SidescreenButtonText $language.Erupt "Immediate eruption for $($language.Code)"
        if (!$rest.GetSliderTooltip(0).Contains($language.Rest)) {
            throw "Unexpected rest tooltip for $($language.Code)."
        }
        $label = $buildLabel.Invoke($null, @([Enum]::Parse($statusEnum, 'InfiniteRest'), [single]2.5, $null))
        if (!$label.Contains($language.Status) -or !$label.Contains($language.Unit)) {
            throw "Unexpected status or mass unit for $($language.Code)."
        }
    }

    $localeField.SetValue($null, $null)
    $preference = [Localization]::GetCurrentLanguageCode()
    $expected = if ($selectChinese.Invoke($null, @($preference))) { '中文' } else { 'English' }
    Expect ($textPicker.Invoke($null, @('中文','English'))) $expected 'Fallback to native language selection when no locale is loaded'
}
finally {
    $localeField.SetValue($null, $savedLocale)
}

Write-Output 'PASS: compiled 0.2.2 building strings, sliders, buttons and status follow the native Chinese/English locale; other locales and absent locale fall back correctly.'