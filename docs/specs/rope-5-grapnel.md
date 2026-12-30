# Grapnel: a rope that catches where nobody can tie it

A hook with four flukes on the end of a rope. Thrown over a wall or onto a ship, it catches on an edge, and the rope holds there.

## In the hands

| | |
|---|---|
| **Throw** | A coil in one hand, the grapnel in the other. Hold the right button and let go. Up to 24 blocks of rope fly along, the other end stays in the hand |
| **Haul in** | Hold the button again. Loose rope comes in at two and a half blocks a second, against a pull as fast as two hands manage |
| **It bites** | Behind an edge, a fence, a rail or a branch. From then on it is a rope like any other: climb it, tie the lower end, haul in what hangs on it |
| **Shake it loose** | `Ctrl` and a right click, when nobody hangs on it |
| **All the way back** | Coil and grapnel are in the hands again |

With one end tied somewhere first, the ordinary throw takes the grapnel from the other hand along. The free end of a rope on a winch is let go and not thrown, so the grapnel stays in the hand there. An end carries a lifting hook or a grapnel, never both.

## When it holds

- **Something is in the way of the fluke.** Right behind an edge that it reaches over, half a block at most, with room for the rope above. Or below a branch or a beam that the rope runs over.
- On the flat it slides. At a bare face it finds nothing.
- What counts is the shape itself, wherever it stands in its block: a thin rail holds at every place along it, as a whole block does. A fence is as high as it looks, although nobody can jump over it.
- **The pull presses it in.** From straight above or from behind it comes out.
- **As much as the edge bears:** stone, brick and metal 10 kN, wood 8, ice 3, earth and leaves 2. Glass nothing. Somebody who climbs pulls with 1 to 2 kN.
- On somebody else's land it does not bite.

The same rule in the world and on a ship.

## Real or not

| | |
|---|---|
| Flight, and what the rope lies on | Real, the same as with any thrown rope |
| Whether it catches | Asked while it moves or something pulls, twenty times a second. Lying still it costs next to nothing |
| The bite | One number for the edge, one direction |
| A grapnel that hits somebody | Not there |

Under 1 microsecond a look, nothing for ropes without one.

## Checks

`python tools/test.py grapnel`: over a parapet and back, somebody climbs, a shake, a bare edge, a fence, pulled from four sides, a branch, somebody else's land, a ship's rail, a full bag, a cut, an ordinary throw with one end tied. Behind a block, a fence and a rail every place is worked out as well.

- [ ] Played in the real game in survival, with pictures.
