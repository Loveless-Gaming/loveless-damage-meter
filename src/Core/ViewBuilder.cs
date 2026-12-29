// Copyright (C) 2026 Loveless Gaming
// SPDX-License-Identifier: GPL-3.0-or-later

namespace LovelessDamageMeter.Core;

/// <summary>Turns the model into lines for the panel. Runs a few times a second (not per frame); allocates only then.</summary>
public sealed class ViewBuilder
{
    private readonly Dictionary<ulong, int> _slots = new();  // player -> palette slot; 0 is always the local player

    public MeterView Build(MeterModel model, double now, ViewOptions o)
    {
        var v = model.Read(now, s => Build(s, o));
        return new MeterView(v.Lines, v.InCombat, model.SecondsSinceCombat(now));
    }

    public MeterView Build(in MeterModel.Snapshot s, ViewOptions o)
    {
        var lines = new List<ViewLine>(32);
        var filter = o.MeOnly ? o.LocalPlayer : 0UL;
        var f = s.Fight;
        var have = s.HasFight;
        var dur = have ? f.Duration(s.Now) : 0;

        // header: the fight, its length and DPS; the tag says the page and who is shown
        var dealt = have ? f.DealtBy(filter) : new DealtStats();
        var title = have
            ? $"Fight {f.Number}  {Fmt.Duration(dur)}  {Fmt.Number(dealt.Damage / dur, o.Numbers)} DPS{(f.Ended ? "  (ended)" : "")}"
            : "No fight yet";
        var tag = (o.MeOnly ? "Me" : "All") + (o.Compact ? "" : $"  {(int)o.Page + 1}/{Pages.Count}");
        lines.Add(new ViewLine(LineKind.Header, title, Right: tag, Tint: Tint.Accent));

        if (o.Compact)
        {
            Compact(lines, s, o, filter, dealt, dur);
        }
        else
        {
            switch (o.Page)
            {
                case Page.Overview: Overview(lines, s, o, filter, dealt, dur); break;
                case Page.AbilitiesFight: Abilities(lines, s, have ? f : null, "Abilities this fight", o, filter); break;
                case Page.AbilitiesSession: Abilities(lines, s, s.Session, "Abilities this session", o, filter); break;
                case Page.Target: Target(lines, s, o); break;
                case Page.History: History(lines, s, o); break;
            }
            if (o.Notice is { Length: > 0 } n) lines.Add(new ViewLine(LineKind.Muted, n, Tint: Tint.Muted));
        }
        return new MeterView(lines.ToArray(), s.InCombat, 0);
    }

    private void Compact(List<ViewLine> lines, in MeterModel.Snapshot s, ViewOptions o, ulong filter, DealtStats dealt, double dur)
    {
        if (!s.HasFight) return;
        SourceBars(lines, s, s.Fight, o, filter, dur, Math.Min(3, o.MaxRows));
        var taken = s.Fight.TakenBy(o.MeOnly ? o.LocalPlayer : 0);
        var heal = s.Fight.HealBy(o.MeOnly ? o.LocalPlayer : 0);
        var parts = $"Taken {Fmt.Number(taken.Damage, o.Numbers)}";
        if (o.HealingAvailable) parts += $"   Healed {Fmt.Number(heal.Effective, o.Numbers)}";
        lines.Add(new ViewLine(LineKind.Muted, parts, Right: dealt.Kills > 0 ? $"{dealt.Kills} kills" : "", Tint: Tint.Muted));
    }

