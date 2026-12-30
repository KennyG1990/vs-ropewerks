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
        static ItemCoil Coil(string of) => (ItemCoil)Yard.Sapi.World.GetItem(new AssetLocation("ropewerks:coil-" + of));

        // ------------------------------------------------------------ a weight hangs on a rope, and somebody cuts it

        IEnumerable<double> Knife()
        {
            foreach (var w in Site(-150, new Vec3d(.8, 0, .5))) yield return w; int slot = 0;
            // The weight comes onto the rope with a jerk of about twice what it weighs: a log for flax, a stone for the chain.
            foreach (var (of, z, needs, load) in new[] { ("flax", 0, .7, "log-placed-oak-ud"), ("iron", 5, 2.2, "rock-granite") })
            {
                Guid id = default; foreach (var w in Server(() =>
                {
                    // A gallows, and a weight with a ring on a plank below it. The rope is a little longer than the way.
                    Set("stonebricks-granite", 3, 3, 0, 6, z - 2, z - 2); Set("stonebricks-granite", 3, 3, 6, 6, z - 1, z); Set("planks-oak-ud", 3, 1, z); Set(load, 3, 2, z); Set("ropewerks:ring-up", 3, 3, z);
                    id = Known.AddRope(Coil(of).Spec, RopeEnd.ToWorld(At(3.5, 5.96, z + .5), P(3, 6, z)), RopeEnd.ToWorld(At(3.5, 3.58, z + .5), P(3, 3, z)), 2.45, 2.45).Id; if (of == "flax") { Give("knife-generic-iron", "chisel-iron"); Yard.Player.InventoryManager.OffhandHotbarSlot.Itemstack = new ItemStack(Yard.Sapi.World.GetItem(new AssetLocation("hammer-iron"))); Yard.Player.InventoryManager.OffhandHotbarSlot.MarkDirty(); }
                })) yield return w; yield return 1.5;
                foreach (var w in Server(() => Yard.Sapi.World.BlockAccessor.BreakBlock(P(3, 1, z), null))) yield return w; yield return 2.5; IRope R() => Known.GetRope(id); ISubGridBody Stone() => R()?.B.Tie == RopeTie.Body ? Known.GetBody(R().B.BodyId) : null; var hung = Stone(); double high = (hung?.LocalToWorld(new Vec3d()).Y ?? 0) - y0;
                Check($"{of}: the weight hangs on it", hung != null && high > 1.4, $"{hung?.Mass:0} kg, {high:0.0} up, pulls {R()?.Tension:0} N"); if (hung == null) yield break;
                foreach (var w in Walk(At(.8, 0, z + .5), .2)) yield return w; foreach (var w in Take(slot++)) yield return w; int before = Known.Ropes.Count; double long0 = R().Full; Look(At(3.5, 4.7, z + .5)); yield return .4; foreach (var w in Shot($"k-{of}-1-hangs", true)) yield return w;
                // A short press must not cut it. Then the button stays down.
                Look(At(3.5, 4.7, z + .5)); yield return .2; Press(true); yield return .3; Press(false); yield return .8; bool whole = Known.Ropes.Count == before; double took = 0; Look(At(3.5, 4.7, z + .5)); yield return .2; Press(true); for (; took < 8 && Known.Ropes.Count == before; took += .05) { Look(At(3.5, 4.7, z + .5)); yield return .05; if (Math.Abs(took - needs * .5) < .03) foreach (var w in Shot($"k-{of}-2-cutting", true)) { took += w; yield return w; } } Press(false);
                var up = Known.Ropes.FirstOrDefault(q => q.A.Tie == RopeTie.World && q.B.Tie == RopeTie.Loose || q.B.Tie == RopeTie.World && q.A.Tie == RopeTie.Loose); double sum = Known.Ropes.Where(q => q.PointAt(0).DistanceTo(At(3.5, 3, z + .5)) < 6).Sum(q => q.Full);
                Check($"{of}: a short press does nothing, and with the button held down it parts where one looks", whole && Known.Ropes.Count == before + 1 && up != null, $"after a short press whole {whole}, then {took:0.0} s, {Known.Ropes.Count - before} rope more, the upper end is {up?.Length:0.00} long, {sum:0.00} in all of {long0:0.00}, looking at {Aim()}");
                yield return 3.5; foreach (var w in Shot($"k-{of}-3-down", true)) yield return w; var ba = Yard.Sapi.World.BlockAccessor; var lies = Enumerable.Range(1, 5).SelectMany(x => Enumerable.Range(z - 2, 5).SelectMany(q => Enumerable.Range(0, 3).Select(y => (x, y, q)))).Where(c => ba.GetBlock(P(c.x, c.y, c.q)).Code.Path == load).ToList();
                Check($"{of}: the weight falls, and is a block on the ground again", lies.Count == 1 && lies[0].y == 0, $"{(lies.Count == 0 ? "nothing" : $"at {lies[0].x} {lies[0].y} {lies[0].q}")}, {Known.GetAllBodies().Count} bodies");
            }
        }

        // ------------------------------------------------------------ down a rope on the trolley

        IEnumerable<double> Zip()
        {
            const string Wall = "stonebricks-granite"; foreach (var w in Site(-210, new Vec3d(-10.5, 8, 1.9))) yield return w; Guid id = default;
            foreach (var w in Server(() =>
            {
                Set(Wall, -12, -9, 0, 7, -3, 3); Set("log-placed-oak-ud", -9, -9, 8, 9, 0, 0); Set(Wall, 14, 17, 0, 2, -3, 3); Set("log-placed-oak-ud", 14, 14, 3, 4, 0, 0); var a = At(-8.5, 10.04, .5); var b = At(14.5, 5.04, .5); double way = a.DistanceTo(b) * 1.004;
                id = Known.AddRope(Coil("flax").Spec, RopeEnd.ToWorld(a, P(-9, 9, 0)), RopeEnd.ToWorld(b, P(14, 4, 0)), way, way).Id; Give("ropewerks:trolley-iron", "ropewerks:trolley-steel"); Yard.Player.Entity.TeleportToDouble(x0 - 10.5, y0 + 8.1, z0 + 1.9);
            })) yield return w; yield return 2; IRope R() => Seen.GetRope(id);
            foreach (var (of, slot, limit) in new[] { ("iron", 0, 14.0), ("steel", 1, 18.0) })
            {
                foreach (var w in Server(() => Yard.Player.Entity.TeleportToDouble(x0 - 10.5, y0 + 8.1, z0 + 1.9))) yield return w; yield return 1.5; foreach (var w in Walk(At(-9.7, 8, 1.9), .2)) yield return w; foreach (var w in Take(slot)) yield return w; Vec3d Hook() => R().PointAt(2); Look(Hook()); yield return .4; foreach (var w in Shot($"z-{of}-1-ready", true)) yield return w;
                foreach (var w in Use(Hook, () => Seen.Climbing != null, "to clip on")) yield return w; bool on = Seen.Climbing != null; double fast = 0, t = 0, stood = -1; bool shot = false, server = false; var was = Me.Pos.XYZ; Look(At(14.5, 4.6, .5));
                for (; t < 14 && Seen.Climbing != null; t += .1)
                {
                    // With the steel one the brake is tried on the way: it has to stop there, and run on when let go.
                    if (of == "steel" && stood < 0 && Me.Pos.X - x0 > 0) { Key("sneak", true); yield return 1.8; var p = Me.Pos.XYZ; yield return .7; stood = p.DistanceTo(Me.Pos.XYZ); foreach (var w in Shot("z-steel-2-braked", true)) yield return w; Key("sneak", false); was = Me.Pos.XYZ; continue; }
                    Look(At(14.5, 4.6, .5)); yield return .1; var now = Me.Pos.XYZ; fast = Math.Max(fast, now.DistanceTo(was) / .1); was = now; server |= Known.IsOnRope(Yard.Player.Entity.EntityId); if (!shot && of == "iron" && Me.Pos.X - x0 > 1) { shot = true; foreach (var w in Shot("z-iron-2-riding", true)) yield return w; was = Me.Pos.XYZ; }
                }
                yield return 1; var end = Me.Pos.XYZ; Check($"{of}: a click clips the trolley on, gravity takes one across, and one stands on the other side", on && server && Seen.Climbing == null && end.X - x0 > 12.8 && Math.Abs(end.Y - y0 - 3) < .3 && fast > 3 && fast < limit * 1.4, $"on {on}, the server knows {server}, {t:0.0} s, {fast:0.0} blocks a second at most, stands {end.X - x0:0.0} over and {end.Y - y0:0.0} up, health {Yard.Player.Entity.WatchedAttributes.GetTreeAttribute("health")?.GetFloat("currenthealth"):0.0}");
                if (of == "steel") Check("steel: the brake stops it on the way, and let go it runs on", stood >= 0 && stood < .3 && end.X - x0 > 12.8, $"moved {stood:0.00} while braked"); foreach (var w in Shot($"z-{of}-3-across", true)) yield return w;
            }
        }
    }
}
