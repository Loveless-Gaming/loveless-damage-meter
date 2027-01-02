// Copyright (C) 2026 Loveless Gaming
// SPDX-License-Identifier: GPL-3.0-or-later

using Kiln;
using LovelessDamageMeter.Core;

namespace LovelessDamageMeter;

/// <summary>On a client that joined someone else's world Kiln's combat events do not fire (they are the host's). There
/// the meter falls back to the game's floating damage numbers (<c>Ui.DamageNumbers</c>): your own hits and the hits you
/// take, as the numbers show them. No abilities, no healing, no target stats; types split evenly when a hit has several.</summary>
internal sealed class RemoteFeed
{
    private readonly MeterModel _model;
    private readonly MeterClock _clock;
    private readonly Logger _log;
    private IDisposable? _sub;
    private bool _failed;
    private uint _clientWorld;   // the last client world seen (UI thread); 0: none seen yet

    public RemoteFeed(MeterModel model, MeterClock clock, Logger log)
    {
        _model = model;
        _clock = clock;
        _log = log;
    }

    public bool Active => _sub != null;

    /// <summary>This client's player while it is joined to a world hosted elsewhere; <c>EntityId.None</c> while
    /// hosting, in the menu or loading. Reads <c>Client</c> in the game; a test sets its own, as Kiln.TestKit has no fake
    /// of kiln.client.</summary>
    internal Func<EntityId> JoinedAs = static () =>
        Client.Available && Client.IsRemote ? Client.LocalPlayer : EntityId.None;

    /// <summary>Which client world this game is in: <c>Client.ClientWorldSession</c> counts every hosted or joined game,
    /// 0 in the menu. A test sets its own, as Kiln.TestKit has no fake of kiln.client.</summary>
    internal Func<uint> ClientWorld = static () =>
    {
        try { return Client.Available ? Client.ClientWorldSession : 0; }
        catch { return 0; }
    };

    /// <summary>UI thread, every frame and before every floating number: on a new hosted or joined world, entity ids start
    /// over, so the running fight and the names go (the session stays). The hosted case is also caught on the server
    /// tick (CombatFeed); joining someone else's world is only seen here, since no server world runs then.</summary>
    public void CheckWorld()
    {
        var world = ClientWorld();
        if (world == 0 || world == _clientWorld) return;
        var first = _clientWorld == 0;
        _clientWorld = world;
        if (first) return;   // the first world this mod sees: nothing from an earlier one to forget
        _model.ResetFight();
        _model.ForgetWorldNames();
    }

    public void Start()
    {
        try
        {
            if (!Ui.DamageNumbers.Available)
            {
                _log.Info($"floating damage numbers unavailable ({Ui.DamageNumbers.UnavailableReason}): a joined client's meter stays empty");
                return;
            }
            _sub = Ui.DamageNumbers.Subscribe(OnNumber, order: int.MaxValue);
        }
        catch (Exception e)
        {
            _log.Info($"floating damage numbers unavailable ({e.GetType().Name}: {e.Message}): a joined client's meter stays empty");
        }
    }

    public void Stop()
    {
        try { _sub?.Dispose(); } catch { /* unloading */ }
        _sub = null;
    }

    // UI thread, once per number as it first draws
    private void OnNumber(DamageNumberEvent ev)
    {
        if (_failed) return;
        try
        {
            CheckWorld();
            var me = JoinedAs();
            if (me.IsNone) return;  // hosting: CombatFeed has the real events
            if (ev.IsResourceChange || ev.IsHealing || ev.IsImmune || ev.Amount == 0) return;
            var amount = (int)Math.Min(ev.Amount, int.MaxValue);
            var now = _clock.Now;
            if (ev.Target == me)
            {
                var t = new TakenHit { Player = me.Value, Attacker = ev.Attacker.Value, Amount = amount };
                Split(ev, ref t.ByType, amount);
                _model.AddTaken(now, t);
            }
            else if (ev.Attacker == me && !ev.Target.IsPlayer)
            {
                var h = new DealtHit
                {
                    Source = me.Value, Owner = me.Value, Target = ev.Target.Value, Amount = amount,
                    Crit = ev.IsCritical, Kill = ev.IsKillingBlow, Ability = 0,
                };
                Split(ev, ref h.ByType, amount);
                if (!_model.HasSourceName(me.Value)) _model.Name(me.Value, "You");
                _model.AddDealt(now, h);
            }
        }
        catch (Exception e)
        {
            _failed = true;
            _log.Warn($"floating-number fallback stopped after an error: {e.GetType().Name}: {e.Message}");
        }
    }

    private static void Split(DamageNumberEvent ev, ref TypeAmounts into, int amount)
    {
        Span<int> types = stackalloc int[DmgTypes.Elemental];
        var n = 0;
        for (var i = 0; i < DmgTypes.Elemental; i++)
            if (ev.HasDamageType(Kind(i))) types[n++] = i;
        if (n == 0)
        {
            into[(int)DmgType.Other] += amount;
            return;
        }
        var each = amount / n;
        for (var k = 0; k < n; k++) into[types[k]] += each + (k == 0 ? amount - each * n : 0);
    }

    private static DamageType Kind(int i) => i switch
    {
        0 => DamageType.Cut, 1 => DamageType.Pierce, 2 => DamageType.Blunt, 3 => DamageType.Poison,
        4 => DamageType.Fire, 5 => DamageType.Ice, 6 => DamageType.Lightning, _ => DamageType.Fog,
    };
}
