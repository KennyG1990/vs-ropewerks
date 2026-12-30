using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using RopeWerks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RopeHands
{
    public sealed partial class Hands
    {
        // ------------------------------------------------------------ over a wall that has no door

        IEnumerable<double> Grapnel()
        {
            foreach (var w in Site(120, new Vec3d(0, 0, 0))) yield return w; const string Wall = "stonebricks-granite";
            foreach (var w in Server(() => { Set(Wall, 6, 13, 0, 5, -4, 4); Set(Wall, 6, 6, 6, 6, -4, 4); Give("ropewerks:coil-flax 30", "ropewerks:grapnel"); var bag = Yard.Player.InventoryManager; var hot = bag.GetHotbarInventory(); var it = hot.First(q => q.Itemstack?.Collectible is ItemGrapnel); bag.OffhandHotbarSlot.Itemstack = it.Itemstack; it.Itemstack = null; it.MarkDirty(); bag.OffhandHotbarSlot.MarkDirty(); })) yield return w; yield return 1.5;
            foreach (var w in Take(0)) yield return w; foreach (var w in Walk(At(.5, 0, .5))) yield return w; Look(At(4.6, 9.5, .5)); yield return .5; foreach (var w in Shot("g1-aim", true)) yield return w;
            IRope R() => ItemCoil.RopeOf(Yard.Player.InventoryManager.ActiveHotbarSlot?.Itemstack) is { } id ? Known.GetRope(id) : null; Press(true); yield return 1.4; Press(false); yield return .4; foreach (var w in Shot("g2-in-flight", true)) yield return w; yield return 3.5; var r = R(); var p = r?.PointAt(0);
            Check("it flies over the wall and lies up there, and the other end is in the hand", r != null && r.B.Tie == RopeTie.Hand && p.X - x0 > 6.5 && p.Y - y0 > 5.8, $"{(p == null ? "no rope" : $"lies {p.X - x0:0.0} over and {p.Y - y0:0.0} up")}, {r?.A.Tie} {r?.B.Tie}"); if (r == null) yield break;
            Press(true); for (int i = 0; i < 200 && R()?.A.Tie == RopeTie.Loose; i++) yield return .1; yield return 1; Press(false); r = R(); Check("hauled back it bites behind the parapet", r?.A.Tie == RopeTie.World, $"{r?.A.Tie}, {r?.Tension:0} N"); foreach (var w in Shot("g3-it-holds", true)) yield return w; if (r?.A.Tie != RopeTie.World) yield break;
            // Let go of the end, take hold of the rope and climb.
            var id1 = r.Id; foreach (var w in Take(4)) yield return w; yield return 1; IRope Hung() => Known.GetRope(id1); double y1 = Me.Pos.Y; foreach (var w in Walk(At(4.6, 0, .5))) yield return w; Vec3d Near() { var h = Hung(); double best = 9; var to = h.PointAt(0); for (double s = 0; s < h.Length; s += .2) { var q = h.PointAt(s); double d = Math.Abs(q.Y - (Me.Pos.Y + 1.7)) + q.DistanceTo(Me.Pos.XYZ) * .3; if (d < best) (best, to) = (d, q); } return to; }
            foreach (var w in Use(Near, () => Known.IsOnRope(Yard.Player.Entity.EntityId), "to take hold")) yield return w; Key("walkforward", true); for (int i = 0; i < 300 && Me.Pos.Y - y0 < 6.6; i++) { yield return .1; if (i == 25) foreach (var w in Shot("g4-climbing")) yield return w; } yield return .6; Key("walkforward", false); yield return .8;
            Check("one climbs up on it and stands on the wall", Me.Pos.Y - y0 > 5.8 && Hung().A.Tie == RopeTie.World, $"{Me.Pos.Y - y0:0.0} up at {Me.Pos.X - x0:0.0}, {Hung().A.Tie}"); foreach (var w in Shot("g5-up-there", true)) yield return w;
            // From up there it comes out with the usual click on its end.
            var foot = Hung().PointAt(0); foreach (var w in Walk(new Vec3d(foot.X + 1.4, Me.Pos.Y, foot.Z + .3))) yield return w; Key("sprint", true); yield return .3; foreach (var w in Use(() => Hung()?.PointAt(.05) ?? foot, () => Hung() == null, "to take it off")) yield return w; Key("sprint", false); yield return .6; var all = Yard.Player.InventoryManager.GetHotbarInventory().Append(Yard.Player.InventoryManager.OffhandHotbarSlot).ToList();
            Check("rope and grapnel are in the bag again", Hung() == null && all.Any(q => q.Itemstack?.Collectible is ItemGrapnel) && all.Where(q => q.Itemstack?.Collectible is ItemCoil).Sum(q => ItemCoil.LengthOf(q.Itemstack)) > 29.9, $"{string.Join(", ", all.Where(q => !q.Empty).Select(q => q.Itemstack.Collectible.Code.Path))}");
        }
    }
}
