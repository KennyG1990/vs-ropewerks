"""Draws the rope textures and writes the recipes and the shape of the rolled-up ladder. Run it after changing a colour or a material."""
import copy, json, math, os, random
from pathlib import Path
from PIL import Image
A = Path(__file__).resolve().parents[1] / "RopeWerks/assets/ropewerks"; GAME = Path(os.environ["APPDATA"]) / "Vintagestory/assets/survival"
FIBRE = dict(reed=((150, 128, 74), (96, 78, 42)), leather=((122, 78, 46), (72, 44, 26)), flax=((205, 190, 150), (142, 126, 92)))
METAL = dict(iron=((128, 126, 124), (62, 60, 60)), steel=((150, 158, 168), (74, 80, 90)))
def mix(a, b, t): return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))
def twisted(light, dark, seed):
    """Three strands wound round each other. It repeats in both directions."""
    r = random.Random(seed); im = Image.new("RGBA", (32, 32)); speck = [[r.uniform(-.13, .13) for _ in range(32)] for _ in range(32)]
    for y in range(32):
        for x in range(32):
            s = ((x + y) / 32 * 4) % 1; edge = abs(s - .5) * 2                     # 0 in the middle of a strand, 1 in the groove
            fibre = .1 * math.sin((x * 3 - y) / 32 * 2 * math.pi * 3)
            im.putpixel((x, y), mix(light, dark, min(1, max(0, edge ** 2 * .9 + fibre + speck[y][x]))) + (255,))
    return im
def links(light, dark):
    """Two links to a block's worth of texture, seen flat, with holes. The game draws this twice, crossed."""
    im = Image.new("RGBA", (32, 32), (0, 0, 0, 0))
    for y in range(32):
        for x in range(32):
            v = (y % 16 - 7.5) / 8; u = (x - 15.5) / 16; out = (abs(u) / .92) ** 2.6 + (abs(v) / 1.02) ** 2.6; hole = (abs(u) / .42) ** 2.6 + (abs(v) / .62) ** 2.6
            if out <= 1 < hole: im.putpixel((x, y), mix(light, dark, min(1, max(0, .5 + u * .55 + v * .3))) + (255,))
    return im
for i, (k, (l, d)) in enumerate(FIBRE.items()): twisted(l, d, i).save(A / f"textures/rope/{k}.png")
for k, (l, d) in METAL.items(): links(l, d).save(A / f"textures/rope/{k}.png")
# The coil in the hand is the game's own rope in another colour.
coil = Image.open(GAME / "textures/item/resource/rope.png").convert("RGBA"); lum = [sum(p[:3]) / 3 for p in coil.getdata()]; lo, hi = min(lum), max(lum)
for k, (l, d) in {**FIBRE, **METAL}.items():
    if k == "reed": continue
    im = Image.new("RGBA", coil.size); im.putdata([mix(d, l, (s - lo) / (hi - lo)) + (p[3],) for s, p in zip(lum, coil.getdata())]); im.save(A / f"textures/item/coil-{k}.png")
shape = json.loads((GAME / "shapes/item/resource/rope.json").read_text("utf-8-sig")); shape["textures"] = {"rope": "game:item/resource/rope", "wood": "game:block/wood/debarked/oak"}
def rung(n, x, y, z, turn): return {"name": f"rung{n}", "from": [x - 4.5, y, z - .35], "to": [x + 4.5, y + .7, z + .35], "rotationOrigin": [x, y, z], "rotationY": turn, "faces": {f: {"texture": "#wood", "uv": [0, 0, 9 if f not in ("east", "west") else .7, .7]} for f in ("north", "east", "south", "west", "up", "down")}}
shape["elements"] += [rung(i, 8 + (i % 3 - 1) * 1.1, 1.2 + i * .55, 8 + (i % 2 - .5) * 1.4, i * 34) for i in range(6)]
(A / "shapes/item/ladder.json").write_text(json.dumps(shape, separators=(",", ":")), "utf-8")
# The winch: a frame that stands still, and a drum with a crank that turns about its axle, nine sixteenths up. It looks north, the drum lies across.
def box(name, a, b, tex, turn=None):
    size = [b[i] - a[i] for i in range(3)]; uv = dict(north=(0, 1), south=(0, 1), east=(2, 1), west=(2, 1), up=(0, 2), down=(0, 2))
    e = {"name": name, "from": a, "to": b, "faces": {f: {"texture": "#" + tex, "uv": [0, 0, min(16, round(size[u], 2)), min(16, round(size[v], 2))]} for f, (u, v) in uv.items()}}
    if turn: e.update(rotationOrigin=turn[0], **{"rotation" + turn[1]: turn[2]})
    return e
