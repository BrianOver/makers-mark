# Room kit for Wave 3 (candidate art)

Answers the owner's notes "why are things floating" and "why is there a random floating person": an empty room with a clear floor line, and each station as its own floor-standing sprite with a contact shadow.

- `forge-empty.png`, `shop-empty.png`: 1280x720 backdrops, no furniture. The wall meets the floor at about 50% of the height.
- Forge props, in the order they are used: `material-shelf`, `furnace`, `bellows`, `anvil`, `quench-trough`, `goods-rack`.
- Shop props: `display-shelf`, `sales-counter`, `ledger-desk`, `stock-crate`.
- `forge-composed.jpg`, `shop-composed.jpg`: the props placed on one floor line at 1.6x, as a target.

Rules when wiring these in: every station's base sits on one floor line; people stand on the same line or in front of it; scale props with Nearest; labels only when the player is near. The props are cut from a generated sheet with a keyed background, so check edges at game scale and re-cut any that fringe.

## Tavern, gatehouse and the other professions

The tavern and gatehouse rooms and their eight station sprites were made the same way and are in the game (`godot/assets/art/town2d-tavern-*`, `town2d-gatehouse-*`, `town2d-station-tavern-*`, `town2d-station-gate-*`). Each prop sheet was generated on a flat magenta background, keyed, split left to right, and shrunk to a target height in game pixels; each room picture was scaled to the room's pixel size. The generated sheets are about 3.5 MB each and are not kept in the repository.
