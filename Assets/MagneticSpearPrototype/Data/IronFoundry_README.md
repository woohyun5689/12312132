# Iron Foundry / Ascent

Open `Assets/MagneticSpearPrototype/Scenes/IronFoundry.unity` and press Play.
Create/open command: `Tools > Iron Foundry > Create or Open Map`.
Frame commands under the same menu show the entrance or the complete route.

An original industrial traversal map inspired by vertical action-platformer pacing.
V2 bounds: x = -8..272, y = -12..116 world units; Grid cell size = 0.5.

## Paintable Tilemaps

| Tilemap | Collision | Spear behavior |
| --- | --- | --- |
| 01_Steel_NoStick | Solid | Cannot anchor |
| 02_Cyan_Stickable | Solid | Anchors to the impact point |
| 03_Cyan_AirHooks_PassThrough | Trigger | Anchors; player can pass through |
| 04_Red_Hazards | Trigger | Respawns player at the latest checkpoint |
| 05_Background_Panels | None | Decoration |
| 06_Background_Structure | None | Decoration |
| 07_Background_Lights | None | Decoration |
| 08_Decoration_NoCollision | None | Decoration |

Steel and cyan solids must not occupy the same grid cell. Remove a cell from the
other solid Tilemap when changing its material. Do not add MagneticSurface2D to
the Grid/root object: its presence on a parent would make every child anchorable.

Terrain tile assets automatically draw exposed edges. Tile assets, embedded
pixel textures, frictionless physics material and a sample prefab are in
`Data/IronFoundry`. The scene contains the actual saved tiles, not runtime-generated
terrain. The creation menu opens an existing scene without regenerating it.

## Route

1. Training dock: wall kicks, material recognition and tether-jump practice.
2. Swing hangar: long pendulum arcs, aerial refills and recovery decks.
3. Wall well: cling, kick and alternate between ledges to reach y=66.
4. Momentum line: swing-jump-dash transfers with an optional upper route.
5. Quench vault: controlled drops, wall catches and a low side exit.
6. Exhaust spire: combined traversal climb to the y=96 extraction deck.

Ten recovery checkpoints plus one exit trigger. Amber beacons turn green when
activated. Falling onto red tiles resets at the last activated checkpoint.

Controls: A/D move/pump swing; hold toward a wall to cling; Space jump/double jump,
wall kick or tether release-jump; Shift dash; right mouse throw; hold Q reel;
release Q swing; R detach/recall; Backspace retry checkpoint; Escape pause.
New anchors and first arrival refill the air jump and dash. See
FoundryTraversalGuide.md for tuning and physics-check instructions.

The stage uses the existing player, spear, magnetic target interface and respawn
manager. Its controller supplies camera bounds and a traversal HUD. The original
prototype scene, imported database and Excel map drafts are not modified.
