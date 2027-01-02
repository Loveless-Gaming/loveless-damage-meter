// Copyright (C) 2026 Loveless Gaming
// SPDX-License-Identifier: GPL-3.0-or-later

using LovelessDamageMeter.Core;
using Xunit;

namespace LovelessDamageMeter.Tests;

public sealed class FormatTests
{
    [Theory]
    [InlineData(0, "0")]
    [InlineData(950, "950")]
    [InlineData(999.6, "1.0k")]
    [InlineData(1000, "1.0k")]
    [InlineData(1234, "1.2k")]
    [InlineData(1299, "1.2k")]
    [InlineData(9999, "9.9k")]
    [InlineData(10_000, "10k")]
    [InlineData(34_567, "34k")]
    [InlineData(999_950, "999k")]
    [InlineData(1_500_000, "1.5M")]
    [InlineData(-2500, "-2.5k")]
    public void Short_numbers(double v, string expected) => Assert.Equal(expected, Fmt.Number(v, NumberStyle.Short));

    [Fact]
    public void Full_numbers_have_separators() => Assert.Equal("1,234,567", Fmt.Number(1_234_567, NumberStyle.Full));

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(7.9, "0:07")]
    [InlineData(65, "1:05")]
    [InlineData(3723, "1:02:03")]
    public void Durations(double s, string expected) => Assert.Equal(expected, Fmt.Duration(s));

    [Theory]
    [InlineData(0.0, "0%")]
    [InlineData(0.004, "0.4%")]
    [InlineData(0.666, "67%")]
    [InlineData(1.0, "100%")]
    public void Percents(double v, string expected) => Assert.Equal(expected, Fmt.Percent(v));

    [Fact]
    public void Nan_is_a_dash() => Assert.Equal("-", Fmt.Number(double.NaN, NumberStyle.Short));
}

public sealed class PeakTests
{
    [Fact]
    public void Peak_is_the_best_rolling_window()
    {
        var p = new PeakTracker();
        for (var s = 0; s < 10; s++) p.Add(s + 0.5, 100);   // 100 per second
        Assert.Equal(100, p.Peak, 3);
        p.Add(10.2, 1000);                                   // a burst: the window 6..10 holds 4 x 100 + 1000
        Assert.Equal(280, p.Peak, 3);
    }

    [Fact]
    public void A_short_fight_divides_by_its_own_length()
    {
        var p = new PeakTracker();
        p.Add(0.1, 600);
        p.Add(1.1, 600);
        Assert.Equal(600, p.Peak, 3);   // 1200 over 2 seconds, not over 5
    }

    [Fact]
    public void Old_seconds_drop_out()
    {
        var p = new PeakTracker();
        p.Add(0, 5000);
        p.Add(100, 10);
        Assert.Equal(5000, p.Peak, 3);   // the old peak is kept as the peak...
        var q = new PeakTracker();
        q.Add(0, 10);
        q.Add(100, 10);
        Assert.True(q.Peak <= 10);       // ...but an old window never adds to a new one
    }
}

public sealed class FightTests
{
    private const ulong Me = 7, Friend = 9, Skeleton = 2000, Wolf = 3000, Troll = 3001;

    private static DealtHit Hit(ulong source, ulong owner, ulong target, int amount, bool crit = false, bool kill = false,
        DmgType type = DmgType.Cut, ulong ability = 1)
    {
        var h = new DealtHit { Source = source, Owner = owner, Target = target, Amount = amount, Crit = crit, Kill = kill, Ability = ability };
        h.ByType[(int)type] = amount;
        return h;
    }

