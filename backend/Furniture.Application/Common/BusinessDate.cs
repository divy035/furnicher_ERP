namespace Furniture.Application.Common;

/// <summary>
/// "Today" for the business. The shop is in India, so the business day follows
/// Indian Standard Time (UTC+5:30) — not the server's clock, which may be in UTC.
/// Without this, an entry made at 2 a.m. IST could be dated "yesterday".
/// </summary>
public static class BusinessDate
{
    private static readonly TimeZoneInfo IndiaTimeZone = FindIndiaTimeZone();

    public static DateOnly Today(TimeProvider clock) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), IndiaTimeZone).DateTime);

    private static TimeZoneInfo FindIndiaTimeZone()
    {
        // "Asia/Kolkata" works on Linux and modern Windows; "India Standard Time" is the Windows name.
        foreach (var id in new[] { "Asia/Kolkata", "India Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }
        // IST has no daylight saving, so a fixed offset is always correct.
        return TimeZoneInfo.CreateCustomTimeZone("IST", TimeSpan.FromMinutes(330), "India Standard Time", "IST");
    }
}
