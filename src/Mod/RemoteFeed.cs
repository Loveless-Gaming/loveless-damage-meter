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

    public RemoteFeed(MeterModel model, MeterClock clock, Logger log)
    {
        _model = model;
        _clock = clock;
        _log = log;
    }

    public bool Active => _sub != null;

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
            if (!Client.Available || !Client.IsRemote) return;  // hosting: CombatFeed has the real events
            if (ev.IsResourceChange || ev.IsHealing || ev.IsImmune || ev.Amount == 0) return;
            var me = Client.LocalPlayer;
            if (me.IsNone) return;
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
