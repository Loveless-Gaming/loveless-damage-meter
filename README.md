<h1 align="center"><a href="https://lovelessgaming.com/tools/loveless-damage-meter/"><img src=".github/readme/banner.gif" width="100%" alt="Loveless Damage Meter"></a></h1>

<p align="center">
  <a href="https://lovelessgaming.com/tools/loveless-damage-meter/"><img src=".github/readme/btn-about.png" height="40" alt="About"></a>
  <a href="CHANGELOG.md"><img src=".github/readme/btn-changelog.png" height="40" alt="Changelog"></a>
  <a href="https://discord.gg/qcmgVa2Fx6"><img src=".github/readme/btn-discord.png" height="40" alt="Discord"></a>
</p>

A compact, movable damage meter for Enshrouded on [Kiln](https://github.com/frostdev-ops/kiln). Written from scratch on Kiln's
MIT-licensed API; it shares no code with any other meter.

- **Mod id:** `loveless-damage-meter` · **Version:** 1.0.2 · **Side:** client (`clients: none`: friends without it can still join you)
- **Needs:** Kiln 0.2.0-dev.33.7 or newer (mod API 0.2.63). No other mod.
- **Writes:** its settings file, and session exports in `kiln\data\loveless-damage-meter\exports\` when you ask. Nothing goes into your world save.

## What it shows

**Overview page** (each part can be switched off in Settings):

| Part | What |
|---|---|
| Header | Fight number, fight time, DPS; `All`/`Me` and the page number |
| Damage dealt | One bar per player and per summon (summons on their own row, in their owner's colour, named like "Skeleton (Ash)"), with damage, DPS and share. Then top hit, crit rate (crits/hits), kills, peak DPS (best 5 seconds), time in combat, and damage by type (cut, pierce, blunt, poison, fire, ice, lightning, shroud, explosion) |
| Damage taken | Total, per player when several, top hit, damage per second, by type |
| Healing | Health really restored. Overheal is shown apart and not counted; natural regeneration is left out |
| Session | Damage, DPS over time in combat, kills, combat time / session time, taken, healed, peak |

**Other pages** (next-page key): Abilities this fight, Abilities this session (weapon, spell or arrow and attack kind,
hits, average, top hit, crit rate, kills), Target (the fight's main target: each damage type's factor, green above
normal, red below, "immune" at zero; `~` means read from its stats, no mark means seen on one of your hits), History
(the last fights: length, main target, damage, DPS, peak, kills).

**Compact mode**: the header, the top three bars and one line with taken, healed and kills.

What counts: damage to creatures by players and their summons. Mining, felling and smashing (wood, stone and metal damage)
are ignored. A fight starts with the first hit dealt or taken and ends after the fight-end timeout without one. The
fight clock is the game's clock, so the pause menu stops it.

## Moving it

The panel is a **Kiln HUD panel**, so it is placed in Kiln's own HUD editor (Kiln 0.2.0-dev.33.7), together with the
game's HUD:

1. In a world, open Kiln's menu (Insert) > **HUD** and press **Arrange on screen** (or bind **Arrange the HUD** in
   Kiln > Keys and press it in play).
2. Drag "Loveless Damage Meter" where you want it; the mouse wheel or `+` / `-` scales it; `H` hides it; `R` resets it.
3. **Enter** applies (Kiln saves it per profile in `_hud-layout.json`), **Esc** cancels.

The HUD page also has Hide and Reset per entry. The panel takes no input during play.

The meter's own **Anchor**, **Offset X/Y**, **Scale** and **Width** settings are the panel's defaults: where it sits
before you place it in the editor, and where **Reset position** (Settings button, key, `/ldm reset-position`, or Reset
in Kiln's HUD editor) puts it back. A place you applied in the editor wins over them. When the panel's anchor is on the
bottom row, it grows upward.

If Kiln's HUD panels are unavailable (the log says so once), the meter falls back to a plain Kiln window: open Kiln's
cursor (Insert) and drag it by its body; Kiln remembers the spot, and the settings above move it.

## Keys

All are in Kiln's menu > **Keys** > Loveless Damage Meter, and can be rebound or unbound there. None use F10 (Building Tools).

| Action | Default |
|---|---|
| Show or hide | Ctrl+F8 |
| Next page (in compact mode: expand first) | F8 |
| Just you or everyone | Shift+F8 |
| Compact or expanded | Alt+F8 |
| Clear the fight | Ctrl+Shift+F8 |
| Clear the session | Ctrl+Alt+F8 |
| Reset position | unbound |
| Save the session to a file | unbound |

The keys change the panel for this game start; the Settings below say how it starts.

## Settings

Kiln's menu > **Settings** > Loveless Damage Meter. Every change applies at once. The file is
`loveless-damage-meter-client.json` in the profile's config folder.

| Section | Setting | Default | What |
|---|---|---|---|
| General | Show | on | Show the panel |
| | Mode | Expanded | Compact or Expanded |
| | Me only | off | Only you and your summons |
| | Fight end seconds | 8 | Seconds without a hit before a fight ends (2-60) |
| | Auto hide | off | Hide out of combat (still shows while Kiln's cursor is up, and in Kiln's HUD editor) |
| | Auto hide delay seconds | 10 | After a fight ends (0-120) |
| | Track healing | on | Count real healing. Kiln then holds hits on players for one game step (about 16 ms) |
| | History fights | 10 | Fights the History page keeps (1-30) |
| | Numbers | Short | Short (1.2k) or Full (1,234) |
| Layout | Anchor | Top left | Default corner (before you place it in Kiln's HUD editor) |
| | Offset X / Offset Y | 24 / 260 | Default pixels from that corner at UI scale 1 |
| | Scale | 1.0 | 0.5-2, on top of the scale set in Kiln's HUD editor |
| | Width | 280 | Pixels at UI scale 1 (180-640) |
| | Opacity | 0.62 | Background, 0 see-through to 1 solid |
| | Font size | 13 | Pixels at scale 1 (9-24) |
| | Max rows | 6 | Bars per table before "+N more" |
| Sections | Damage dealt, Damage taken, Healing, Session, Damage types, Peak DPS, Combat time | all on | Parts of the Overview page |
| Colours | Background, Text, Muted, Accent, You, Others, Good, Bad | | `#RRGGBB`; Others is a comma list used in the order players appear. A bad value falls back to the default |
| Export | Format | Json | Json, Csv or Both |
| | On session reset | off | Save the session automatically before clearing it |

Under the form: **Reset position**, **Clear fight**, **Clear session**, **Save session**.

## Commands

While you host a world, in chat or Kiln's console: `/ldm reset-position | reset-fight | reset-session | export | show | hide`. It needs admin rights (Kiln's rule: the console, or a player whose group may kick and ban), so guests can't use it.
`export` replies with the path of the saved file.

