// Copyright (C) 2026 Loveless Gaming
// SPDX-License-Identifier: GPL-3.0-or-later

using Kiln;
using LovelessDamageMeter.Core;

namespace LovelessDamageMeter;

/// <summary>Feeds the model from Kiln's combat service while this game hosts the world (single player or co-op host):
/// <c>EntityDamagedEvent</c> for damage dealt, taken, crits and kills (it does not hold hits), an optional
/// <c>EntityHealEvent</c> filtered to players for real healing, <c>Combat.OnDamageCalculated</c> for ability names and
/// observed susceptibility, and attribute reads for the main target. Every part that is unavailable on this build turns
/// off alone, with one log line. No handler lets an exception out.</summary>
internal sealed class CombatFeed
{
    private readonly MeterModel _model;
    private readonly MeterClock _clock;
    private readonly Logger _log;
    private readonly HitStash _stash = new();
    private readonly HashSet<string> _said = new();

    private EventSubscription? _damaged;
    private EventSubscription? _heal;
    private IDisposable? _calc;
    private bool _calcTried;
    private volatile string? _calcError;   // the first failure on the worker thread, said once on the tick thread
    private readonly List<EntityId> _healWatched = new();
    private bool _wantHealing = true;
    private ulong _step;
    private uint _serverSession;

    // the main target's observed susceptibility, from hits (tick thread only)
    private uint _obsTarget;
    private TypeFactors _obsFactors;
    private int _obsMask;

    private static readonly AttributeId[] SusceptibilityIds =
    [
        GameAttributes.DamageSusceptibility_Cut, GameAttributes.DamageSusceptibility_Pierce, GameAttributes.DamageSusceptibility_Blunt,
        GameAttributes.DamageSusceptibility_Poison, GameAttributes.DamageSusceptibility_Fire, GameAttributes.DamageSusceptibility_Ice,
        GameAttributes.DamageSusceptibility_Lightning, GameAttributes.DamageSusceptibility_Fog,
        GameAttributes.DamageSusceptibility_Physical, GameAttributes.DamageSusceptibility_Magical,
    ];
    private readonly AttributeValue?[] _attrBuf = new AttributeValue?[10];

    public CombatFeed(MeterModel model, MeterClock clock, Logger log)
    {
        _model = model;
        _clock = clock;
        _log = log;
    }

    public bool HealingActive => _heal != null;
    public bool AbilitiesActive => _calc != null;
    public bool TargetReadsWork { get; private set; } = true;

    /// <summary>Whether the healing subscription should exist (the setting).</summary>
    public bool WantHealing
    {
        get => _wantHealing;
        set => _wantHealing = value;
    }

    public void Start()
    {
        try
        {
            _damaged = Events.On<EntityDamagedEvent>(OnDamaged, EventPriority.Monitor);
        }
        catch (Exception e)
        {
            Once("damaged", $"combat events unavailable ({e.GetType().Name}: {e.Message}): the meter counts nothing while hosting");
        }
    }

    public void Stop()
    {
        Dispose(ref _damaged);
        Dispose(ref _heal);
        try { _calc?.Dispose(); } catch { /* unloading */ }
        _calc = null;
    }

