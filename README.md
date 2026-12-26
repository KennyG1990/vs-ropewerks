# RopeWerks

Ropes, chains and rope ladders for Vintage Story that have weight and tension. They sag, swing, run round edges, lie on the ground and break when the pull is more than they bear.

**A mod of its own.** It needs [Atlas Core](https://github.com/KennyG1990/vs-atlas-core), which does the physics, and nothing else. It works without ships. With [Horizons & Hulls](https://github.com/KennyG1990/vs-horizons-hulls) you can also moor an airship, rappel down from it and hang its balloon on stays.

**Status: release candidate 0.1.0-rc.3**, for Vintage Story 1.22.7 and Atlas Core 0.3.0-rc.3. [North star](docs/NORTH-STAR.md)

## What they bear

| | Bears | Rope ladder |
|---|---|---|
| Reed | 0.5 t | 1 t |
| Leather | 1 t | 2 t |
| Flax | 4 t | 8 t |
| Iron chain | 10 t | |
| Steel chain | 25 t | |

## How to use them

- **Tie:** right-click a block with a coil, on land or aboard a ship. The coil pays out while you walk. Right-click another block to tie the other end.
- **Throw:** tie one end, aim into the air, hold right-click and let go.
- **Pick up:** right-click a loose end with an empty hand.
- **Climb:** right-click a rope or its knot. W up, S down, Shift slides, A and D swing, Space lets go. Keep W pressed at the top to step off.
- **Haul in, let out:** hold right-click on a knot. With Shift it lets rope out. By hand you can pull about 70 kg.
- **Coil up:** Ctrl and right-click a knot or a loose end.
- **Longer, shorter:** craft two coils together, up to 60 blocks. A knife halves a rope, a chisel halves a chain.
- **Winches:** a chain or a rope on a drum. Click starts and stops the shaft, Shift and click takes the brake off, holding the button cranks by hand. Any turning shaft drives them, several in a row.
- **Lifting:** hooks, rings and several ropes on one load. The rigging manual in the handbook says how, with angles and safe loads.
- **Ladders:** right-click the edge of a deck or a wall. The ladder unrolls downwards.
- **Balloons:** a rope from an airship's rail to its balloon is a stay. Tie at least six, crossed like the legs of a trestle. The handbook in the game explains all of this too.

## In this folder

- `RopeWerks` is the mod.
- `tools/make_assets.py` draws the textures and writes the recipes.
- Checks that need a ship live with [Horizons & Hulls](https://github.com/KennyG1990/vs-horizons-hulls/tree/main/tests): server parts `ra` to `rk`, `wn`, `wr` and `wa`, player parts `ropes` and `rappel`.

## Licence

Copyright (c) 2026 Moshine. All rights reserved. Free to use, to run on servers and to build on. Not to be uploaded again or copied from without my agreement. The whole text: [LICENSE](LICENSE).
