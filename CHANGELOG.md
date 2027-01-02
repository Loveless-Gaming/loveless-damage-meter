# Changelog

## 1.0.2 (2027-01-01)

Not yet tested in game.

- Joining someone else's world now forgets the old world's player and creature names too, so your own row says
  "You" and not a name an old world gave that entity id. 1.0.1 said it did this, but it only did it when you hosted a
  new world. The running fight is cleared at the same time; the session stays.
- If the damage-calculation hook (ability names, the Target page's observed weaknesses) ever fails, the log now says
  so once. Before, it failed silently.
- Tests: they now fail on any warning the mod logs, not only on errors (every guarded failure logs a warning). New
  tests cover real healing, the damage-calculation handler (fed a hit in Kiln's native layout), a joined client's
  floating numbers, and a new hosted or joined world. 50 core + 17 Kiln tests. Kiln.TestKit has no fake of the game
  UI, so the panel and keys are still tested in the game only.
- `pack.ps1` runs the tests against the Release build, with the same version, and refuses to pack if the DLL the
  tests loaded is not the one going into the zip (before, the tests ran against a Debug build).
- The build asks Git nothing: the DLL's version string is plain `1.0.2`, and the debug file no longer carries the Git
  commit, whose id the DLL referenced. The same source files now build the same DLL (checked: a `git archive`
  copy with no `.git`, in another folder, built the released DLL byte for byte). `.gitattributes` pins each C#
  file's line endings, so a clone or a GitHub download builds the released DLL byte for byte too.
- A test runs `/ldm` as a guest (refused: reset, hide, export) and as a player whose group may kick and ban (runs).
- Added after the 1.0.2 zip was built, with no change to any file in it: a test that a damage calculation that
  cannot be read is said once in the log, and the hosting test now also sends a floating number with no attacker
  (not counted as yours). 50 core + 18 Kiln tests. Regeneration not counted as healing is still tested in the game
  only (Kiln.TestKit posts no heal cause).

## 1.0.1 (2026-12-31)

- The `/ldm` chat command needs admin rights now (by Kiln's rule: the console, or a player whose group may kick and
  ban), so a guest in a hosted world can no longer hide, reset or export the meter on the host's PC. Not yet tried
  in a hosted world.
- Joining another world forgets the old world's player and creature names, so recycled entity ids no longer show
  old names. Session rows from the old world then show "Player" or "Creature" until the session is cleared.
- The zip carries the GPL licence text (1.0.0's zip still had the older Free-Use file; the GPL applies to it too).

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
