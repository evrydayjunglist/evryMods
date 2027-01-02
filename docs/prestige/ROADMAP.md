# Exiled Ascension (`prestige`) roadmap

**Released through `0.3.4` · Milestone 1 (`0.4.0`) verified locally, awaiting release approval.**
The [Exiled Ascension guide](../../mods/prestige/README.md) covers the 0.4.0 candidate and the upgrade warning for Prestige Rebirth characters.
Everything below Milestone 1 describes planned behavior; milestone order and tuning values can change as dependencies and playtests clarify what feels best.

The vision is an **Ascension WoW–inspired meta-progression and challenge suite for Path of Exile**, delivered as **one modular mod** (`id: "prestige"`, display name **Exiled Ascension**) that works across **any softcore non-Ruthless league** (Standard, Allflame, SSF, or custom league sets). Every major system—Prestige, Trials, Heirlooms, Ascensionless/Draft, and Seals—has an **independent toggle** in settings, **in-game NPCs and UI**, and **per-character opt-in** so players who ignore it play the base game untouched.

## What ships today (`0.3.4`)

[Prestige 0.3.4](https://github.com/evrydayjunglist/evryMods/releases/tag/prestige-v0.3.4) (built against LocalExile `v0.10.0-beta`, plus one unreleased docs commit `76b7daf` on `main`) includes:

- **Core retirement loop:** Speak to **Navali, the Chronicler** in Karui Shores (or type `/prestige`) once you beat Act 10 Kitava and meet the rank's level gate (default 80, +2 per rank to 100, with custom `rankLevelOverrides`). Retirement resets level, XP, skill bar, passives, ascendancy, campaign quests, and Kitava penalties while keeping identity, cosmetics, banked items, gold, Atlas, waypoints, and the **Book of Lives**.
- **Rewards & safety:** Choose permanent Maximum Life, Maximum Mana, Movement Speed (bounded by per-stat and total pick caps), or scaling league gold. Carried valuables must be banked first; retirement and gold credit commit atomically with rollback on failure.
- **Placeholder milestones:** The Book of Lives records `HeirloomMilestone` (default rank 5) and `LevelHundredMilestone` (first retirement whose requirement is 100), with payouts deferred.
- **Language & optional LECE panel:** Server replies support English and Simplified Chinese (`zh-Hans`). With LECE `1.6.0+` (`rawAccess: false`, game build `3.29.3d`), the **C** character sheet displays **Prestige Rank** with an optional Aureate gold shimmer.
- **Limits in 0.3.4:** Still scoped to `"leagues": "listed"` with an incomplete `Prestige Rebirth` league (`modules.json` is behind Standard); newer server character keys (`inventory.weaponSet`, Set 2 skill-bar flags, `Game.EnergyBlade`, `Game.AnimatedGuardianEquipment`, `Game.SpectreBank`, `passives.free_reset`, Mercenaries) are not handled on reset; Atlas jewels trigger the row-23 bank refusal; and the 5 test files under `mods/prestige/tests/` have no runnable `.csproj`.

## Confirmed design pillars

1. **One mod, modular toggles.** Keep Prestige, Trials, Heirlooms, Ascensionless/Draft, and Seals inside this single mod. Each pillar can be switched on or off independently in Waypoint settings.
2. **Works in any softcore non-Ruthless league.** Run with `"leagues": "all"` (no separate `Prestige Rebirth` league) so players can layer Exiled Ascension onto Standard, Allflame, SSF, or modded leagues—while excluding **Hardcore** and **Ruthless**, which clash with multi-life Prestige, Heirlooms, and Trials.
3. **Character-create opt-in & first-zone access.** Expose **Exiled Ascension** as a character-creation mode checkbox alongside HC/SSF/Ruthless (mutually exclusive with Hardcore and Ruthless; compatible with SSF). Opted-in characters meet NPCs right on the **Twilight Strand** (`1_1_1`, beside the waking spot before the first fight) for level-1 Trials and Ascensionless/Draft, while existing softcore non-Ruthless characters keep a **hybrid Prestige-only opt-in** at Navali in Karui Shores.
4. **In-game NPCs and LECE UI for everything.** Clicking an NPC opens an interactive in-game window (tabs, cards, reward pickers, confirmation dialogs, HUD toasts, and character-sheet badges) using supported LECE APIs (`rawAccess: false`).
5. **Best-effort stock-client support.** Keep chat commands working without LECE wherever reasonable (such as `/prestige` and basic Trial status/opt-in), while allowing UI-heavy features (such as cross-class Ascendancy browsing and drafting) to require LECE if a chat fallback becomes an impractical chore.

## Milestones

Each row defines a player-verifiable outcome and its main prerequisites. Later pillars stay independently switchable even when shipped in the same package.

### Foundation & interface

| # | Milestone | Acceptance check | Depends on |
|---|---|---|---|
| 1 | [League-anywhere foundation & test harness](#milestone-1-in-detail) · **Verified locally** | Install in Standard or Allflame with no league setup, run `dotnet test` cleanly across the test suite, and retire a modern character cleanly with zero leaked weapon-set/skill/summon state, Atlas jewels kept, and hired mercenaries parked in reserve. | `0.3.4` |
| 2 | [Character-create mode, in-game NPCs & Chronicler UI](#milestone-2-in-detail) | Select **Exiled Ascension** on Character Create (mutually exclusive with Hardcore and Ruthless; SSF allowed; HC/Ruthless blocked on the server), see NPCs on Twilight Strand (opted-in characters), Lioneye's Watch, and Karui Shores, and use a real LECE window for rank, eligibility, rewards, confirmation, and Book of Lives. Existing softcore non-Ruthless characters can still opt in to Prestige-only at Navali; stock client keeps `/prestige` chat fallback. | 1 |

### Challenges & meta-progression

| # | Milestone | Acceptance check | Depends on |
|---|---|---|---|
| 3 | [Trials (Challenge Modes)](#milestone-3-in-detail) | Opt into one or more Trials on the Twilight Strand at level 1 (or upon rebirth), play with live world/rule changes (All-Magic, All-Rare, Nightmare, Ironman/No-Stash), see active Trial badges, and earn Book of Lives stamps + rewards on completion. | 2 |
| 4 | [Heirlooms, scaling companions & milestones](#milestone-4-in-detail) | Hit the rank-5 Heirloom milestone and claim a scaling Heirloom item that levels up with the character across lives; optionally scale hired mercenaries down and level them back up with your rebirth; hit the first level-100 requirement milestone and claim its signature reward; choose expanded Prestige perks. | 2, 3 |

### Classless freedom & build twists

| # | Milestone | Acceptance check | Depends on |
|---|---|---|---|
| 5 | [Ascensionless & Draft Mode](#milestone-5-in-detail) | Opt in on the Twilight Strand (or on rebirth), earn Labyrinth points normally, and spend them in an in-game LECE panel to pick Ascendancy notables from any class (Free-Pick) or from random 3-card rolls (Draft, with Prestige/Trial rerolls). | 2, 3 |
| 6 | [Chronicler Seals (Mystic Enchants)](#milestone-6-in-detail) | Unlock collectible build-twisting Seals from Trials, bosses, and Prestige ranks, slot them in an in-game panel (e.g. 1 Legendary + 3 Minor slots), and swap builds cleanly without modifying item data. | 3, 4 |

## Milestone 1 in detail

**Verified locally on 2027-01-02 UTC.** Both release builds finished with zero warnings or errors. The archive contains the two DLLs, manifest, settings and icon. The client targets LECE SDK 1.6.0.

- In Standard on LocalExile 0.10.0-beta, a disposable Witch retired from level 82 to level 1 twice, first in Predictive and then in Lockstep. Both the character panel and Book of Lives advanced from rank 1 to rank 2. Each life earned +5 maximum life. The test used commands to set level and Kitava completion on game build 3.29.3d with LECE 1.9.0.
- The same packaged server DLL passed eight tests on each of the six declared betas before 0.10.0 and all nine on 0.10.0. Only the latter has the Atlas socket lookup. Stock game data has no Atlas sockets, so the test adds one to an isolated passive tree and checks both jewel types. Mercenary parking and the per-life reset are covered by automated tests.
- To run the suite with .NET 10, place a LocalExile 0.10.0-beta checkout named `LocalExile` beside this repository and run `dotnet test tests/prestige/Prestige.Tests.csproj -c Release` from this repository. For a different server path, append `-p:LocalExileRoot="path/to/LocalExile"`.

1. **Switch to `"leagues": "all"`, rename display name to `Exiled Ascension`, and remove `Leagues/Prestige Rebirth/`.**
   - Keep `id: "prestige"` for seamless Waypoint upgrades and existing `prestige.history.v1` saves; set display `name` to `"Exiled Ascension"`, `version` to `"0.4.0"`, and `"leagues": "all"`.
   - Remove the incomplete `Leagues/Prestige Rebirth/` folder and document clearly in `README.md` that players upgrading from `0.3.4` with characters in `Prestige Rebirth` should finish them first or stay on `0.3.4` (LocalExile cannot migrate them, and removing the league folder leaves them saved but unenterable until `0.3.4` is reinstalled).
2. **Fix character-reset drift against current LocalExile.**
   - Clear newer per-life `ModuleData` keys in `NewLife()`: `inventory.weaponSet`, `Game.SkillBar.Unassigned.Set2`, `Game.SkillBar.AttackInPlace.Set2`, `Game.SkillBar.Mask52.Set2`, `Game.EnergyBlade`, `Game.AnimatedGuardianEquipment`, `Game.SpectreBank`, `passives.free_reset`, `passives.recovery.v1`, `Game.CraftedAspects`, `Game.CooldownTriggers`, and `vendors.stock.*`.
   - **Atlas jewels (row 23):** Exclude Atlas jewel slots (`IsAtlasJewelSlot`) from the retirement refusal and preserve them across reset so Atlas progression carries forward intact.
   - **Mercenaries (parked in M1):** Leave permanent hired mercenaries (slots `0..2`, inventory rows `95..97`) and their equipped gear safely in reserve. On retirement, un-invite any active follower (`InvitedKey = null`, `InvitedBeforeTemporary = null`) and drop any temporary slot-3 recruit (`Slots["3"]` + row `107`). LocalExile's built-in `mercenaryLevel <= playerLevel + 20` rule keeps over-leveled mercenaries out of combat until the character catches up.
3. **Wire up automated tests and fix hot-path nits.**
   - Add `tests/prestige/Prestige.Tests.csproj` (mirroring `tests/playerbots/PlayerBots.Tests.csproj`) hosting all server test suites + M1 regression tests so `dotnet test` runs in seconds.
   - Mutate `sources` in place in `PrestigeBonuses.cs` instead of copying the dictionary on every stat build, stop taking `lock (CaptionGate)` on every frame in `PrestigePanel.OnFrame` once language detection settles, and remove dead code (`PrestigeMod.cs`).
   - Add LECE SDK `1.9.0` to `.github/workflows/release.yml` so M2 can adopt newer SDK UI and toast APIs without CI lag.

## Milestone 2 in detail

**Add the Character-Create Exiled Ascension mode (excluding Hardcore and Ruthless), give every system a physical home in Wraeclast, and ship a clean in-game UI.**

- **Character-create mode & HC/Ruthless exclusion (addresses M1's open `"leagues": "all"` scope):**
  - **Server-side league guard:** Block Hardcore and Ruthless leagues (`league.Hardcore`, `league.HardMode` / `ruthless` form) from Exiled Ascension features (Prestige, Trials, Ascensionless) while keeping SSF fully supported. Characters who previously died in Hardcore and migrated into a softcore league remain eligible in their softcore league.
  - **LECE Character-Create checkbox (`RegisterLeagueCardMode` + `IPreGameService.CharacterCreating`):** Inject an **Exiled Ascension** mode checkbox into softcore non-Ruthless league cards (`LeagueFilter` omits dedicated Hardcore cards such as `Hardcore Allflame`), pass the selection through `CreateCharacter` into `GameEvents.CharacterCreated`, and enforce two-way mutual exclusion with the Hardcore and Ruthless checkboxes (ticking Exiled Ascension makes HC and Ruthless unclickable, and ticking HC or Ruthless makes Exiled Ascension unclickable; SSF stays clickable).
  - **Hybrid rule for existing characters:** Fresh characters created with the Exiled Ascension flag (or opting in at level 1 on Twilight Strand without LECE) unlock every enabled pillar (Prestige, Trials, Heirlooms, Ascensionless/Draft, Seals). Existing softcore non-Ruthless characters created without the flag see no Twilight Strand clutter and can still opt in to **Prestige-only** at Navali in Karui Shores (never retroactive Trials or Ascensionless).
- **NPC placement:**
  - **Twilight Strand (`1_1_1`):** For Exiled Ascension characters (and level-1 stock-client opt-in), spawn a safe, non-blocking **Herald / Chronicler envoy** right near the waking spot (before the dying exile and first zombie) so brand-new and freshly rebirthed characters can open the mod window immediately.
  - **Lioneye's Watch (`1_1_town`) & Karui Shores (`2_11_endgame_town`):** Place **Navali, the Chronicler** (plus Trial/Ascension tabs on one shared Chronicler hub or paired NPCs) beside the waypoint; optionally allow inviting them to hideouts later.
- **LECE Hub Window (`rawAccess: false`):**
  - Clean tabbed window: **Overview / Prestige**, **Book of Lives** (paginated history with rank, level, ascendancy, reward, and Trial stamps), and placeholder/live tabs for enabled pillars.
  - Visual reward selection, live checklist of unmet requirements (Kitava, level, unbanked item), and a two-step confirmation dialog instead of typing `/prestige choose` + `/prestige confirm`.
  - HUD toast notifications (`IToastService`) on milestone unlock, Trial completion/failure, and Prestige readiness.
- **Stock-client fallback:** Keep `/prestige` chat commands functional for players without LECE (including level-1 opt-in on Twilight Strand before level 2); ensure disabling the UI or running without LECE degrades cleanly.

## Milestone 3 in detail

**Opt-in Challenge Modes (Trials) that reshape a leveling life and reward completion.**

- **Activation & lock-in:** Characters opt into Trials on the **Twilight Strand** at level 1 (or immediately during Prestige rebirth before stepping out). Once the character leaves the Strand or gains level 2, Trials lock in for that life (abandoning a Trial is allowed at the NPC and records it as failed/abandoned, never re-enterable mid-life).
- **Initial Trial roster (starting hypotheses, tunable in settings):**
  - **All-Magic World (Blue):** Every ordinary pack upgrades to Magic via `GameHooks.AreaPackScale` (`UpgradeToMagic = int.MaxValue`), with tuned XP/drop bonus.
  - **All-Rare World (Yellow):** Every ordinary pack upgrades to Rare (requires verifying or adding a small general `UpgradeToRare` field on `PackScale` in LocalExile, or promoting spawns cleanly in `AreaPopulated`).
  - **Nightmare:** Monsters gain extra life, damage, and speed (`MonsterSpawnStats` / `IncomingDamage`) with boosted loot/XP (`Drops` / `Experience`).
  - **Ironman / Self-Found Trial:** Blocks stash access, vendor crafting/buying, crafting bench, and mercenary invites/gear swaps until the Trial completes—preventing shared Standard stashes or parked mercenaries from trivializing the run.
  - **One-Life (Hardcore Trial):** Softcore characters can opt into a single-death Trial (`PlayerDeath`) without leaving their league; dying fails the Trial instead of deleting the character.
- **Stacking & completion:** Allow stacking compatible Trials (e.g., All-Magic + Ironman) for higher Prestige credit, unique Book of Lives stamps, HUD/C-panel badges, and unlocks for Milestones 4–6.

## Milestone 4 in detail

**Make Prestige ranks, companions, and milestones feel rewarding across multiple lives.**

- **Heirlooms (Rank 5 milestone):** Claimable through Navali's UI once earned. A Prestige Heirloom item scales its base stats/tier smoothly as the character levels from 1 to endgame (recalculated safely without corrupting normal items), carries distinct Relic/Foil visual presentation, and stays bound to the character/account across rebirths (exempt from the unbanked-item refusal or kept in an Heirloom rack).
- **Scaling Mercenaries:** Let hired permanent mercenaries optionally scale down to the rebirthed character's level and grow back up alongside them across the new life (replacing M1's simple parked-in-reserve rule when enabled, with clean handling for over-leveled gear on the mercenary).
- **Level-100 requirement milestone:** Deliver a concrete signature reward on the first retirement whose *requirement* is 100 (e.g., extra Heirloom slot, bonus Prestige pick budget, cosmetic/portrait recognition, or Draft reroll perk).
- **Expanded Prestige perks:** Keep the existing Life / Mana / Movement Speed / Gold picks and add optional, tunable rebirth perks (such as a modest per-rank leveling XP bonus like Ascension WoW, or bonus Trial reroll charges) while avoiding runaway power creep that trivializes early acts.

## Milestone 5 in detail

**Ascensionless and Draft Mode — Ascension WoW's classless build freedom in PoE.**

- **Two modes (opt-in at level 1 or on rebirth, independently toggleable in settings):**
  - **Ascensionless (Free-Pick):** Any base class can spend its 8 Labyrinth Ascendancy points (earned normally from Normal/Cruel/Merciless/Uber Lab) to pick Ascendancy notables from *any* of the 19 Ascendancies.
  - **Ascensionless Draft (Wildcard):** Each Lab tier rolls 3 random cross-class Ascendancy notables to choose from, with reroll tokens earned via Prestige ranks and completed Trials.
- **Technical plan & investigation gate before coding:**
  - Server applies chosen notables through `GameEvents.GrantedPassives` (which already resolves stats, attributes, and self-buffs). Before implementing, audit all 19 Ascendancies' notables to identify any mechanics that check `MainAscendancy` directly and define clean exclusions or support rules.
  - Client uses a dedicated **LECE Ascension Panel** (opened at the Labyrinth Altar or Town Archivist NPC) to browse, search, filter, or draft across all 19 classes cleanly—avoiding fragile edits to the stock passive canvas. (This feature may require LECE for the picker/draft UI, with read-only `/prestige` summary in chat.)

## Milestone 6 in detail

**Chronicler Seals (Mystic Enchants equivalent) — collectible build-altering perks.**

- Unlock Seals by completing Trials, defeating pinnacle/act bosses during a Prestige life, or hitting rank milestones.
- Slot unlocked Seals in an in-game LECE panel (for example: 1 **Legendary Seal** + 3 **Minor Seals**, swappable in town/hideout for gold or freely) to add build-defining twists without overwriting or corrupting real item mods.
- Seals unlock account-wide per league (or per character—to be decided before M6) and stay disabled unless the Seals pillar is enabled in settings.

## Rules across milestones

- **Zero impact when unused.** A character in any league who never opts in at a Prestige/Trial/Ascension NPC must see zero gameplay, stat, loot, or save changes.
- **Independent feature toggles.** Server owners can enable only Prestige, only Trials, only Ascensionless, or all of them together through `settings.json`.
- **Atomic, rollback-safe persistence.** Every retirement, Trial state transition, Heirloom claim, and Ascensionless respec must save cleanly under `Saves.Atomically` and keep existing `prestige.history.v1` saves backward-compatible.
- **No `rawAccess` hacks.** Stay on supported LECE APIs (`rawAccess: false`) so client updates stay safe and community-compatible.
- **Verify against declared versions.** Before publishing any release, verify the built server DLL loads cleanly on every version listed in `compatibleClientVersions`, run automated tests, and live-test in both Predictive and Lockstep.

## Open decisions to settle before their milestone starts

1. **League-card mutual exclusion hook (M2):** Confirm whether two-way disabling between Exiled Ascension and the stock Hardcore/Ruthless checkboxes works reliably across English and Chinese clients via `LeagueOverlayFilled`, or warrants adding a small `IsEnabled` / `ConflictsWith` helper in `LocalExile-ClientExtender`.
2. **All-Rare Trial implementation (M3):** Confirm whether we add a tiny general `UpgradeToRare` hook to `LocalExile` `PackScale` (cleanest, benefits any mod) or handle promotion inside the mod via `AreaPopulated`.
3. **Stock-client boundary (M3/M5):** Confirm where chat fallback stops (likely kept for Prestige + basic Trial opt-in/status; LECE required for Ascensionless browsing/drafting and Seals UI).
4. **Scaling Mercenary gear rules (M4):** Decide whether a scaled-down mercenary's endgame gear also scales down smoothly with them or stays inactive until the mercenary levels back up to its requirements.

## Keeping this roadmap current

When a milestone starts, mark it active here and record any design decisions that change its acceptance checks. When a milestone ships, link its release tag, summarize what was verified (tests + live Predictive/Lockstep checks), and carry remaining gaps forward. Keep current commands, settings, and upgrade notes in [mods/prestige/README.md](../../mods/prestige/README.md).
