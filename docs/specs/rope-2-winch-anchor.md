---
id: ROPE-2
title: A winch and a real anchor: a drum that runs out and winds in, a chain, and a weight
---

Requested on 2026-12-25: "you can wrap or wind up a rope or a chain around like a spool and have that spool be able to like unspool. So if it's spooled up and I grab one end of the rope and I start running, it will unspool [...] this will give a natural mechanism to make an anchor. So the anchor is not something that is just one block, it's a combination of systems. You have a heavy block, you have a medium in between, either a rope or a chain, and a spool."

## Today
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
A block with a drum, for the deck or the ground. A coil of any kind goes onto it, up to 60 blocks, and one can see how full it is. Rope and drum turn together.

| Lever | What it does |
| --- | --- |
| **Brake on** | Nothing moves. The rope holds like a knot |
| **Free** | The drum turns as fast as it is pulled. Take the end and run, and it unwinds behind you. Let a weight go, and it falls and drags the chain with it |
| **Slow** | Pays out under the brake, at a walking pace, whatever hangs on it |
| **Wind in** | By hand with the crank, or by itself when an axle turns it |

- It rubs a little, so a light rope end does not empty it by itself. At the end of the rope it stops with a jerk, and too hard a jerk breaks the rope.
- **By hand:** slow and strong, about 1 t at a tenth of a block a second.
- **By power:** the game has no electricity, but it has axles. A steam engine, a windmill or a water wheel turns the drum, and a lever starts and stops it. That is the button. The heavier the load, the slower it winds, and too heavy a load stalls it.

## 2. The weight
- An **iron ring** set on a block says: this comes loose. What is built onto the ring's block goes with it, up to 8 blocks. Tie rope or chain to the ring.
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
- [ ] Running away with the end takes out exactly as much rope as the way is long, and the drum shows it.
- [ ] A block dropped from 30 blocks lands no more than a fifth later than in a free fall.
- [ ] Brake on in mid-fall: chain holds a block of stone that fell 5 blocks, a reed rope does not.
- [ ] The crank lifts 1 t and not 3. An engine lifts both, the heavy one more slowly.
- [ ] A ship on a block of stone stays put in a breeze. In a storm the block drags, and the check says from which wind on.
- [ ] After a restart with a weight half way down it hangs where it hung, and nothing is lost or doubled.
- [ ] Two players: one winds, the other one sees the same drum and the same weight.
