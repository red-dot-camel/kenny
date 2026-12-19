using System.Globalization;
using Kenny.Core.Configuration;
using Microsoft.Extensions.Options;

namespace Kenny.Web;

/// <summary>Shows dates and times in the formats of <see cref="DisplayOptions"/>, in the server's local time zone.</summary>
public sealed class DateDisplay(IOptionsMonitor<KennyOptions> options, TimeProvider time)
{
    // Read on each call: the formats can change on the settings page.
    DisplayOptions Display => options.CurrentValue.Display;

    /// <summary>The date alone, such as 26.12.2026.</summary>
    public string Date(DateTimeOffset moment) =>
        Local(moment).ToString(Display.DateFormat, CultureInfo.InvariantCulture);

    /// <summary>Date and time, such as 26.12.2026 14:05.</summary>
    public string DateTime(DateTimeOffset moment) =>
        Date(moment) + " " + Local(moment).ToString(Display.TimeFormat, CultureInfo.InvariantCulture);

    DateTimeOffset Local(DateTimeOffset moment) => TimeZoneInfo.ConvertTime(moment, time.LocalTimeZone);
}