    [Fact]
    public void A_fight_starts_with_the_first_hit_and_ends_after_the_timeout()
    {
        var m = new MeterModel { FightTimeout = 8, LocalPlayer = Me };
        Assert.False(m.InCombat(0));
        m.AddDealt(10, Hit(Me, Me, Wolf, 100));
        Assert.True(m.InCombat(10));
        m.AddDealt(14, Hit(Me, Me, Wolf, 100));
        Assert.True(m.InCombat(21.9));
        m.Tick(22.1);
        Assert.False(m.InCombat(22.1));
        m.Read(22.1, s =>
        {
            Assert.True(s.Fight.Ended);
            Assert.Equal(4, s.Fight.Duration(s.Now), 3);   // first hit to last hit, not to the timeout
            Assert.Single(s.History);
            Assert.Equal(200, s.History[0].DamageAll);
            Assert.Equal(4, s.SessionCombat, 3);
            return 0;
        });
    }

    [Fact]
    public void A_hit_after_the_timeout_starts_fight_two_without_a_tick()
    {
        var m = new MeterModel { FightTimeout = 5 };
        m.AddDealt(0, Hit(Me, Me, Wolf, 50));
        m.AddDealt(30, Hit(Me, Me, Troll, 70));
        m.Read(30, s =>
        {
            Assert.Equal(2, s.Fight.Number);
            Assert.Equal(70, s.Fight.DealtBy(0).Damage);
            Assert.Equal(120, s.Session.DealtBy(0).Damage);
            Assert.Single(s.History);
            return 0;
        });
    }

    [Fact]
    public void Dps_uses_elapsed_time_while_running_and_at_least_one_second()
    {
        var m = new MeterModel { FightTimeout = 8 };
        m.AddDealt(100, Hit(Me, Me, Wolf, 500));
        m.Read(100, s => { Assert.Equal(1, s.Fight.Duration(s.Now), 3); return 0; });
        m.Read(104, s => { Assert.Equal(4, s.Fight.Duration(s.Now), 3); return 0; });
    }

    [Fact]
    public void Summons_are_their_own_row_credited_to_the_owner()
    {
        var m = new MeterModel();
        m.AddDealt(0, Hit(Me, Me, Wolf, 300, crit: true));
        m.AddDealt(0.5, Hit(Skeleton, Me, Wolf, 100, kill: true));
        m.AddDealt(1, Hit(Friend, Friend, Troll, 50));
        m.Read(1, s =>
        {
            Assert.Equal(3, s.Fight.Sources.Count);
            Assert.True(s.Fight.Sources[Skeleton].IsSummon);
            Assert.Equal(Me, s.Fight.Sources[Skeleton].Owner);
            var mine = s.Fight.DealtBy(Me);
            Assert.Equal(400, mine.Damage);
            Assert.Equal(1, mine.Crits);
            Assert.Equal(1, mine.Kills);
            Assert.Equal(300, mine.TopHit);
            Assert.Equal(450, s.Fight.DealtBy(0).Damage);
            Assert.Equal(Wolf, s.Fight.MainTarget);
            return 0;
        });
    }

    [Fact]
    public void Types_and_abilities_are_summed()
    {
        var m = new MeterModel();
        m.AddDealt(0, Hit(Me, Me, Wolf, 100, type: DmgType.Fire, ability: 11));
        m.AddDealt(1, Hit(Me, Me, Wolf, 40, type: DmgType.Fire, ability: 11));
        m.AddDealt(2, Hit(Me, Me, Wolf, 60, type: DmgType.Ice, ability: 12));
        m.Read(2, s =>
        {
            var d = s.Fight.DealtBy(Me);
            Assert.Equal(140, d.ByType[(int)DmgType.Fire]);
            Assert.Equal(60, d.ByType[(int)DmgType.Ice]);
            Assert.Equal(200, d.ByType.Total);
            Assert.Equal(140, s.Fight.Abilities[new AbilityKey(Me, 11)].Damage);
            Assert.Equal(2, s.Fight.Abilities[new AbilityKey(Me, 11)].Hits);
            return 0;
        });
    }

    [Fact]
    public void A_new_world_forgets_names_by_entity_id()
    {
        var m = new MeterModel();
        m.Name(Me, "Ranger");
        m.NameTarget(Wolf, "Wolf");
        m.NameAbility(11, "Fireball");
        m.ForgetWorldNames();
        Assert.False(m.HasSourceName(Me));
        Assert.False(m.HasTargetName(Wolf));
        Assert.True(m.HasAbilityName(11));
        m.Read(0, s =>
        {
            Assert.Equal("Creature", s.TargetName(Wolf));
            Assert.Equal("Player", s.SourceName(Me));
            return 0;
        });
    }

