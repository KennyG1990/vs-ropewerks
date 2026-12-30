---
id: ROPE-1
title: Rope making: any length, cut it anywhere, and stronger rope from more strands
---

Rope can be reinforced with different fibers and cut to length. Material cost scales with length.

The ropes themselves come first: KennyG1990/vs-atlas-core#46.

## What there is
- Five kinds, each with its own strength, weight and stretch: reed 0.5 t, leather 1 t, flax 4 t, iron chain 10 t, steel chain 25 t.
- A rope is as long as it says, down to a tenth of a block. A coil is made 10 blocks long. Two of a kind join, up to 100. A knife halves one in the crafting grid, a chisel does it for chain.
- A rope that breaks becomes two ropes, each with the length that is left on its side.

## 1. Any length
- **In the crafting grid** a coil is always 10 blocks. For more, join. For less, cut: in the grid in halves, on the spot wherever you look. One coil size keeps the grid simple, and cutting gives every other length.
- The same amount of material for each block, whichever way it is made.

## 2. Cut it anywhere
- Look at a rope with a knife in your hand and hold the right button. It parts where you look. For chain it takes a chisel and a hammer, and longer.
- It works on the ground, hanging and under load. Cut the rope a crate hangs on, and the crate falls. Cut the mooring, and the ship is free.
- Both pieces stay where they are, with exactly the lengths of the two sides. Coil them up as usual.
- Somebody who hangs on the rope stays on their side of the cut.
- A rope that is tied on somebody else's claimed land can only be cut by those who may use that land.

## 3. Stronger rope
- **More strands:** lay two or three ropes of one kind together. Strength and weight add up, less a tenth of the strength for the twist. Three strands of flax bear 10.8 t instead of 4 and weigh three times as much. The rope gets thicker, and one can see it.
- Three strands are still one rope with bigger numbers. No strand is worked out by itself.

Left out on purpose, because it is work without play: a rope walk where you pace off the length, mixing fibres (the stiffest one takes nearly all the load anyway), wire cores, tar and rot.

## Who does what
- Atlas Core gets one new call: part a rope at a place along it. Breaking does that inside already.
- The rope mod does the strands, the knife, the recipes and the pictures.

## Checks
A ticked box was measured on a real server, with the number behind it. An open one says what is missing.

- [x] A rope is as long in all after cutting as before: 8.1 blocks give 4.1 and 4.0, and a coil of 10 that is tied, drawn in and untied is 10.0 again. (`cut`, `tie`)
- [x] 30 blocks on the ground cut at 11.4 give 11.40 and 18.60. Cut above a hanging crate that pulled 39 kN, 4.0 stay up and 6.0 fall with it. Nothing shorter than half a block comes of it.
- [ ] Cut by hand in the real game under a load, with pictures. (play `knife`)
- [x] Three strands of flax are made for 10.8 t: they hold 10.4 and part at 11.2, and coiled up they are still three.
- [x] A climber above the cut stays (0.00 lower after 0.8 s), one below it falls with the rope (3.02). (`cut`)
- [x] All 888 recipes of the mods together load without a warning (28 December). The ones that came later, for the cableway and the grapnel, do so on the test server.
- [ ] A world saved by the version before opens with every rope, block and coil as it was. (`upgrade`)