    private void Overview(List<ViewLine> lines, in MeterModel.Snapshot s, ViewOptions o, ulong filter, DealtStats dealt, double dur)
    {
        var f = s.Fight;
        var have = s.HasFight;
        var who = o.MeOnly ? o.LocalPlayer : 0;

        if (o.ShowDealt)
        {
            lines.Add(new ViewLine(LineKind.Section, "Damage dealt", Right: Fmt.Number(dealt.Damage, o.Numbers)));
            if (have && dealt.Hits > 0)
            {
                SourceBars(lines, s, f, o, filter, dur, o.MaxRows);
                lines.Add(new ViewLine(LineKind.Text,
                    $"Top {Fmt.Number(dealt.TopHit, o.Numbers)}   Crit {Fmt.Percent(dealt.CritRate)} ({dealt.Crits}/{dealt.Hits})",
                    Right: $"{dealt.Kills} {(dealt.Kills == 1 ? "kill" : "kills")}"));
                var extra = "";
                if (o.ShowPeak) extra = $"Peak {Fmt.Number(f.PeakFor(filter), o.Numbers)} DPS";
                if (o.ShowCombatTime) extra += (extra.Length > 0 ? "   " : "") + $"In combat {Fmt.Duration(s.SessionCombat)}";
                if (extra.Length > 0) lines.Add(new ViewLine(LineKind.Muted, extra, Tint: Tint.Muted));
                if (o.ShowTypes) TypeBars(lines, dealt.ByType, dealt.Damage, o);
            }
            else lines.Add(new ViewLine(LineKind.Muted, "Hit a creature to start a fight.", Tint: Tint.Muted));
        }

        if (o.ShowTaken && have)
        {
            var taken = f.TakenBy(who);
            if (taken.Hits > 0)
            {
                lines.Add(new ViewLine(LineKind.Section, "Damage taken", Right: Fmt.Number(taken.Damage, o.Numbers)));
                if (!o.MeOnly && f.Taken.Count > 1)
                {
                    foreach (var (p, t) in f.Taken.OrderByDescending(kv => kv.Value.Damage).Take(o.MaxRows))
                        lines.Add(new ViewLine(LineKind.Bar, s.SourceName(p), Fmt.Number(t.Damage, o.Numbers),
                            Fmt.Percent((double)t.Damage / Math.Max(1, taken.Damage)), (float)t.Damage / Math.Max(1, taken.Damage),
                            Tint.Player, SlotOf(p, o.LocalPlayer)));
                }
                lines.Add(new ViewLine(LineKind.Text, $"Top {Fmt.Number(taken.TopHit, o.Numbers)}   {taken.Hits} hits",
                    Right: $"{Fmt.Number(taken.Damage / dur, o.Numbers)}/s"));
                if (o.ShowTypes) TypeBars(lines, taken.ByType, taken.Damage, o);
            }
        }

        if (o.ShowHealing && o.HealingAvailable && have)
        {
            var heal = f.HealBy(who);
            if (heal.Heals > 0)
                lines.Add(new ViewLine(LineKind.Section, "Healing",
                    Right: Fmt.Number(heal.Effective, o.Numbers) + (heal.Overheal > 0 ? $"  (+{Fmt.Number(heal.Overheal, o.Numbers)} over)" : "")));
        }

        if (o.ShowSession)
        {
            var sd = s.Session.DealtBy(filter);
            var combat = s.SessionCombat;
            lines.Add(new ViewLine(LineKind.Section, "Session", Right: Fmt.Number(sd.Damage, o.Numbers)));
            lines.Add(new ViewLine(LineKind.Text,
                $"{Fmt.Number(combat > 0 ? sd.Damage / Math.Max(1, combat) : 0, o.Numbers)} DPS in combat   {sd.Kills} kills",
                Right: $"{Fmt.Duration(combat)} / {Fmt.Duration(s.SessionLength)}"));
            var st = s.Session.TakenBy(who);
            var sh = s.Session.HealBy(who);
            var line = $"Taken {Fmt.Number(st.Damage, o.Numbers)}";
            if (o.HealingAvailable) line += $"   Healed {Fmt.Number(sh.Effective, o.Numbers)}";
            if (o.ShowPeak) line += $"   Peak {Fmt.Number(s.Session.PeakFor(filter), o.Numbers)}";
            lines.Add(new ViewLine(LineKind.Muted, line, Tint: Tint.Muted));
        }
    }

