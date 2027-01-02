# evryMods

Community mods for [LocalExile](https://github.com/LocalExile/LocalExile), the local server for the Path of Exile
3.29.3d client, maintained by evrydayjunglist. They moved here from the official
[LocalExile-Mods](https://github.com/LocalExile/LocalExile-Mods) repository
([#232](https://github.com/LocalExile/LocalExile-Mods/issues/232)) with the same ids, settings and history.

<!-- mods-table:start -->
| Mod | What it does |
|---|---|
| [playerbots](mods/playerbots/) | Server-driven characters that play the campaign, visit the towns and can join a party, so a server feels lived in (a league's mod) |
| [prestige](mods/prestige/) | Retire with Navali in any league to earn a permanent bonus or gold. Start again at level 1 with your Atlas, waypoints and Book of Lives. |
| [survivors](mods/survivors/) | The Survivors league: survive the horde; skills cast themselves, and each run level offers an upgrade (a league's mod) |
| [zoom](mods/zoom/) | A wider view in normal play: the camera stands further back, and /zoom sets how far. |
<!-- mods-table:end -->

## Install

In [Waypoint](https://github.com/LocalExile/Waypoint), find the mod in **Browse** and install it.

**Already have the official copy?** It keeps working but gets no more updates. Uninstall it in Waypoint, then install
the Community copy before you play again. Settings and what a mod saves are in `data/mods/`, outside its own folder.

## Bugs and ideas

Open an issue here with the mod's version, your LocalExile version, what you did and the part of the server log around it.

## Credits

- **Player bots** is by nikolos89, who wrote it as a LocalExile module.
- **Survivors** is by GafGafGaf5612, who wrote it as LocalExile modules and a league.
- **Exiled Ascension** and **Zoom** are by evrydayjunglist.
- dayzworld and lxf505226 wrote the Simplified Chinese translations.
- Wrathen, mrnamwen and the other LocalExile-Mods contributors fixed and maintained them. Their commits are in this
  repository's history. Pull request numbers in older commits are LocalExile-Mods'.

## Releasing a mod

1. Raise `version` in `mods/<id>/mod.json`, run `.github/scripts/build-index.ps1` to update `mods.json` and the table
   above, and commit.
2. Push the tag `<id>-v<version>`. The `Mod release` workflow builds the zip as a draft release.
3. Try it in game, then publish the draft. Waypoint lists it after the next
   [Archives](https://github.com/LocalExile/Archives) scan.

## License

[Apache License 2.0](LICENSE). Not affiliated with or endorsed by Grinding Gear Games.
