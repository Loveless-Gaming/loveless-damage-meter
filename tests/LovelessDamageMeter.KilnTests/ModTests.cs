// Copyright (C) 2026 Loveless Gaming
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Kiln;
using Kiln.TestKit;
using LovelessDamageMeter;
using Xunit;

namespace LovelessDamageMeter.KilnTests;

/// <summary>The mod loaded by Kiln's own loader, as a hosting client (single player): hits from Kiln.Combat's
/// fake reach the combat feed, and the session export (a chat/console command) shows what was counted.
/// Every test ends with <see cref="AssertNoWarnings"/>: the mod's guards log at Warn, so a guarded failure fails the
/// test even when the numbers still come out right.
/// Kiln.TestKit has no fake of kiln.ui (the panel, keys, settings buttons), kiln.client or the damage computation
/// (Combat.OnDamageCalculated). The panel and keys are tested in the game only. The damage computation is fed to the
/// shipped handler (CombatFeed.OnCalc) as a hit in Kiln's native layout; what kiln.client would say (joined as whom,
/// which client and server world) comes from seams of the shipped code (RemoteFeed.JoinedAs and ClientWorld,
/// CombatFeed.ServerWorld). All are reached by reflection because the loader runs the mod in a load context of its own.</summary>
public sealed class ModTests
{
    private static KilnHarness NewHost() => new(new KilnHarnessOptions { Side = HarnessSide.HostingClient });

    // The harness is a server loader and skips a side "client" mod, so the test manifest says "both"; the code under
    // test is the shipped assembly, and the hosting-client side is what single player runs.
    private static ModHandle Load(KilnHarness kiln) =>
        kiln.Load<LovelessDamageMeterMod>(new ModManifest("loveless-damage-meter") { Name = "Loveless Damage Meter", Side = ModSide.Both });

    [Fact]
    public void Loads_with_no_faults_and_degrades_quietly_without_a_game()
    {
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step(5);
        Assert.True(mod.IsLoaded, mod.Error ?? kiln.DumpLogs());
        Assert.True(kiln.HasLog("loaded", mod.Id) || kiln.HasLog("cannot draw", mod.Id), kiln.DumpLogs());
        AssertNoWarnings(kiln, mod);
    }

    [Fact]
    public void A_players_hits_on_a_creature_are_counted_with_crit_free_totals()
    {
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step();
        Assert.True(mod.IsLoaded, mod.Error ?? kiln.DumpLogs());

        var ada = kiln.Players.Join("Ada");
        kiln.Step();
        var wolf = kiln.Entities.Create();
        kiln.Combat.SetHealth(wolf, 1000, 1000);
        kiln.Combat.Hit(wolf, 40, ada.Entity);
        kiln.Step();
        kiln.Combat.Hit(wolf, 60, ada.Entity);
        kiln.Step(3);

        var json = Export(kiln, mod);
        var src = json.RootElement.GetProperty("sources");
        Assert.Equal(1, src.GetArrayLength());
        var row = src[0];
        Assert.Equal(100, row.GetProperty("damage").GetInt64());
        Assert.Equal(2, row.GetProperty("hits").GetInt64());
        Assert.Equal(60, row.GetProperty("topHit").GetInt64());
        Assert.False(row.GetProperty("summon").GetBoolean());
        AssertNoWarnings(kiln, mod);
    }

    [Fact]
    public void A_killing_blow_counts_a_kill_and_damage_to_a_player_is_taken_not_dealt()
    {
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step();
        var ada = kiln.Players.Join("Ada");
        kiln.Step();
        kiln.Combat.SetHealth(ada.Entity, 200, 200);
        var wolf = kiln.Entities.Create();
        kiln.Combat.SetHealth(wolf, 50, 50);

        kiln.Combat.Hit(ada.Entity, 30, wolf);   // the wolf bites Ada
        kiln.Step(2);
        kiln.Combat.Hit(wolf, 80, ada.Entity);   // Ada kills the wolf
        kiln.Step(3);

        var json = Export(kiln, mod).RootElement;
        var row = json.GetProperty("sources")[0];
        Assert.Equal(1, row.GetProperty("kills").GetInt64());
        var taken = json.GetProperty("taken");
        Assert.Equal(1, taken.GetArrayLength());
        Assert.Equal(30, taken[0].GetProperty("damage").GetInt64());
        AssertNoWarnings(kiln, mod);
    }