    // one bar per player and summon, biggest first; summons are their own rows, credited (and coloured) to their owner
    private void SourceBars(List<ViewLine> lines, in MeterModel.Snapshot s, Ledger l, ViewOptions o, ulong filter, double dur, int max)
    {
        long total = 0, top = 0;
        foreach (var r in l.Sources.Values)
        {
            if (filter != 0 && r.Owner != filter) continue;
            total += r.Stats.Damage;
            if (r.Stats.Damage > top) top = r.Stats.Damage;
        }
        if (total <= 0) return;
        var rows = l.Sources.Values.Where(r => filter == 0 || r.Owner == filter).OrderByDescending(r => r.Stats.Damage).ToList();
        var shown = 0;
        foreach (var r in rows)
        {
            if (shown == max)
            {
                var rest = rows.Skip(max).Sum(x => x.Stats.Damage);
                lines.Add(new ViewLine(LineKind.Muted, $"+{rows.Count - max} more", Right: Fmt.Number(rest, o.Numbers), Tint: Tint.Muted));
                break;
            }
            var name = r.IsSummon ? $"{s.SourceName(r.Source)} ({s.SourceName(r.Owner)})" : s.SourceName(r.Source);
            lines.Add(new ViewLine(LineKind.Bar, name, Fmt.Number(r.Stats.Damage, o.Numbers),
                $"{Fmt.Number(r.Stats.Damage / dur, o.Numbers)}/s {Fmt.Percent((double)r.Stats.Damage / total)}",
                (float)r.Stats.Damage / top, r.IsSummon ? Tint.Summon : Tint.Player, SlotOf(r.Owner, o.LocalPlayer)));
            shown++;
        }
    }

    private static void TypeBars(List<ViewLine> lines, in TypeAmounts by, long total, ViewOptions o)
    {
        if (total <= 0) return;
        long top = 0;
        for (var i = 0; i < DmgTypes.Count; i++) top = Math.Max(top, by[i]);
        if (top <= 0) return;
        // biggest first; types with nothing are left out
        Span<int> order = stackalloc int[DmgTypes.Count];
        for (var i = 0; i < order.Length; i++) order[i] = i;
        for (var i = 1; i < order.Length; i++)
            for (var j = i; j > 0 && by[order[j]] > by[order[j - 1]]; j--) (order[j], order[j - 1]) = (order[j - 1], order[j]);
        foreach (var t in order)
        {
            var v = by[t];
            if (v <= 0) break;
            lines.Add(new ViewLine(LineKind.Bar, DmgTypes.Name(t), Fmt.Number(v, o.Numbers), Fmt.Percent((double)v / total),
                (float)v / top, Tint.Type, t));
        }
    }

    private void Abilities(List<ViewLine> lines, in MeterModel.Snapshot s, Ledger? l, string caption, ViewOptions o, ulong filter)
    {
        if (l == null || l.Abilities.Count == 0)
        {
            lines.Add(new ViewLine(LineKind.Section, caption));
            lines.Add(new ViewLine(LineKind.Muted, "Nothing yet.", Tint: Tint.Muted));
            return;
        }
        var rows = new List<(AbilityKey Key, DealtStats Stats, ulong Owner)>();
        long total = 0, top = 0;
        foreach (var (k, st) in l.Abilities)
        {
            var owner = l.Sources.TryGetValue(k.Source, out var src) ? src.Owner : k.Source;
            if (filter != 0 && owner != filter) continue;
            rows.Add((k, st, owner));
            total += st.Damage;
            top = Math.Max(top, st.Damage);
        }
        lines.Add(new ViewLine(LineKind.Section, caption, Right: Fmt.Number(total, o.Numbers)));
        if (total <= 0) return;
        var manyOwners = rows.Select(r => r.Owner).Distinct().Count() > 1;
        var max = Math.Max(o.MaxRows, 12);
        foreach (var r in rows.OrderByDescending(r => r.Stats.Damage).Take(max))
        {
            var src = l.Sources.TryGetValue(r.Key.Source, out var row) ? row : null;
            var name = s.AbilityName(r.Key.Ability);
            if (src is { IsSummon: true }) name = $"{s.SourceName(src.Source)}: {name}";
            if (manyOwners) name += $" [{s.SourceName(r.Owner)}]";
            lines.Add(new ViewLine(LineKind.Bar, name, Fmt.Number(r.Stats.Damage, o.Numbers),
                $"{Fmt.Percent((double)r.Stats.Damage / total)} c{Fmt.Percent(r.Stats.CritRate)}",
                (float)r.Stats.Damage / top, src is { IsSummon: true } ? Tint.Summon : Tint.Player, SlotOf(r.Owner, o.LocalPlayer)));
            lines.Add(new ViewLine(LineKind.Muted,
                $"  {r.Stats.Hits} hits   avg {Fmt.Number((double)r.Stats.Damage / Math.Max(1, r.Stats.Hits), o.Numbers)}   top {Fmt.Number(r.Stats.TopHit, o.Numbers)}",
                Right: r.Stats.Kills > 0 ? $"{r.Stats.Kills} kills" : "", Tint: Tint.Muted));
        }
        if (rows.Count > max) lines.Add(new ViewLine(LineKind.Muted, $"+{rows.Count - max} more", Tint: Tint.Muted));
    }