## Single player, hosting, joining

- **Single player and hosting** (you run the world): everything works, for every player in your world. Kiln's combat
  events are the source; ability names and observed weaknesses come from Kiln's damage calculation.
- **Joined to someone else's world**: Kiln's combat events are the host's, so the meter falls back to the floating damage
  numbers your game draws: your own hits and the hits you take. No abilities, healing or target stats there.
- **Dedicated server**: not loaded (a client mod).

## When a part of Kiln is missing

Each part turns off alone with one line in `kiln\logs\kiln.log` (search `loveless-damage-meter`), and the rest keeps
working: no damage calculation (abilities by attack kind only), no attribute reads (Target page from your hits only), no
healing events, no floating numbers, no chat commands, no settings buttons. Nothing is allowed to throw out of the
game's frame or tick.

## Install

1. Install [Kiln](https://github.com/frostdev-ops/kiln) 0.2.0-dev.33.7 or newer for Enshrouded.
2. Download `loveless-damage-meter-<version>.zip` from Nexus Mods or lovelessgaming.com (after the final in-world check).
3. Import it with Kiln's mod library (`kilnctl library import loveless-damage-meter-<version>.zip`, or Kiln's own menu), enable it, and start the game.

## Building

```powershell
pwsh ./pack.ps1 -KilnFeed <folder with Kiln's .nupkg release assets>   # build, run both test sets, zip into dist\
pwsh ./pack.ps1 -SkipTests                                             # build and zip only
```

`pack.ps1` finds Kiln in the usual Steam folders (or pass `-KilnHost <Enshrouded>\kiln\host`). The project references the
installed Kiln assemblies without copying them. `src/Core` has no Kiln types and is tested with plain xunit (aggregation,
fight timing, peak DPS, formatting, the view, the export). `tests/LovelessDamageMeter.KilnTests` loads the built mod with
Kiln.TestKit (Kiln's real loader and combat service with fake hits, no game) and checks what it counts through
`/ldm export`. Kiln's packages are not on nuget.org: `-KilnFeed` copies the `.nupkg` files from Kiln's GitHub release
into `.kiln-packages`. The kit is a server loader, so the test manifest says side `both`; the shipped one says `client`.

## About, AI disclosure and support

- Made by [Loveless Gaming](https://lovelessgaming.com). Written from scratch on Kiln's MIT-licensed mod API; it shares
  no code with any other meter.
- **AI disclosure:** the code was written with AI assistance (Claude by Anthropic) and directed by a human. It is tested
  with 67 automated tests (50 on the meter's core, 17 under Kiln's own test kit). In game, version 1.0.0 loaded and
  put its panel in Kiln's HUD editor; no version has been tested in combat yet.
- Not affiliated with or endorsed by Keen Games or the Kiln project. Enshrouded is a trademark of Keen Games.
- Bugs: the [Loveless Gaming Discord](https://discord.gg/qcmgVa2Fx6) or the Nexus Posts tab.
- Free, always. If it earns a spot on your HUD, [Ko-fi](https://ko-fi.com/lovelessgaming) keeps the lights on, but it's
  never expected.

## License

© 2026 Loveless Gaming. Free software under the [GNU General Public License](LICENSE), version 3 or later, without any warranty. You may use, study, change and share it; a changed version you share has to stay under the GPL, with its source.

The license covers the code. The Loveless Gaming name, logo and artwork, and the pictures on this page, are not part of it: please give your own version its own name and look.

Additional permission under section 7 of the GNU GPL: you may combine this mod with the game it is made for, the game's mod loader and libraries, and other mods, and share the result of that combination, even where those parts are not under the GPL.

The banner art was made in Google Gemini.

<p align="center"><a href="https://lovelessgaming.com"><img src=".github/readme/footer.png" width="100%" alt="lovelessgaming.com"></a></p>
