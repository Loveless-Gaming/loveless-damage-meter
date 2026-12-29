// Copyright (C) 2026 Loveless Gaming
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;

namespace LovelessDamageMeter.Core;

/// <summary>Number, time and percent formatting. ASCII only (the game font has no middle dot or thin space).</summary>
public static class Fmt
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>A count of health points: "950", "1.2k", "34k", "1.5M" (Short) or "1,234" (Full).</summary>
    public static string Number(double value, NumberStyle style)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return "-";
        var neg = value < 0;
        var v = Math.Abs(value);
        string s;
        if (style == NumberStyle.Full)
            s = Math.Round(v, MidpointRounding.AwayFromZero).ToString("#,0", Inv);
        else if (Math.Round(v, MidpointRounding.AwayFromZero) < 1000)
            s = Math.Round(v, MidpointRounding.AwayFromZero).ToString("0", Inv);
        else
            s = Scaled(v);
        return neg ? "-" + s : s;
    }

    // 1.2k for 1,000-9,999; 12k for 10,000-999,999; then M and B the same way. Rounds down at the boundary so
    // 999,950 does not read "1000k".
    private static string Scaled(double v)
    {
        string[] units = ["k", "M", "B", "T"];
        var u = -1;
        while (v >= 1000 && u < units.Length - 1)
        {
            v /= 1000;
            u++;
        }
        if (u < 0) { v = 1; u = 0; }  // 999.6 rounds up to a thousand: "1.0k"
        if (v < 10)
        {
            var r = Math.Floor(v * 10) / 10;
            return r.ToString("0.0", Inv) + units[u];
        }
        var w = Math.Floor(v);
        if (w >= 1000 && u < units.Length - 1) return "1.0" + units[u + 1];
        return w.ToString("0", Inv) + units[u];
    }

    /// <summary>Seconds as "0:07", "1:05", "1:02:03".</summary>
    public static string Duration(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
        var t = (long)Math.Floor(seconds);
        var h = t / 3600;
        var m = t / 60 % 60;
        var s = t % 60;
        return h > 0
            ? string.Create(Inv, $"{h}:{m:00}:{s:00}")
            : string.Create(Inv, $"{m}:{s:00}");
    }

    /// <summary>A share 0..1 as "67%"; under 1 % with one decimal ("0.4%").</summary>
    public static string Percent(double share)
    {
        if (double.IsNaN(share) || share <= 0) return "0%";
        var p = share * 100;
        return p < 1 ? p.ToString("0.0", Inv) + "%" : Math.Round(p, MidpointRounding.AwayFromZero).ToString("0", Inv) + "%";
    }

    /// <summary>A multiplier as "x1.50".</summary>
    public static string Factor(double f) => "x" + f.ToString("0.00", Inv);
}