    [Fact]
    public void Taken_counts_per_player_and_by_type()
    {
        var m = new MeterModel();
        var t = new TakenHit { Player = Me, Attacker = Wolf, Amount = 80 };
        t.ByType[(int)DmgType.Pierce] = 80;
        m.AddTaken(0, t);
        m.AddTaken(1, new TakenHit { Player = Friend, Attacker = Wolf, Amount = 20 });
        m.Read(1, s =>
        {
            Assert.Equal(80, s.Fight.TakenBy(Me).Damage);
            Assert.Equal(100, s.Fight.TakenBy(0).Damage);
            Assert.Equal(80, s.Fight.TakenBy(Me).ByType[(int)DmgType.Pierce]);
            return 0;
        });
    }

    [Fact]
    public void A_heal_never_starts_a_fight_but_counts_in_one_and_in_the_session()
    {
        var m = new MeterModel { FightTimeout = 5 };
        m.AddHeal(0, new HealEvent { Player = Me, Effective = 50, Overheal = 10 });
        Assert.False(m.InCombat(0));
        m.AddTaken(1, new TakenHit { Player = Me, Amount = 30 });
        m.AddHeal(2, new HealEvent { Player = Me, Effective = 25 });
        m.Read(2, s =>
        {
            Assert.Equal(25, s.Fight.HealBy(Me).Effective);
            Assert.Equal(75, s.Session.HealBy(Me).Effective);
            Assert.Equal(10, s.Session.HealBy(Me).Overheal);
            return 0;
        });
    }

    [Fact]
    public void Resets_clear_what_they_say()
    {
        var m = new MeterModel { FightTimeout = 1 };
        m.AddDealt(0, Hit(Me, Me, Wolf, 10));
        m.AddDealt(5, Hit(Me, Me, Wolf, 20));
        m.ResetFight();
        m.Read(5, s =>
        {
            Assert.False(s.HasFight);
            Assert.Equal(30, s.Session.DealtBy(0).Damage);
            Assert.Single(s.History);
            return 0;
        });
        m.ResetSession();
        m.Read(5, s =>
        {
            Assert.Equal(0, s.Session.DealtBy(0).Damage);
            Assert.Empty(s.History);
            Assert.Equal(0, s.SessionCombat);
            return 0;
        });
        m.AddDealt(6, Hit(Me, Me, Wolf, 1));
        m.Read(6, s => { Assert.Equal(1, s.Fight.Number); return 0; });
    }

    [Fact]
    public void History_keeps_the_newest_n()
    {
        var m = new MeterModel { FightTimeout = 1, HistorySize = 3 };
        for (var i = 0; i < 6; i++) m.AddDealt(i * 10, Hit(Me, Me, Wolf, i + 1));
        m.Tick(100);
        m.Read(100, s =>
        {
            Assert.Equal(3, s.History.Count);
            Assert.Equal(6, s.History[0].Number);
            Assert.Equal(4, s.History[2].Number);
            return 0;
        });
    }

    [Fact]
    public void Zero_and_negative_hits_are_ignored()
    {
        var m = new MeterModel();
        m.AddDealt(0, Hit(Me, Me, Wolf, 0));
        m.AddTaken(0, new TakenHit { Player = Me, Amount = -5 });
        Assert.False(m.InCombat(0));
    }

    [Fact]
    public void Idle_seconds_count_from_the_fight_end()
    {
        var m = new MeterModel { FightTimeout = 5 };
        Assert.True(double.IsPositiveInfinity(m.SecondsSinceCombat(0)));
        m.AddDealt(10, Hit(Me, Me, Wolf, 1));
        Assert.Equal(0, m.SecondsSinceCombat(12));
        Assert.Equal(3, m.SecondsSinceCombat(18), 3);   // ended at 15
    }
}

