using Xunit;

namespace ElementIV.Tests;

/// <summary>The checks of the Stream Deck plugin's volume arithmetic, carried over one for one.</summary>
public class VolumeTests
{
    [Fact]
    public void A_step_stops_at_the_ceiling_and_at_the_floor()
    {
        Assert.Equal(6, Volume.NextStep(-40, 6, 0));
        Assert.Equal(3, Volume.NextStep(-3, 8, 0));
        Assert.Equal(0, Volume.NextStep(5, 3, 0)); // above the ceiling: no further up
        Assert.Equal(-3, Volume.NextStep(5, -3, 0)); // but down
        Assert.Equal(10, Volume.NextStep(-20, 25, 0)); // 10 dB per command
        Assert.Equal(-2.5, Volume.NextStep(-125, -10, 0));
    }

    [Fact]
    public void There_is_never_a_step_from_an_unknown_level()
    {
        Assert.Equal(0, Volume.NextStep(double.NaN, 5, 0));
        Assert.True(double.IsNaN(Volume.Preview(double.NaN, 5, 0)));
    }

    [Fact]
    public void Whatever_the_level_the_turn_and_the_ceiling_no_step_goes_above_the_ceiling_and_the_steps_add_up_to_the_preview()
    {
        var random = new Random(20261213);
        double Half(double a, double b) => Volume.RoundHalf(a + random.NextDouble() * (b - a)) + 0.0;
        for (var i = 0; i < 20_000; i++)
        {
            double start = Half(-127.5, 14), want = Half(-60, 60), ceiling = Half(-60, 14);
            double level = start, left = want;
            for (double d; (d = Volume.NextStep(level, left, ceiling)) != 0; left -= d)
            {
                Assert.True(Math.Abs(d) <= 10 && d * 2 == Math.Floor(d * 2));
                level += d;
                Assert.True(d < 0 || level <= ceiling, $"{start} + {want} with ceiling {ceiling}: {level}");
                Assert.True(level >= -127.5);
            }
            Assert.Equal(Volume.Preview(start, want, ceiling), level);
        }
    }

    [Theory]
    [InlineData("-45", -45.0)]
    [InlineData("45", -45.0)]
    [InlineData("−45", -45.0)]
    [InlineData(" -42,5 ", -42.5)]
    [InlineData("-42.7", -42.5)]
    [InlineData("0", 0.0)]
    [InlineData("-30 dB", -30.0)]
    public void A_typed_level_is_attenuation(string text, double level) => Assert.Equal(level, Volume.ParseTarget(text));

    [Theory]
    [InlineData("")]
    [InlineData("loud")]
    [InlineData("-")]
    [InlineData(null)]
    [InlineData("-200")]
    public void What_is_not_a_level_is_not_taken_for_one(string? text) => Assert.Null(Volume.ParseTarget(text));

    [Fact]
    public void Zero_is_zero_not_minus_zero() => Assert.False(double.IsNegative(Volume.ParseTarget("0")!.Value));

    [Fact]
    public void Deltas_are_whole_half_decibels_toward_zero_and_ten_at_most()
    {
        Assert.Equal(2.5, Volume.ClampDelta(2.9));
        Assert.Equal(-2.5, Volume.ClampDelta(-2.9));
        Assert.Equal(10, Volume.ClampDelta(31));
        Assert.Equal(-10, Volume.ClampDelta(-31));
        Assert.Equal(0, Volume.ClampDelta(double.PositiveInfinity));
    }

    [Theory]
    [InlineData(-32.0, "−32.0")]
    [InlineData(0.0, "0.0")]
    [InlineData(3.5, "+3.5")]
    [InlineData(-127.5, "−127.5")]
    public void Levels_read_with_one_decimal_and_a_real_minus_sign(double level, string text) => Assert.Equal(text, Volume.Format(level));

    [Fact]
    public void A_bar_runs_from_the_floor_to_its_top()
    {
        Assert.Equal(0, Volume.Fraction(-100));
        Assert.Equal(0.6, Volume.Fraction(-32), 3);
        Assert.Equal(1, Volume.Fraction(5));
        Assert.Equal(-32, Volume.AtFraction(0.6));
        Assert.Equal(-40, Volume.AtFraction(0.5, top: 0));
        Assert.Equal(-45, Volume.AtFraction(0.5, top: -10));
    }

    [Theory]
    [InlineData(-32, null, 1, 0, -31)]     // one notch
    [InlineData(-32, -30.0, 1, 0, -29)]    // on top of what is still coming
    [InlineData(-32, -27.0, 5, 0, -26)]    // never more than the lead ahead of what is heard
    [InlineData(-32, null, 100, 0, -26)]
    [InlineData(-3, null, 6, 0, 0)]        // nor above the ceiling
    [InlineData(-3, -1.0, 6, -2, -2)]
    [InlineData(2, null, 1, 0, 2)]         // a level above the ceiling is left where it is
    [InlineData(-32, -40.0, 1, 0, -31)]    // a target that is behind us is forgotten
    [InlineData(-32, null, -5, 0, -32)]    // this is not for turning down
    [InlineData(-32, null, double.NaN, 0, -32)]
    public void Upward_turns_add_up_but_stay_within_reach(double level, double? pending, double turn, double ceiling, double expected) =>
        Assert.Equal(expected, Volume.RiseTarget(level, pending, turn, ceiling));
}
