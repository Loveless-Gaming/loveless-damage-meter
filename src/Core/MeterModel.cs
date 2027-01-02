// Copyright (C) 2026 Loveless Gaming
// SPDX-License-Identifier: GPL-3.0-or-later

namespace LovelessDamageMeter.Core;

/// <summary>Susceptibility of the main target per elemental type, as the mod read it (1 = normal, 0 = immune).</summary>
public struct TargetInfo
{
    public ulong Entity;
    public TypeFactors Factors;
    /// <summary>Bit per elemental type: the factor is known.</summary>
    public int KnownMask;
    /// <summary>Bit per elemental type: the factor was seen on a real hit (more exact than the attribute read).</summary>
    public int ObservedMask;
}

/// <summary>The whole meter: the running fight, the session, the history and the names. Every member takes the model's
/// lock, so the game's tick thread, the UI thread and key callbacks can all call it. Time is seconds on a clock the caller
/// supplies (the game clock while hosting, so the pause menu stops fights; a stopwatch elsewhere).</summary>
public sealed class MeterModel
{
    private readonly object _lock = new();
    private readonly Dictionary<ulong, string> _sourceNames = new();
    private readonly Dictionary<ulong, string> _abilityNames = new();
    private readonly Dictionary<ulong, string> _targetNames = new();
    private readonly List<FightSummary> _history = new();
    private readonly Fight _fight = new();
    private readonly Ledger _session = new();
    private int _fightCount;
    private double _sessionCombat;   // seconds of finished fights
    private double _sessionStart = double.NaN;
    private double _lastCombatEnd = double.NegativeInfinity;
    private bool _haveFight;
    private TargetInfo _target;
    private long _version;

    /// <summary>Seconds without a hit after which a fight ends.</summary>
    public double FightTimeout { get; set; } = 8;

    /// <summary>How many finished fights the History page keeps.</summary>
    public int HistorySize { get; set; } = 10;

    /// <summary>The local player's key, for the "mine" columns of the history.</summary>
    public ulong LocalPlayer { get; set; }

    /// <summary>Changes on every update: the view rebuilds only when it moved.</summary>
    public long Version => Interlocked.Read(ref _version);

    public void Name(ulong source, string name)
    {
        lock (_lock) _sourceNames[source] = name;
    }

    public void NameAbility(ulong ability, string name)
    {
        lock (_lock) _abilityNames[ability] = name;
    }

    public void NameTarget(ulong target, string name)
    {
        lock (_lock) _targetNames[target] = name;
    }

    /// <summary>A new world: entity ids start over, so the names of players, summons and creatures by id go too
    /// (ability names are kept).</summary>
    public void ForgetWorldNames()
    {
        lock (_lock)
        {
            _sourceNames.Clear();
            _targetNames.Clear();
            Bump();
        }
    }

    public bool HasSourceName(ulong source)
    {
        lock (_lock) return _sourceNames.ContainsKey(source);
    }

    public bool HasAbilityName(ulong ability)
    {
        lock (_lock) return _abilityNames.ContainsKey(ability);
    }

    public bool HasTargetName(ulong target)
    {
        lock (_lock) return _targetNames.ContainsKey(target);
    }

    public void AddDealt(double now, in DealtHit h)
    {
        if (h.Amount <= 0) return;
        lock (_lock)
        {
            Touch(now);
            _fight.AddDealt(now, h);
            _session.AddDealt(now, h);
            Bump();
        }
    }

    public void AddTaken(double now, in TakenHit h)
    {
        if (h.Amount <= 0) return;
        lock (_lock)
        {
            Touch(now);
            _fight.AddTaken(h);
            _session.AddTaken(h);
            Bump();
        }
    }

    /// <summary>A heal counts toward the running fight if there is one, and always toward the session. It does not start a
    /// fight: eating out of combat is not combat.</summary>
    public void AddHeal(double now, in HealEvent e)
    {
        if (e.Effective <= 0 && e.Overheal <= 0) return;
        lock (_lock)
        {
            EndIfIdle(now);
            if (_haveFight && !_fight.Ended) _fight.AddHeal(e);
            _session.AddHeal(e);
            Bump();
        }
    }

    public void SetTarget(in TargetInfo t)
    {
        lock (_lock)
        {
            _target = t;
            Bump();
        }
    }

    /// <summary>Call regularly (the tick): ends a fight after the timeout.</summary>
    public void Tick(double now)
    {
        lock (_lock)
        {
            if (EndIfIdle(now)) Bump();
        }
    }

    public void ResetFight()
    {
        lock (_lock)
        {
            _fight.Clear();
            _haveFight = false;
            _target = default;
            Bump();
        }
    }