public sealed class ViewTests
{
    private const ulong Me = 7, Friend = 9, Skeleton = 2000, Wolf = 3000;

    private static MeterModel Sample()
    {
        var m = new MeterModel { LocalPlayer = Me };
        m.Name(Me, "Ash");
        m.Name(Friend, "Ada");
        m.Name(Skeleton, "Skeleton");
        m.NameTarget(Wolf, "Wolf");
        m.NameAbility(11, "Fire Staff (Magic)");
        var a = new DealtHit { Source = Me, Owner = Me, Target = Wolf, Amount = 600, Ability = 11, Crit = true };
        a.ByType[(int)DmgType.Fire] = 600;
        m.AddDealt(0, a);
        var b = new DealtHit { Source = Skeleton, Owner = Me, Target = Wolf, Amount = 200, Ability = 12 };
        b.ByType[(int)DmgType.Cut] = 200;
        m.AddDealt(1, b);
        var c = new DealtHit { Source = Friend, Owner = Friend, Target = Wolf, Amount = 200, Ability = 13 };
        c.ByType[(int)DmgType.Pierce] = 200;
        m.AddDealt(1, c);
        return m;
    }

    [Fact]
    public void Overview_lists_players_and_summons_biggest_first()
    {
        var v = new ViewBuilder().Build(Sample(), 2, new ViewOptions { LocalPlayer = Me });
        Assert.StartsWith("Fight 1  0:02  500 DPS", v.Lines[0].Left);
        Assert.Equal("All  1/5", v.Lines[0].Right);
        var bars = v.Lines.Where(l => l.Kind == LineKind.Bar && l.Tint is Tint.Player or Tint.Summon).ToList();
        Assert.Equal("Ash", bars[0].Left);
        Assert.Equal(0, bars[0].Slot);                    // the local player is always slot 0
        Assert.Equal(1f, bars[0].Fraction);
        Assert.Contains(bars, b => b.Left == "Skeleton (Ash)" && b.Tint == Tint.Summon && b.Slot == 0);
        Assert.Contains(bars, b => b.Left == "Ada" && b.Slot == 1);
        Assert.Contains(v.Lines, l => l.Left.StartsWith("Top 600") && l.Left.Contains("Crit 33% (1/3)"));
        Assert.True(v.InCombat);
    }

    [Fact]
    public void Me_only_hides_other_players_but_keeps_my_summons()
    {
        var v = new ViewBuilder().Build(Sample(), 2, new ViewOptions { LocalPlayer = Me, MeOnly = true });
        Assert.Equal("Me  1/5", v.Lines[0].Right);
        Assert.DoesNotContain(v.Lines, l => l.Left == "Ada");
        Assert.Contains(v.Lines, l => l.Left == "Skeleton (Ash)");
        Assert.Contains(v.Lines, l => l.Kind == LineKind.Section && l.Left == "Damage dealt" && l.Right == "800");
    }

    [Fact]
    public void Compact_is_short()
    {
        var v = new ViewBuilder().Build(Sample(), 2, new ViewOptions { LocalPlayer = Me, Compact = true });
        Assert.True(v.Lines.Length <= 5);
        Assert.Equal("All", v.Lines[0].Right);
    }

    [Fact]
    public void Sections_can_be_switched_off()
    {
        var v = new ViewBuilder().Build(Sample(), 2, new ViewOptions
        {
            LocalPlayer = Me, ShowTypes = false, ShowSession = false, ShowPeak = false, ShowCombatTime = false,
        });
        Assert.DoesNotContain(v.Lines, l => l.Tint == Tint.Type);
        Assert.DoesNotContain(v.Lines, l => l.Left == "Session");
        Assert.DoesNotContain(v.Lines, l => l.Left.StartsWith("Peak"));
    }

