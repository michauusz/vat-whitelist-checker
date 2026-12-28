namespace VatWhitelist.App;

internal static class PolishCalendar
{
    /// <summary>The list is valid for a day in Poland, also when the computer is somewhere else.</summary>
    public static DateOnly Today(TimeProvider clock)
    {
        var poland = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), poland).DateTime);
    }
}
