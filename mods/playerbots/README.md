# Player bots

Server-driven characters that make a server look lived in: bots are created over time, play through the campaign, visit
the towns where players are, can join a player's party and fight beside them, and leave again. Path of Exile has no such
thing, so it is a mod.

It was LocalExile's Custom module `PlayerBots`, and is the same code; what it saves now lives in `data/mods/playerbots/`.

## Turning it on

It is a league's mod (`"leagues": "listed"`): it runs only in the leagues that list it, and no league lists it as it
comes. After installing it, tick **Player bots** in a league's list in Waypoint's Leagues section, or add it in
`data/league-modules.json` of your LocalExile:

```json
{ "Standard": { "add": ["playerbots"] } }
```

Set **League** in the mod settings to that same league (`Standard` by default), then restart the servers.
The mod runs one population. If the selected league is missing or does not list the mod, the Gateway logs a
warning and pauses the bots until you correct the settings and restart. Switching leagues keeps the
previous league's bots in the save, ready to resume when you switch back.

A league that listed the old module (`Custom/PlayerBots` or `PlayerBots`) lists this mod: the id is the same in any case.
At the first start its settings move from `data/modules/PlayerBots.json` to `data/mods/playerbots.json`, and the bots'
state is copied from `Modules/Custom/PlayerBots/state/bots.json` to `data/mods/playerbots/bots.json`, so the bots go on
where they were.

## Commands

