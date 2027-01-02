// Copyright (C) 2026 Loveless Gaming
// SPDX-License-Identifier: GPL-3.0-or-later

using Kiln;
using LovelessDamageMeter.Core;

namespace LovelessDamageMeter;

/// <summary>The panel. Two ways to sit on screen:
/// <list type="bullet">
/// <item><b>A Kiln HUD panel</b> (<see cref="Hud.Panel"/>), the normal case: it is listed in Kiln's HUD editor (Kiln menu,
/// HUD, "Arrange on screen", or the "Arrange the HUD" key), where the player moves, scales and hides it with the game's
/// own HUD parts. The meter's anchor, offsets, scale and width settings are the panel's defaults: what it starts at, and
/// what "Reset position" (or Reset in the editor) goes back to. A layout the player applied in the editor wins.</item>
/// <item><b>A Kiln window</b> with no title bar and no input of its own, when HUD panels are not available: it can be
/// dragged while Kiln's cursor is up, Kiln remembers the spot, and the settings move it with MoveTo.</item>
/// </list>
/// Both draw the same prepared view; nothing is formatted per frame.</summary>
internal sealed class Panel : IDisposable
{
    private const string PlacementId = "panel";
    private const string Title = "Loveless Damage Meter";

    private UiWindow? _window;
    private HudPanel? _hud;
    private PanelCorner _corner;
    private int _offX, _offY;
    private float _regWidth, _regHeight;   // what the HUD panel was registered with, in its units
    private float _needHeight;             // the tallest content drawn since, in the same units
    private volatile bool _reregister;
    private long _lastRegisterTicks;
    private bool _bottomUp;                // the HUD panel's current anchor is on the bottom row: content grows upward
    private long _lastAnchorRead;
    private volatile MeterView _view = MeterView.Empty;
    private volatile PanelStyle _style = new();
    private int _drawFaults;
    private int _drawFaultSaid;            // 1 once a draw failure was logged (render thread; said once per panel)
    private bool _placePending;
    private readonly Action<string> _warn;
    // labels cut to fit their row, by (label, room in whole pixels): a label that overflows is cut once, not every frame
    private static readonly Dictionary<(string, int), string> FitCache = new();

    public Panel(Action<string> warn) => _warn = warn;

    public MeterView View
    {
        get => _view;
        set => _view = value;
    }

    public PanelStyle Style
    {
        get => _style;
        set => _style = value;
    }

    /// <summary>True when the panel is a Kiln HUD panel (listed in Kiln's HUD editor).</summary>
    public bool InHudEditor => _hud != null;

    public PanelCorner Corner => _corner;

    /// <summary>Makes the panel: a HUD panel when Kiln offers them, else a window.</summary>
    public void Create(PanelCorner corner, int offsetX, int offsetY, bool startOpen)
    {
        _corner = corner;
        _offX = offsetX;
        _offY = offsetY;
        if (TryRegisterHud()) return;
        CreateWindow(startOpen);
    }

    /// <summary>The layout settings changed: new defaults for the HUD panel (applied on the next frame), or a new
    /// corner and a move for the window.</summary>
    public void LayoutChanged(PanelCorner corner, int offsetX, int offsetY)
    {
        var cornerChanged = corner != _corner;
        _corner = corner;
        _offX = offsetX;
        _offY = offsetY;
        if (_hud != null)
        {
            _needHeight = 0;
            _reregister = true;
            return;
        }
        if (cornerChanged) CreateWindow(_window?.Open ?? false);
        _placePending = true;
    }

    /// <summary>The style changed (width, scale, font): the HUD panel's size is part of its registration.</summary>
    public void SizeChanged()
    {
        if (_hud == null) return;
        _needHeight = 0;
        _reregister = true;
    }

    /// <summary>Back to the settings' corner and offsets: clears a layout applied in Kiln's HUD editor, or moves the
    /// window on the next frame.</summary>
    public void ResetPosition()
    {
        if (_hud != null)
        {
            try { _hud.Reset(); }
            catch (Exception e) { _warn($"the HUD panel could not be reset ({e.GetType().Name}: {e.Message})"); }
            return;
        }
        _placePending = true;
    }

    // ---- the HUD panel ----

