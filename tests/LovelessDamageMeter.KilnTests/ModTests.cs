// Copyright (C) 2026 Loveless Gaming
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using Kiln;
using Kiln.TestKit;
using LovelessDamageMeter;
using Xunit;

namespace LovelessDamageMeter.KilnTests;

/// <summary>The mod loaded by Kiln's own loader, as a hosting client (single player): hits from Kiln.Combat's
/// fake reach the combat feed, and the session export (a chat/console command) shows what was counted.</summary>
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
        // nothing thrown out of a handler: no Kiln error lines for the mod
        Assert.False(kiln.LogsOf(mod).Any(l => l.Level == LogLevel.Error), kiln.DumpLogs());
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
    }

    // `ldm export` writes the session JSON to the mod's data folder and replies with its path
    private static JsonDocument Export(KilnHarness kiln, ModHandle mod)
    {
        var r = kiln.RunCommand("ldm export");
        Assert.True(r.Error is null, $"{r.Error}\n{kiln.DumpLogs()}");
        var path = r.Output.LastOrDefault(l => l.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
        Assert.True(path != null && File.Exists(path), $"no export: {string.Join(" | ", r.Output)}\n{kiln.DumpLogs()}");
        var doc = JsonDocument.Parse(File.ReadAllText(path!));
        File.Delete(path!);   // two exports in one second would share a name
        return doc;
    }
}
