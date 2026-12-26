using AmeSync.Qb;

namespace AmeSync.Tests;

public class QbRequestTimeoutTests
{
    [Fact]
    public void A_configured_value_inside_the_range_is_used_as_is()
    {
        Assert.Equal(TimeSpan.FromSeconds(240), QbRequestTimeout.FromConfig(240));
    }

    // A blank or deleted key deserialises to 0. That must not mean "time out
    // immediately" — it would abandon every session on its first request and stop the
    // bridge dead, which is worse than the hang this guard exists to fix.
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void Zero_or_negative_falls_back_to_the_default(int configured)
    {
        Assert.Equal(TimeSpan.FromSeconds(QbRequestTimeout.DefaultSeconds),
                     QbRequestTimeout.FromConfig(configured));
    }

    // The slowest healthy request seen in the field is a ~1,900-row
    // receivepaymenttodeposit read at about 48s, so anything under the floor would cut
    // off legitimate work and poison a perfectly good session.
    [Fact]
    public void A_value_below_the_floor_is_raised_to_it()
    {
        Assert.Equal(TimeSpan.FromSeconds(QbRequestTimeout.MinSeconds), QbRequestTimeout.FromConfig(5));
    }

    [Fact]
    public void A_value_above_the_ceiling_is_capped()
    {
        Assert.Equal(TimeSpan.FromSeconds(QbRequestTimeout.MaxSeconds), QbRequestTimeout.FromConfig(86_400));
    }

    [Fact]
    public void The_bounds_leave_room_for_the_default()
    {
        Assert.InRange(QbRequestTimeout.DefaultSeconds, QbRequestTimeout.MinSeconds, QbRequestTimeout.MaxSeconds);
    }

    // The guard is worthless if one stalled company can block the next for hours.
    [Fact]
    public void The_ceiling_stays_within_half_an_hour()
    {
        Assert.True(QbRequestTimeout.FromConfig(int.MaxValue) <= TimeSpan.FromMinutes(30));
    }
}