frame = [box("sill1", [1, 0, 3.4], [15, 1.4, 5], "wood"), box("sill2", [1, 0, 11], [15, 1.4, 12.6], "wood")]
for side, x in (("w", 1.2), ("e", 13)):
    frame += [box("foot" + side, [x, 0, 2.6], [x + 1.8, 1.5, 13.4], "plank"), box("post" + side, [x + .2, 1.5, 6.6], [x + 1.6, 11, 9.4], "plank"), box("cap" + side, [x, 10.4, 6.2], [x + 1.8, 11.8, 9.8], "iron")]
    frame += [box("strut1" + side, [x + .3, 1, 3], [x + 1.4, 9.4, 4.3], "wood", ([x + .8, 1, 3.6], "X", 24)), box("strut2" + side, [x + .3, 1, 11.7], [x + 1.4, 9.4, 13], "wood", ([x + .8, 1, 12.4], "X", -24))]
drum = [box("axle", [.4, 8.3, 7.3], [15.8, 9.7, 8.7], "iron"), box("core", [3.4, 7, 6], [12.6, 11, 10], "wood"), box("core2", [3.4, 6.2, 6.8], [12.6, 11.8, 9.2], "wood"), box("core3", [3.4, 7.8, 5.2], [12.6, 10.2, 10.8], "wood")]
for n, x in enumerate((3, 12.4)):
    for k, half in enumerate((5.6, 5.6, 5.6, 5.6)): drum.append(box(f"rim{n}{k}", [x, 9 - half, 8 - 2.32], [x + .6, 9 + half, 8 + 2.32], "plank", ([x, 9, 8], "X", 45 * k)))
crank = [box("arm", [15.3, 8.5, 7.5], [16.1, 14, 8.5], "iron"), box("handle", [15.6, 12.8, 7.4], [18.6, 14, 8.6], "wood")]
# The lever on the crank's post stands where the rope goes. The brake screw on the other post has a knob on one end of its bar, so that one sees how far it is turned.
lever = [box("lever", [13.6, 11.2, 7.7], [14.2, 14.4, 8.3], "iron"), box("grip", [13.4, 14, 7.4], [14.4, 16.2, 8.6], "wood")]
screw = [box("spindle", [1.8, 11.4, 7.7], [2.4, 14.4, 8.3], "iron"), box("bar", [.2, 13.6, 7.5], [4, 14.5, 8.5], "wood"), box("knob", [.3, 14.5, 7.6], [1.1, 15.7, 8.4], "iron")]
paint = {"wood": "game:block/wood/debarked/oak", "plank": "game:block/wood/planks/oak1", "iron": "game:block/metal/sheet/iron1"}; (A / "shapes/block").mkdir(parents=True, exist_ok=True)
for n, e in (("winch", frame), ("winch-drum", drum), ("winch-crank", crank), ("winch-lever", lever), ("winch-screw", screw), ("winch-whole", frame + drum + crank + lever + screw), ("winch-stub", [box("stub", [0, 6.6, 6.6], [1.3, 9.4, 9.4], "wood"), box("stub2", [0, 6.6, 6.6], [1.3, 9.4, 9.4], "wood", ([0, 8, 8], "X", 45))])): (A / f"shapes/block/{n}.json").write_text(json.dumps({"textureWidth": 16, "textureHeight": 16, "textures": paint, "elements": e}, separators=(",", ":")), "utf-8")
# The hinge beam: eight-sided and as thick as a block, so that it still fills its place when it turns. It looks north, where the deck is nailed under its two straps.
def barrel(name, x0, x1, r, tex): return [box(f"{name}{k}", [x0, 8 - r, 8 - r * .4142], [x1, 8 + r, 8 + r * .4142], tex, ([8, 8, 8], "X", 45 * k)) for k in range(4)]
beam = barrel("beam", 0, 16, 8, "wood") + barrel("band1", 1.4, 3.2, 8.12, "iron") + barrel("band2", 12.8, 14.6, 8.12, "iron") + [box(f"strap{i}", [x, 16, -7], [x + 1.4, 16.3, 8], "iron") for i, x in enumerate((1.6, 13))]
(A / "shapes/block/hinge.json").write_text(json.dumps({"textureWidth": 16, "textureHeight": 16, "textures": {k: paint[k] for k in ("wood", "iron")}, "elements": beam}, separators=(",", ":")), "utf-8")
# The cableway. A wheel that lies flat: the disc turns with the rope and is drawn by itself, the block shows its hub. The rope runs 12.8 sixteenths from the middle.
def flat(name, r, y0, y1, tex, n=8): w = r * math.tan(math.pi / (2 * n)); return [box(f"{name}{k}", [8 - r, round(y0 - .02 * k, 2), 8 - w], [8 + r, round(y1 + .02 * k, 2), 8 + w], tex, ([8, 8, 8], "Y", 180 / n * k)) for k in range(n)]          # each a hair higher, or they flicker

