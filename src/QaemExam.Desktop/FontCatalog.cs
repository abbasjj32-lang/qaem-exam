using System.Windows.Media;

namespace QaemExam.Desktop;

public static class FontCatalog
{
    public static IReadOnlyList<string> GetInstalledFonts()
    {
        return Fonts.SystemFontFamilies
            .Select(family => family.Source)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    public static string ChoosePersianDefault(IReadOnlyCollection<string>? installed = null)
    {
        var fonts = installed ?? GetInstalledFonts();
        if (fonts.Contains("B Nazanin", StringComparer.CurrentCultureIgnoreCase))
            return fonts.First(name => string.Equals(name, "B Nazanin", StringComparison.CurrentCultureIgnoreCase));

        if (fonts.Contains("Tahoma", StringComparer.CurrentCultureIgnoreCase))
            return fonts.First(name => string.Equals(name, "Tahoma", StringComparison.CurrentCultureIgnoreCase));

        return fonts.FirstOrDefault() ?? "Tahoma";
    }
}
