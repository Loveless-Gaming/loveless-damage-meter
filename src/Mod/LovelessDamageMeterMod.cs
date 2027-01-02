// Copyright (C) 2026 Loveless Gaming
// SPDX-License-Identifier: GPL-3.0-or-later

using Kiln;
using LovelessDamageMeter.Core;

namespace LovelessDamageMeter;

/// <summary>Loveless Damage Meter: a compact, movable damage meter for Enshrouded on Kiln. A client mod: it loads in the
/// main menu and stays loaded; while this game hosts a world (single player, co-op host) Kiln's combat events feed it on
/// the server tick; on a client that joined another world it falls back to the floating damage numbers. It writes
/// nothing to the world save: only its settings file, and session exports in its own data folder when asked.</summary>
public sealed class LovelessDamageMeterMod : Mod
{
    internal const string Id = "loveless-damage-meter";

    private readonly MeterModel _model = new();
    private readonly MeterClock _clock = new();
    private readonly ViewBuilder _builder = new();
    private ModConfig<MeterConfig>? _cfg;
    private CombatFeed? _feed;
    private RemoteFeed? _remote;
    private Panel? _panel;
    private IDisposable? _settingsActions;
    private readonly List<CommandRegistration> _commands = new();

    // session state the keys change; the settings set where they start
    private volatile bool _show = true;
    private volatile bool _meOnly;
    private volatile bool _compact;
    private volatile int _page;

    private long _builtVersion = -1;
    private double _builtAt = double.NegativeInfinity;
    private long _lastBuildTicks;
    private volatile bool _dirty = true;
    private bool _wasHosting;
    private readonly HashSet<string> _said = new();

