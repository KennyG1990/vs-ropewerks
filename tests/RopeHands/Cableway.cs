using System;
using System.Collections.Generic;
using System.Linq;
using RopeWerks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace RopeHands
{
    public sealed partial class Hands
    {
        // ------------------------------------------------------------ a cableway from box to box

        IEnumerable<double> Cable()
        {
            foreach (var w in Site(120, new Vec3d(-8.5, 0, 3))) yield return w; var ways = Yard.Sapi.ModLoader.GetModSystem<CableSystem>(); var view = capi.ModLoader.GetModSystem<CableView>(); BlockPos w1 = P(-10, 3, 0), s = P(3, 4, 0), w2 = P(16, 3, 0);
            foreach (var w in Server(() =>
            {
                foreach (var (x, up) in new[] { (-10, 3), (3, 4), (16, 3) }) for (int y = 0; y < up; y++) Set("log-placed-oak-ud", x, y, 0); Set("ropewerks:cablewheel", -10, 3, 0); Set("ropewerks:cablesaddle", 3, 4, 0); Set("ropewerks:cablewheel", 16, 3, 0);
                // The mill is there already: a rotor, gears and a standing axle under the first wheel.
                Set("creativerotor-north", -10, 1, -1); var by = Yard.Player; void Put(string code, BlockPos at, BlockFacing on) { string why = ""; var ba = Yard.Sapi.World.BlockAccessor; ba.SetBlock(0, at); var b = ba.GetBlock(new AssetLocation("game:" + code)); if (!b.TryPlaceBlock(Yard.Sapi.World, by, new ItemStack(b), new BlockSelection { Position = at, Face = on, HitPosition = new Vec3d(.5, .5, .5) }, ref why)) throw new Exception(code + " cannot stand there: " + why); }
                Put("angledgears-s", P(-10, 1, 0), BlockFacing.SOUTH); Put("woodenaxle-ud", P(-10, 2, 0), BlockFacing.UP); ((BlockCableWheel)Yard.Sapi.World.BlockAccessor.GetBlock(w1)).tryConnect(Yard.Sapi.World, by, w1, BlockFacing.DOWN); Strong(P(-10, 1, -1));
                Set("planks-oak-ud", -4, 0, 3); Set("planks-oak-ud", -4, 1, 3); Set("planks-oak-ud", -4, 2, 3); Set("chest-north", -4, 3, 3); var box = Is<BlockEntityGenericTypedContainer>(P(-4, 3, 3)); for (int i = 0; i < 6; i++) { box.Inventory[i].Itemstack = new ItemStack(Yard.Sapi.World.GetItem(new AssetLocation("game:nugget-nativecopper")), 128); box.Inventory[i].MarkDirty(); }
                Set("log-placed-oak-ud", 10, 0, 2); Set("log-placed-oak-ud", 10, 1, 2); Set("log-placed-oak-ud", 10, 2, 2); Set("chest-north", 10, 0, 1); Give("ropewerks:coil-iron 30", "ropewerks:coil-iron 35", "ropewerks:cablebucket 6", "ropewerks:cablepost-fill-north", "ropewerks:cablepost-tip-north", "game:flint 20");
            })) yield return w; yield return 1.5;
            Vec3d Rim(BlockPos p) => p.ToVec3d().Add(.5, .5, .85); foreach (var w in Take(0)) yield return w; foreach (var w in Walk(At(-8.6, 0, 2.6))) yield return w;
            foreach (var w in Use(() => Rim(w1), () => CableLaying.Of(Holds).Count == 1, "the first wheel")) yield return w; foreach (var w in Walk(At(-3.5, 0, 1.9))) yield return w; foreach (var w in Walk(At(3.5, 0, 3))) yield return w;
            foreach (var w in Use(() => s.ToVec3d().Add(.5, .55, .65), () => CableLaying.Of(Holds).Count == 2, "the saddle")) yield return w; foreach (var w in Walk(At(13.4, 0, 3))) yield return w; Look(Rim(w2)); yield return .4; string plan = view.Hint; foreach (var w in Shot("c1-laying", true)) yield return w;
            foreach (var w in Use(() => Rim(w2), () => ways.LineAt(w1) != null, "the other wheel")) yield return w; var l = ways.LineAt(w1); yield return .6; Check("three clicks hang the line, and beforehand it says how much rope it takes", l != null && plan.Contains("3") && view.LineAt(w1) != null, $"said \"{plan}\", {l?.Rope:0.0} blocks up, in the hand {Holds?.Collectible.Code}"); if (l == null) yield break;
            foreach (var w in Walk(At(3, 0, 9.5))) yield return w; Look(At(3, 3, 0)); foreach (var w in Shot("c2-the-line")) yield return w; Vec3d There(double u) => l.Place(u, out _);
            // A chute at the box, a post at the other.
            foreach (var w in Take(3)) yield return w; foreach (var w in Walk(At(-2.4, 0, 1.4))) yield return w; Key("sneak", true); yield return .3; foreach (var w in Use(() => At(-3.5, 3.4, 3), () => Yard.Sapi.World.BlockAccessor.GetBlock(P(-4, 3, 2)) is BlockCablePost, "the chute")) yield return w; Key("sneak", false); var chute = Yard.Sapi.World.BlockAccessor.GetBlock(P(-4, 3, 2)) as BlockCablePost; Check("the chute turns its back to the box it is put on", chute?.Behind == BlockFacing.SOUTH, $"{chute?.Code}");
            foreach (var w in Take(4)) yield return w; foreach (var w in Server(() => { Set("planks-oak-ud", 12, 13, 0, 1, 3, 4); Yard.Player.Entity.TeleportToDouble(x0 + 12.7, y0 + 2.1, z0 + 4); })) yield return w; yield return 1.5; foreach (var w in Use(() => At(10.6, 2.98, 2.5), () => Yard.Sapi.World.BlockAccessor.GetBlock(P(10, 3, 2)) is BlockCablePost, "the tipping post")) yield return w; var post = Yard.Sapi.World.BlockAccessor.GetBlock(P(10, 3, 2)) as BlockCablePost; Check("the post turns its arm to the rope", post?.Variant["side"] == "north", $"{post?.Code}"); foreach (var w in Server(() => { Set(null, 12, 13, 0, 1, 3, 4); Yard.Player.Entity.TeleportToDouble(x0 + 12.7, y0 + .1, z0 + 4); })) yield return w; yield return 1.5;
            foreach (var w in Take(2)) yield return w; foreach (var w in Walk(At(-3.5, 0, 1.9))) yield return w; foreach (double x in new[] { -7.5, -1.0, 5.5 }) { int had = l.Buckets.Count; foreach (var w in Walk(At(x, 0, 2.2))) yield return w; double u = l.Nearest(At(x, 3.4, 1.3), out _); foreach (var w in Use(() => There(u), () => l.Buckets.Count > had, "to hang a bucket")) yield return w; } Check("a click on the rope hangs a bucket there", l.Buckets.Count == 3, $"{l.Buckets.Count} buckets"); if (l.Buckets.Count == 0) yield break;
            foreach (var w in Take(5)) yield return w; var last = l.Buckets[^1]; foreach (var w in Use(() => There(l.Now(last)).Add(0, -.9, 0), () => last.Kg > 0, "to put flint in")) yield return w; Check("goods in the hand go into it", last.Kg > 0 && Holds == null, $"{last.Kg:0.0} kg, the game says {view.Hint}"); foreach (var w in Shot("c3-flint-in-it", true)) yield return w; foreach (var w in Take(7)) yield return w; foreach (var w in Use(() => There(l.Now(last)).Add(0, -.9, 0), () => last.Kg == 0, "to take it out")) yield return w; Check("and an empty hand takes them out again", last.Kg == 0, $"{last.Kg:0.0} kg");
            foreach (var w in Walk(At(-8.6, 0, 2.6))) yield return w; foreach (var w in Use(() => Rim(w1), () => l.Gear != 0, "the lever")) yield return w; yield return 6; var p = Yard.Sapi.World.BlockAccessor.GetBlockEntity(w1).GetBehavior<CablePower>(); Look(Rim(w1)); Check("the lever lets it run, and what one sees runs as fast as what the server has", l.Speed > .2 && Math.Abs(view.LineAt(w1).Gone - l.Gone) < .6, $"{l.Speed:0.00} blocks a second at {p.Turns:0.0} turns, seen {view.LineAt(w1).Gone:0.0}, is {l.Gone:0.0}, {l.Stuck}"); foreach (var w in Shot("c4-the-wheel-turns", true)) yield return w;
            var to = Is<BlockEntityGenericTypedContainer>(P(10, 0, 1)); int Across() => to.Inventory.Where(q => !q.Empty).Sum(q => q.StackSize); foreach (var w in Walk(At(4, 0, 9.5))) yield return w; Look(At(2, 2.8, 0)); foreach (var w in Shot("c5-full-ones-go")) yield return w; for (int i = 0; i < 60 && Across() == 0; i++) yield return 1; foreach (var w in Walk(At(12.5, 0, 6))) yield return w; Look(At(10, 2.4, 1)); foreach (var w in Shot("c6-at-the-post")) yield return w; Check("copper from one box arrives in the other", Across() > 0, $"{Across()} nuggets across, {l.Buckets.Count(q => q.Kg > 0)} buckets full");
            Look(Rim(w2)); foreach (var w in Walk(At(13.4, 0, 3))) yield return w; Key("sprint", true); yield return .3; foreach (var w in Use(() => Rim(w2), () => ways.LineAt(w1) == null, "to take it down")) yield return w; Key("sprint", false); yield return 1; double bag = Yard.Player.InventoryManager.GetHotbarInventory().Where(q => q.Itemstack?.Collectible is ItemCoil).Sum(q => ItemCoil.LengthOf(q.Itemstack)); Check("Ctrl and a click takes it down, and the rope is in the bag", ways.LineAt(w1) == null && Math.Abs(bag - 65) < .3, $"{bag:0.0} of 65 blocks");
        }
    }
}
