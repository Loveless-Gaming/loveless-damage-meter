// Copyright (C) 2026 Loveless Gaming
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;

namespace LovelessDamageMeter;

/// <summary>The meter's clock in seconds. While this game hosts the world it moves with the game clock (the server tick
/// adds each step's clock delta), so the offline pause menu stops fights. Elsewhere (joined to another world) the UI
/// frame adds wall time. Only one of the two advances it at a time; the lock keeps reads whole.</summary>
internal sealed class MeterClock
{
    private readonly object _lock = new();
    private readonly Stopwatch _wall = Stopwatch.StartNew();
    private double _now;
    private double _lastWall;

    public double Now
    {
        get
        {
            lock (_lock) return _now;
        }
    }

    /// <summary>A server step: <paramref name="clockDelta"/> in 1/60 s units.</summary>
    public void AdvanceGame(uint clockDelta)
    {
        lock (_lock)
        {
            // a long stall (a save, a load) is not combat time: cap one step at a second
            _now += Math.Min(clockDelta, 60u) / 60.0;
            _lastWall = _wall.Elapsed.TotalSeconds;
        }
    }

    /// <summary>A UI frame while not hosting.</summary>
    public void AdvanceWall()
    {
        lock (_lock)
        {
            var w = _wall.Elapsed.TotalSeconds;
            _now += Math.Clamp(w - _lastWall, 0, 1);
            _lastWall = w;
        }
    }

    /// <summary>Re-bases wall time without moving the clock (after hosting, so the first frame does not jump).</summary>
    public void SyncWall()
    {
        lock (_lock) _lastWall = _wall.Elapsed.TotalSeconds;
    }
}
