using System;
using System.Globalization;

namespace OniSuperGeotuner
{
    internal static class GeotunerText
    {
        internal static bool IsChineseLocale(string code)
        {
            return string.Equals(code, "zh", StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(code) && (code.StartsWith("zh-", StringComparison.OrdinalIgnoreCase) ||
                code.StartsWith("zh_", StringComparison.OrdinalIgnoreCase)));
        }

        internal static string Text(string chinese, string english)
        {
            string code = Localization.GetLocale()?.Code;
            if (string.IsNullOrEmpty(code))
                code = Localization.GetCurrentLanguageCode();
            return IsChineseLocale(code) ? chinese : english;
        }

        internal static string FormatText(string chinese, string english, params object[] arguments) =>
            string.Format(CultureInfo.CurrentCulture, Text(chinese, english), arguments);

        internal static string TuningTitle => Text("超级调谐", "Super Geotuner");

        internal static string FlowText(float kilogramsPerSecond) =>
            kilogramsPerSecond < 0.001f
                ? FormatText("{0:0.###} 克/秒", "{0:0.###} g/s", kilogramsPerSecond * 1000f)
                : FormatText("{0:0.###} 千克/秒", "{0:0.###} kg/s", kilogramsPerSecond);
    }
}
