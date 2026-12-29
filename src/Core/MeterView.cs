// Copyright (C) 2026 Loveless Gaming
// SPDX-License-Identifier: GPL-3.0-or-later

namespace LovelessDamageMeter.Core;

public enum LineKind : byte
{
    /// <summary>The panel's top line: Left is the title, Right the page/mode tag.</summary>
    Header,
    /// <summary>A section caption: Left, Right a total.</summary>
    Section,
    /// <summary>A bar: Left label, Value, Right extra, Fraction 0..1, Color.</summary>
    Bar,
    /// <summary>Plain text: Left, optional Right aligned.</summary>
    Text,
    /// <summary>Muted text.</summary>
    Muted,
}

/// <summary>Colour roles; the mod maps them to real colours from the settings.</summary>
public enum Tint : byte
{
    Text,
    Muted,
    Accent,
    Good,
    Bad,
    /// <summary>A player's bar: <see cref="ViewLine.Slot"/> picks the palette entry (0 = the local player).</summary>
    Player,
    /// <summary>A summon's bar: the owner's palette entry, dimmed.</summary>
    Summon,
    /// <summary>A damage type's colour: <see cref="ViewLine.Slot"/> is the <see cref="DmgType"/>.</summary>
    Type,
}

public readonly record struct ViewLine(LineKind Kind, string Left, string Value = "", string Right = "", float Fraction = 0,
    Tint Tint = Tint.Text, int Slot = 0);

/// <summary>What the panel draws, built a few times a second off the draw thread; the draw callback only reads it.</summary>
public sealed class MeterView
{
    public static readonly MeterView Empty = new([], false, double.PositiveInfinity);

    public MeterView(ViewLine[] lines, bool inCombat, double idleSeconds)
    {
        Lines = lines;
        InCombat = inCombat;
        IdleSeconds = idleSeconds;
    }

    public ViewLine[] Lines { get; }
    public bool InCombat { get; }

    /// <summary>Seconds since the last fight ended (0 in combat, +inf before the first).</summary>
    public double IdleSeconds { get; }
}

public sealed record ViewOptions
{
    public Page Page { get; init; } = Page.Overview;
    public bool Compact { get; init; }
    /// <summary>Show only the local player (and their summons).</summary>
    public bool MeOnly { get; init; }
    public ulong LocalPlayer { get; init; }
    public NumberStyle Numbers { get; init; } = NumberStyle.Short;
    public int MaxRows { get; init; } = 8;
    public bool ShowDealt { get; init; } = true;
    public bool ShowTaken { get; init; } = true;
    public bool ShowHealing { get; init; } = true;
    public bool ShowSession { get; init; } = true;
    public bool ShowTypes { get; init; } = true;
    public bool ShowPeak { get; init; } = true;
    public bool ShowCombatTime { get; init; } = true;
    /// <summary>Why a feature is missing on this game build, shown once at the bottom (null: nothing missing).</summary>
    public string? Notice { get; init; }
    public bool HealingAvailable { get; init; } = true;
    public bool TargetAvailable { get; init; } = true;
}
