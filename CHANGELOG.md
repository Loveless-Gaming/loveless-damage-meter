# Changelog

## 1.0.0 (2026-12-15)

First release. Open source under the GNU GPL 3.0 since 2026-12-28.

- Damage dealt per player and per summon (summons credited to their owner), DPS, top hit, crit rate, kills, peak DPS
  (best 5 seconds), time in combat, damage by type.
- Damage taken by type; real healing (overheal and natural regeneration excluded; optional).
- Pages: Overview, Abilities this fight, Abilities this session, Target (main target's factor per damage type), History
  (last N fights).
- Compact and expanded modes; auto-hide out of combat with a delay.
- The panel is a Kiln HUD panel: placed, scaled and hidden in Kiln's HUD editor (Kiln 0.2.0-dev.33.7). The meter's
  anchor, offsets, scale and width are its defaults and the reset target; a plain draggable window is the fallback when
  HUD panels are unavailable. Opacity, font size, rows, sections and colours in Kiln's Settings, live; reset-position
  button, key and command.
- Rebindable keys (Ctrl+F8, F8, Shift+F8, Alt+F8, Ctrl+Shift+F8, Ctrl+Alt+F8; reset position and export unbound).
- Session export to JSON or CSV in the mod's data folder.
- Joined clients fall back to floating damage numbers.
- Needs Kiln 0.2.0-dev.33.7 (mod API 0.2.63). Tested with Kiln.TestKit (the mod loaded by Kiln's loader, hits from Kiln's
  combat service) and plain xunit over the core.