    private bool TryRegisterHud()
    {
        try
        {
            if (!Hud.Available) return false;
            var st = _style;
            var lineH = st.FontSize * 1.38f;
            // room for the header, the rows and a few lines; grows on its own if the content needs more
            var est = (st.FontSize * 1.38f + 2) + lineH * (st.MaxRows + 5) + 8;
            _regWidth = st.Width * st.Scale;
            _regHeight = MathF.Max(MathF.Max(est, _needHeight), lineH * 2) * st.Scale;
            var (anchor, ox, oy) = HudDefaults(_corner, _offX, _offY);
            var options = new HudPanelOptions
            {
                Title = Title,
                Width = _regWidth,
                Height = _regHeight,
                Anchor = anchor,
                OffsetX = ox,
                OffsetY = oy,
                Units = HudPanelUnits.UiPixels,
                Resizable = true,
                MinScale = 0.5f,
                MaxScale = 2f,
                PlayHudOnly = true,
                Preview = Preview,
            };
            var old = _hud;
            _hud = null;
            try { old?.Dispose(); } catch { /* replaced */ }
            var hud = Hud.Panel(PlacementId, options);
            if (!hud.Available)
            {
                try { hud.Dispose(); } catch { /* inert */ }
                return false;
            }
            _hud = hud;
            _bottomUp = _corner is PanelCorner.BottomLeft or PanelCorner.BottomRight;
            _lastAnchorRead = 0;
            _lastRegisterTicks = Environment.TickCount64;
            if (_window != null)
            {
                try { _window.Dispose(); } catch { /* replaced */ }
                _window = null;
            }
            return true;
        }
        catch (Exception e)
        {
            _warn($"Kiln HUD panels unavailable ({e.GetType().Name}: {e.Message}); using a movable window instead");
            _hud = null;
            return false;
        }
    }

    // the settings' corner and offsets as a HUD panel anchor: offsets go right and down from the anchor
    internal static (HudAnchor Anchor, float X, float Y) HudDefaults(PanelCorner c, int offX, int offY) => c switch
    {
        PanelCorner.TopRight => (HudAnchor.TopRight, -offX, offY),
        PanelCorner.BottomLeft => (HudAnchor.BottomLeft, offX, -offY),
        PanelCorner.BottomRight => (HudAnchor.BottomRight, -offX, -offY),
        _ => (HudAnchor.TopLeft, offX, offY),
    };

    // the anchor the player's layout uses now (the editor may have moved it to another corner): once a second
    private void ReadAnchor()
    {
        var t = Environment.TickCount64;
        if (t - _lastAnchorRead < 1000) return;
        _lastAnchorRead = t;
        try
        {
            foreach (var p in Hud.Panels)
            {
                if (p.ModId != LovelessDamageMeterMod.Id || p.Id != PlacementId) continue;
                _bottomUp = p.Layout.Anchor is HudAnchor.BottomLeft or HudAnchor.BottomCenter or HudAnchor.BottomRight;
                return;
            }
        }
        catch { /* keep the last answer */ }
    }

    // Kiln's editor is open: draw the live view as the sample (it is already a snapshot)
    private void Preview(UiDraw ui)
    {
        try { DrawHud(ui, _hud); }
        catch { /* a preview that throws five times is turned off by Kiln */ }
    }

    // ---- the window (when HUD panels are not available) ----

    private void CreateWindow(bool startOpen)
    {
        try { _window?.Dispose(); } catch { /* replaced */ }
        var pivot = Pivot(_corner);
#pragma warning disable KILNX033 // ClassicLook: a plain translucent panel, not the game look's ornate frame
        _window = Ui.Window(Title, DrawWindow, new UiWindowOptions
        {
            Interactive = false,
            TitleBar = false,
            AutoResize = true,
            BackgroundAlpha = 0f,          // the panel draws its own background, so opacity is live
            ClassicLook = true,
            Backdrop = false,
            RememberPlacement = true,
            PlacementId = PlacementId,
            RememberPivot = pivot,
            Position = (pivot.X == 0 ? 0.015f : 0.985f, pivot.Y == 0 ? 0.25f : 0.75f),
            FirstUsePivot = pivot,
            StartOpen = startOpen,
        });
#pragma warning restore KILNX033
        // with nothing remembered yet, put it at the configured offsets on the first frame
        _placePending = _window.RememberedPlacement is null;
    }

    private static (float X, float Y) Pivot(PanelCorner c) => c switch
    {
        PanelCorner.TopRight => (1f, 0f),
        PanelCorner.BottomLeft => (0f, 1f),
        PanelCorner.BottomRight => (1f, 1f),
        _ => (0f, 0f),
    };

    // ---- per frame ----