    public override void OnLoad()
    {
        _cfg = Config.Register<MeterConfig>(ConfigKind.Client);
        ApplyConfig(initial: true);
        _cfg.Changed += OnConfigChanged;

        _feed = new CombatFeed(_model, _clock, Log) { WantHealing = _cfg.Value.General.TrackHealing };
        _feed.Start();
        Context.Tick.Pre += OnTickPre;   // driven by the hosted server world; nothing runs in the menu or when joined

        _remote = new RemoteFeed(_model, _clock, Log);
        _remote.Start();

        // commands first: they work with no game UI (a console, the export)
        RegisterCommands();

        if (!Ui.Available)
        {
            Log.Info("no game UI here (kiln.ui unavailable): the meter counts but cannot draw; /ldm commands still work");
            return;
        }
        try
        {
            var lay = _cfg.Value.Layout;
            _panel = new Panel(m => Once("panel:" + m, m)) { Style = PanelStyle.From(_cfg.Value) };
            _panel.Create(lay.Anchor, lay.OffsetX, lay.OffsetY, startOpen: false);
            Ui.Frame += OnFrame;
        }
        catch (Exception e)
        {
            Log.Warn($"the panel could not be created ({e.GetType().Name}: {e.Message}): the meter counts but cannot draw");
            _panel = null;
        }

        RegisterKeys();
        RegisterSettingsActions();
        Log.Info($"loaded: panel {(_panel == null ? "off" : _panel.InHudEditor ? "on (in Kiln's HUD editor)" : "on (movable window)")}, keys Ctrl+F8 show/hide, F8 next page (rebind in Kiln > Keys)");
    }

    public override void OnUnload()
    {
        try { Ui.Frame -= OnFrame; } catch { /* unloading */ }
        try { Context.Tick.Pre -= OnTickPre; } catch { /* unloading */ }
        _feed?.Stop();
        _remote?.Stop();
        _panel?.Dispose();
        try { _settingsActions?.Dispose(); } catch { /* unloading */ }
        foreach (var c in _commands)
            try { c.Dispose(); } catch { /* unloading */ }
    }

    private void OnTickPre(in TickInfo tick)
    {
        _feed?.OnTick(tick);
    }

    // ---- the UI frame: clock when not hosting, the view a few times a second, visibility and placement ----

    private void OnFrame(UiDraw ui)
    {
        try
        {
            _remote?.CheckWorld();
            var hosting = SafeHosting();
            if (!hosting)
            {
                if (_wasHosting) _clock.SyncWall();
                _clock.AdvanceWall();
            }
            _wasHosting = hosting;

            var now = _clock.Now;
            var ticks = Environment.TickCount64;
            var version = _model.Version;
            // rebuild on change at most 8 times a second, and once a second anyway (durations move)
            if (_dirty || (version != _builtVersion && ticks - _lastBuildTicks >= 125) || ticks - _lastBuildTicks >= 1000)
            {
                _dirty = false;
                _builtVersion = version;
                _lastBuildTicks = ticks;
                _builtAt = now;
                if (_panel != null) _panel.View = _builder.Build(_model, now, ViewOptions(hosting));
            }

            if (_panel == null || _cfg == null) return;
            var g = _cfg.Value.General;
            var inGame = SafeInGame();
            var view = _panel.View;
            var autoHidden = g.AutoHide && !view.InCombat && view.IdleSeconds >= g.AutoHideDelaySeconds;
            // while Kiln's cursor is up the panel always shows, so it can be moved out of combat too
            var visible = _show && inGame && (!autoHidden || ui.Capturing);
            _panel.Frame(ui, visible);
        }
        catch (Exception e)
        {
            Once("frame", $"frame handler failed once and is guarded: {e.GetType().Name}: {e.Message}");
        }
    }

    private ViewOptions ViewOptions(bool hosting)
    {
        var c = _cfg!.Value;
        var local = SafeLocal();
        _model.LocalPlayer = local;
        string? notice = null;
        var remote = !hosting && SafeRemote();
        if (remote) notice = "Joined: your hits from floating numbers only.";
        else if (hosting && _feed is { AbilitiesActive: false } && (Page)_page is Page.AbilitiesFight or Page.AbilitiesSession)
            notice = "Ability names unavailable on this build.";
        return new ViewOptions
        {
            Page = (Page)_page,
            Compact = _compact,
            MeOnly = _meOnly,
            LocalPlayer = local,
            Numbers = c.General.Numbers == NumberStyleSetting.Full ? NumberStyle.Full : NumberStyle.Short,
            MaxRows = Math.Clamp(c.Layout.MaxRows, 1, 20),
            ShowDealt = c.Sections.DamageDealt,
            ShowTaken = c.Sections.DamageTaken,
            ShowHealing = c.Sections.Healing,
            ShowSession = c.Sections.Session,
            ShowTypes = c.Sections.DamageTypes,
            ShowPeak = c.Sections.PeakDps,
            ShowCombatTime = c.Sections.CombatTime,
            HealingAvailable = !remote && c.General.TrackHealing,
            TargetAvailable = !remote,
            Notice = notice,
        };
    }

    // ---- settings ----

    private void ApplyConfig(bool initial)
    {
        var c = _cfg!.Value;
        _model.FightTimeout = Math.Clamp(c.General.FightEndSeconds, 2, 60);
        _model.HistorySize = Math.Clamp(c.General.HistoryFights, 1, 30);
        if (initial)
        {
            _show = c.General.Show;
            _meOnly = c.General.MeOnly;
            _compact = c.General.Mode == PanelMode.Compact;
        }
        if (_panel != null) _panel.Style = PanelStyle.From(c);
        if (_feed != null) _feed.WantHealing = c.General.TrackHealing;
        _dirty = true;
    }

    private void OnConfigChanged(ConfigChangedEvent e)
    {
        try
        {
            ApplyConfig(initial: false);
            var c = _cfg!.Value;
            bool layoutChanged = false, sizeChanged = false;
            foreach (var path in e.Changed)
            {
                var p = path.ToLowerInvariant();
                if (p.EndsWith("general.show")) _show = c.General.Show;
                else if (p.EndsWith("general.meonly")) _meOnly = c.General.MeOnly;
                else if (p.EndsWith("general.mode")) _compact = c.General.Mode == PanelMode.Compact;
                else if (p.EndsWith("layout.anchor") || p.EndsWith("layout.offsetx") || p.EndsWith("layout.offsety"))
                    layoutChanged = true;
                else if (p.EndsWith("layout.width") || p.EndsWith("layout.scale") || p.EndsWith("layout.fontsize")
                         || p.EndsWith("layout.maxrows"))
                    sizeChanged = true;
            }
            // the HUD panel takes new defaults (a layout applied in Kiln's HUD editor still wins); the window moves
            if (layoutChanged) _panel?.LayoutChanged(c.Layout.Anchor, c.Layout.OffsetX, c.Layout.OffsetY);
            else if (sizeChanged) _panel?.SizeChanged();
        }
        catch (Exception ex)
        {
            Once("config", $"a settings change could not be applied (guarded): {ex.GetType().Name}: {ex.Message}");
        }
    }

    // ---- keys (Kiln > Keys; all rebindable) ----

    private void RegisterKeys()
    {
        const string cat = "Loveless Damage Meter";
        TryKey($"{Id}.toggle", "Ctrl+F8", () => { _show = !_show; _dirty = true; }, "Show or hide the damage meter", cat);
        TryKey($"{Id}.next-page", "F8", () =>
        {
            if (_compact) _compact = false;   // the pages live in the expanded panel
            else _page = (int)Pages.Next((Page)_page);
            _dirty = true;
        }, "Damage meter: next page", cat);
        TryKey($"{Id}.who", "Shift+F8", () =>
        {
            _meOnly = !_meOnly;
            _dirty = true;
            Toast(_meOnly ? "Damage meter: just you" : "Damage meter: everyone");
        }, "Damage meter: just you or everyone", cat);
        TryKey($"{Id}.compact", "Alt+F8", () => { _compact = !_compact; _dirty = true; }, "Damage meter: compact or expanded", cat);
        TryKey($"{Id}.reset-fight", "Ctrl+Shift+F8", () =>
        {
            _model.ResetFight();
            _dirty = true;
            Toast("Damage meter: fight cleared");
        }, "Damage meter: clear the fight", cat);
        TryKey($"{Id}.reset-session", "Ctrl+Alt+F8", ResetSession, "Damage meter: clear the session", cat);
        TryKey($"{Id}.reset-position", "None", ResetPosition, "Damage meter: put the panel back at its corner", cat);
        TryKey($"{Id}.export", "None", () => Export(), "Damage meter: save the session to a file", cat);
    }

    private void TryKey(string id, string key, Action action, string description, string category)
    {
        try
        {
            KeyBindings.Register(id, key, () =>
            {
                try { action(); }
                catch (Exception e) { Once("key:" + id, $"key {id} failed (guarded): {e.GetType().Name}: {e.Message}"); }
            }, description, category);
        }
        catch (Exception e)
        {
            Once("keyreg:" + id, $"key binding {id} not registered: {e.GetType().Name}: {e.Message}");
        }
    }

    private void ResetSession()
    {
        if (_cfg?.Value.Export.OnSessionReset == true) Export(quiet: true);
        _model.ResetSession();
        _dirty = true;
        Toast("Damage meter: session cleared");
    }

    private void ResetPosition()
    {
        _panel?.ResetPosition();
        Toast("Damage meter: back at its corner");
    }

    private void RegisterSettingsActions()
    {
        try
        {
            _settingsActions = Ui.AddSettingsActions(Id, new UiSettingsActions
            {
                Description = "Move the panel in Kiln's HUD editor (Kiln menu, HUD, Arrange on screen). Reset position goes back to the corner and offsets above. Clear numbers, or save the session to the mod's data folder.",
                Buttons =
                [
                    new UiSettingsAction("Reset position", ResetPosition) { Kind = UiButtonKind.Primary },
                    new UiSettingsAction("Clear fight", () => { _model.ResetFight(); _dirty = true; }),
                    new UiSettingsAction("Clear session", ResetSession),
                    new UiSettingsAction("Save session", () => Export()),
                ],
                Status = () => _lastExport ?? "",
            });
        }
        catch (Exception e)
        {
            Once("actions", $"settings buttons unavailable ({e.GetType().Name}: {e.Message}); the keys still work");
        }
    }

    // chat or console commands, when Kiln.Chat is here (they run while a world is hosted)
    private void RegisterCommands()
    {
        try
        {
            _commands.Add(Commands.Register("ldm", c =>
            {
                var arg = (c.ArgOrDefault(0) ?? "").ToLowerInvariant();
                switch (arg)
                {
                    case "reset-position": ResetPosition(); c.Reply("panel back at its corner"); break;
                    case "reset-fight": _model.ResetFight(); _dirty = true; c.Reply("fight cleared"); break;
                    case "reset-session": ResetSession(); c.Reply("session cleared"); break;
                    case "export": c.Reply(Export(quiet: true) ?? "nothing saved"); break;
                    case "show": _show = true; _dirty = true; c.Reply("shown"); break;
                    case "hide": _show = false; _dirty = true; c.Reply("hidden"); break;
                    default: c.Reply("ldm reset-position | reset-fight | reset-session | export | show | hide"); break;
                }
            }, CommandPermission.Admin, "<reset-position|reset-fight|reset-session|export|show|hide>", "Loveless Damage Meter"));
        }
        catch (Exception e)
        {
            Log.Info($"chat commands unavailable ({e.GetType().Name}: {e.Message}); the keys and Settings buttons still work");
        }
    }

    // ---- export (the mod's data folder; never the world save) ----

    private volatile string? _lastExport;
    internal Func<DateTimeOffset> ExportClock = static () => DateTimeOffset.Now;   // a test pins it to one second

    private string? Export(bool quiet = false)
    {
        try
        {
            var fmt = _cfg?.Value.Export.Format ?? ExportFormat.Json;
            var when = ExportClock();
            var (json, csv) = _model.Read(_clock.Now, s =>
                (fmt is ExportFormat.Json or ExportFormat.Both ? SessionExport.Json(s, when) : null,
                 fmt is ExportFormat.Csv or ExportFormat.Both ? SessionExport.Csv(s) : null));
            var dir = Path.Combine(Context.DataDirectory, "exports");
            Directory.CreateDirectory(dir);
            // a second save in the same second gets -2, -3 ...: one free name for the .json and the .csv together
            var named = Path.Combine(dir, $"session-{when:yyyy-MM-dd_HH-mm-ss}");
            var stem = named;
            for (var n = 2; File.Exists(stem + ".json") || File.Exists(stem + ".csv"); n++) stem = $"{named}-{n}";
            string? first = null;
            if (json != null) File.WriteAllText(first = stem + ".json", json);
            if (csv != null) File.WriteAllText(stem + ".csv", csv);
            first ??= stem + ".csv";
            _lastExport = $"Saved {Path.GetFileName(first)}";
            Log.Info($"session saved: {first}");
            if (!quiet) Toast($"Damage meter: saved {Path.GetFileName(first)}");
            return first;
        }
        catch (Exception e)
        {
            _lastExport = "Save failed: " + e.Message;
            Log.Warn($"session export failed: {e.GetType().Name}: {e.Message}");
            if (!quiet) Toast("Damage meter: save failed (see the log)", ToastKind.Warning);
            return null;
        }
    }

    // ---- small guarded helpers ----

    private void Toast(string text, ToastKind kind = ToastKind.Info)
    {
        try { if (Ui.Available) Hud.Toast(text, kind, 2.5); }
        catch { /* no toast */ }
    }

    private static bool SafeHosting()
    {
        try { return Client.Available && Client.IsHosting; }
        catch { return false; }
    }

    private static bool SafeRemote()
    {
        try { return Client.Available && Client.IsRemote; }
        catch { return false; }
    }

    private static bool SafeInGame()
    {
        try { return !Client.Available || Client.InGame; }
        catch { return true; }
    }

    private static ulong SafeLocal()
    {
        try { return Client.Available ? Client.LocalPlayer.Value : 0; }
        catch { return 0; }
    }

    private void Once(string key, string message)
    {
        lock (_said)
            if (!_said.Add(key)) return;
        Log.Warn(message);
    }
}
