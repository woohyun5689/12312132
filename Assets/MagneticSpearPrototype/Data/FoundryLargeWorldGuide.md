# Iron Foundry: large world

Open IronFoundry.unity. The original six traversal sectors remain playable.
Their old exit is now a checkpoint that leads into six additional sectors.

Design bounds: x=-8..1104, y=-12..252 (1112 x 264 world units).
This is about four times the width and twice the height of the previous layout.
The Grid still uses 0.5-unit cells and the same eight material/decorative Tilemaps.

7. Crane sea: a long swing chain with lower recovery decks.
8. Foundry cathedral: a right ascent, left return and upper crossing.
9. Glass canopy: a high ridge plus an optional lower service route.
10. Deep drain: a large S-shaped descent with sheltered ledges.
11. Counterweight well: a broad ascending switchback.
12. Skyline run: a final climb toward the extraction roof at y=230.

Thirty checkpoints and one final exit. Existing movement rules are unchanged.
The camera and horizontal reset limits are serialized on FoundryStageController.

Build menu: Tools > Iron Foundry > Expand to Large World.
The command backs up the current scene and will not duplicate an existing expansion.
Backup: Scenes/Backups/IronFoundry_BeforeLargeWorld*.unity.
Generation checks: material overlap, checkpoint support and single final exit.
Report: output/IronFoundry/large-world-report.txt.
