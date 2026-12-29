// Copyright (C) 2026 Loveless Gaming
// SPDX-License-Identifier: GPL-3.0-or-later

using LovelessDamageMeter.Core;

namespace LovelessDamageMeter;

/// <summary>What the game's damage computation said about a hit (<c>Combat.OnDamageCalculated</c>, a worker thread),
/// kept until the hit's <c>EntityDamagedEvent</c> (the tick thread) picks it up by impact and target. A fixed ring: no
/// allocation per hit; an entry not picked up is overwritten 256 hits later.</summary>
internal sealed class HitStash
{
    public struct Entry
    {
        public uint Impact;
        public uint Target;
        public uint Item;       // the ammunition (a staff's spell, an arrow) when known, else the weapon
        public uint Weapon;
        public TypeFactors Susceptibility;
        public int Mask;        // elemental types the hit carried (their susceptibility is known)
    }

    private const int Size = 256;
    private readonly Entry[] _ring = new Entry[Size];
    private readonly object _lock = new();
    private int _next;

    public void Put(in Entry e)
    {
        lock (_lock)
        {
            _ring[_next] = e;
            _next = (_next + 1) & (Size - 1);
        }
    }

    public bool TryTake(uint impact, uint target, out Entry e)
    {
        lock (_lock)
        {
            // newest first: the same impact can hit a target again later (a zone's ticks)
            for (var i = 1; i <= Size; i++)
            {
                ref var r = ref _ring[(_next - i) & (Size - 1)];
                if (r.Impact == impact && r.Target == target && r.Impact != 0)
                {
                    e = r;
                    return true;
                }
            }
        }
        e = default;
        return false;
    }

    public void Clear()
    {
        lock (_lock)
        {
            Array.Clear(_ring);
            _next = 0;
        }
    }
}
