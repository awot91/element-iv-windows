using Xunit;

namespace ElementIV.Tests;

/// <summary>
/// What is remembered for a second press of a mode: how the amp was set before modes were
/// picked, as far as modes have changed it. Plain values in, plain values out.
/// </summary>
public class HomeTests
{
    /// <summary>The user's own setup: headphones on USB, the speakers waiting at −20 with loudness on.</summary>
    private static readonly Setup Desk = new()
    {
        Output = Output.Headphones, Input = Input.Usb, Led = true,
        Headphones = new() { ProfileId = "1", LevelDb = -25 },
        Speakers = new() { ProfileId = "3", LevelDb = -20, Loudness = true },
    };

    private static readonly Mode Game = new() { Name = "Game", Symbol = ModeSymbol.Game, Input = Input.Optical, Output = Output.Speakers };

    [Fact]
    public void What_a_mode_changed_is_remembered_and_nothing_else()
    {
        var after = Desk with { Output = Output.Speakers, Input = Input.Optical };
        var home = new Home().With(Desk, after, Game);
        Assert.Equal((Output.Headphones, Input.Usb, (bool?)null), (home.Output, home.Input, home.Led));
        Assert.Equal(new HomeOutput { LevelDb = -25 }, home.Headphones); // they were left: where they were is where they come back to
        Assert.True(home.Speakers.IsEmpty); // nothing of theirs was touched
        Assert.Equal(Game with { Name = "", Symbol = default }, home.Via); // the mode goes by what it sets, not by what it is called
        Assert.False(home.IsEmpty);
    }

    [Fact]
    public void Of_several_modes_in_a_row_the_earliest_value_is_the_one_from_before()
    {
        var game = Desk with { Output = Output.Speakers, Input = Input.Optical };
        var movies = game with { Led = false, Speakers = game.Speakers with { Loudness = false, LevelDb = -35 } };
        var music = movies with { Output = Output.Headphones, Input = Input.Usb, Headphones = movies.Headphones with { ProfileId = "0", LevelDb = -40, Crossfeed = true } };
        var last = new Mode { Input = Input.Usb, Output = Output.Headphones, ProfileId = "0" };

        var home = new Home().With(Desk, game, Game).With(game, movies, new Mode { Led = Switch.Off }).With(movies, music, last);
        Assert.Equal((Output.Headphones, Input.Usb, true), (home.Output, home.Input, home.Led)); // not the speakers and the optical input that Music found
        Assert.Equal(new HomeOutput { ProfileId = "1", LevelDb = -25, Crossfeed = false }, home.Headphones); // −25, not the −40 of the mode before
        Assert.Equal(new HomeOutput { LevelDb = -20, Loudness = true }, home.Speakers);
        Assert.Equal(last, home.Via);
    }

    [Fact]
    public void The_level_that_the_last_mode_put_its_own_in_place_of_is_kept_apart_and_only_for_that_mode()
    {
        // Night on the headphones that are live: −25 becomes −45.
        var night = new Mode { Name = "Night", VolumeDb = -45, Led = Switch.Off };
        var quiet = Desk with { Led = false, Headphones = Desk.Headphones with { LevelDb = -45 } };
        var home = new Home().With(Desk, quiet, night);
        Assert.Equal(new OwnLevel(Output.Headphones, -25), home.Own);
        Assert.Equal(-25, home.Headphones.LevelDb); // and among what was changed, like everything else

        // The next mode has no level: what is kept apart is about the last mode, so it is gone. The rest stays.
        var next = home.With(quiet, quiet with { Input = Input.Optical }, new Mode { Input = Input.Optical });
        Assert.Null(next.Own);
        Assert.Equal(-25, next.Headphones.LevelDb);

        // A mode with a level of its own that finds the output at that level has put nothing in place of anything.
        Assert.Null(new Home().With(quiet, quiet with { Led = true }, night with { Led = Switch.On }).Own);
        // Headphones that were turned down because they came on, by a mode without a level: not a level of the mode's own.
        var speakers = Desk with { Output = Output.Speakers };
        var cameOn = Desk with { Headphones = Desk.Headphones with { LevelDb = -40 } };
        Assert.Null(new Home().With(speakers, cameOn, new Mode { Output = Output.Headphones }).Own);
        // It is for the output the mode ends on.
        var toSpeakers = new Mode { Output = Output.Speakers, VolumeDb = -30 };
        Assert.Equal(new OwnLevel(Output.Speakers, -20), new Home().With(Desk, speakers with { Speakers = Desk.Speakers with { LevelDb = -30 } }, toSpeakers).Own);
    }

    [Fact]
    public void A_level_nobody_has_asked_the_amp_for_is_not_remembered()
    {
        var unknown = Desk with { Headphones = Desk.Headphones with { LevelDb = null } };
        var home = new Home().With(unknown, unknown with { Output = Output.Speakers }, Game);
        Assert.Null(home.Headphones.LevelDb);
        // Known before and not after, or the other way round: no telling whether it changed.
        Assert.Null(new Home().With(Desk, unknown, Game).Headphones.LevelDb);
        Assert.Null(new Home().With(unknown, Desk, Game).Headphones.LevelDb);
    }

