---
id: ROPE-1
title: Rope making: any length, cut it anywhere, and stronger rope from more strands
---

Requested on 2026-12-25: "Can you like reinforce rope with different types of fibers? [...] you should be able to like make the rope a certain length [...] it uses less material to make short rope. Maybe you can like cut the rope off [...] one giant rope, put it down on the ground, cut it in half. Now you have two different ropes."

The ropes themselves come first: KennyG1990/vs-atlas-core#46.

## What there is
- Five kinds, each with its own strength, weight and stretch: reed 0.5 t, leather 1 t, flax 4 t, iron chain 10 t, steel chain 25 t.
- A rope is as long as it says, down to a tenth of a block. A coil is made 10 blocks long. Two of a kind join, up to 60. A knife halves one in the crafting grid, a chisel does it for chain.
- A rope that breaks becomes two ropes, each with the length that is left on its side.

## 1. Any length
- **In the crafting grid:** 1 flax twine gives 1.1 blocks, 2 give 2.2, up to 9 for 10. For more, join.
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
- [ ] A rope of 7.3 blocks takes exactly the twine for 7.3 blocks, and measures 7.3 in the world.
- [ ] A rope of 30 cut at 11.4 gives 11.4 and 18.6, on the ground, hanging and under load. Nothing is gained by cutting and joining again.
- [ ] Three strands bear 10.8 t: hold at 10.5, part at 11.2.
- [ ] A climber above the cut stays, one below it falls with the rope.
- [ ] The old recipes and all ropes in existing worlds stay as they are.
