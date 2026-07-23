# Hostile Takeover

An Oxide/uMod Rust server plugin that spawns a hackable locked crate with Tunnel Dweller guards and a Heavy Scientist boss at locations you record relative to monuments.

## Install

1. Copy `HostileTakeover.cs` into `oxide/plugins/` on the Rust server.
2. Wait for the plugin to compile, or run `oxide.reload HostileTakeover` in the server console.
3. Join as an owner/admin. Alternatively grant another user access:

   `oxide.grant user STEAM_ID hostiletakeover.admin`

## Record and test an event

Fresh installations include a ready-to-use `supermarket` location for the vanilla Abandoned Supermarket monument. Test it immediately with `/takeover start supermarket`.

To add another location:

1. Go to a monument and stand exactly where the center of the crate should be.
2. Face the direction the crate should face.
3. Run `/takeover add launch` (replace `launch` with any short unique name).
4. Run `/takeover start launch`.
5. Run `/takeover stop launch` to clean it up during testing.

The position is saved relative to the monument, so it survives procedural map wipes and monument rotation. If a monument type has several instances, starting the event chooses an unused instance at random.

## Commands

- `/takeover add <name>` records the current position and facing direction.
- `/takeover remove <name>` removes a saved location.
- `/takeover list` lists saved event locations.
- `/takeover nearby` shows the monument nearest to you.
- `/takeover start <name>` starts the saved event immediately.
- `/takeover stop <name|all>` removes spawned entities for matching events.

## Automatic events

After the first load, edit `oxide/config/HostileTakeover.json` and set:

```json
"Auto events enabled": true
```

The same configuration controls event frequency, lifetime, maximum concurrent events, scientist count, radius, health, announcements, and prefab paths. Reload the plugin after editing it.

NPC positions are validated against Rust's navigation mesh before spawning. If a requested point is invalid, the plugin searches nearby before skipping the NPC. The search can be tuned with `NPC NavMesh search radius` and `NPC spawn search attempts`.

The Hostile Takeover crate takes two minutes to hack by default. Change it in seconds with:

```json
"Crate hack time (seconds)": 120.0
```

This only changes crates spawned by Hostile Takeover; vanilla locked crates keep the server's normal hack duration.

Players cannot begin hacking an event crate until every spawned guard and boss is dead. This is enabled by default and can be changed with:

```json
"Require all scientists dead before hacking crate": true
```

Regular guards default to Tunnel Dwellers:

```json
"Scientist prefab": "assets/rust.ai/agents/npcplayer/humannpc/tunneldweller/npc_tunneldweller.prefab"
```

Version 1.5.2 supports both Tunnel Dweller and Scientist NPC player classes through their shared Rust navigator components.

Version 1.6.0 installs the recorded Abandoned Supermarket location when the plugin has no saved locations. It is stored relative to the vanilla monument, so it works across procedural map seeds and monument rotations. Existing or intentionally customized location data is not overwritten.

Version 1.7.0 adds a vending-machine icon on the map. Hovering it shows the event title, monument, remaining enemy count, and crate hack time. It changes to `CRATE READY` when the last enemy dies. Configure it with:

```json
"Map information marker enabled": true,
"Map information marker title": "HOSTILE TAKEOVER"
```

Version 1.7.1 announces the monument and its current map grid when an event begins. The message is configurable and supports `{monument}` and `{grid}` placeholders:

```json
"Event start message": "A hostile takeover of {monument} at {grid} has begun. Take it back to claim the loot!"
```

Version 1.7.2 uses Rust's base network update method for the vending information marker, fixing compilation on current server builds.

The boss defaults to Rust's land-compatible Heavy Scientist prefab. These settings are added automatically:

```json
"Boss enabled": true,
"Boss scientist prefab": "assets/rust.ai/agents/npcplayer/humannpc/scientist/scientistnpc_heavy.prefab",
"Boss health": 1000.0,
"Boss spawn radius": 7.0
```

Rust controls the Heavy Scientist prefab's native weapon loadout. It can use the Oil Rig heavy loadout rather than guaranteeing an M249 every time.

Version 1.4.0 stopped using Gen2 scientists at ordinary land monuments. Standalone Gen2 entities can fail navigation and send invalid skeleton/ragdoll state to clients. Existing Gen2 configuration values are migrated automatically to the land-compatible ScientistNPC prefabs.

Version 1.4.1 adds a safe stationary fallback for monuments such as Abandoned Supermarket that have no compatible human-NPC navigation near the crate. Stationary guards can defend and return fire but cannot chase players. Disable this behavior with `Use stationary NPCs when no NavMesh is available` if you prefer to skip them.

Each active event also displays a colored circle on every player's map. The marker is removed automatically when the event ends. Its appearance can be changed with:

```json
"Map marker enabled": true,
"Map marker radius": 0.4,
"Map marker opacity": 0.85,
"Map marker primary color": "#D94B3D",
"Map marker outline color": "#000000"
```

Automatic scheduling only selects enabled locations that have been recorded with `/takeover add`.

## Notes

- The crate uses Rust's normal hackable locked-crate behavior and loot handling.
- Spawned entities do not save across server restarts and are cleaned up when the plugin unloads.
- Guard placement uses a downward ground check around the crate. Record crate spots with enough open floor around them for the configured spawn radius.
- Rust updates can rename prefabs. If an entity fails to spawn, the server log will identify the configured crate, guard, or boss prefab that needs updating.
