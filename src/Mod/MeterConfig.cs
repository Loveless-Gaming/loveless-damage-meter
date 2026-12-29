// Copyright (C) 2026 Loveless Gaming
// SPDX-License-Identifier: GPL-3.0-or-later

using Kiln;

namespace LovelessDamageMeter;

public enum PanelCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

public enum PanelMode
{
    Compact,
    Expanded,
}

public enum ExportFormat
{
    Json,
    Csv,
    Both,
}

/// <summary>The player's settings (kiln/config or the profile's config folder: loveless-damage-meter-client.json). Every
/// entry applies live from Kiln's Settings page.</summary>
public sealed class MeterConfig
{
    public GeneralSection General { get; set; } = new();
    public LayoutSection Layout { get; set; } = new();
    public SectionsSection Sections { get; set; } = new();
    public ColoursSection Colours { get; set; } = new();
    public ExportSection Export { get; set; } = new();
}

[Comment("What the meter counts and when it shows.")]
public sealed class GeneralSection
{
    [Comment("Show the panel. The show/hide key flips this.")]
    public bool Show { get; set; } = true;

    [Comment("Compact: a header, the top three bars and one line. Expanded: every section and the pages.")]
    public PanelMode Mode { get; set; } = PanelMode.Expanded;

    [Comment("Show only you and your summons (on), or everyone in the world you host (off).")]
    public bool MeOnly { get; set; } = false;

    [Comment("Seconds without a hit dealt or taken after which a fight ends."), Range(2, 60, 1, Unit = "s")]
    public int FightEndSeconds { get; set; } = 8;

    [Comment("Hide the panel out of combat. It still shows while Kiln's cursor is up, so you can move it.")]
    public bool AutoHide { get; set; } = false;

    [Comment("Seconds after a fight ends before the panel hides (with Auto hide on)."), Range(0, 120, 1, Unit = "s")]
    public int AutoHideDelaySeconds { get; set; } = 10;

    [Comment("Count real healing: what was restored, overheal and natural regeneration left out. Kiln holds hits on you for one game step (about 16 ms) while this is on.")]
    public bool TrackHealing { get; set; } = true;

    [Comment("How many finished fights the History page keeps."), Range(1, 30)]
    public int HistoryFights { get; set; } = 10;

    [Comment("Short: 1.2k, 34k, 1.5M. Full: 1,234.")]
    public NumberStyleSetting Numbers { get; set; } = NumberStyleSetting.Short;
}

public enum NumberStyleSetting
{
    Short,
    Full,
}

[Comment("Where the panel sits and how big it is. Dragging the panel (while Kiln's cursor is up) wins until you reset its position.")]
public sealed class LayoutSection
{
    [Comment("The corner the panel is measured from; it grows away from that corner.")]
    public PanelCorner Anchor { get; set; } = PanelCorner.TopLeft;

    [Comment("Distance from the anchor corner, sideways, in pixels at UI scale 1."), Range(0, 2000, 1, Unit = "px")]
    public int OffsetX { get; set; } = 24;

    [Comment("Distance from the anchor corner, up or down, in pixels at UI scale 1."), Range(0, 2000, 1, Unit = "px")]
    public int OffsetY { get; set; } = 260;

    [Comment("Size of everything in the panel."), Range(0.5, 2.0, 0.05)]
    public double Scale { get; set; } = 1.0;

    [Comment("Width of the panel in pixels at UI scale 1."), Range(180, 640, 10, Unit = "px")]
    public int Width { get; set; } = 280;

    [Comment("Background opacity: 0 is see-through, 1 solid."), Range(0.0, 1.0, 0.05)]
    public double Opacity { get; set; } = 0.62;

    [Comment("Text size in pixels at scale 1."), Range(9, 24, 1, Unit = "px")]
    public int FontSize { get; set; } = 13;

    [Comment("Bars per table before the rest is summed as \"+N more\"."), Range(1, 20)]
    public int MaxRows { get; set; } = 6;
}

[Comment("Which parts of the Overview page show.")]
public sealed class SectionsSection
{
    public bool DamageDealt { get; set; } = true;
    public bool DamageTaken { get; set; } = true;
    public bool Healing { get; set; } = true;
    public bool Session { get; set; } = true;
    [Comment("Damage per type (cut, pierce, fire ...) under dealt and taken.")]
    public bool DamageTypes { get; set; } = true;
    [Comment("The best 5-second DPS of the fight and of the session.")]
    public bool PeakDps { get; set; } = true;
    [Comment("Time in combat this session.")]
    public bool CombatTime { get; set; } = true;
}

[Comment("Colours as #RRGGBB. A value that is not a colour falls back to the default.")]
public sealed class ColoursSection
{
    public string Background { get; set; } = "#0E0F13";
    public string Text { get; set; } = "#E6E1D3";
    public string Muted { get; set; } = "#9A968C";
    [Comment("The header line.")]
    public string Accent { get; set; } = "#E8B04A";
    [Comment("Your own bar.")]
    public string You { get; set; } = "#D9822B";
    [Comment("Other players' bars, in the order they are first seen (comma separated).")]
    public string Others { get; set; } = "#4FA3D9,#7BC96F,#C77DDB,#E0C341,#E06A6A,#5FCFC0";
    [Comment("Better than normal on the Target page.")]
    public string Good { get; set; } = "#6FD27A";
    [Comment("Worse than normal, or immune, on the Target page.")]
    public string Bad { get; set; } = "#E36A5C";
}

[Comment("Saving the session to the mod's data folder (kiln/data/loveless-damage-meter). Nothing is written to your world.")]
public sealed class ExportSection
{
    public ExportFormat Format { get; set; } = ExportFormat.Json;

    [Comment("Save the session automatically before it is reset.")]
    public bool OnSessionReset { get; set; } = false;
}
