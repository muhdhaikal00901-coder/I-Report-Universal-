using System.Globalization;
using ClosedXML.Excel;

namespace MIS.KPI.Helpers;

/// <summary>
/// Cell text that does not depend on the server's language. GetString() writes
/// dates and decimals in the server's own format, so a date stored on an
/// English (UK) or Malaysian server could not be read back by the charts.
/// </summary>
public static class ExcelText
{
    public static string Of(IXLCell cell)
    {
        var value = cell.Value;

        if (value.IsDateTime)
        {
            var date = value.GetDateTime();
            return date.ToString(
                date.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss",
                CultureInfo.InvariantCulture);
        }

        return value.IsNumber
            ? value.GetNumber().ToString(CultureInfo.InvariantCulture)
            : cell.GetString();
    }
}
