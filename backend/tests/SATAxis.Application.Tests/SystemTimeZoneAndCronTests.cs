using SATAxis.Application.Configuration;

namespace SATAxis.Application.Tests;

public sealed class SystemTimeZoneAndCronTests
{
    [Fact]
    public void BuenosAiresLocalTimeIsStoredAsUtcAndReturnsToTheSameWallClock()
    {
        var timeZone = FindTimeZone("Argentina Standard Time", "America/Argentina/Buenos_Aires");
        var local = new DateTime(2028, 1, 3, 10, 0, 0, DateTimeKind.Unspecified);

        var resolved = SystemTimeZoneConversion.ResolveLocal(local, timeZone);

        Assert.Equal(new DateTimeOffset(2028, 1, 3, 13, 0, 0, TimeSpan.Zero), resolved.OccursAtUtc);
        Assert.Equal(local, SystemTimeZoneConversion.ToSystemTime(resolved.OccursAtUtc, timeZone).DateTime);
    }

    [Fact]
    public void InvalidDaylightSavingTimeAdvancesToTheFirstValidMinute()
    {
        var timeZone = FindTimeZone("Eastern Standard Time", "America/New_York");

        var resolved = SystemTimeZoneConversion.ResolveLocal(new DateTime(2028, 3, 12, 2, 30, 0), timeZone);

        Assert.Equal(new DateTime(2028, 3, 12, 3, 0, 0), resolved.LocalDateTime);
        Assert.Equal(new DateTimeOffset(2028, 3, 12, 7, 0, 0, TimeSpan.Zero), resolved.OccursAtUtc);
    }

    [Fact]
    public void AmbiguousDaylightSavingTimeUsesTheFirstChronologicalOccurrence()
    {
        var timeZone = FindTimeZone("Eastern Standard Time", "America/New_York");

        var resolved = SystemTimeZoneConversion.ResolveLocal(new DateTime(2028, 11, 5, 1, 30, 0), timeZone);

        Assert.Equal(new DateTimeOffset(2028, 11, 5, 5, 30, 0, TimeSpan.Zero), resolved.OccursAtUtc);
    }

    [Fact]
    public void MissingOrInvalidConfigurationFailsClosed()
    {
        Assert.Throws<InvalidTimeZoneException>(() => SystemTimeZoneConversion.Resolve(null));
        Assert.Throws<InvalidTimeZoneException>(() => SystemTimeZoneConversion.Resolve("Zona inexistente de SATAxis"));
    }

    [Fact]
    public void WindowsTimeZoneCanBeExposedAsIanaForTheBrowser()
    {
        var timeZone = FindTimeZone("Argentina Standard Time", "America/Argentina/Buenos_Aires");

        var ianaId = SystemTimeZoneConversion.ToIanaId(timeZone);

        Assert.Contains('/', ianaId);
    }

    [Fact]
    public void CronUsesTheGeneralCalendarButReturnsUtc()
    {
        var timeZone = FindTimeZone("Argentina Standard Time", "America/Argentina/Buenos_Aires");

        var next = SystemCronSchedule.GetNextOccurrence(
            "0 10 * * MON",
            new DateTimeOffset(2028, 1, 2, 14, 0, 0, TimeSpan.Zero),
            timeZone);

        Assert.Equal(new DateTimeOffset(2028, 1, 3, 13, 0, 0, TimeSpan.Zero), next);
    }

    [Theory]
    [InlineData("0 10 * * MON", "2028-01-03T13:00:00+00:00")]
    [InlineData("0 10 * * 1", "2028-01-03T13:00:00+00:00")]
    [InlineData("0 10 * * MON#2", "2028-01-10T13:00:00+00:00")]
    [InlineData("0 10 1 1,4,7,10 *", "2028-04-01T13:00:00+00:00")]
    public void CronSupportsTheStoredExtendedForms(
        string expression,
        string expectedUtc
    )
    {
        var timeZone = FindTimeZone("Argentina Standard Time", "America/Argentina/Buenos_Aires");
        var after = new DateTimeOffset(2028, 1, 1, 14, 0, 0, TimeSpan.Zero);

        var next = SystemCronSchedule.GetNextOccurrence(expression, after, timeZone);

        Assert.Equal(DateTimeOffset.Parse(expectedUtc), next);
    }

    [Theory]
    [InlineData("0 10 * *")]
    [InlineData("60 10 * * *")]
    [InlineData("0 24 * * *")]
    [InlineData("0 10 * * 1-7")]
    public void InvalidCronFailsExplicitly(string expression)
    {
        Assert.Throws<InvalidOperationException>(() => SystemCronSchedule.GetNextOccurrence(expression, DateTimeOffset.UtcNow, TimeZoneInfo.Utc));
    }

    [Fact]
    public void CronComparisonKeepsFivePositionsAndIgnoresOrderWithinEachField()
    {
        const string original = "10,20 8,16 1,5 1,4 MON#2,FRIL";
        const string permutation = "20,10 16,8 5,1 4,1 FRIL,MON#2";
        SystemCronSchedule.Validate(original);
        SystemCronSchedule.Validate(permutation);
        Assert.True(SystemCronSchedule.Equivalent(original, permutation));
        Assert.False(SystemCronSchedule.Equivalent(original, "8,16 10,20 1,5 1,4 MON#2,FRIL"));
        Assert.False(SystemCronSchedule.Equivalent(original, "10,20 8,16 1,5 1,4 MON#3,FRIL"));
    }

    [Theory]
    [InlineData("0 8 * * MON,MON")]
    [InlineData("0 8 * * SUN,7")]
    [InlineData("*,invalid 8 * * MON")]
    [InlineData("0,,10 8 * * MON")]
    [InlineData("0-incorrecto 8 * * MON")]
    [InlineData("*/incorrecto 8 * * MON")]
    public void CronValidationChecksEveryAlternative(string expression)
    {
        Assert.Throws<InvalidOperationException>(() => SystemCronSchedule.Validate(expression));
    }

    private static TimeZoneInfo FindTimeZone(params string[] ids)
    {
        foreach (var id in ids)
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
        }
        throw new InvalidOperationException($"No se encontró ninguna zona horaria de prueba: {string.Join(", ", ids)}.");
    }
}