- `/botinvite <bot name>`: invite a bot you can see into your party (the party panel's invite box works too).
- `/botleave`: the bots following you leave and go back to their quests.

The party leader's level scaling option applies to bots too. With scaling on, a lower-level member in the
same campaign area can reduce your damage and change XP rewards. Turn off level scaling in the party
options to keep everyone at their own level. Scaling never changes a bot's saved level.

## Settings

| Setting | Default | |
|---|---|---|
| `maxBots` | 100 | bots at most across the whole server |
| `extraBots` | delete | what happens to the bots over `maxBots`: `delete` (gone for good) or `keep` (unused in the save until there is room) |
| `townBotsMode` | auto | `auto` (scaled from `maxBots`), `custom` (uses `townBots`), or `organic` (life cycle only, no backfill) |
| `townBots` | 2 to 5 | target visitors per occupied town in `custom` mode, capped at 25 and `maxBots` |
| `persistenceMode` | cycling | `cycling` (campaign bots visit other towns between quests, with a level and equipment to match) or `persistent` (each bot stays in its own act and never loses a level). Both go on to maps after the campaign |
| `firstSpawnSeconds` | 60 | how long after the Gateway starts the first bot is created |
| `spawnIntervalSeconds` | 60 | how often a new bot is created, while there are fewer than the most |
| `league` | Standard | the league the bots belong to. Enable the mod in this league to see and invite them |
| `questMinutes` | 2 to 6 | how long a quest takes, out of sight |
| `townActivities` | 2 to 4 | how many places a staying visit goes to in town |
| `idleSeconds` | 8 to 75 | how long a bot stands at each place in town |
| `deathChancePerQuest` | 0.15 | a death makes the bot retry the quest |
| `statusSeconds` | 10 | how often the status file and the state are rewritten |

## Fewer bots, or none

Lower `maxBots` and the mod deletes the extra bots for good, about ten a second and without asking. It starts within seconds if
the server is running, or else at its next start. The bots you have had longest stay. The mod has to be on in its league.

- **All of them:** set `maxBots` to 0. This also deletes the bots of leagues you used before. No new ones come until you raise it.
- **Only for now:** set `extraBots` to `keep` before you lower `maxBots`. The extra bots stay in the save, unused, and come back
  first when you raise it.

If the server warns about unreadable or invalid settings, it keeps the extra bots until you correct the file.
When moving a save, copy `data/mods/playerbots.json` before enabling the mod. Without that file the defaults apply.

Deleting takes the account, the character, its items, its stash and its friend links. Only Waypoint's save backups still have it.
Right before, the mod checks that it is still a bot (see below). An account you set a password on is yours and stays, and so does a
bot you renamed.

## What a bot is

- **An account and a character** in the save database: account `<name>_bot`, a random Russian or English character name,
  a random class. Its progress (level, last town) is written to the character record.
- **A visible body in towns and parties.** Whenever a player is in a town, visiting bots materialize there as real
  server-driven players (LocalExile's `Program.DriveByServer`) wearing their equipped gear in town stance, walking
  between stashes and NPCs, and despawning cleanly when they leave. Inviting a town bot promotes that live body straight
  into a party follower. Nearby players see its attacks and casts in both network modes. A living follower near a
  kill counts towards the party loot bonus. Items reserved for bots become available to players on the next area
  update. When dismissed, a bot walks to the nearest exit before it despawns.
- **Gear**: real base items of the game data for its class and level (weapon by class, armour by the class's
  attributes, a belt). Party builds include connected passives and compatible linked gems.
- **The route**: `story-main.md` (the main story, 52 quests) and `story-side.md` (side quests, 30), act by act, main
  quests first; the order is LocalExile's campaign driver's (`scripts/dev/campaign/order.py`). A quest is simulated out
  of sight for `questMinutes`; the zone, kills, deaths and gear changes are logged.
- **Town visits**: after a quest, a quick visit (out of its own portal by an NPC, hands the quest in, leaves by portal)
  or a stay (by the stash and the guild stash, a few things to do). In `auto` and `custom` modes, occupied towns get
  priority for new bots. All towns share one spawn timer. An empty town may have to wait for the next spawn or a
  quest to finish. Cycling bots can visit another town between quests during the campaign and resume their route
  afterwards. Persistent bots stay in their own act. In `organic` mode, only the bots' own quest and map cycles
  determine where they visit.
- **After the campaign**: in both modes a bot that finished all 82 quests runs simulated maps from Karui Shores, up to level 100
  and on from there, as the same character. It keeps its XP and main inventory when its equipment improves. It also keeps its
  place in `maxBots`, so in both modes the towns of Acts 1 to 10 empty once every bot has reached maps.

A restart resumes the bots. Their name, class, level, equipment and town come from the save database, and
`data/mods/playerbots/bots.json` adds what they were doing and how far their quests are. A bot that is missing from it, or has
another town in it than in the database, gets its quest estimated from its town. Going from `persistent` to `cycling` moves a campaign
bot's level into its town's range. A `bots.json` that cannot be read is left as it is, and the mod does not start: move
the file out of that folder and restart. The bots come back from the save database, the oldest first and as many as `maxBots`
allows. `extraBots` says what happens to the others.

## Whose character it is

The mod only writes to a character or deletes it while it is provably a bot's. A bot account carries a mark in place of its
password hash (`PlayerBots:`, which no real hash holds). The mod checks the databases before it writes to a bot or brings it into
play, and every second while it is in play. What the game itself saves for a bot in play can therefore go on for about a second after a change.
The bot is left alone, with the reason in the server console and the log, when:

- its account has a password, or the character and the account were not made together;
- there is another character on its account;
- someone imported a build onto it, moved it to another league, or it died in Hardcore;
- its name and someone else's differ only in letter case. The database allows that for names in other alphabets, but
  the server would mix up their items;
- it was renamed while the server runs (it comes back under the new name after a restart), someone is playing it, or its save
  failed or cannot be read.

The same reasons keep it from being deleted, except that a bot in another league, one that died in Hardcore or one whose save cannot
be read is still a bot. One whose account is no longer called `<character name>_bot` is not deleted either, also after a restart.
A bot that could not be deleted is tried again at every start. A bot account without a character is only reported, unless the mod
deleted that character itself. You can delete such an account in Waypoint with the servers stopped.

A bot that is left alone keeps its place in `maxBots`, so no new account replaces it, and after a restart the mod looks at it again.
Only one whose account has a password has no place any more: a new bot comes instead. Bots of a league other than the `league`
setting wait without a place, and a start does not report them.

To play a bot's character yourself, stop the server, set a password on its account in Waypoint and start again. If the
password is set while the server runs, the bot leaves about a second later. A login waits until the bot has let go of the
character, and is refused if that takes longer than 30 seconds.

Restore `auth.db` and `characters.db` from the same backup, as Waypoint does. An older `auth.db` beside newer characters still
says that an account you took over is a bot's.

## Files

| Path | What |
|---|---|
| `data/mods/playerbots/logs/bots-<date>.log` | one line per event: `date time \| account \| character \| what` (errors too) |
| `data/mods/playerbots/logs/status.txt` | every bot, its level, act and what it is doing, rewritten every `statusSeconds` |
| `data/mods/playerbots/bots.json` | the bots' state for a restart. Waypoint's save backups do not include it |

## Testing

Use a separate LocalExile source checkout with its game data prepared and the server stopped.
The tests use the Gateway's temporary saves and load the checkout's game data. From the evryMods root,
run the following in PowerShell, replacing the path with the absolute path to that checkout.

```powershell
dotnet test tests/playerbots -c Release -p:LocalExileRoot="D:\LocalExile"
```

See [the live checks](tests/TownMovement.md) for movement, combat and party transfers in both network modes.

## Not done yet

Party combat uses the ordinary player pipeline; offscreen quests, loot and crafting remain simulated. Trading, chat and
advanced tactical or ascendancy builds remain open.

## LocalExile versions

**Updating from 1.4.4 or earlier:** stop the servers before you install it. The old version does not tell the new one which bots
it is still saving. Bots an earlier version left unused because there were more than `maxBots` are deleted at the first start.
If you want them, set `extraBots` to `keep` after installing and before you start the servers. Going back to 1.4.4 or earlier
brings its own deletions back. Set `persistenceMode` to `persistent` first.

Player Bots 1.5.0 requires the party level scaling option introduced in LocalExile v0.8.0-beta.
See [mod.json](mod.json) for the supported releases. For v0.7.2-beta and v0.7.3-beta, use
[Player Bots 1.3.1](https://github.com/LocalExile/LocalExile-Mods/releases/tag/playerbots-v1.3.1).
On older versions, update LocalExile first.
While a LocalExile still has the Custom module, that module runs and this mod waits
("LocalExile has a module of that id").