    /// <summary>From the UI frame: show or hide, keep the HUD panel's registration current, draw it, and move the
    /// window when asked.</summary>
    public void Frame(UiDraw ui, bool visible)
    {
        if (_hud != null)
        {
            var hud = _hud;
            // a new size or new defaults: register again (an applied layout is kept by Kiln), never mid-arrangement
            if (_reregister && !hud.IsArranging && Environment.TickCount64 - _lastRegisterTicks >= 500)
            {
                _reregister = false;
                if (!TryRegisterHud()) CreateWindow(visible);
                return;
            }
            hud.Visible = visible;
            if (!hud.IsVisible) return;
            ReadAnchor();
            DrawHud(ui, hud);
            return;
        }

        if (_window == null) return;
        if (_window.Open != visible) _window.Open = visible;
        if (!_placePending || ui.Width <= 0 || ui.Height <= 0) return;
        _placePending = false;
        var dpi = Math.Max(0.1f, ui.Scale);
        var fx = Math.Clamp(_offX * dpi / ui.Width, 0f, 1f);
        var fy = Math.Clamp(_offY * dpi / ui.Height, 0f, 1f);
        var p = Pivot(_corner);
        _window.MoveTo(p.X == 0 ? fx : 1 - fx, p.Y == 0 ? fy : 1 - fy, p.X, p.Y);
    }

    private void DrawHud(UiDraw ui, HudPanel? hud)
    {
        if (hud == null) return;
        try
        {
            var r = hud.Rect;
            var unit = hud.Scale;   // display pixels per registered unit, UI scale and the player's scale included
            if (r.Width <= 0 || r.Height <= 0 || unit <= 0) return;
            var st = _style;
            var s = unit * st.Scale;
            var h = ContentHeight(_view, st, s);
            var y = _bottomUp ? r.Y + r.Height - h : r.Y;
            DrawContent(ui, UiLayer.Background, r.X, y, r.Width, s, background: true);
            // content taller than the registration: ask for more room (once it settles; only grows here)
            var needUnits = h / unit;
            if (needUnits > _regHeight + 0.5f)
            {
                _needHeight = needUnits / st.Scale + st.FontSize * 1.38f * 2;
                _reregister = true;
            }
            _drawFaults = 0;
        }
        catch (Exception e)
        {
            DrawFailed(e);
        }
    }

    // the render thread, every frame the window is open: reads the prepared view and style, formats nothing
    private void DrawWindow(UiDraw ui)
    {
        try
        {
            var st = _style;
            var s = ui.Scale * st.Scale;
            var w = st.Width * s;
            // the background behind the whole window (its size from the last frame; AutoResize settles in one frame)
            var (wx, wy, ww, wh) = ui.WindowRect;
            if (ww > 0 && wh > 0)
                ui.DrawRect(UiLayer.Background, wx, wy, wx + ww, wy + wh, st.Background.WithAlpha((byte)(st.Opacity * 255)), 4 * s);
            var cur = ui.Cursor;
            var h = DrawContent(ui, UiLayer.Window, cur.ScreenX, cur.ScreenY, w, s, background: false);
            ui.Space(w, h);
            _drawFaults = 0;
        }
        catch (Exception e)
        {
            // Kiln closes a window after five throws in a row; stop one short and draw nothing this frame
            DrawFailed(e);
            ui.Space(10, 10);
        }
    }

    /// <summary>A frame that could not be drawn: said once in the log (the first one; later ones would repeat every
    /// frame), and after three in a row the panel shows nothing until the next view update.</summary>
    private void DrawFailed(Exception e)
    {
        if (++_drawFaults >= 3) _view = MeterView.Empty;
        if (Interlocked.Exchange(ref _drawFaultSaid, 1) == 0)
            _warn($"the panel could not be drawn (guarded, said once; after three failed frames in a row it draws nothing until the next update): {e.GetType().Name}: {e.Message}");
    }

    // ---- drawing (shared) ----

    private static float LineH(float fs) => MathF.Ceiling(fs * 1.38f);

    /// <summary>The height <see cref="DrawContent"/> will use, without drawing: the same steps per line kind.</summary>
    private static float ContentHeight(MeterView v, PanelStyle st, float s)
    {
        var fs = st.FontSize * s;
        var lineH = LineH(fs);
        var pad = 4 * s;
        var y = pad;
        var lines = v.Lines;
        if (lines.Length == 0) y += lineH;
        foreach (ref readonly var l in lines.AsSpan())
            y += Step(l.Kind, lineH, s);
        return MathF.Max(lineH, y + pad);
    }

    private static float Step(LineKind k, float lineH, float s) => k switch
    {
        LineKind.Header => lineH + 2 * s,
        LineKind.Section => 4 * s + lineH,
        LineKind.Muted => lineH * 0.95f,
        _ => lineH,
    };

