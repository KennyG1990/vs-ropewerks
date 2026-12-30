---
id: ROPE-2
title: A winch and a real anchor: a drum that runs out and winds in, a chain, and a weight
---

Goal: a rope or a chain winds up on a spool and unspools from it; somebody who takes one end of a spooled rope and runs pays it out. That gives a natural anchor: not a single block but a combination of parts, a heavy block, a rope or a chain in between, and a spool.

## Before this
The anchor behind the capstan is a trick: it finds the ground under the ship and holds her at a fixed point with an invisible line. No weight falls, no chain runs out. Ropes are real (KennyG1990/vs-atlas-core#46), and a rope already knows how much of it is out and how much is left at its knot. A spool is a knot that keeps the rest and turns.

## What is real and what is not
Design rule: no difficulty for its own sake, and no cost for something a picture does as well.

| Part | |
| --- | --- |
| Rope or chain that is out | **Real.** It hangs, pulls, bends round things and can break, as today |
| Rope on the drum | **A number and a picture.** The drum looks fuller or emptier and turns. No windings are worked out |
| The drum itself | **One number:** how fast it may pay out at this pull |
| The falling weight | **Real while it moves.** Once it lies still it is a block again and costs nothing |
| An anchor on the ground | **One number:** how much it holds before it drags |
| A ship at anchor with nobody near | **Asleep.** Costs nothing until something moves her |

Cost to stay under: 0.1 ms a tick for a winch that is running, nothing for one at rest.

## 1. The winch
A block with a drum, for the deck or the ground. A coil of any kind goes onto it, up to 100 blocks, and one can see how full it is. Rope and drum turn together.

| Lever | What it does |
| --- | --- |
| **Upright: locked** | Nothing moves. The brake holds up to six tons and slips softly above that |
| **Forward: releasing** | The drum turns as it is pulled, no faster than the brake screw lets it. Take the end and run, and it unwinds behind you. Let a weight go, and it falls and drags the chain with it |
| **Back: reeling in** | By itself when an axle turns it. Without one, by hand at the crank for as long as the button is held |

The brake screw has five notches: 0.3, 0.6, 1.2 and 2.4 blocks a second, and nothing that holds it back, as for an anchor. Whoever walks off with the end is never held back by it.

- It rubs a little, so a light rope end does not empty it by itself. At the end of the rope it stops with a jerk, and too hard a jerk breaks the rope.
- **By hand:** slow and strong, up to 1.1 t, a ton at less than a tenth of a block a second and light things at almost one.
- **By power:** the game has no electricity, but it has axles. A steam engine, a windmill or a water wheel turns the drum, and a lever starts and stops it. That is the button. The heavier the load, the slower it winds, and too heavy a load stalls it.

## 2. The weight
- An **iron ring** set on a block says: this comes loose. What is built onto the ring's block goes with it, up to 64 blocks. Tie rope or chain to the ring.
- It stays an ordinary block until something lifts it or the block under it is gone. Then it hangs, swings and falls by its own weight, and becomes a block again when it lies still and nobody pulls.
- Any block will do, and it weighs what it weighs.

## 3. Put together: an anchor
Winch, chain, ring on a heavy block. Set the lever to free, and the weight drops off the bow, runs the chain out at the speed of the fall, and hits the bottom. Brake on. She drifts until the chain is tight, and stays.

- **What it holds:** a weight on the ground holds by rubbing, a bit more than half of what it weighs, and less in water. So a block of stone holds a boat, and a big airship in a storm drags it along. More weight, more chain, or two anchors.
- **An iron anchor** with flukes that dig in, for ships that a block cannot hold.
- A long chain holds better than a short one, because it pulls along the ground and not upwards. That comes from the physics by itself.
- The capstan keeps its simple anchor for small boats until this one is proven.

## 4. What else it does
The same three parts make a crane for cargo, a lift, a drawbridge, a well, a mooring winch that pulls a ship to her berth, and the balloon winch of KennyG1990/vs-horizons-hulls#19.

## Order
1. Winch with brake, free and crank. First thing to try: take the end and run.
2. The ring, and a block that falls and is wound up again.
3. The anchor on a ship.
4. Winding by axle.

## Who does what
Atlas Core: a knot that keeps spare rope, with a brake and a turning drum. A block that comes loose as a body and settles again as a block. The rope mod: winch, ring, anchor, levers, sound and pictures.

## Checks
A ticked box was measured on a real server, with the number behind it. An open one says what is missing.

- [x] Whoever walks off with the end takes the rope along, at 1 and at 4 blocks a second: 12.0 of 12 out after 10.2 to 10.6 blocks, then it slips from the hand and says why. (`winch`)
- [x] A stone with a ring falls 30 blocks in 2.45 s, an anchor on its chain as well. A free fall takes 2.47.
- [x] The brake thrown in while 2.7 t of stone fall: an iron chain holds, with 5.9 of its 10 t at most.
- [ ] A reed rope does not hold what fell 5 blocks, although it carried it well before. (`winch`)
- [x] One crank lifts 900 kg and not 2.7 t, and says so. (`winch`)
- [ ] A shaft lifts both, the heavy one more slowly. (`shaft`)
- [x] A block of stone holds a ship in a breeze (4 kN). In a storm (18 kN) it drags along, 39 blocks. An iron anchor of 900 kg holds there, and one crank still pulls it out from above.
- [x] After a restart a stone half way down hangs where it hung: 10.33 out before and after, same lever, same screw, nothing lost or doubled. (`restart`)
- [ ] Somebody else works the lever, and the one who looks on sees the same lever, rope and weight. (play `watch`)
