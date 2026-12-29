// Copyright (C) 2026 Loveless Gaming
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Kiln;
using LovelessDamageMeter.Core;

namespace LovelessDamageMeter;

/// <summary>The settings the draw callback needs, parsed once per config change (never per frame).</summary>
internal sealed class PanelStyle
{
    public float Scale = 1, Width = 280, FontSize = 13, Opacity = 0.62f;
    public int MaxRows = 6;
    public Color Background = new(14, 15, 19), Text = new(230, 225, 211), Muted = new(154, 150, 140), Accent = new(232, 176, 74);
    public Color You = new(217, 130, 43), Good = new(111, 210, 122), Bad = new(227, 106, 92);
    public Color[] Others = [new(79, 163, 217), new(123, 201, 111), new(199, 125, 219)];

    // fixed colours per damage type (cut, pierce, blunt, poison, fire, ice, lightning, shroud, explosion, other)
    public static readonly Color[] TypeColors =
    [
        new(200, 200, 205), new(170, 190, 150), new(190, 160, 120), new(120, 200, 80), new(240, 120, 50),
        new(110, 190, 240), new(230, 220, 90), new(170, 110, 220), new(240, 160, 90), new(140, 140, 140),
    ];

    public static PanelStyle From(MeterConfig c)
    {
        var d = new PanelStyle();
        var s = new PanelStyle
        {
            Scale = (float)Math.Clamp(c.Layout.Scale, 0.5, 2.0),
            Width = Math.Clamp(c.Layout.Width, 180, 640),
            FontSize = Math.Clamp(c.Layout.FontSize, 9, 24),
            Opacity = (float)Math.Clamp(c.Layout.Opacity, 0, 1),
            MaxRows = Math.Clamp(c.Layout.MaxRows, 1, 20),
            Background = Hex(c.Colours.Background, d.Background),
            Text = Hex(c.Colours.Text, d.Text),
            Muted = Hex(c.Colours.Muted, d.Muted),
            Accent = Hex(c.Colours.Accent, d.Accent),
            You = Hex(c.Colours.You, d.You),
            Good = Hex(c.Colours.Good, d.Good),
            Bad = Hex(c.Colours.Bad, d.Bad),
        };
        var others = (c.Colours.Others ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => TryHex(x, out var col) ? col : (Color?)null).Where(x => x != null).Select(x => x!.Value).ToArray();
        s.Others = others.Length > 0 ? others : d.Others;
        return s;
    }

    public Color Tint(Tint t, int slot) => t switch
    {
        Core.Tint.Muted => Muted,
        Core.Tint.Accent => Accent,
        Core.Tint.Good => Good,
        Core.Tint.Bad => Bad,
        Core.Tint.Player => PlayerColor(slot),
        Core.Tint.Summon => Dim(PlayerColor(slot)),
        Core.Tint.Type => (uint)slot < TypeColors.Length ? TypeColors[slot] : Muted,
        _ => Text,
    };

    public Color PlayerColor(int slot) => slot <= 0 ? You : Others[(slot - 1) % Others.Length];

    private static Color Dim(Color c) => new((byte)(c.R * 0.65f), (byte)(c.G * 0.65f), (byte)(c.B * 0.65f), c.A);

    public static Color Hex(string? s, Color fallback) => TryHex(s, out var c) ? c : fallback;

    public static bool TryHex(string? s, out Color c)
    {
        c = default;
        if (string.IsNullOrWhiteSpace(s)) return false;
        var t = s.Trim().TrimStart('#');
        if (t.Length != 6 || !uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
        c = new Color((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }
}
