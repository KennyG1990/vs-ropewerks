# Cableway: goods over a valley

A loop of rope over two wheels, with buckets that go round all day. Ore from the mine to the smelter, grain from the mill to the harbour. It works on land with only the game, Atlas Core and this mod.

## The parts

| Part | What it does |
|---|---|
| **Cable wheel** | Lies flat and turns the rope round, 1.6 blocks across. An axle from above or below drives it. Without one it turns along. One line has two |
| **Saddle** | Two rollers on a beam, one for the way there and one for the way back. It goes on top of whatever pylon somebody builds |
| **Rope** | Ordinary coils of any kind. With a coil in the hand: click the first wheel, then each saddle, then the second wheel. It takes twice the way there |
| **Tension screw** | On top of a wheel, five notches. Either wheel's will do. It says how hard the rope is pulled |
| **Bucket** | Clamps onto the rope, anywhere within reach. It carries four stacks |
| **Chute** | Stands beside the rope with its back to a box. A bucket that comes past takes from the box behind it, or above it, what it has room for |
| **Tipping post** | Tips a bucket that comes past into the box below the rope, up to seven blocks down. When that is full, the bucket keeps its load and comes round again |

Nothing here is a machine with a button. How fast and how much follows from the shaft, the wheel, the spacing and the load.

## The sums

- **Sag.** Between two supports a rope that is pulled with T hangs by `f = (w + q) · L² / (8 · T)`: w is its own weight a block, q the weight of the buckets spread over the span, L the span. Twice the span hangs four times as deep. A heavy load on a slack rope hangs deeper than that, as a chain does, because the pull in the middle is less than at the ends: a full span of 60 blocks 12.3 blocks instead of 8.9. Pulled with less than three quarters of what it weighs, a span comes down to the ground.
- **Pull.** The screw keeps the pull the same, as the weight in a real station does. On a slope the weight of rope and buckets comes on top, so the highest place pulls hardest. More than the rope bears, and it parts there.
- **Speed.** `v = 2π · r · turns`. At 24 turns a minute that is 2 blocks a second.
- **Goods an hour.** `v / spacing · what a bucket holds`.
- **Power.** What goes up, less what comes down, plus a fiftieth of all weight for the rollers. A line that carries down more than up drives its shaft.
- **Grip.** The wheel turns the rope only by rubbing: the tight side can pull 2.2 times as hard as the slack one. More, and the wheel slips under the rope. The screw helps, up to what the rope bears.

## Real or not

| | |
|---|---|
| Sag, pull, speed, power, grip | Real, by the sums above. Worked out when something changes, not every tick |
| A bucket on its way | A place along the rope and a picture. No body, no collision between buckets |
| A bucket that hangs too deep | Real: where it touches the ground the line stands still and says where |
| Rope that swings in the wind, pylons that bend | Not there. It would cost, and nobody could do anything with it |

## Cost, and nobody at home

One number for a line moves: how far it has gone round. Everything else follows from it. Less than 0.05 ms a tick for ten lines with twenty buckets each. Whoever is more than 320 blocks from a line hears nothing of it, and a bucket that is filled or emptied is sent alone, not with the whole line.

A line runs on when nobody is near. What was in the box at the chute goes across, and what arrives waits at the tipping post until its box is there again. A box far from everybody gets nothing new, because whatever fills it stands still as well. A line at rest whose shaft is out of sight does not start, and says so.

**One book for each box, not for each post.** What was in a box when its land was put away, what was taken since and what arrived is written down once for the box, however many chutes and lines share it, and it stays written down when the line is gone. The box gets it before anybody can open it. With a book for each chute, two chutes hand out the same goods twice.

**Land.** A post works with a box on somebody's land only when it stands on land of the same owner. Otherwise it says so.

**Whose line it is.** A line belongs to whoever may use both of its wheels: what goes round comes from one end and belongs at the other. Only they take it down by hand, turn its screw, and over free land reach into its buckets or build a post beside it. On claimed land its owner decides who does that. The lever works for whoever may use the wheel it is on. With both wheels on free land a line is open to everybody, like a chest there.

**Locks.** A locked box works only with a post that the same player or the same group has reinforced. Otherwise a chute would open every lock. A chest that holds a share for every player lets nothing out and takes nothing in.

**What falls.** A bucket falls where it hangs. The rope falls at the wheel on claimed land if there is one, because on free land anybody can break a wheel, and where the line broke otherwise. The game does not save what falls onto land that is put away. That is written into the same book, and lies there when somebody comes.

**A server that is killed** goes back to its last save. Land that was put away since then was saved by itself, so what moved between the two can be missing or be there twice. A server that is stopped in the usual way loses nothing.

## Order

1. Wheels, saddles, rope, sag and screw: it hangs, and the text says how deep and how hard it is pulled.
2. The shaft: it turns, needs what the sum says, and slips.
3. Buckets, chute and tipping post.
4. Nobody near, saving, a rope that parts, taking it down again: every block of rope and every item comes back.
5. The page in the handbook and the look of it.

## Checks

A ticked box was measured on a real server, with the number behind it.

- [x] Sag of 20, 40 and 60 blocks within 1 % of a real chain, empty and loaded: 0.93 for 0.93, 4.01 for 4.00, 12.32 for 12.27. (`ropeway`)
- [x] Goods a minute from turns, wheel and spacing: 58,368 pieces, the sum says 58,267.
- [x] What the shaft has to give is what the sum by hand says: 5,326 N uphill, 390 level, and 4,541 the other way downhill. There the line keeps itself going.
- [x] Too heavy uphill it slips at the wheel. A bucket that would touch the ground stops the line, and it says where. Far too heavy, the rope parts and lies there, all of it.
- [x] With nobody near it goes on delivering, also to a box where no bucket ever was.
- [x] Nothing is lost or doubled: over a restart in the usual way, a line taken down, a full bag, a wheel that somebody breaks, two chutes at one box. (`cable`, `boxes`, `restart`)
- [ ] A full box takes what fits and not one piece more. (`boxes`)
- [ ] What boxes are due and owe goes through a save. (`boxes`)
- [ ] A stranger gets no line from the wheel that stands on free land, no goods out of its buckets or with a post of their own, and none out of a locked box. (`cable`, `boxes`)
- [ ] When somebody breaks the wheel on free land, the rope lies at the other one. What falls where nobody is lies there later. (`cable`, `boxes`)
- [ ] A wall that was built while the lever held the line is seen before it starts. (`cable`)
- [x] Ten lines with twenty buckets each take 0.026 ms a tick.
- [ ] Played in the real game in survival: built, filled, driven by a windmill, with pictures.
