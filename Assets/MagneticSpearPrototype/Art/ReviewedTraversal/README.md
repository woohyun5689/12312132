# Traversal artwork

- `WallHang.png` is the unchanged user-supplied `50fd1526c6d9e5dc.png` (150 × 80). The importer slices two 75 × 80 cells at 32 pixels per unit, aligned to the supporting hand.
- `wall_grab` displays the first supplied pose for 0.12 seconds; `wall_hold` displays the second pose. Both face the contacted wall.
- Wall ascent/descent retains the existing `ReviewedCharacterV14` clips. Magnetic movement reuses airborne dash frames 01–03 with their original timing and a separate looping playback clock, continuing through the arrival vault until the spear returns to hand.
- `ReviewedTraversalSpriteGeometry` clips exposed weapon pixels at render time for spear-away movement. Original textures, pivots and animation libraries stay intact.
- `Resources/ReviewedTraversal/Spear.png` is the unchanged user-supplied `632d5e048b9050f9.png`. `MagneticSpearWeapon` aligns its grip and tip to the existing gameplay positions.

Recreate the supplied hanging sprite metadata and additive library with `unity --format json command --project-path . reviewed_traversal_art_import` in stopped Edit mode. This operation does not save or rebuild the map.
