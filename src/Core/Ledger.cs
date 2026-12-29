// Copyright (C) 2026 Loveless Gaming
// SPDX-License-Identifier: GPL-3.0-or-later

namespace LovelessDamageMeter.Core;

/// <summary>Damage dealt by one row (a player, a summon, an ability).</summary>
public sealed class DealtStats
{
    public long Damage;
    public int Hits;
    public int Crits;
    public int TopHit;
    public int Kills;
    public TypeAmounts ByType;

    public void Add(in DealtHit h)
    {
        Damage += h.Amount;
        Hits++;
        if (h.Crit) Crits++;
        if (h.Amount > TopHit) TopHit = h.Amount;
        if (h.Kill) Kills++;
        ByType.Add(h.ByType);
    }

    public void Add(DealtStats o)
    {
        Damage += o.Damage;
        Hits += o.Hits;
        Crits += o.Crits;
        if (o.TopHit > TopHit) TopHit = o.TopHit;
        Kills += o.Kills;
        ByType.Add(o.ByType);
    }

    public double CritRate => Hits > 0 ? (double)Crits / Hits : 0;
}

/// <summary>A row of the dealt table: a player or a summon, with the player it is credited to.</summary>
public sealed class SourceRow
{
    public ulong Source;
    public ulong Owner;
    public bool IsSummon => Source != Owner;
    public readonly DealtStats Stats = new();
}

public sealed class TakenStats
{
    public long Damage;
    public int Hits;
    public int TopHit;
    public TypeAmounts ByType;

    public void Add(in TakenHit h)
    {
        Damage += h.Amount;
        Hits++;
        if (h.Amount > TopHit) TopHit = h.Amount;
        ByType.Add(h.ByType);
    }
}

public sealed class HealStats
{
    public long Effective;
    public long Overheal;
    public int Heals;
}

public readonly record struct AbilityKey(ulong Source, ulong Ability);

/// <summary>A rolling DPS window of whole seconds; keeps the highest value it has seen. No allocation after construction.</summary>
public sealed class PeakTracker
{
    public const int WindowSeconds = 5;
    private readonly long[] _buckets = new long[WindowSeconds];
    private long _second = long.MinValue;  // the second the newest bucket holds
    private long _first = long.MinValue;   // the first second with damage
    public double Peak { get; private set; }

    public void Add(double now, long amount)
    {
        Advance(now);
        _buckets[Mod(_second)] += amount;
        Update();
    }

    /// <summary>Moves the window to <paramref name="now"/> (old seconds drop out).</summary>
    public void Advance(double now)
    {
        var s = (long)Math.Floor(now);
        if (_second == long.MinValue)
        {
            _second = s;
            _first = s;
            return;
        }
        if (s <= _second) return;
        var steps = Math.Min(s - _second, WindowSeconds);
        for (long i = 1; i <= steps; i++) _buckets[Mod(_second + i)] = 0;
        _second = s;
    }

    private void Update()
    {
        long sum = 0;
        foreach (var b in _buckets) sum += b;
        // a fight shorter than the window divides by its own length, so a 2-second burst is not cut to 2/5
        var span = Math.Min(WindowSeconds, _second - _first + 1);
        var dps = (double)sum / Math.Max(1, span);
        if (dps > Peak) Peak = dps;
    }

    private static int Mod(long s) => (int)(((s % WindowSeconds) + WindowSeconds) % WindowSeconds);
}

/// <summary>Everything counted over a stretch of time: one fight, or the whole session. Mutated on one thread at a
/// time (the model's lock).</summary>
public class Ledger
{
    public readonly Dictionary<ulong, SourceRow> Sources = new();
    public readonly Dictionary<AbilityKey, DealtStats> Abilities = new();
    public readonly Dictionary<ulong, TakenStats> Taken = new();
    public readonly Dictionary<ulong, HealStats> Healing = new();
    public readonly Dictionary<ulong, long> TargetDamage = new();
    public readonly Dictionary<ulong, PeakTracker> PeakByOwner = new();
    public PeakTracker PeakAll { get; private set; } = new();

