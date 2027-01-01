# Town movement with several bots

1. In Waypoint, enable Player Bots for the test character's league. In the mod settings, choose **Custom count per town** and set both ends of **Bots per town (Custom)** to 3. Restart the server.
2. Set the client's network mode to **Lockstep**, log in, and travel by waypoint to the Act 3 Sarn Encampment. Wait until three town visitors have joined. The Gateway log shows one `create peer player` line per visitor on the player's town connection.
3. From the waypoint, click open ground towards the stairs. After the character stops, click a second open spot. On each click, the character should walk and the waypoint should move across the screen. The server can report changing coordinates through `/pos` even when the client is frozen.
4. Repeat in **Predictive** after logging out and back in. Both modes should show the character leaving the waypoint.

For full coverage, use a character with all campaign waypoints unlocked. Repeat the two open-ground clicks after three visitors have joined the town in each of Acts 1–10 and Karui Shores in the epilogue. Use each act's own waypoint tab: Lioneye's Watch, Sarn Encampment and Highgate each have two distinct campaign instances. Pick a fixed landmark near the waypoint to check visible movement in each town.

## Party combat and transfer

1. In Sarn, invite one visitor with `/botinvite <name>` and another through the party panel. Check that both portraits appear.
2. Travel to the Coast. Let the bots engage a monster that survives several hits while your character stands still. Watch for repeated swings or casting motions and skill effects before the monster dies.
3. Check that kills grant party experience. Kick one bot and use `/botleave` for the other. Check both portraits disappear and both bots leave.
4. Repeat in the other network mode. Check the Gateway log for any cleanup exceptions, including failures in `DropAllZones`.
