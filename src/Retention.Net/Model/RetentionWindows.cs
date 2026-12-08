namespace Retention;

public static class RetentionWindows
{
    public static TimeSpan Days(this int value) => TimeSpan.FromDays(value);

    public static TimeSpan Hours(this int value) => TimeSpan.FromHours(value);

    public static TimeSpan Minutes(this int value) => TimeSpan.FromMinutes(value);
}