    [Fact]
    public void Abilities_page_names_summon_abilities_by_summon()
    {
        var v = new ViewBuilder().Build(Sample(), 2, new ViewOptions { LocalPlayer = Me, Page = Page.AbilitiesFight });
        Assert.Contains(v.Lines, l => l.Kind == LineKind.Bar && l.Left.StartsWith("Fire Staff (Magic)"));
        Assert.Contains(v.Lines, l => l.Kind == LineKind.Bar && l.Left.StartsWith("Skeleton: Unnamed"));
    }

    [Fact]
    public void Target_page_marks_weak_resisted_and_immune()
    {
        var m = Sample();
        var t = new TargetInfo { Entity = Wolf };
        t.Factors[(int)DmgType.Fire] = 1.5f;
        t.Factors[(int)DmgType.Ice] = 0f;
        t.Factors[(int)DmgType.Cut] = 0.5f;
        t.Factors[(int)DmgType.Pierce] = 1f;
        t.KnownMask = (1 << (int)DmgType.Fire) | (1 << (int)DmgType.Ice) | (1 << (int)DmgType.Cut) | (1 << (int)DmgType.Pierce);
        t.ObservedMask = 1 << (int)DmgType.Fire;
        m.SetTarget(t);
        var v = new ViewBuilder().Build(m, 2, new ViewOptions { LocalPlayer = Me, Page = Page.Target });
        Assert.Contains(v.Lines, l => l.Kind == LineKind.Section && l.Left == "Wolf");
        Assert.Contains(v.Lines, l => l.Left == "Fire" && l.Tint == Tint.Good && l.Right == "x1.50");
        Assert.Contains(v.Lines, l => l.Left == "Ice" && l.Tint == Tint.Bad && l.Right == "immune");
        Assert.Contains(v.Lines, l => l.Left == "Cut" && l.Tint == Tint.Bad && l.Right == "~x0.50");
        Assert.Contains(v.Lines, l => l.Left == "Pierce" && l.Tint == Tint.Muted);
    }

    [Fact]
    public void History_page_lists_fights_newest_first()
    {
        var m = Sample();
        m.FightTimeout = 2;
        m.Tick(10);
        var v = new ViewBuilder().Build(m, 10, new ViewOptions { LocalPlayer = Me, Page = Page.History });
        Assert.Contains(v.Lines, l => l.Left.StartsWith("#1  0:01  Wolf") && l.Value == "1.0k");
        Assert.False(v.InCombat);
        Assert.Equal(7, v.IdleSeconds, 3);   // last hit at 1, ended at 1 + 2
    }

    [Fact]
    public void Empty_model_says_so()
    {
        var v = new ViewBuilder().Build(new MeterModel(), 0, new ViewOptions());
        Assert.Equal("No fight yet", v.Lines[0].Left);
    }
}

public sealed class ExportTests
{
    [Theory]
    [InlineData("Wolf", "Wolf")]
    [InlineData("Fire, Staff", "\"Fire, Staff\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("=1+1", "'=1+1")]
    public void Csv_cells_are_escaped(string v, string expected) => Assert.Equal(expected, SessionExport.Cell(v));

    [Fact]
    public void Json_and_csv_hold_the_session()
    {
        var m = new MeterModel();
        m.Name(1, "Ash");
        m.NameAbility(5, "Bow");
        var h = new DealtHit { Source = 1, Owner = 1, Target = 99, Amount = 123, Ability = 5 };
        h.ByType[(int)DmgType.Pierce] = 123;
        m.AddDealt(0, h);
        var json = m.Read(1, s => SessionExport.Json(s, new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero)));
        Assert.Contains("\"name\": \"Ash\"", json);
        Assert.Contains("\"pierce\": 123", json);
        Assert.Contains("\"ability\": \"Bow\"", json);
        var csv = m.Read(1, s => SessionExport.Csv(s));
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("kind,name,owner,damage", lines[0]);
        Assert.Equal("player,Ash,Ash,123,1,0,123,0,0,123,0,0,0,0,0,0,0,0", lines[1]);
        Assert.StartsWith("ability,Bow,Ash,123", lines[2]);
    }
}