    private static void Target(List<ViewLine> lines, in MeterModel.Snapshot s, ViewOptions o)
    {
        var t = s.Target;
        if (!o.TargetAvailable)
        {
            lines.Add(new ViewLine(LineKind.Section, "Main target"));
            lines.Add(new ViewLine(LineKind.Muted, "Not available on this game build or when joined.", Tint: Tint.Muted));
            return;
        }
        if (t.Entity == 0 || t.KnownMask == 0)
        {
            lines.Add(new ViewLine(LineKind.Section, "Main target"));
            lines.Add(new ViewLine(LineKind.Muted, "Hit a creature to read it.", Tint: Tint.Muted));
            return;
        }
        var dealt = s.HasFight && s.Fight.TargetDamage.TryGetValue(t.Entity, out var d) ? d : 0;
        lines.Add(new ViewLine(LineKind.Section, s.TargetName(t.Entity), Right: Fmt.Number(dealt, o.Numbers)));
        for (var i = 0; i < DmgTypes.Elemental; i++)
        {
            if ((t.KnownMask & (1 << i)) == 0) continue;
            var fct = t.Factors[i];
            var seen = (t.ObservedMask & (1 << i)) != 0 ? "" : "~";
            if (fct <= 0.0005f)
                lines.Add(new ViewLine(LineKind.Text, DmgTypes.Name(i), Right: "immune", Tint: Tint.Bad));
            else
            {
                var tint = fct > 1.005f ? Tint.Good : fct < 0.995f ? Tint.Bad : Tint.Muted;
                var word = fct > 1.005f ? "weak" : fct < 0.995f ? "resists" : "normal";
                lines.Add(new ViewLine(LineKind.Text, DmgTypes.Name(i), Value: word, Right: seen + Fmt.Factor(fct), Tint: tint));
            }
        }
        lines.Add(new ViewLine(LineKind.Muted, "~ read from its stats; no mark: seen on a hit.", Tint: Tint.Muted));
    }

    private static void History(List<ViewLine> lines, in MeterModel.Snapshot s, ViewOptions o)
    {
        lines.Add(new ViewLine(LineKind.Section, "Last fights", Right: s.History.Count.ToString()));
        if (s.History.Count == 0)
        {
            lines.Add(new ViewLine(LineKind.Muted, "Finished fights show here.", Tint: Tint.Muted));
            return;
        }
        foreach (var h in s.History)
        {
            var dmg = o.MeOnly ? h.DamageMine : h.DamageAll;
            var kills = o.MeOnly ? h.KillsMine : h.KillsAll;
            var peak = o.MeOnly ? h.PeakMine : h.PeakAll;
            lines.Add(new ViewLine(LineKind.Text, $"#{h.Number}  {Fmt.Duration(h.Duration)}  {h.MainTarget}",
                Value: Fmt.Number(dmg, o.Numbers),
                Right: $"{Fmt.Number(dmg / Math.Max(1, h.Duration), o.Numbers)}/s" + (o.ShowPeak ? $" pk {Fmt.Number(peak, o.Numbers)}" : "") +
                       (kills > 0 ? $" K{kills}" : "")));
        }
    }

    // the local player is slot 0; everyone else gets the next free slot the first time they are seen
    private int SlotOf(ulong player, ulong local)
    {
        if (player == local && local != 0) return 0;
        if (_slots.TryGetValue(player, out var slot)) return slot;
        slot = _slots.Count + 1;
        _slots[player] = slot;
        return slot;
    }
}