disc = flat("groove", 12.4, 7.2, 8.8, "wood") + flat("rimlow", 13.6, 6.5, 7.2, "plank") + flat("rimhigh", 13.6, 8.8, 9.5, "plank") + [box("strap1", [-5, 9.5, 7.2], [21, 9.9, 8.8], "iron"), box("strap2", [7.2, 9.5, -5], [8.8, 9.9, 21], "iron")]
hub = [box("hub", [6, 4.6, 6], [10, 11.4, 10], "iron"), box("hub2", [6, 4.6, 6], [10, 11.4, 10], "iron", ([8, 8, 8], "Y", 45)), box("screwbar", [5, 14.2, 7.4], [11, 15.2, 8.6], "wood"), box("spindle", [7.4, 11.4, 7.4], [8.6, 16, 8.6], "iron")]
stub = [box("stub", [6.6, 0, 6.6], [9.4, 16, 9.4], "wood"), box("stub2", [6.6, 0, 6.6], [9.4, 16, 9.4], "wood", ([8, 8, 8], "Y", 45))]
# The saddle's beam lies across the rope, and the rope lies in the two rollers.
def roller(name, x): return [box(f"{name}{k}", [x - 1.4, 10.1 - 1.6, 8 - .67], [x + 1.4, 10.1 + 1.6, 8 + .67], "wood", ([x, 10.1, 8], "X", 45 * k)) for k in range(4)] + [box(name + "cheek1", [x - 2.2, 7, 6.2], [x - 1.5, 13.4, 9.8], "iron"), box(name + "cheek2", [x + 1.5, 7, 6.2], [x + 2.2, 13.4, 9.8], "iron")]
saddle = [box("foot", [5, 0, 5], [11, 1.6, 11], "plank"), box("post", [6.4, 1.6, 6.4], [9.6, 5.4, 9.6], "wood"), box("beam", [-7.4, 5.2, 6.4], [23.4, 7.4, 9.6], "plank"), box("brace1", [1.2, 2.2, 7], [7, 3.6, 9], "wood", ([7, 2.2, 8], "Z", -28)), box("brace2", [9, 2.2, 7], [14.8, 3.6, 9], "wood", ([9, 2.2, 8], "Z", 28))] + roller("left", 8 - 12.8) + roller("right", 8 + 12.8)
# The chute hangs on a box behind it, to the north, and lets go over the rope. The post holds an arm out that tips what comes past.
chute = [box("back", [3, 9, 0], [13, 13, 1.4], "plank"), box("floor", [3.4, 7.6, 0], [12.6, 8.6, 17], "plank", ([8, 8, 0], "X", 14)), box("wall1", [3, 8, 0], [4, 12, 17], "wood", ([8, 8, 0], "X", 14)), box("wall2", [12, 8, 0], [13, 12, 17], "wood", ([8, 8, 0], "X", 14)), box("lip", [3.4, 3.2, 15.6], [12.6, 4, 17], "iron")]
tip = [box("post", [6.4, 0, 6.4], [9.6, 16, 9.6], "wood"), box("foot", [5, 0, 5], [11, 1.2, 11], "plank"), box("arm", [7, 12.4, -6], [9, 14, 8], "iron"), box("hook", [7, 12.4, -7.4], [9, 17, -6], "iron"), box("stay", [7.4, 8, 1], [8.6, 9.2, 8], "wood", ([8, 8, 8], "X", 35))]
# A bucket hangs 22.4 sixteenths below the rope, from a clamp with a wheel on either side of it.
tub = [box("floor", [3.4, 0, 3], [12.6, .8, 13], "plank"), box("side1", [2.6, 0, 2.6], [3.4, 8.6, 13.4], "plank"), box("side2", [12.6, 0, 2.6], [13.4, 8.6, 13.4], "plank"), box("end1", [3.4, 0, 2.6], [12.6, 8.6, 3.4], "plank"), box("end2", [3.4, 0, 12.6], [12.6, 8.6, 13.4], "plank"), box("hoop1", [2.4, 2, 2.4], [13.6, 2.8, 13.6], "iron"), box("hoop2", [2.4, 6.6, 2.4], [13.6, 7.4, 13.6], "iron")]
hanger = [box("bail1", [2, 6.6, 7.4], [2.6, 16, 8.6], "iron"), box("bail2", [13.4, 6.6, 7.4], [14, 16, 8.6], "iron"), box("bar", [2, 15.4, 7.2], [14, 16.4, 8.8], "iron"), box("neck", [7.4, 16.4, 7.4], [8.6, 21.4, 8.6], "iron"), box("clamp", [7, 21.2, 6], [9, 23.6, 10], "iron")]
heap = [box("goods", [3.4, 6, 3.4], [12.6, 8.4, 12.6], "goods"), box("goods2", [5, 8.2, 5], [11, 9.8, 11], "goods", ([8, 8, 8], "Y", 20))]
def shape(path, e): (A / f"shapes/{path}.json").write_text(json.dumps({"textureWidth": 16, "textureHeight": 16, "textures": {**paint, **({"goods": "game:block/soil/muddygravel"} if "bucket" in path else {})}, "elements": e}, separators=(",", ":")), "utf-8")
for n, e in (("cablewheel", hub), ("cablewheel-disc", disc), ("cablewheel-whole", hub + disc), ("cablewheel-stub", stub), ("cablesaddle", saddle), ("cablepost-fill", chute), ("cablepost-tip", tip)): shape("block/" + n, e)
shape("item/cablebucket", tub + hanger); shape("item/cablebucket-load", heap)
def item(code, **k): return dict(type="item", code=code, **k)
def tool(what, wear): return dict(type="item", tags=["tool-" + what], isTool=True, toolDurabilityCost=wear)
def rec(pat, o, n=1, name=None, **ing): rows = pat.split(","); return dict(**(dict(name=name) if name else {}), ingredientPattern=pat, width=len(rows[0]), height=len(rows), ingredients=ing, output=item(o, quantity=n))
def longer(code, cut): return [rec("AB", code, name="join", A=item(code), B=item(code)), rec("K,A", code, 2, "halve", K=tool(cut, 1), A=item(code))]
# A new coil says nothing about its length and so has the usual 10 blocks. With a length on it here, the handbook would not show the recipe.
coils = [rec("RRR", "coil-reed", R=item("game:rope")), rec("TTT", "coil-flax", T=item("game:flaxtwine", quantity=3)), rec("KLL", "coil-leather", K=tool("knife", 2), L=item("game:leather-normal-*"))]
coils += [rec("CHC", f"coil-{m}", C=item(f"game:metalchain-{m}", quantity=2), H=tool("hammer", 5)) for m in METAL]
# A short piece takes only what it is long. The name says how long it gets, in tenths of a block. The longest comes first: a recipe without a shape also fits a grid with more in it, and the game takes the first that fits.
def short(code, n, tenths, **stuff): return dict(name=f"short-{tenths}", shapeless=True, ingredientPattern="".join("ABCDEFGHI"[i] for i in range(n + len(stuff.get("tools", [])))), width=0, height=0, ingredients={**{"ABCDEFGHI"[i]: stuff["of"] for i in range(n)}, **{"ABCDEFGHI"[n + i]: t for i, t in enumerate(stuff.get("tools", []))}}, output=item(code, quantity=1))
def grid(r): k = len(r["ingredientPattern"]); r["width"], r["height"] = (k, 1) if k <= 3 else (3, 3); r["ingredientPattern"] = r["ingredientPattern"] if k <= 3 else ",".join(r["ingredientPattern"].ljust(9, "_")[i:i + 3] for i in (0, 3, 6)); return r
coils += [grid(short("coil-flax", n, 11 * n, of=item("game:flaxtwine"))) for n in range(8, 0, -1)]
coils += [grid(short("coil-reed", n, (33, 66)[n - 1], of=item("game:rope"))) for n in (2, 1)]
coils += [grid(short("coil-leather", 1, 50, of=item("game:leather-normal-*"), tools=[tool("knife", 1)]))]
coils += [grid(short(f"coil-{m}", n, 25 * n, of=item(f"game:metalchain-{m}"), tools=[tool("hammer", 2)])) for m in METAL for n in (3, 2, 1)]
# Side by side they become one thicker rope, one after the other a longer one.
coils += [rec(",".join("A" * n), f"coil-{m}", name=f"lay{n}", A=item(f"coil-{m}")) for m in FIBRE for n in (2, 3)]
for m in (*FIBRE, *METAL): coils += longer(f"coil-{m}", "knife" if m in FIBRE else "chisel")
ladders = [r for m in FIBRE for r in [rec("SAS,SSS,SAS", f"ladder-{m}", S=item("game:stick"), A=item(f"coil-{m}")), *longer(f"ladder-{m}", "knife")]]
winch = [rec("PNP,PAP,SHS", "winch-north", P=item("game:plank-*", quantity=2), N=item("game:metalnailsandstrips-*", quantity=2), A=dict(type="block", code="game:woodenaxle-ud"), S=item("game:stick", quantity=2), H=tool("hammer", 4))]; winch[0]["output"]["type"] = "block"
hinge = [rec("NHN,LLL", "hinge-north", 2, L=dict(type="block", code="game:log-placed-*-ud"), N=item("game:metalnailsandstrips-*", quantity=2), H=tool("hammer", 4))]; hinge[0]["output"]["type"] = "block"
plank, nails, hammer = item("game:plank-*"), item("game:metalnailsandstrips-*"), tool("hammer", 4)
cable = [rec("PPP,NAN,PHP", "cablewheel", P=item("game:plank-*", quantity=2), N=nails, A=dict(type="block", code="game:woodenaxle-ud"), H=hammer), rec("PPP,NHN,_L_", "cablesaddle", P=plank, N=nails, L=dict(type="block", code="game:log-placed-*-ud"), H=hammer),
    rec("P_P,PNP,_H_", "cablepost-fill-north", P=plank, N=nails, H=hammer), rec("RN,SH,S_", "cablepost-tip-north", R=item("game:rod-iron"), N=nails, S=item("game:stick"), H=hammer), rec("NHN,P_P,PPP", "cablebucket", P=plank, N=nails, H=hammer)]
for c in cable[:4]: c["output"]["type"] = "block"
for n, l in (("coils", coils), ("ladders", ladders), ("winch", winch), ("hinge", hinge), ("cableway", cable)): (A / f"recipes/grid/{n}.json").write_text(json.dumps(l, indent=1), "utf-8")
# With the mod switched off no recipe of it is left, also none that was written by hand.
rest = [dict(op="add", path=f"/{i}/enabled", value=False, file=f"ropewerks:recipes/grid/{f.name}", condition=dict(when="villagersOff-ropewerks", isValue="true")) for f in sorted((A / "recipes/grid").glob("*.json")) for i in range(len(json.loads(f.read_text("utf-8"))))]
(A / "patches").mkdir(exist_ok=True); (A / "patches/rest.json").write_text(json.dumps(rest, indent=1), "utf-8")
print("textures, shape and", len(coils) + len(ladders), "recipes,", len(rest), "rest patches")
