# The rigging manual

Eight pages in the game's handbook (`RealRopes/assets/realropes/lang/en.json`, `handbook-rigging-1` to `-8`), with drawings from `src/RiggingArt.cs`. Whoever learns it there must be able to do it outside. So it follows two rules:

1. **Nothing is in it that real riggers do not teach.** The sources are below.
2. **Loads in the game behave as it says.** Each rule has a check. Where the game differs, page 8 says so.

![All drawings](rigging-pictures.png)

It teaches a craft. What a player builds with it is up to them: the pages on ropes say what a rope can do, not what it is good for.

## Rules and checks

`rk` is a part of the test robot in vs-horizons-hulls (real blocks and coils on a real server), "bench" is `tests/ropes` in vs-atlas-core.

| Rule | Check | Measured | Calculated |
|---|---|---|---|
| The flatter the legs, the harder they pull | `rk` | 3.910, 4.339, 5.291, 7.381 t at 75, 60, 45, 31 degrees | 3.910, 4.339, 5.289, 7.376 |
| Of four legs count two | `rk` | chains, two of them 0.1 longer: 3.12, 0.01, 3.12, 0.01 t | the longer ones slack |
| Rope stretches and shares a little | `rk` | flax: 2.14, 0.94, 2.14, 0.94 t | |
| It hangs with its weight under the hook | `rk` | leans 9.6 degrees | 9.6 |
| Ropes measured to the point above the weight | `rk` | leans 0.0 degrees | level |
| The heavy end pulls harder | `rk` | 4.35 and 3.00 t | 4.34 and 2.99 |
| Tied low it turns over | `rk` | leans 179 degrees, tied high 2 | |
| Two baskets carry a long load | `rk` | 0.78 t in each part | 0.78 |
| One basket beside the weight tips it out | `rk` | see the test | |
| A slack rope gets a jerk | `rk` | 3.2 times the weight for one block, 4.2 for two | at most 5.2 and 6.9 |
| Light loads trail, heavy ones hang | `rk` | 24 degrees against 2 in the same wind | by drag and weight |
| A long rope swings slowly | bench | 4.5, 9.1, 13.6 s for 5, 20, 45 blocks | 4.5, 9.0, 13.5 |
| What blocks weigh | `rk` | from the game's own densities | |

Not checked in the game, because the game does not have it: choker hitches, knots that weaken a rope, sharp edges, wear, sun and heat, tight bends, grounding a helicopter. Hand signals are pictures only.

## Sources

- US Army, *Rigging Techniques, Procedures, and Applications*, FM 5-125 ([text](https://archive.org/details/RiggingTechniquesProceduresAndApplicationsFM51252001)): fibre rope a quarter of its strength and chain a sixth, knots and what they are for, splices, the leg formula with length and height, care of rope
- US Army, Marine Corps, Navy, Air Force and Coast Guard, *Multiservice Helicopter Sling Load*, [volume I](https://webharvest.gov/peth04/20041016015352/https:/www.doctrine.quantico.usmc.mil/signpubs/r4113e1.pdf) and [II](https://webharvest.gov/peth04/20041016015352/https:/www.doctrine.quantico.usmc.mil/signpubs/r4113e2.pdf): hand signals (STANAG 3117), who stands where, light loads and what steadies them, static electricity
- UK Civil Aviation Authority, [CAP 426](https://caa.co.uk/publication/download/12326): swinging, a tenth slower, empty nets, everything on the hook counts, tackle at least three times as strong as the load
- OSHA, [safe sling use](https://www.osha.gov/safe-sling-use/tables-figures), [rope slings](https://www.osha.gov/safe-sling-use/nat-synth-fiber) and [29 CFR 1910.184](https://www.osha.gov/laws-regs/regulations/standardnumber/1910/1910.184): a fifth of the strength for synthetic rope, chokers and baskets, nothing flatter than 30 degrees, when to throw a sling away, no knots, no jerks, nobody underneath
- New South Wales, dogging and rigging guide: [weight](https://www.nsw.gov.au/employment/dogging-and-rigging/guide/part-1-general-rigging-principles/weight-load), [balance](https://www.nsw.gov.au/employment/dogging-and-rigging/guide/part-1-general-rigging-principles/centre-gravity), [legs](https://www.nsw.gov.au/employment/dogging-and-rigging/guide/part-1-general-rigging-principles/sling-selection-and-working-load-limit/selecting-connection-method)
- Knots and strength: [Wikibooks](https://en.wikibooks.org/wiki/Knots/Properties_of_knots), [Sail Magazine](https://sailmagazine.com/diy/busted/)

"A fifth" is the stricter of the two numbers for fibre rope. For chain the Army asks for a sixth, so the manual is a little bolder there.

The Canadian forces teach this as helicopter underslung operations. No public manual of theirs was found. Review by someone trained in helicopter underslung operations is required.
