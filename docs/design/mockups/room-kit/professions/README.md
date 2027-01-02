# Floor-standing station sprites for alchemy, tanning and engineering (candidate art)

Thirteen sprites at game size, named after the sprite ids they replace in `godot/assets/art/`.
Same style and scale as the blacksmith set in the forge room. Not wired in yet.

| Sprite | Size |
|---|---|
| town2d-station-alch-cauldron | 24x34 |
| town2d-station-alch-still | 32x46 |
| town2d-station-alch-shelf | 28x48 |
| town2d-station-alch-rack | 26x42 |
| town2d-station-alch-herbs | 34x46 |
| town2d-station-tan-frame | 34x34 |
| town2d-station-tan-hides | 44x48 |
| town2d-station-tan-rack | 42x48 |
| town2d-station-tan-vats | 42x30 |
| town2d-station-eng-bench | 40x38 |
| town2d-station-eng-gears | 36x48 |
| town2d-station-eng-crate | 34x32 |
| town2d-station-eng-flywheel | 36x46 |

Wiring them in needs a layout change, not only a file copy: today each profession has fixed
rows (alchemy 2 and 3, tanning 9, engineering 11), and rows 2 and 3 are on the back wall. The
workshop floor starts at about row 8, where the blacksmith row stands.