    public void AddDealt(double now, in DealtHit h)
    {
        if (!Sources.TryGetValue(h.Source, out var row))
            Sources[h.Source] = row = new SourceRow { Source = h.Source, Owner = h.Owner };
        row.Stats.Add(h);
        var key = new AbilityKey(h.Source, h.Ability);
        if (!Abilities.TryGetValue(key, out var ab)) Abilities[key] = ab = new DealtStats();
        ab.Add(h);
        TargetDamage[h.Target] = TargetDamage.GetValueOrDefault(h.Target) + h.Amount;
        if (!PeakByOwner.TryGetValue(h.Owner, out var pk)) PeakByOwner[h.Owner] = pk = new PeakTracker();
        pk.Add(now, h.Amount);
        PeakAll.Add(now, h.Amount);
    }

    public void AddTaken(in TakenHit h)
    {
        if (!Taken.TryGetValue(h.Player, out var t)) Taken[h.Player] = t = new TakenStats();
        t.Add(h);
    }

    public void AddHeal(in HealEvent e)
    {
        if (!Healing.TryGetValue(e.Player, out var s)) Healing[e.Player] = s = new HealStats();
        s.Effective += Math.Max(0, e.Effective);
        s.Overheal += Math.Max(0, e.Overheal);
        s.Heals++;
    }

    public virtual void Clear()
    {
        Sources.Clear();
        Abilities.Clear();
        Taken.Clear();
        Healing.Clear();
        TargetDamage.Clear();
        PeakByOwner.Clear();
        PeakAll = new PeakTracker();
    }

    /// <summary>Damage dealt by players matching <paramref name="owner"/> (0 = everyone), summons included.</summary>
    public DealtStats DealtBy(ulong owner)
    {
        var s = new DealtStats();
        foreach (var r in Sources.Values)
            if (owner == 0 || r.Owner == owner) s.Add(r.Stats);
        return s;
    }

    public TakenStats TakenBy(ulong player)
    {
        var s = new TakenStats();
        foreach (var (p, t) in Taken)
        {
            if (player != 0 && p != player) continue;
            s.Damage += t.Damage;
            s.Hits += t.Hits;
            if (t.TopHit > s.TopHit) s.TopHit = t.TopHit;
            s.ByType.Add(t.ByType);
        }
        return s;
    }

    public HealStats HealBy(ulong player)
    {
        var s = new HealStats();
        foreach (var (p, h) in Healing)
        {
            if (player != 0 && p != player) continue;
            s.Effective += h.Effective;
            s.Overheal += h.Overheal;
            s.Heals += h.Heals;
        }
        return s;
    }

    public double PeakFor(ulong owner) =>
        owner == 0 ? PeakAll.Peak : PeakByOwner.TryGetValue(owner, out var p) ? p.Peak : 0;

    /// <summary>The creature that took the most damage, 0 when none.</summary>
    public ulong MainTarget
    {
        get
        {
            ulong best = 0;
            long most = -1;
            foreach (var (t, d) in TargetDamage)
                if (d > most) (best, most) = (t, d);
            return best;
        }
    }
}

/// <summary>One fight: starts with the first hit dealt or taken, ends after the timeout without one.</summary>
public sealed class Fight : Ledger
{
    public int Number;
    public double Start;
    public double LastActivity;
    public bool Ended;

    /// <summary>The fight's length: up to now while it runs, up to its last hit once ended. At least one second, so a
    /// single hit is not divided by zero.</summary>
    public double Duration(double now) => Math.Max(1.0, (Ended ? LastActivity : Math.Max(now, LastActivity)) - Start);
}

/// <summary>A finished fight, kept for the History page.</summary>
public sealed record FightSummary(
    int Number, double Duration, long DamageAll, long DamageMine, double PeakAll, double PeakMine,
    int KillsAll, int KillsMine, long TakenAll, long TakenMine, long HealAll, long HealMine, string TopSource, string MainTarget);
