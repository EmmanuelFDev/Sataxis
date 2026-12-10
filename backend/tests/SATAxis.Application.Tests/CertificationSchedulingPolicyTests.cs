using SATAxis.Application.Certification;

namespace SATAxis.Application.Tests;

public sealed class CertificationSchedulingPolicyTests
{
    [Fact]
    public void MissingExecutionModeDefaultsToRunNow()
    {
        var executionMode = CertificationSchedulingPolicy.NormalizeExecutionMode(null);

        Assert.Equal(
            CertificationSchedulingPolicy.RunNow,
            executionMode
        );
    }

    [Fact]
    public void OnlyCanonicalExecutionModesAreSupported()
    {
        Assert.True(CertificationSchedulingPolicy.IsSupportedExecutionMode(
            CertificationSchedulingPolicy.RunNow
        ));
        Assert.True(CertificationSchedulingPolicy.IsSupportedExecutionMode(
            CertificationSchedulingPolicy.ScheduleOnce
        ));
        Assert.True(CertificationSchedulingPolicy.IsSupportedExecutionMode(
            CertificationSchedulingPolicy.Recurring
        ));
        Assert.False(CertificationSchedulingPolicy.IsSupportedExecutionMode(
            "recurring"
        ));
        Assert.False(CertificationSchedulingPolicy.IsSupportedExecutionMode(
            string.Empty
        ));
    }

    [Fact]
    public void CurrentAndFutureMinutesAreAcceptedAndPreviousMinuteIsRejected()
    {
        var utcNow = new DateTimeOffset(
            2028,
            5,
            17,
            14,
            30,
            45,
            TimeSpan.Zero
        );

        Assert.True(CertificationSchedulingPolicy.IsCurrentOrFutureUtcMinute(
            new DateTimeOffset(
                2028,
                5,
                17,
                14,
                30,
                0,
                TimeSpan.Zero
            ),
            utcNow
        ));
        Assert.True(CertificationSchedulingPolicy.IsCurrentOrFutureUtcMinute(
            new DateTimeOffset(
                2028,
                5,
                17,
                14,
                31,
                0,
                TimeSpan.Zero
            ),
            utcNow
        ));
        Assert.False(CertificationSchedulingPolicy.IsCurrentOrFutureUtcMinute(
            new DateTimeOffset(
                2028,
                5,
                17,
                14,
                29,
                59,
                TimeSpan.Zero
            ),
            utcNow
        ));
    }
}