    private float DrawContent(UiDraw ui, UiLayer layer, float x, float y0, float w, float s, bool background)
    {
        var v = _view;
        var st = _style;
        var fs = st.FontSize * s;
        var lineH = LineH(fs);
        var pad = 4 * s;
        if (background)
        {
            var h = ContentHeight(v, st, s);
            ui.DrawRect(layer, x, y0, x + w, y0 + h, st.Background.WithAlpha((byte)(st.Opacity * 255)), 4 * s);
            y0 += pad;
        }
        var y = y0;
        var lines = v.Lines;
        if (lines.Length == 0)
        {
            ui.DrawText(layer, x + pad, y, Title, st.Accent, fs);
            y += lineH;
        }
        foreach (ref readonly var l in lines.AsSpan())
        {
            switch (l.Kind)
            {
                case LineKind.Header:
                    TextRow(ui, layer, x, y, w, pad, l.Left, "", l.Right, st.Accent, st.Muted, fs);
                    break;
                case LineKind.Section:
                    ui.DrawRect(layer, x, y + 2 * s, x + w, y + 2 * s + MathF.Max(1, s), st.Muted.WithAlpha(90));
                    TextRow(ui, layer, x, y + 4 * s, w, pad, l.Left, "", l.Right, st.Text, st.Text, fs);
                    break;
                case LineKind.Bar:
                {
                    var col = st.Tint(l.Tint, l.Slot);
                    var top = y + 1 * s;
                    var bottom = y + lineH - 1 * s;
                    ui.DrawRect(layer, x, top, x + w, bottom, st.Muted.WithAlpha(28), 2 * s);
                    var fw = w * Math.Clamp(l.Fraction, 0f, 1f);
                    if (fw > 1) ui.DrawRect(layer, x, top, x + fw, bottom, col.WithAlpha(150), 2 * s);
                    TextRow(ui, layer, x, y + (lineH - fs) * 0.35f, w, pad, l.Left, l.Value, l.Right, st.Text, st.Text, fs);
                    break;
                }
                case LineKind.Muted:
                    TextRow(ui, layer, x, y, w, pad, l.Left, l.Value, l.Right, st.Muted, st.Muted, fs * 0.92f);
                    break;
                default:
                {
                    var col = l.Tint == Tint.Text ? st.Text : st.Tint(l.Tint, l.Slot);
                    TextRow(ui, layer, x, y, w, pad, l.Left, l.Value, l.Right, st.Text, col, fs);
                    break;
                }
            }
            y += Step(l.Kind, lineH, s);
        }
        return MathF.Max(lineH, y - y0);
    }

    // left text; value right-aligned before the right text; right text at the right edge
    private static void TextRow(UiDraw ui, UiLayer layer, float x, float y, float w, float pad, string left, string value,
        string right, Color leftColor, Color rightColor, float fs)
    {
        var rightEdge = x + w - pad;
        var rw = 0f;
        if (right.Length > 0)
        {
            rw = ui.MeasureText(right, fs, 0).Width;
            ui.DrawText(layer, rightEdge - rw, y, right, rightColor, fs);
            rw += 6 * fs / 13f;
        }
        var vw = 0f;
        if (value.Length > 0)
        {
            vw = ui.MeasureText(value, fs, 0).Width;
            ui.DrawText(layer, rightEdge - rw - vw, y, value, rightColor, fs);
            vw += 6 * fs / 13f;
        }
        if (left.Length > 0)
        {
            // keep the label clear of the numbers: one line, cut to the space left
            var room = MathF.Max(8, w - pad * 2 - rw - vw);
            var lw = ui.MeasureText(left, fs, 0).Width;
            if (lw <= room) ui.DrawText(layer, x + pad, y, left, leftColor, fs);
            else ui.DrawText(layer, x + pad, y, Fit(ui, left, fs, room), leftColor, fs);
        }
    }

    // a label too long for its row: cut with "..". Cached; the render thread is the only caller.
    private static string Fit(UiDraw ui, string s, float fs, float room)
    {
        var key = (s, (int)room * 1000 + (int)(fs * 10));
        if (FitCache.TryGetValue(key, out var cached)) return cached;
        if (FitCache.Count > 512) FitCache.Clear();
        return FitCache[key] = FitCore(ui, s, fs, room);
    }

    private static string FitCore(UiDraw ui, string s, float fs, float room)
    {
        var lo = 0;
        var hi = s.Length;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (ui.MeasureText(string.Concat(s.AsSpan(0, mid), ".."), fs, 0).Width <= room) lo = mid;
            else hi = mid - 1;
        }
        return lo <= 0 ? ".." : string.Concat(s.AsSpan(0, lo), "..");
    }

    public void Dispose()
    {
        try { _hud?.Dispose(); } catch { /* unloading */ }
        try { _window?.Dispose(); } catch { /* unloading */ }
        _hud = null;
        _window = null;
    }
}
