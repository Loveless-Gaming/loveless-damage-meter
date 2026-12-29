// Copyright (C) 2026 Loveless Gaming
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.CompilerServices;

namespace LovelessDamageMeter.Core;

/// <summary>The damage types the meter shows, in display order. Kiln-free: the mod maps the game's types onto these.</summary>
public enum DmgType : byte
{
    Cut,
    Pierce,
    Blunt,
    Poison,
    Fire,
    Ice,
    Lightning,
    Shroud,
    Explosion,
    Other,
}

public static class DmgTypes
{
    public const int Count = 10;

    /// <summary>The eight types a creature has a susceptibility for (what the Target page lists).</summary>
    public const int Elemental = 8;

    private static readonly string[] Names = ["Cut", "Pierce", "Blunt", "Poison", "Fire", "Ice", "Lightning", "Shroud", "Explosion", "Other"];

    public static string Name(DmgType t) => (uint)t < Count ? Names[(int)t] : "?";
    public static string Name(int t) => (uint)t < Count ? Names[t] : "?";
}

/// <summary>Damage per <see cref="DmgType"/>, a fixed inline array: no allocation.</summary>
[InlineArray(DmgTypes.Count)]
public struct TypeAmounts
{
    private long _e0;

    public readonly long Total
    {
        get
        {
            long s = 0;
            for (var i = 0; i < DmgTypes.Count; i++) s += this[i];
            return s;
        }
    }

    public void Add(in TypeAmounts other)
    {
        for (var i = 0; i < DmgTypes.Count; i++) this[i] += other[i];
    }

    public void Clear()
    {
        for (var i = 0; i < DmgTypes.Count; i++) this[i] = 0;
    }
}

/// <summary>A value per elemental type and whether it is known.</summary>
[InlineArray(DmgTypes.Elemental)]
public struct TypeFactors
{
    private float _e0;
}

/// <summary>One hit a player or a player's summon dealt to a creature.</summary>
public struct DealtHit
{
    /// <summary>Who dealt it: the player, or the summon (its own row).</summary>
    public ulong Source;
    /// <summary>The player behind it (the same as <see cref="Source"/> for a player's own hit).</summary>
    public ulong Owner;
    public ulong Target;
    /// <summary>A key for the ability (weapon or spell and attack kind); 0 = unknown.</summary>
    public ulong Ability;
    public int Amount;
    public bool Crit;
    public bool Kill;
    public TypeAmounts ByType;
}

/// <summary>One hit a player took.</summary>
public struct TakenHit
{
    public ulong Player;
    public ulong Attacker;
    public int Amount;
    public TypeAmounts ByType;
}

/// <summary>Health a player really got back (overheal excluded by the caller; natural regeneration never reported).</summary>
public struct HealEvent
{
    public ulong Player;
    public int Effective;
    public int Overheal;
}

public enum NumberStyle
{
    /// <summary>1.2k, 34k, 1.5M</summary>
    Short,
    /// <summary>1,234</summary>
    Full,
}

public enum Page
{
    Overview,
    AbilitiesFight,
    AbilitiesSession,
    Target,
    History,
}

public static class Pages
{
    public const int Count = 5;

    public static string Name(Page p) => p switch
    {
        Page.Overview => "Overview",
        Page.AbilitiesFight => "Abilities (fight)",
        Page.AbilitiesSession => "Abilities (session)",
        Page.Target => "Target",
        Page.History => "History",
        _ => "?",
    };

    public static Page Next(Page p) => (Page)(((int)p + 1) % Count);
}