    public void ResetSession()
    {
        lock (_lock)
        {
            _fight.Clear();
            _haveFight = false;
            _session.Clear();
            _history.Clear();
            _sessionCombat = 0;
            _sessionStart = double.NaN;
            _fightCount = 0;
            _target = default;
            Bump();
        }
    }

    public bool InCombat(double now)
    {
        lock (_lock) return _haveFight && !_fight.Ended && now - _fight.LastActivity < FightTimeout;
    }

    /// <summary>Seconds since the last fight ended (0 while one runs, +inf before the first).</summary>
    public double SecondsSinceCombat(double now)
    {
        lock (_lock)
        {
            if (_haveFight && !_fight.Ended && now - _fight.LastActivity < FightTimeout) return 0;
            var end = _haveFight ? _fight.LastActivity + FightTimeout : _lastCombatEnd;
            return double.IsNegativeInfinity(end) ? double.PositiveInfinity : Math.Max(0, now - end);
        }
    }

    /// <summary>Runs <paramref name="read"/> under the lock with a consistent view of everything (for the view builder
    /// and the export). Keep it short.</summary>
    public T Read<T>(double now, Func<Snapshot, T> read)
    {
        lock (_lock)
        {
            EndIfIdle(now);
            return read(new Snapshot(this, now));
        }
    }

    // a hit: start a fight if none runs (ending a stale one first), extend the running one
    private void Touch(double now)
    {
        EndIfIdle(now);
        if (double.IsNaN(_sessionStart)) _sessionStart = now;
        if (!_haveFight || _fight.Ended)
        {
            _fight.Clear();
            _fight.Ended = false;
            _fight.Number = ++_fightCount;
            _fight.Start = now;
            _haveFight = true;
            _target = default;
        }
        _fight.LastActivity = Math.Max(_fight.LastActivity, now);
    }

    private bool EndIfIdle(double now)
    {
        if (!_haveFight || _fight.Ended || now - _fight.LastActivity < FightTimeout) return false;
        _fight.Ended = true;
        var d = _fight.Duration(now);
        _sessionCombat += d;
        _lastCombatEnd = _fight.LastActivity + FightTimeout;
        _history.Insert(0, Summarize(_fight, d));
        while (_history.Count > Math.Max(1, HistorySize)) _history.RemoveAt(_history.Count - 1);
        return true;
    }

    private FightSummary Summarize(Fight f, double duration)
    {
        var me = LocalPlayer;
        var all = f.DealtBy(0);
        var mine = me != 0 ? f.DealtBy(me) : new DealtStats();
        SourceRow? top = null;
        foreach (var r in f.Sources.Values)
            if (top == null || r.Stats.Damage > top.Stats.Damage) top = r;
        var target = f.MainTarget;
        return new FightSummary(f.Number, duration, all.Damage, mine.Damage, f.PeakFor(0), me != 0 ? f.PeakFor(me) : 0,
            all.Kills, mine.Kills, f.TakenBy(0).Damage, me != 0 ? f.TakenBy(me).Damage : 0,
            f.HealBy(0).Effective, me != 0 ? f.HealBy(me).Effective : 0,
            top != null ? SourceNameOf(top.Source) : "-", target != 0 ? TargetNameOf(target) : "-");
    }

    private void Bump() => Interlocked.Increment(ref _version);

    private string SourceNameOf(ulong s) => _sourceNames.TryGetValue(s, out var n) ? n : "Player";
    private string AbilityNameOf(ulong a) => a == 0 ? "Other" : _abilityNames.TryGetValue(a, out var n) ? n : "Unnamed";
    private string TargetNameOf(ulong t) => _targetNames.TryGetValue(t, out var n) ? n : "Creature";

    /// <summary>A consistent read of the model; valid only inside <see cref="Read{T}"/>.</summary>
    public readonly struct Snapshot
    {
        private readonly MeterModel _m;

        internal Snapshot(MeterModel m, double now)
        {
            _m = m;
            Now = now;
        }

        public double Now { get; }
        public bool HasFight => _m._haveFight;
        public Fight Fight => _m._fight;
        public Ledger Session => _m._session;
        public IReadOnlyList<FightSummary> History => _m._history;
        public TargetInfo Target => _m._target;
        public bool InCombat => _m._haveFight && !_m._fight.Ended;

        /// <summary>Combat time of the session, the running fight included.</summary>
        public double SessionCombat => _m._sessionCombat + (InCombat ? _m._fight.Duration(Now) : 0);

        /// <summary>Wall time since the session's first hit (on the caller's clock).</summary>
        public double SessionLength => double.IsNaN(_m._sessionStart) ? 0 : Math.Max(0, Now - _m._sessionStart);

        public string SourceName(ulong s) => _m.SourceNameOf(s);
        public string AbilityName(ulong a) => _m.AbilityNameOf(a);
        public string TargetName(ulong t) => _m.TargetNameOf(t);
    }
}
