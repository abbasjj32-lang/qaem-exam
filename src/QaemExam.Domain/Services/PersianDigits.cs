using System.Globalization;
namespace QaemExam.Domain.Services;
public static class PersianDigits
{
    private const string Persian = "۰۱۲۳۴۵۶۷۸۹";
    public static string ToPersian(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var chars = value.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
            if (chars[i] is >= '0' and <= '9') chars[i] = Persian[chars[i] - '0'];
            else if (chars[i] is >= '٠' and <= '٩') chars[i] = Persian[chars[i] - '٠'];
        return new string(chars);
    }
    public static string ToLatin(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var chars = value.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
            if (chars[i] is >= '۰' and <= '۹') chars[i] = (char)('0' + chars[i] - '۰');
            else if (chars[i] is >= '٠' and <= '٩') chars[i] = (char)('0' + chars[i] - '٠');
            else if (chars[i] == '٫') chars[i] = '.';
            else if (chars[i] == '،') chars[i] = ',';
        return new string(chars);
    }
    public static string FormatMark(decimal mark) =>
        ToPersian(mark.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', '/'));

    public static bool TryParseMark(string value, out decimal mark)
    {
        ArgumentNullException.ThrowIfNull(value);
        var normalized = ToLatin(value.Trim()).Replace('/', '.');
        const NumberStyles styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        return decimal.TryParse(normalized, styles, CultureInfo.InvariantCulture, out mark)
            && IsValidMark(mark);
    }

    public static bool IsValidMark(decimal mark) => mark >= 0m && mark % 0.25m == 0m;
}