    [Fact]
    public void An_output_without_an_active_profile_before_has_none_to_go_back_to()
    {
        var bare = Desk with { Speakers = Desk.Speakers with { ProfileId = null } };
        var home = new Home().With(bare, bare with { Speakers = bare.Speakers with { ProfileId = "3" } }, new Mode { ProfileId = "3" });
        Assert.Null(home.Speakers.ProfileId);
        Assert.True(home.IsEmpty);
    }

    [Fact]
    public void A_press_leads_back_only_when_it_would_find_nothing_to_set()
    {
        // Day and Night differ in their level and in nothing else, so on the speakers both are in use.
        var day = new Mode { Name = "Day", Symbol = ModeSymbol.Music, Output = Output.Speakers, VolumeDb = -25 };
        var night = new Mode { Name = "Night", Output = Output.Speakers, VolumeDb = -45 };
        var plain = new Mode { Name = "Speakers", Output = Output.Speakers };
        var setLast = day with { Name = "", Symbol = default }; // as it is remembered
        var state = new AmpState { Link = Link.Connected, Output = Output.Speakers, SpeakersDb = -25, BackFrom = setLast };
        Assert.True(day.Matches(state) && night.Matches(state) && plain.Matches(state));

        Assert.True(day.LeadsBack(state));
        Assert.False(night.LeadsBack(state)); // it has its level to set
        Assert.True(plain.LeadsBack(state)); // it has nothing to set

        // Turned by hand since: the mode set last leads back from wherever that is, the other one still has its level to set.
        var turned = state with { SpeakersDb = -31.5 };
        Assert.True(day.LeadsBack(turned));
        Assert.False(night.LeadsBack(turned));
        // At Night's level, Night has nothing to set either.
        Assert.True(night.LeadsBack(state with { SpeakersDb = -45 }));
        // A level above the ceiling is so at the ceiling.
        Assert.True(night.LeadsBack(state with { SpeakersDb = -50 }, new Limits { SpeakersCeilingDb = -50 }));
        Assert.False(night.LeadsBack(state with { SpeakersDb = -50 }));

        // Nothing to go back to, or not in use: a press sets it.
        Assert.False(day.LeadsBack(state with { BackFrom = null }));
        Assert.False(day.LeadsBack(state with { Output = Output.Headphones, HeadphonesDb = -25 }));
        Assert.False(plain.LeadsBack(state with { Link = Link.NoReply }));
    }

    [Fact]
    public void It_leads_back_only_while_the_amp_is_as_the_last_mode_left_it()
    {
        var home = new Home().With(Desk, Desk with { Output = Output.Speakers, Input = Input.Optical }, Game);
        var state = new AmpState { Link = Link.Connected, Output = Output.Speakers, Input = Input.Optical, SpeakersDb = -20 };
        var limits = new Limits();
        Assert.True(home.IsAlive(state, limits));
        Assert.True(home.IsAlive(state with { SpeakersDb = -31, Loudness = true }, limits)); // nothing the mode sets
        Assert.False(home.IsAlive(state with { Input = Input.Usb }, limits)); // set by hand since
        Assert.False(home.IsAlive(state with { Link = Link.NotFound }, limits));

        // A mode that changed nothing leaves nothing to go back to, whatever the amp is set to.
        var nothing = new Home().With(Desk, Desk, Game);
        Assert.True(nothing.IsEmpty);
        Assert.False(nothing.IsAlive(state, limits));
        Assert.False(new Home { Input = Input.Usb }.IsAlive(state, limits)); // and without the mode it came from, no telling
    }

    [Theory]
    [InlineData(-52.0, -52.0, 0.0, true)]
    [InlineData(-52.0, -51.5, 0.0, false)]   // turned by hand
    [InlineData(-52.3, -52.5, 0.0, true)]    // the amp goes in halves; the mode is set to the nearest
    [InlineData(-10.0, -20.0, -20.0, true)]  // it asks for more than the ceiling allows: at the ceiling it is in use
    [InlineData(-10.0, -10.0, -20.0, false)]
    public void A_mode_that_is_only_a_level_is_in_use_at_that_level(double mode, double amp, double ceiling, bool expected)
    {
        var quiet = new Mode { VolumeDb = mode };
        var state = new AmpState { Link = Link.Connected, Output = Output.Speakers, SpeakersDb = amp, HeadphonesDb = mode };
        Assert.Equal(expected, quiet.Matches(state, new Limits { SpeakersCeilingDb = ceiling }));
        Assert.False(quiet.Matches(state with { SpeakersDb = null }, new Limits()));
    }

    [Fact]
    public void For_any_other_mode_the_level_does_not_count()
    {
        var night = new Mode { Output = Output.Headphones, VolumeDb = -45, Loudness = Switch.On };
        var state = new AmpState { Link = Link.Connected, Output = Output.Headphones, HeadphonesDb = -30, Loudness = true };
        Assert.True(night.Matches(state));
        Assert.False(night.Matches(state with { Loudness = false }));
        Assert.False(new Mode().Matches(state)); // a mode that sets nothing is never in use
    }
}
