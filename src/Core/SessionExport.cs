// Copyright (C) 2026 Loveless Gaming
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;
using System.Text.Json;

namespace LovelessDamageMeter.Core;

/// <summary>Writes the session as JSON or CSV text. Pure: the mod decides where the file goes (its data folder).</summary>
public static class SessionExport
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Json(in MeterModel.Snapshot s, DateTimeOffset when)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("mod", "loveless-damage-meter");
            w.WriteString("exported", when.ToString("O", Inv));
            w.WriteNumber("combatSeconds", Math.Round(s.SessionCombat, 1));
            w.WriteNumber("sessionSeconds", Math.Round(s.SessionLength, 1));

            w.WriteStartArray("sources");
            foreach (var r in s.Session.Sources.Values.OrderByDescending(r => r.Stats.Damage))
            {
                w.WriteStartObject();
                w.WriteString("name", s.SourceName(r.Source));
                w.WriteString("owner", s.SourceName(r.Owner));
                w.WriteBoolean("summon", r.IsSummon);
                Stats(w, r.Stats);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("abilities");
            foreach (var (k, st) in s.Session.Abilities.OrderByDescending(kv => kv.Value.Damage))
            {
                w.WriteStartObject();
                w.WriteString("ability", s.AbilityName(k.Ability));
                w.WriteString("source", s.SourceName(k.Source));
                Stats(w, st);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("taken");
            foreach (var (p, t) in s.Session.Taken)
            {
                w.WriteStartObject();
                w.WriteString("player", s.SourceName(p));
                w.WriteNumber("damage", t.Damage);
                w.WriteNumber("hits", t.Hits);
                w.WriteNumber("topHit", t.TopHit);
                Types(w, t.ByType);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("healing");
            foreach (var (p, h) in s.Session.Healing)
            {
                w.WriteStartObject();
                w.WriteString("player", s.SourceName(p));
                w.WriteNumber("effective", h.Effective);
                w.WriteNumber("overheal", h.Overheal);
                w.WriteNumber("heals", h.Heals);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("fights");
            foreach (var f in s.History)
            {
                w.WriteStartObject();
                w.WriteNumber("number", f.Number);
                w.WriteNumber("seconds", Math.Round(f.Duration, 1));
                w.WriteNumber("damage", f.DamageAll);
                w.WriteNumber("damageMine", f.DamageMine);
                w.WriteNumber("peakDps", Math.Round(f.PeakAll, 1));
                w.WriteNumber("kills", f.KillsAll);
                w.WriteNumber("taken", f.TakenAll);
                w.WriteNumber("healed", f.HealAll);
                w.WriteString("topSource", f.TopSource);
                w.WriteString("mainTarget", f.MainTarget);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void Stats(Utf8JsonWriter w, DealtStats st)
    {
        w.WriteNumber("damage", st.Damage);
        w.WriteNumber("hits", st.Hits);
        w.WriteNumber("crits", st.Crits);
        w.WriteNumber("topHit", st.TopHit);
        w.WriteNumber("kills", st.Kills);
        Types(w, st.ByType);
    }

    private static void Types(Utf8JsonWriter w, in TypeAmounts by)
    {
        w.WriteStartObject("byType");
        for (var i = 0; i < DmgTypes.Count; i++)
            if (by[i] > 0) w.WriteNumber(DmgTypes.Name(i).ToLowerInvariant(), by[i]);
        w.WriteEndObject();
    }

    /// <summary>One row per source and ability: kind,name,owner,damage,hits,crits,topHit,kills, then one column per type.</summary>
    public static string Csv(in MeterModel.Snapshot s)
    {
        var sb = new StringBuilder();
        sb.Append("kind,name,owner,damage,hits,crits,top_hit,kills");
        for (var i = 0; i < DmgTypes.Count; i++) sb.Append(',').Append(DmgTypes.Name(i).ToLowerInvariant());
        sb.Append('\n');
        foreach (var r in s.Session.Sources.Values.OrderByDescending(r => r.Stats.Damage))
            Row(sb, r.IsSummon ? "summon" : "player", s.SourceName(r.Source), s.SourceName(r.Owner), r.Stats);
        foreach (var (k, st) in s.Session.Abilities.OrderByDescending(kv => kv.Value.Damage))
            Row(sb, "ability", s.AbilityName(k.Ability), s.SourceName(k.Source), st);
        return sb.ToString();
    }

    private static void Row(StringBuilder sb, string kind, string name, string owner, DealtStats st)
    {
        sb.Append(kind).Append(',').Append(Cell(name)).Append(',').Append(Cell(owner)).Append(',')
          .Append(st.Damage.ToString(Inv)).Append(',').Append(st.Hits.ToString(Inv)).Append(',')
          .Append(st.Crits.ToString(Inv)).Append(',').Append(st.TopHit.ToString(Inv)).Append(',').Append(st.Kills.ToString(Inv));
        for (var i = 0; i < DmgTypes.Count; i++) sb.Append(',').Append(st.ByType[i].ToString(Inv));
        sb.Append('\n');
    }

    // RFC 4180: quote a cell that holds a comma, a quote or a line break; a leading = + - @ is prefixed so a
    // spreadsheet never runs a creature name as a formula
    public static string Cell(string v)
    {
        if (v.Length > 0 && v[0] is '=' or '+' or '-' or '@') v = "'" + v;
        return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }
}