    [Fact]
    public void A_creature_hitting_a_creature_is_not_counted()
    {
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step();
        var a = kiln.Entities.Create();
        var b = kiln.Entities.Create();
        kiln.Combat.SetHealth(b, 100, 100);
        kiln.Combat.Hit(b, 25, a);
        kiln.Step(3);
        Assert.Equal(0, Export(kiln, mod).RootElement.GetProperty("sources").GetArrayLength());
        AssertNoWarnings(kiln, mod);
    }

    [Fact]
    public void Reset_session_command_clears_the_counts()
    {
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step();
        var ada = kiln.Players.Join("Ada");
        kiln.Step();
        var wolf = kiln.Entities.Create();
        kiln.Combat.SetHealth(wolf, 1000, 1000);
        kiln.Combat.Hit(wolf, 40, ada.Entity);
        kiln.Step(3);
        var r = kiln.RunCommand("ldm reset-session");
        Assert.True(r.Error is null, r.Error);
        Assert.Equal(0, Export(kiln, mod).RootElement.GetProperty("sources").GetArrayLength());
        AssertNoWarnings(kiln, mod);
    }

    // ---- /ldm is an admin command (Kiln's rule: the console, or a player whose group may kick and ban) ----

    [Fact]
    public void Ldm_commands_are_refused_to_a_guest_and_run_for_an_admin()
    {
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step();
        var guest = kiln.Players.Join("Guest");
        var admin = kiln.Players.Join("Host", rights: PlayerPermissions.KickBan);
        kiln.Step();
        var wolf = kiln.Entities.Create();
        kiln.Combat.SetHealth(wolf, 1000, 1000);
        kiln.Combat.Hit(wolf, 40, admin.Entity);
        kiln.Step(3);

        foreach (var line in new[] { "ldm reset-session", "ldm reset-fight", "ldm hide", "ldm export" })
        {
            var refused = kiln.RunCommand(guest, line);
            Assert.True(refused.Error is not null, $"a guest ran /{line}: {string.Join(" | ", refused.Output)}");
            Assert.DoesNotContain(refused.Output, l => l.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
        }
        Assert.Equal(1, Export(kiln, mod).RootElement.GetProperty("sources").GetArrayLength());   // nothing was cleared

        var ran = kiln.RunCommand(admin, "ldm reset-session");
        Assert.True(ran.Error is null, ran.Error);
        Assert.Contains("session cleared", ran.Output);
        Assert.Equal(0, Export(kiln, mod).RootElement.GetProperty("sources").GetArrayLength());
        AssertNoWarnings(kiln, mod);
    }

    // ---- OnHeal: Kiln.Combat's fake posts EntityHealEvent for a healing hit (a negative amount) ----

    [Fact]
    public void Healing_on_a_player_counts_effective_healing_and_overheal()
    {
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step();
        var ada = kiln.Players.Join("Ada");
        kiln.Step();
        kiln.Combat.SetHealth(ada.Entity, 100, 200);
        kiln.StepUntil(() => kiln.HasLog("healing: on", mod.Id), 120);   // the subscription is checked every 30 steps
        kiln.Step();

        kiln.Combat.Hit(ada.Entity, -30, ada.Entity);    // 100 -> 130: all effective
        kiln.Step(3);
        kiln.Combat.Hit(ada.Entity, -150, ada.Entity);   // 130 -> 200: 70 effective, 80 over
        kiln.Step(3);

        var healing = Export(kiln, mod).RootElement.GetProperty("healing");
        Assert.Equal(1, healing.GetArrayLength());
        Assert.Equal("Ada", healing[0].GetProperty("player").GetString());
        Assert.Equal(100, healing[0].GetProperty("effective").GetInt64());
        Assert.Equal(80, healing[0].GetProperty("overheal").GetInt64());
        Assert.Equal(2, healing[0].GetProperty("heals").GetInt64());
        AssertNoWarnings(kiln, mod);
    }

    // D-6: Kiln.TestKit's heals all have the cause Kiln, so the regeneration filter gets the event the game would send:
    // the same heal on the same player, once as natural regeneration (left out) and once as a potion (counted)
    [Fact]
    public void Natural_regeneration_is_not_counted_as_healing_but_a_potion_is()
    {
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step();
        var ada = kiln.Players.Join("Ada");
        kiln.Step();
        kiln.Combat.SetHealth(ada.Entity, 100, 200);
        kiln.Step();

        OnHeal(mod, HealEvent(ada.Entity, 40, 100, 200, "Regeneration"));
        kiln.Step();
        Assert.Equal(0, Export(kiln, mod).RootElement.GetProperty("healing").GetArrayLength());

        OnHeal(mod, HealEvent(ada.Entity, 40, 100, 200, "Attribute"));
        kiln.Step();
        var healing = Export(kiln, mod).RootElement.GetProperty("healing");
        Assert.Equal(1, healing.GetArrayLength());
        Assert.Equal("Ada", healing[0].GetProperty("player").GetString());
        Assert.Equal(40, healing[0].GetProperty("effective").GetInt64());
        Assert.Equal(1, healing[0].GetProperty("heals").GetInt64());
        AssertNoWarnings(kiln, mod);
    }

    // D-11: two saves in the same second used to share a name, so the second overwrote the first
    [Fact]
    public void Two_exports_in_the_same_second_are_both_kept()
    {
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step();
        ExportClock(mod, new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var first = ExportPath(kiln);
        var second = ExportPath(kiln);
        try
        {
            Assert.NotEqual(first, second);
            Assert.True(File.Exists(first) && File.Exists(second));
            Assert.Equal("session-2027-01-01_12-00-00.json", Path.GetFileName(first));
            Assert.Equal("session-2027-01-01_12-00-00-2.json", Path.GetFileName(second));
        }
        finally { File.Delete(first); File.Delete(second); }
        AssertNoWarnings(kiln, mod);
    }

    // D-11: a frame the panel can't draw used to vanish without a word. Kiln.TestKit has no fake of kiln.ui (UiDraw and
    // HudPanel only exist over the game's UI), so the panel's failure path is fed directly: said once, then quiet
    [Fact]
    public void A_panel_frame_that_cannot_be_drawn_is_said_once()
    {
        var said = new List<string>();
        var panelType = typeof(LovelessDamageMeterMod).Assembly.GetType("LovelessDamageMeter.Panel")
                        ?? throw new TypeLoadException("LovelessDamageMeter.Panel");
        var panel = Activator.CreateInstance(panelType, [(Action<string>)said.Add])!;
        var failed = panelType.GetMethod("DrawFailed", BindingFlags.Instance | BindingFlags.NonPublic)
                     ?? throw new MissingMethodException("Panel.DrawFailed");
        for (var i = 0; i < 5; i++) failed.Invoke(panel, [new InvalidOperationException("no font")]);
        var line = Assert.Single(said);
        Assert.Contains("could not be drawn", line);
        Assert.Contains("InvalidOperationException: no font", line);
    }

    [Fact]
    public void Healing_a_creature_is_not_counted()
    {
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step();
        var ada = kiln.Players.Join("Ada");
        kiln.StepUntil(() => kiln.HasLog("healing: on", mod.Id), 120);
        kiln.Step();
        var wolf = kiln.Entities.Create();
        kiln.Combat.SetHealth(wolf, 10, 100);
        kiln.Combat.Hit(wolf, -50, ada.Entity);
        kiln.Step(3);
        Assert.Equal(0, Export(kiln, mod).RootElement.GetProperty("healing").GetArrayLength());
        AssertNoWarnings(kiln, mod);
    }

    // ---- OnCalc: what the damage computation said, matched to the hit by impact and target ----

    [Fact]
    public void A_damage_calculation_names_the_ability_and_gives_the_targets_observed_susceptibility()
    {
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step();
        var ada = kiln.Players.Join("Ada");
        kiln.Step();
        var wolf = kiln.Entities.Create();
        kiln.Combat.SetHealth(wolf, 1000, 1000);

        // the game computed impact 77 on the wolf: cut 100 -> 150 (weak, 1.5), fire 50 -> 25 (resists, 0.5)
        const uint impact = 77;
        Capture(mod, impact, wolf, weapon: new ItemId(0x1234), ammunition: new ItemId(0),
            pre: Vector((DamageType.Cut, 100f), (DamageType.Fire, 50f)),
            sus: Vector((DamageType.Cut, 150f), (DamageType.Fire, 25f)));
        kiln.Combat.HitWithImpact(wolf, 40, ada.Entity, ada.Entity, impact);
        kiln.Step();
        kiln.Combat.Hit(wolf, 10, ada.Entity);   // no calculation: the attack-kind ability
        kiln.StepUntil(() => MainTarget(mod).Entity == wolf.Value, 60);   // the Target page reads every 20 steps

        var t = MainTarget(mod);
        Assert.Equal((1 << 0) | (1 << 4), t.Observed);   // cut and fire, seen on the hit
        Assert.Equal(1.5f, t.Cut, 3);
        var abilities = Export(kiln, mod).RootElement.GetProperty("abilities");
        Assert.Equal(2, abilities.GetArrayLength());     // the weapon's and the attack kind's
        AssertNoWarnings(kiln, mod);
    }

    [Fact]
    public void A_damage_calculation_for_another_impact_is_not_used()
    {
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step();
        var ada = kiln.Players.Join("Ada");
        kiln.Step();
        var wolf = kiln.Entities.Create();
        kiln.Combat.SetHealth(wolf, 1000, 1000);
        Capture(mod, 77, wolf, new ItemId(0x1234), new ItemId(0),
            Vector((DamageType.Cut, 100f)), Vector((DamageType.Cut, 150f)));
        kiln.Combat.HitWithImpact(wolf, 40, ada.Entity, ada.Entity, 78);
        kiln.StepUntil(() => MainTarget(mod).Entity == wolf.Value, 60);
        Assert.Equal(0, MainTarget(mod).Observed);
        AssertNoWarnings(kiln, mod);
    }

    // ---- RemoteFeed: a joined client counts from the floating damage numbers (Kiln.TestKit fakes them) ----

    [Fact]
    public void A_joined_client_counts_its_own_hits_and_hits_taken_from_the_floating_numbers()
    {
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step();
        var me = new EntityId(41);
        var wolf = kiln.Entities.Create();
        JoinedAs(mod, me);

        kiln.UiDamageNumbers.Frame(
            Number(1, target: wolf, attacker: me, change: -40, DamageType.Fire, flags: HitFlags.Crit),
            Number(2, target: wolf, attacker: me, change: -60, DamageType.Cut, DamageType.Fire, flags: HitFlags.KillingBlow),
            Number(3, target: me, attacker: wolf, change: -15, DamageType.Blunt),
            Number(4, target: me, attacker: me, change: 20, DamageType.Healing, flags: HitFlags.Healing), // not counted
            Number(5, target: wolf, attacker: me, change: -99, isResource: true)); // a resource change: not counted
        kiln.Step(2);

        var json = Export(kiln, mod).RootElement;
        var src = json.GetProperty("sources");
        Assert.Equal(1, src.GetArrayLength());
        var row = src[0];
        Assert.Equal("You", row.GetProperty("name").GetString());
        Assert.Equal(100, row.GetProperty("damage").GetInt64());
        Assert.Equal(2, row.GetProperty("hits").GetInt64());
        Assert.Equal(1, row.GetProperty("crits").GetInt64());
        Assert.Equal(1, row.GetProperty("kills").GetInt64());
        var by = row.GetProperty("byType");
        Assert.Equal(70, by.GetProperty("fire").GetInt64());   // 40 + half of 60
        Assert.Equal(30, by.GetProperty("cut").GetInt64());
        var taken = json.GetProperty("taken");
        Assert.Equal(1, taken.GetArrayLength());
        Assert.Equal(15, taken[0].GetProperty("damage").GetInt64());
        Assert.Equal(0, json.GetProperty("healing").GetArrayLength());
        AssertNoWarnings(kiln, mod);
    }

    [Fact]
    public void A_hosting_client_ignores_the_floating_numbers()
    {
        // JoinedAs left as shipped: it reads kiln.client, which is not here, so this is not a joined client
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step();
        var wolf = kiln.Entities.Create();
        kiln.UiDamageNumbers.Frame(
            Number(1, target: wolf, attacker: new EntityId(41), change: -40, DamageType.Fire),
            Number(2, target: wolf, attacker: EntityId.None, change: -30, DamageType.Cut));   // no attacker: not "you"
        kiln.Step(2);
        Assert.Equal(0, Export(kiln, mod).RootElement.GetProperty("sources").GetArrayLength());
        AssertNoWarnings(kiln, mod);
    }

    [Fact]
    public void The_damage_calculation_handler_keeps_a_players_hit_for_the_target_page()
    {
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step();
        var ada = kiln.Players.Join("Ada");
        kiln.Step();
        var wolf = kiln.Entities.Create();
        kiln.Combat.SetHealth(wolf, 1000, 1000);

        // what the game hands Combat.OnDamageCalculated: cut 100 -> 150 (weak, 1.5), fire 50 -> 25 (resists, 0.5)
        const uint impact = 77;
        Calc(mod, Hit(HitPlayerAttacker, impact, ada.Entity, wolf, weapon: 0x1234,
            pre: [(DamageType.Cut, 100f), (DamageType.Fire, 50f)],
            sus: [(DamageType.Cut, 150f), (DamageType.Fire, 25f)]));
        kiln.Combat.HitWithImpact(wolf, 40, ada.Entity, ada.Entity, impact);
        kiln.StepUntil(() => MainTarget(mod).Entity == wolf.Value, 60);

        var t = MainTarget(mod);
        Assert.Equal((1 << 0) | (1 << 4), t.Observed);
        Assert.Equal(1.5f, t.Cut, 3);
        AssertNoWarnings(kiln, mod);
    }

    [Theory]
    [InlineData(0u)]                                    // a creature's attack
    [InlineData(HitPlayerAttacker | HitHealing)]        // a player's heal
    public void The_damage_calculation_handler_ignores_other_hits(uint flags)
    {
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step();
        var ada = kiln.Players.Join("Ada");
        kiln.Step();
        var wolf = kiln.Entities.Create();
        kiln.Combat.SetHealth(wolf, 1000, 1000);
        Calc(mod, Hit(flags, 77, ada.Entity, wolf, weapon: 0x1234,
            pre: [(DamageType.Cut, 100f)], sus: [(DamageType.Cut, 150f)]));
        kiln.Combat.HitWithImpact(wolf, 40, ada.Entity, ada.Entity, 77);
        kiln.StepUntil(() => MainTarget(mod).Entity == wolf.Value, 60);
        Assert.Equal(0, MainTarget(mod).Observed);
        AssertNoWarnings(kiln, mod);
    }

    [Fact]
    public void A_damage_calculation_that_cannot_be_read_is_said_once_and_nothing_breaks()
    {
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step();
        var ada = kiln.Players.Join("Ada");
        kiln.Step();
        CalcUnreadable(mod);   // a hit at address 0: reading it throws inside OnCalc, as on the game's worker thread
        CalcUnreadable(mod);
        kiln.Step(2);
        const string said = "a damage calculation could not be read (guarded, said once): NullReferenceException";
        Assert.Equal(1, kiln.LogsOf(mod).Count(l => l.Level == LogLevel.Warn && l.Text.Contains(said, StringComparison.Ordinal)));
        var wolf = kiln.Entities.Create();
        kiln.Combat.SetHealth(wolf, 1000, 1000);
        kiln.Combat.Hit(wolf, 40, ada.Entity);
        kiln.Step(3);
        Assert.Equal(40, Export(kiln, mod).RootElement.GetProperty("sources")[0].GetProperty("damage").GetInt64());
        AssertNoWarnings(kiln, mod, said);
    }

    // ---- a new world: entity ids start over, so the old world's names go (the session stays) ----

    [Fact]
    public void A_new_hosted_world_forgets_the_old_worlds_names()
    {
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step();
        uint world = 1;
        ServerWorld(mod, () => world);
        var ada = kiln.Players.Join("Ada");
        kiln.Step();
        var wolf = kiln.Entities.Create();
        kiln.Combat.SetHealth(wolf, 1000, 1000);
        kiln.Combat.Hit(wolf, 40, ada.Entity);
        kiln.Step(3);
        Assert.Equal("Ada", Export(kiln, mod).RootElement.GetProperty("sources")[0].GetProperty("name").GetString());

        world = 2;   // the next hosted game
        kiln.Step(2);
        var src = Export(kiln, mod).RootElement.GetProperty("sources");
        Assert.Equal(1, src.GetArrayLength());
        Assert.Equal("Player", src[0].GetProperty("name").GetString());
        Assert.Equal(40, src[0].GetProperty("damage").GetInt64());
        AssertNoWarnings(kiln, mod);
    }

    [Fact]
    public void Joining_another_world_forgets_the_old_worlds_names()
    {
        using var kiln = NewHost();
        var mod = Load(kiln);
        kiln.Step();
        var ada = kiln.Players.Join("Ada");
        kiln.Step();
        var wolf = kiln.Entities.Create();
        kiln.Combat.SetHealth(wolf, 1000, 1000);
        ClientWorld(mod, 1);   // hosting: client world 1
        kiln.Combat.Hit(wolf, 40, ada.Entity);
        kiln.Step(3);
        // a number drawn while hosting is not counted (CombatFeed has the hit), but world 1 is seen
        kiln.UiDamageNumbers.Frame(Number(1, target: wolf, attacker: ada.Entity, change: -40, DamageType.Cut));
        kiln.Step();
        Assert.Equal("Ada", Export(kiln, mod).RootElement.GetProperty("sources")[0].GetProperty("name").GetString());

        // join someone else's world (client world 2), where this client's player has Ada's old entity id
        ClientWorld(mod, 2);
        JoinedAs(mod, ada.Entity);
        var boar = kiln.Entities.Create();
        kiln.UiDamageNumbers.Frame(Number(2, target: boar, attacker: ada.Entity, change: -25, DamageType.Cut));
        kiln.Step(2);
        var src = Export(kiln, mod).RootElement.GetProperty("sources");
        Assert.Equal(1, src.GetArrayLength());
        Assert.Equal("You", src[0].GetProperty("name").GetString());
        Assert.Equal(65, src[0].GetProperty("damage").GetInt64());   // the session stays
        AssertNoWarnings(kiln, mod);
    }

    // ---- helpers ----

    // What the harness itself causes: Kiln.TestKit has no fake of the damage computation, so the meter says once that
    // ability names are off. Any other Warn or Error line of the mod is a guarded failure.
    private static readonly string[] ExpectedWarnings = ["combat.damage_calc is off on this build"];

    private static void AssertNoWarnings(KilnHarness kiln, ModHandle mod, params string[] alsoExpected)
    {
        // LogLevel: Error 1, Warn 2, Info 3
        var expected = ExpectedWarnings.Concat(alsoExpected).ToArray();
        var bad = kiln.LogsOf(mod)
            .Where(l => l.Level <= LogLevel.Warn && !expected.Any(e => l.Text.Contains(e, StringComparison.Ordinal)))
            .ToList();
        Assert.True(bad.Count == 0, "the mod logged a warning or error:\n" + string.Join("\n", bad) + "\n\n" + kiln.DumpLogs());
    }

    private static DamageVector Vector(params (DamageType Type, float Value)[] values)
    {
        var v = new float[13];
        foreach (var (type, value) in values) v[(int)type] = value;
        var dv = new DamageVector(v);
        foreach (var (type, value) in values) Assert.Equal(value, dv[type]);   // the game's type order is the enum's
        return dv;
    }

    private static FakeDamageNumber Number(ulong id, EntityId target, EntityId attacker, int change, params DamageType[] types) =>
        Number(id, target, attacker, change, HitFlags.None, false, types);

    private static FakeDamageNumber Number(ulong id, EntityId target, EntityId attacker, int change, DamageType t0,
        HitFlags flags) => Number(id, target, attacker, change, flags, false, t0);

    private static FakeDamageNumber Number(ulong id, EntityId target, EntityId attacker, int change, DamageType t0,
        DamageType t1, HitFlags flags) => Number(id, target, attacker, change, flags, false, t0, t1);

    private static FakeDamageNumber Number(ulong id, EntityId target, EntityId attacker, int change, bool isResource) =>
        Number(id, target, attacker, change, HitFlags.None, isResource);

    private static FakeDamageNumber Number(ulong id, EntityId target, EntityId attacker, int change, HitFlags flags,
        bool isResource, params DamageType[] types)
    {
        ushort mask = 0;
        foreach (var t in types) mask |= (ushort)(1 << (int)t);
        return new FakeDamageNumber
        {
            GameInstanceId = isResource ? 0 : id, Target = target, Part = target, Attacker = attacker, Source = attacker,
            ImpactId = (uint)id, HealthChange = change, Flags = flags, DamageTypes = mask, IsResourceChange = isResource,
            Alpha = 1, Scale = 1, DurationSeconds = 1,
        };
    }

    // The mod's instance lives in the loader's load context: its types are not this assembly's, so reach in by name.
    // Not kept in a local of a test method (ModHandle.Instance: that would hold the load context).

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Capture(ModHandle mod, uint impact, EntityId target, ItemId weapon, ItemId ammunition,
        DamageVector pre, DamageVector sus)
    {
        var feed = Field(mod.Instance!, "_feed");
        var m = feed.GetType().GetMethod("Capture", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingMethodException("CombatFeed.Capture");
        m.Invoke(feed, [impact, target, weapon, ammunition, pre, sus]);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void JoinedAs(ModHandle mod, EntityId me)
    {
        var remote = Field(mod.Instance!, "_remote");
        var f = remote.GetType().GetField("JoinedAs", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingFieldException("RemoteFeed.JoinedAs");
        f.SetValue(remote, new Func<EntityId>(() => me));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ClientWorld(ModHandle mod, uint world)
    {
        var remote = Field(mod.Instance!, "_remote");
        var f = remote.GetType().GetField("ClientWorld", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingFieldException("RemoteFeed.ClientWorld");
        f.SetValue(remote, new Func<uint>(() => world));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ServerWorld(ModHandle mod, Func<uint> world)
    {
        var feed = Field(mod.Instance!, "_feed");
        var f = feed.GetType().GetField("ServerWorld", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingFieldException("CombatFeed.ServerWorld");
        f.SetValue(feed, world);
    }

    // ---- the damage computation: a hit in Kiln's native layout (KilnDamageHit, 400 bytes), handed to CombatFeed.OnCalc
    // the way Combat.OnDamageCalculated does (DamageCalculation is a view over a pointer to it) ----

    private const uint HitHealing = 1, HitPlayerAttacker = 4;   // DamageCalculation.IsHealing, IsPlayerAttacker

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct NativeHit
    {
        public uint Size, Flags, Attacker, Target, ImpactId, ProgramId, AttackCategory, Reserved0;
        public fixed float Raw[13], Base[13], HitValue[13], PreTarget[13], Susceptible[13], Final[13];
        public float StatScale, WeaponScale, AttackMod, CritChance, CritFactor;
        public int RawAmount, HitAmount, GameAmount, Amount;
        public byte GameCrit, Crit, Reserved1, Reserved2;
        public uint Source, Weapon, Ammunition, Reserved3;
    }

    private static unsafe NativeHit Hit(uint flags, uint impact, EntityId attacker, EntityId target, uint weapon,
        (DamageType Type, float Value)[] pre, (DamageType Type, float Value)[] sus)
    {
        var h = new NativeHit
        {
            Size = (uint)sizeof(NativeHit), Flags = flags, Attacker = (uint)attacker.Value, Target = (uint)target.Value,
            ImpactId = impact, Weapon = weapon, Source = (uint)attacker.Value,
        };
        foreach (var (type, value) in pre) h.PreTarget[(int)type] = value;   // the game's type order is the enum's
        foreach (var (type, value) in sus) h.Susceptible[(int)type] = value;
        return h;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe void Calc(ModHandle mod, NativeHit hit)
    {
        // the layout must be Kiln's own: same size and every field at the same offset as Kiln.DamageNative.Hit
        var kilnHit = typeof(DamageCalculation).Assembly.GetType("Kiln.DamageNative+Hit")
                      ?? throw new TypeLoadException("Kiln.DamageNative+Hit");
        Assert.Equal(400, Marshal.SizeOf(kilnHit));
        Assert.Equal(Marshal.SizeOf(kilnHit), sizeof(NativeHit));
        foreach (var f in typeof(NativeHit).GetFields())
            Assert.True(Marshal.OffsetOf(kilnHit, f.Name) == Marshal.OffsetOf<NativeHit>(f.Name), $"offset of {f.Name}");

        var feed = Field(mod.Instance!, "_feed");
        var m = feed.GetType().GetMethod("OnCalc", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingMethodException("CombatFeed.OnCalc");
        var handler = (DamageCalculationHandler)Delegate.CreateDelegate(typeof(DamageCalculationHandler), feed, m);
        var p = (nint)(&hit);
        ref var calc = ref Unsafe.As<nint, DamageCalculation>(ref p);
        handler(ref calc);
    }

    /// <summary>OnCalc handed a DamageCalculation whose hit is at address 0: any read of it throws.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    // the heal event the game posts, built the way Kiln builds one, with the cause set by name
    private static EntityHealEvent HealEvent(EntityId target, int amount, int before, int max, string cause)
    {
        var ctor = typeof(EntityHealEvent).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
                       [typeof(EntityId), typeof(int), typeof(int), typeof(int), typeof(bool)], null)
                   ?? throw new MissingMethodException("EntityHealEvent(EntityId, int, int, int, bool)");
        var e = (EntityHealEvent)ctor.Invoke([target, amount, before, max, true]);
        var f = typeof(EntityHealEvent).GetField("<Cause>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingFieldException("EntityHealEvent.Cause");
        f.SetValue(e, Enum.Parse<HealCause>(cause));
        return e;
    }

    private static void OnHeal(ModHandle mod, EntityHealEvent e)
    {
        var feed = Field(mod.Instance!, "_feed");
        var m = feed.GetType().GetMethod("OnHeal", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingMethodException("CombatFeed.OnHeal");
        m.Invoke(feed, [e]);
    }

    private static void CalcUnreadable(ModHandle mod)
    {
        var feed = Field(mod.Instance!, "_feed");
        var m = feed.GetType().GetMethod("OnCalc", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingMethodException("CombatFeed.OnCalc");
        var handler = (DamageCalculationHandler)Delegate.CreateDelegate(typeof(DamageCalculationHandler), feed, m);
        nint zero = 0;
        handler(ref Unsafe.As<nint, DamageCalculation>(ref zero));
    }

    private readonly record struct Target(ulong Entity, int Observed, float Cut);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Target MainTarget(ModHandle mod)
    {
        var info = Field(Field(mod.Instance!, "_model"), "_target");   // a boxed copy of Core.TargetInfo
        var factors = Field(info, "Factors");                           // TypeFactors: an inline array, cut first
        return new Target((ulong)Field(info, "Entity"), (int)Field(info, "ObservedMask"), (float)Field(factors, "_e0"));
    }

    private static object Field(object o, string name) =>
        (o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
         ?? throw new MissingFieldException(o.GetType().Name, name)).GetValue(o)
        ?? throw new InvalidOperationException($"{o.GetType().Name}.{name} is null");

    // `ldm export` writes the session JSON to the mod's data folder and replies with its path
    private static void ExportClock(ModHandle mod, DateTimeOffset when)
    {
        var f = mod.Instance!.GetType().GetField("ExportClock", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingFieldException("LovelessDamageMeterMod.ExportClock");
        f.SetValue(mod.Instance, (Func<DateTimeOffset>)(() => when));
    }

    private static string ExportPath(KilnHarness kiln)
    {
        var r = kiln.RunCommand("ldm export");
        Assert.True(r.Error is null, $"{r.Error}\n{kiln.DumpLogs()}");
        var path = r.Output.LastOrDefault(l => l.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
        Assert.True(path != null && File.Exists(path), $"no export: {string.Join(" | ", r.Output)}\n{kiln.DumpLogs()}");
        return path!;
    }

    private static JsonDocument Export(KilnHarness kiln, ModHandle mod)
    {
        var r = kiln.RunCommand("ldm export");
        Assert.True(r.Error is null, $"{r.Error}\n{kiln.DumpLogs()}");
        var path = r.Output.LastOrDefault(l => l.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
        Assert.True(path != null && File.Exists(path), $"no export: {string.Join(" | ", r.Output)}\n{kiln.DumpLogs()}");
        var doc = JsonDocument.Parse(File.ReadAllText(path!));
        File.Delete(path!);   // keep the exports folder empty between tests
        return doc;
    }
}