    /// <summary>Every server step while hosting (Context.Tick.Pre).</summary>
    public void OnTick(in TickInfo tick)
    {
        try
        {
            _clock.AdvanceGame(tick.ClockDelta);
            _step++;
            var now = _clock.Now;
            _model.Tick(now);

            var session = ServerWorld();
            if (session != _serverSession)
            {
                // a new hosted world: entity ids start over, so the running fight and per-entity caches go
                _serverSession = session;
                _model.ResetFight();
                _model.ForgetWorldNames();
                _stash.Clear();
                _obsTarget = 0;
                _obsMask = 0;
            }

            if (!_calcTried) TryRegisterCalc();
            if (_calcError is { } calcError)
                Once("calc-handler", $"a damage calculation could not be read (guarded, said once): {calcError}");
            if (_step % 30 == 0) UpdateHealSubscription();
            if (_step % 20 == 0) ReadMainTarget(now);
        }
        catch (Exception e)
        {
            Once("tick", $"tick handler failed once and is guarded: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>Which server world this game hosts: <c>Client.ServerWorldSession</c> counts hosted games. A test sets its
    /// own, as Kiln.TestKit has no fake of kiln.client.</summary>
    internal Func<uint> ServerWorld = static () =>
    {
        try { return Client.Available ? Client.ServerWorldSession : 0; }
        catch { return 0; }
    };

    private void OnDamaged(EntityDamagedEvent e)
    {
        try
        {
            if (e.IsWeakSpot || e.Amount <= 0 || (e.Flags & HitFlags.Healing) != 0) return;
            if ((e.Flags & (HitFlags.Terrain | HitFlags.Building)) != 0) return;
            var now = _clock.Now;
            var target = e.RootTarget.IsNone ? e.Target : e.RootTarget;
            var by = e.DamageByType;

            if (target.IsPlayer)
            {
                var taken = new TakenHit { Player = target.Value, Attacker = e.Attacker.Value, Amount = e.Amount };
                Map(by, ref taken.ByType, e.Amount);
                EnsurePlayerName(target);
                _model.AddTaken(now, taken);
                return;
            }

            if (e.OwnerPlayer.IsNone) return;  // a creature hitting a creature, a trap: not a player's damage
            // mining, felling and smashing: wood, stone and metal damage is not combat
            var harvest = by[DamageType.Wood] + by[DamageType.Stone] + by[DamageType.Metal];
            if (harvest > 0 && harvest * 2 >= e.Amount) return;

            var source = e.Attacker.IsNone ? e.OwnerPlayer : e.Attacker;
            var hit = new DealtHit
            {
                Source = source.Value,
                Owner = e.OwnerPlayer.Value,
                Target = target.Value,
                Amount = e.Amount,
                Crit = (e.Flags & HitFlags.Crit) != 0,
                Kill = e.KillingBlow,
            };
            Map(by, ref hit.ByType, e.Amount);

            if (_stash.TryTake(e.ImpactId, target.Value, out var calc))
            {
                hit.Ability = AbilityKey(calc.Item, e.AttackCategory);
                Observe(target.Value, calc);
            }
            else hit.Ability = AbilityKey(0, e.AttackCategory);

            EnsurePlayerName(e.OwnerPlayer);
            if (source != e.OwnerPlayer) EnsureCreatureName(source, isSummon: true);
            EnsureCreatureName(target, isSummon: false);
            EnsureAbilityName(hit.Ability, calc.Item, e.AttackCategory, source != e.OwnerPlayer);
            _model.AddDealt(now, hit);
        }
        catch (Exception ex)
        {
            Once("damaged-handler", $"a damage event could not be counted (guarded, said once): {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void OnHeal(EntityHealEvent e)
    {
        try
        {
            if (e.Canceled || e.Cause == HealCause.Regeneration || !e.Target.IsPlayer) return;
            var eff = e.EffectiveAmount;
            var over = e.Overheal;
            if (eff <= 0 && over <= 0) return;
            EnsurePlayerName(e.Target);
            _model.AddHeal(_clock.Now, new HealEvent { Player = e.Target.Value, Effective = eff, Overheal = over });
        }
        catch (Exception ex)
        {
            Once("heal-handler", $"a heal could not be counted (guarded): {ex.GetType().Name}: {ex.Message}");
        }
    }

    // worker thread of the server step: copy what we need, nothing else (no Kiln calls, no allocation)
    private void OnCalc(ref DamageCalculation h)
    {
        try
        {
            if (!h.IsPlayerAttacker || h.IsHealing) return;
            Capture(h.ImpactId, h.Target, h.Weapon, h.Ammunition, h.PreTarget, h.Susceptible);
        }
        catch (Exception e)
        {
            // a worker thread: never throw back into the game's hit conclusion; the tick says it once
            _calcError ??= $"{e.GetType().Name}: {e.Message}";
        }
    }

    /// <summary>What <see cref="OnCalc"/> keeps of a player's hit: the item and, per type the hit carried, what the
    /// target did to it (susceptible / pre-target). Split out so a test can feed it: Kiln.TestKit has no fake of the
    /// damage computation, so the game is the only caller of OnCalc.</summary>
    internal void Capture(uint impact, EntityId target, ItemId weapon, ItemId ammunition, in DamageVector pre, in DamageVector sus)
    {
        try
        {
            var entry = new HitStash.Entry
            {
                Impact = impact,
                Target = target.Value,
                Weapon = weapon.Value,
                Item = ammunition.Value != 0 ? ammunition.Value : weapon.Value,
            };
            for (var i = 0; i < DmgTypes.Elemental; i++)
            {
                var kt = KilnType(i);
                var p = pre[kt];
                if (p > 0.0001f)
                {
                    entry.Susceptibility[i] = sus[kt] / p;
                    entry.Mask |= 1 << i;
                }
            }
            _stash.Put(entry);
        }
        catch (Exception e)
        {
            _calcError ??= $"{e.GetType().Name}: {e.Message}";
        }
    }

    private void TryRegisterCalc()
    {
        _calcTried = true;
        try
        {
            if (!Capabilities.Is("combat.damage_calc"))
            {
                Once("calc", "combat.damage_calc is off on this build: abilities show by attack kind only, the Target page uses stats only");
                return;
            }
            _calc = Combat.OnDamageCalculated(OnCalc, priority: int.MinValue);  // last: see the amount other mods left
            _log.Info("ability names and observed susceptibility: on (Combat.OnDamageCalculated)");
        }
        catch (Exception e)
        {
            Once("calc", $"Combat.OnDamageCalculated unavailable ({e.GetType().Name}: {e.Message}): abilities show by attack kind only");
        }
    }

    // real healing needs EntityHealEvent, which holds watched hits for one step: watch only the players' entities, and
    // only while the setting is on
    private void UpdateHealSubscription()
    {
        if (!_wantHealing)
        {
            if (_heal != null)
            {
                Dispose(ref _heal);
                _healWatched.Clear();
                _log.Info("healing: off (setting)");
            }
            return;
        }
        var players = CurrentPlayers();
        if (players.Count == 0) return;
        if (_heal != null && players.Count == _healWatched.Count && players.All(_healWatched.Contains)) return;
        Dispose(ref _heal);
        try
        {
            _heal = Events.On<EntityHealEvent>(OnHeal, EventFilter.ForEntities(players), EventPriority.Monitor);
            _healWatched.Clear();
            _healWatched.AddRange(players);
            _log.Info($"healing: on, watching {players.Count} player(s)");
        }
        catch (Exception e)
        {
            _wantHealing = false;
            Once("heal", $"healing events unavailable ({e.GetType().Name}: {e.Message}): healing is not counted");
        }
    }

    private List<EntityId> CurrentPlayers()
    {
        var list = new List<EntityId>();
        try
        {
            if (Players.Available)
                foreach (var p in Players.All)
                    if (!p.Entity.IsNone) list.Add(p.Entity);
        }
        catch { /* fall back to the local player */ }
        try
        {
            if (list.Count == 0 && Client.Available && !Client.LocalPlayer.IsNone) list.Add(Client.LocalPlayer);
        }
        catch { /* none */ }
        return list;
    }

    private void ReadMainTarget(double now)
    {
        var main = _model.Read(now, s => s.HasFight && !s.Fight.Ended ? s.Fight.MainTarget : 0UL);
        if (main == 0) return;
        var info = new TargetInfo { Entity = main };
        if (TargetReadsWork)
        {
            try
            {
                if (AttributeValues.Available)
                {
                    var n = AttributeValues.ReadMany(new EntityId((uint)main), SusceptibilityIds, _attrBuf);
                    if (n > 0)
                    {
                        var physical = _attrBuf[8]?.Value ?? 1.0;
                        var magical = _attrBuf[9]?.Value ?? 1.0;
                        for (var i = 0; i < DmgTypes.Elemental; i++)
                        {
                            if (_attrBuf[i] is not { } v) continue;
                            // the type's own value times its group's (physical: cut, pierce, blunt; magical: the elements)
                            var group = i <= 2 ? physical : i == 3 ? 1.0 : magical;
                            info.Factors[i] = (float)(v.Value * group);
                            info.KnownMask |= 1 << i;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                TargetReadsWork = false;
                Once("attr", $"target attribute reads unavailable ({e.GetType().Name}: {e.Message}): the Target page shows only types seen on hits");
            }
        }
        if (_obsTarget == main)
        {
            for (var i = 0; i < DmgTypes.Elemental; i++)
            {
                if ((_obsMask & (1 << i)) == 0) continue;
                info.Factors[i] = _obsFactors[i];
                info.KnownMask |= 1 << i;
                info.ObservedMask |= 1 << i;
            }
        }
        _model.SetTarget(info);
    }

    private void Observe(uint target, in HitStash.Entry calc)
    {
        if (calc.Mask == 0) return;
        if (_obsTarget != target)
        {
            _obsTarget = target;
            _obsMask = 0;
        }
        for (var i = 0; i < DmgTypes.Elemental; i++)
        {
            if ((calc.Mask & (1 << i)) == 0) continue;
            _obsFactors[i] = calc.Susceptibility[i];
            _obsMask |= 1 << i;
        }
    }

    // --- names: once per entity or ability, on the tick thread ---

    private void EnsurePlayerName(EntityId player)
    {
        if (player.IsNone || _model.HasSourceName(player.Value)) return;
        string? name = null;
        try { name = Players.Available ? Players.Find(player)?.Name : null; }
        catch { /* unnamed */ }
        var local = SafeLocal();
        _model.Name(player.Value, string.IsNullOrWhiteSpace(name) ? (player == local ? "You" : $"Player {player.Value}") : name);
    }

    private void EnsureCreatureName(EntityId entity, bool isSummon)
    {
        if (entity.IsNone) return;
        if (isSummon ? _model.HasSourceName(entity.Value) : _model.HasTargetName(entity.Value)) return;
        string? name = null;
        try { name = Creatures.Of(entity).Inspect()?.DisplayName; }
        catch { /* unnamed */ }
        name = string.IsNullOrWhiteSpace(name) ? (isSummon ? "Summon" : "Creature") : name;
        if (isSummon) _model.Name(entity.Value, name);
        else _model.NameTarget(entity.Value, name);
    }

    private void EnsureAbilityName(ulong key, uint item, byte attackCategory, bool summon)
    {
        if (_model.HasAbilityName(key)) return;
        var kind = ((AttackCategories)attackCategory).DisplayName();
        string? itemName = null;
        if (item != 0)
        {
            try { itemName = Items.DisplayName(new ItemId(item)); }
            catch { /* unnamed */ }
        }
        string name;
        if (!string.IsNullOrWhiteSpace(itemName)) name = attackCategory == 0 ? itemName : $"{itemName} ({kind})";
        else if (summon) name = attackCategory == 0 ? "Attack" : kind;
        else name = attackCategory == 0 ? "Other" : kind;
        _model.NameAbility(key, name);
    }

    private static EntityId SafeLocal()
    {
        try { return Client.Available ? Client.LocalPlayer : EntityId.None; }
        catch { return EntityId.None; }
    }

    // an item and an attack kind; the top bit keeps every key non-zero
    private static ulong AbilityKey(uint item, byte attackCategory) => (1UL << 63) | ((ulong)item << 8) | attackCategory;

    // our elemental index -> the game's DamageType
    private static DamageType KilnType(int i) => i switch
    {
        0 => DamageType.Cut,
        1 => DamageType.Pierce,
        2 => DamageType.Blunt,
        3 => DamageType.Poison,
        4 => DamageType.Fire,
        5 => DamageType.Ice,
        6 => DamageType.Lightning,
        _ => DamageType.Fog,
    };

    /// <summary>The game's per-type amounts onto the meter's types; anything Kiln could not attribute goes to Other.</summary>
    internal static void Map(DamageAmounts by, ref TypeAmounts into, int amount)
    {
        long sum = 0;
        for (var i = 0; i < DmgTypes.Elemental; i++)
        {
            var v = by[KilnType(i)];
            into[i] += v;
            sum += v;
        }
        var expl = by[DamageType.Explosion];
        into[(int)DmgType.Explosion] += expl;
        sum += expl;
        if (sum < amount) into[(int)DmgType.Other] += amount - sum;
    }

    private void Once(string key, string message)
    {
        lock (_said)
            if (!_said.Add(key)) return;
        _log.Warn(message);
    }

    private static void Dispose(ref EventSubscription? s)
    {
        try { s?.Dispose(); } catch { /* unloading */ }
        s = null;
    }
}
