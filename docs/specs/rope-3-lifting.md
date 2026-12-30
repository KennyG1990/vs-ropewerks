---
id: ROPE-3
title: Lifting things with a ring, a hook and a basket, and several ropes on one load
---

Support lifting animals and player-built cargo baskets from airships. A load may be shared across several ropes within their combined strength limits.

## Before this
- A rope ties to any block and holds there. The block itself never comes along: to the world it is rock.
- **Several ropes on one load share it.** A hull of 11 t on 4, 8 and 16 ropes: each bears its part within one percent. They share evenly when they are equally tight. A slack one waits until the others stretch, so a badly tied second rope helps little. That comes from the physics by itself.

## 1. The ring makes a load of it
The iron ring from [the anchor](rope-2-winch-anchor.md): what is built onto the ring's block comes loose when it is pulled up, up to 64 blocks for a load. So a basket is whatever somebody builds: a floor of planks, a fence round it, a ring on each corner, four ropes to one hook.

- It carries what is in it: chests, people, animals.
- Set down on level ground it becomes blocks again, by itself, when the ropes are slack.

## 2. The hook
The end of a rope with a hook on it. Hold it against a ring and it is on, click and it is off. No knots, one hand, and it works from a rope ladder or from below a ship. A hook takes up to four ropes, so a basket hangs level.

## 3. Animals
- **In a basket:** they walk in, or are led in on the game's own leash. Works with 1.
- **A sling** round one animal, later: a rope end that ties to an animal, which then hangs from it and does not like it.

## What the ship knows
What hangs below counts as weight. The balance board (KennyG1990/vs-horizons-hulls#27) shows it.

## Real or not
Real: the ropes, the load while it hangs or moves. Not real: the hook closing, knots, a load that stands on the ground.

## The guide
[The rigging manual](../rigging-manual.md) teaches it in the handbook.

## Checks
A ticked box was measured on a real server, with the number behind it. An open one says what is missing.

- [x] A crate with its weight on one side hangs 14 degrees crooked on four equal ropes, and level within 0.1 when the ropes are shortened by what the guide says.
- [x] A light, large crate of 163 kg begins to swing at 10 blocks a second (48 degrees). At 9 it hangs still again (0.6).
- [ ] How fast a ship rises when 5 t come off, with and without letting air out first. The load comes off and the balance board counts it, but in the last run the ship did not climb. Open: whether that is the ropes or the ship.
- [x] A basket with a chest and a live sheep on four ropes goes up, 202 blocks away and down again. Everything is still in it, and the sheep is well.
- [x] One rope of 4 t under 6 t parts, two hold. Of two unequal ones the short one parts first.
- [x] Ropes cut one after another: the basket tips to the side where the rope is missing, 27, 82 and 94 degrees.
- [ ] Hooked up, lifted, set down and let go by hand in the real game, with pictures. (play `lift`)
