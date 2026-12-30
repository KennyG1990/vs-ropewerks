using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using HarmonyLib;
using RopeWerks;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RopeRobot
{
    public sealed partial class Robot
    {
        /// <summary>Somebody with a coil in one hand and a grapnel in the other, looking along +x and so many degrees up.</summary>
        Guest Thrower(string name, Vec3d at, double up, string of = "flax", double blocks = 30) { var who = new Guest(sapi, name, Coil(of).Roll(blocks)); who.Bar[1].Itemstack = new ItemStack(sapi.World.GetItem(new AssetLocation("ropewerks:grapnel"))); Stand(who, at); who.Body.Pos.Yaw = GameMath.PIHALF; who.Body.Pos.Pitch = (float)(Math.PI - up * GameMath.DEG2RAD); return who; }
        void Hand(string deed, Guest who, params object[] more) => AccessTools.Method(typeof(RopeSystem), deed).Invoke(ropes, new object[] { who.Player, who.Slot }.Concat(more).ToArray());
        /// <summary>Hauls for so many seconds, or until something happens.</summary>
        double Haul(Guest who, double seconds, System.Func<bool> until) { double t = 0; for (; t < seconds && !until(); t += .1) { Hand("HaulGrapnel", who); Run(.1); } return t; }
        int Grapnels(Guest who) => who.Bar.Where(s => s.Itemstack?.Collectible is ItemGrapnel).Sum(s => s.StackSize);

        IEnumerable<double> Grapnel()
        {
            yield return .05;
            // A wall six blocks high with a terrace behind it, and a parapet along its edge.
            void Wall(bool parapet) { Set("rock-granite", 6, 13, 0, 4, -4, 4); if (parapet) Set("rock-granite", 6, 6, 5, 5, -4, 4); }
            Wall(true); yield return .05; var who = Thrower("climber", Mid(P(0, 0, 0), y: 0), 62); Hand("ThrowGrapnel", who, 1.0); var r = InHand(who); double far = 0, high = 0; if (r == null) { Check("a grapnel is thrown", false, $"told {string.Join(" ", who.Told)}"); yield break; }
            Run(4, () => { var q = r.PointAt(0); far = Math.Max(far, q.X - who.Body.Pos.X); high = Math.Max(high, q.Y - who.Body.Pos.Y); }); var lies = r.PointAt(0); Check("thrown, it flies over the wall and lies on the terrace, and the other end stays in the hand", r.A.Tie == RopeTie.Loose && r.B.Tie == RopeTie.Hand && lies.X > P(7, 0, 0).X && lies.Y > P(0, 5, 0).Y - .1 && Grapnels(who) == 0, $"{far:0.0} far and {high:0.0} high at most, lies {lies.X - o.X:0.0} over and {lies.Y - o.Y:0.0} up, {r.A.Tie} {r.B.Tie}, {Grapnels(who)} grapnels left in the bag");
            double took = Haul(who, 25, () => r.A.Tie != RopeTie.Loose || InHand(who) == null); bool bit = r.A.Tie == RopeTie.World; var on = bit ? r.A.Cell : null; Haul(who, 6, () => false); Check("hauled back it bites behind the parapet, and stays there however hard two hands pull", bit && on.X == P(6, 0, 0).X && on.Y == P(0, 5, 0).Y && r.A.Tie == RopeTie.World && r.Tension > 200, $"after {took:0.0} s on {(on == null ? "nothing" : Code(on))} at {(on == null ? "-" : $"{on.X - o.X} {on.Y - o.Y}")}, {r.A.Tie}, {r.Tension:0} N");
            // Somebody of ninety kilograms climbs up.
            var system = sapi.ModLoader.Systems.First(m => m.GetType().Name == "AtlasPhysicsModSystem"); var yard = AccessTools.Field(system.GetType(), "ropes").GetValue(system); var other = new Guest(sapi, "second"); double along = r.Length - 3; Stand(other, r.PointAt(along).AddCopy(0, -1.1, 0)); void Grip(double at) => AccessTools.Method(yard.GetType(), "Grip").Invoke(yard, new object[] { other.Player.Entity.EntityId, new AtlasCore.Net.AtlasGripPacket { RopeId = r.Id.ToString("N"), Along = (float)at } }); Grip(along); Run(1); double hung = r.Tension, y0 = other.Body.Pos.Y; bool refused = false; for (double half = along / 2 + .8; along > 1.6; along -= .15) { Grip(along); Run(.1); if (Math.Abs(along - half) < .08) { Hand("ShakeGrapnel", who); refused = r.A.Tie == RopeTie.World && who.Told.LastOrDefault() is "ropewerks-in-use" or "ropewerks-under-load"; } } bool still = r.A.Tie == RopeTie.World; double climbed = other.Body.Pos.Y - y0; AccessTools.Method(yard.GetType(), "LetGo").Invoke(yard, new object[] { other.Player.Entity.EntityId });
            Check("somebody climbs up on it, and nobody shakes it loose meanwhile", still && climbed > 2 && refused && hung > 300, $"{hung:0} N with somebody on it, climbed {climbed:0.0}, holds {still}, still holds after a shake {refused}, told {who.Told.LastOrDefault()}");
            Stand(other, new Vec3d(o.X, o.Y - 50, o.Z)); Run(1); Hand("ShakeGrapnel", who); bool off = r.A.Tie == RopeTie.Loose; took = Haul(who, 25, () => InHand(who) == null); double back = ItemCoil.LengthOf(who.Slot.Itemstack); Check("with slack in it a shake lets it go, and hauled in all the way coil and grapnel are in the hands again", off && InHand(who) == null && Math.Abs(back - 30) < .01 && Grapnels(who) == 1 && ItemGrapnel.In(who.Player) && !atlas.Ropes.Any(), $"off {off}, after {took:0.0} s {back:0.0} blocks and {Grapnels(who)} grapnel, {atlas.Ropes.Count} ropes left"); Clear();

            // The same without a parapet: nothing there to bite on.
            foreach (int z in Enumerable.Range(-4, 9)) ba.SetBlock(0, P(6, 5, z)); who = Thrower("flat", Mid(P(0, 0, 0), y: 0), 62); Hand("ThrowGrapnel", who, 1.0); r = InHand(who); Run(4); bool up = r.PointAt(0).Y > P(0, 5, 0).Y - .1; bool bitten = false; took = Haul(who, 25, () => { bitten |= r.A.Tie != RopeTie.Loose; return InHand(who) == null; }); Check("over a bare edge and across the flat it comes back", up && !bitten && InHand(who) == null && Grapnels(who) == 1, $"was up there {up}, bitten {bitten}, {took:0.0} s"); Clear();

            // Pulled straight up from above, or from behind, it comes out. Pressed in it holds up to what the edge bears.
            Set("rock-granite", 6, 6, 5, 5, -4, 4); IRope Hooked(Vec3d hand, double length) { var x = atlas.AddRope(Coil("iron").Spec, RopeEnd.ToWorld(new Vec3d(P(7, 0, 0).X + .04, P(0, 6, 0).Y + .04, P(0, 0, 0).Z + .5), P(6, 5, 0)), RopeEnd.Loose(), length, length, new[] { new Vec3d(P(7, 0, 0).X + .04, P(0, 6, 0).Y + .04, P(0, 0, 0).Z + .5), hand }); x.Note = Fluke.A; return x; }
            (bool Holds, double At) Pull(Vec3d from, double most) { double seen = 0; var x = Hooked(from, from.DistanceTo(new Vec3d(P(7, 0, 0).X, P(0, 6, 0).Y, P(0, 0, 0).Z + .5)) + .1); var post = Set("rock-granite", (int)Math.Floor(from.X) - o.X, (int)Math.Floor(from.Y) - o.Y, (int)Math.Floor(from.Z) - o.Z); atlas.TieRope(x.Id, true, RopeEnd.ToWorld(from, post)); for (int i = 0; i < 200 && x.A.Tie == RopeTie.World && x.Tension < most; i++) { atlas.SetRopeLength(x.Id, x.Length - .004, x.Full); Run(.05); seen = Math.Max(seen, x.Tension); } bool holds = x.A.Tie == RopeTie.World; Clear(); ba.SetBlock(0, post); return (holds, seen); }
            var front = Pull(Mid(P(-2, 5, 0)), 7000); var hard = Pull(Mid(P(-2, 5, 0)), 14000); var above = Pull(Mid(P(7, 13, 0)), 3000); var behind = Pull(Mid(P(13, 7, 0)), 3000); Check("it holds when it is pressed into the edge, up to a ton, and comes out when it is pulled straight up or from behind", front.Holds && !hard.Holds && hard.At > 9000 && !above.Holds && !behind.Holds, $"from the front holds {front.At:0} N {front.Holds}, lets go at {hard.At:0} N, from above {above.Holds} at {above.At:0}, from behind {behind.Holds} at {behind.At:0}");

            // A branch: thrown over it, hauled back, it comes up from below.
            for (int x = 5; x <= 13; x++) for (int y = 0; y <= 6; y++) for (int z = -4; z <= 4; z++) ba.SetBlock(0, P(x, y, z)); Set("log-placed-oak-ns", 6, 6, 5, 5, -4, 4); who = Thrower("branch", Mid(P(0, 0, 0), y: 0), 58); Hand("ThrowGrapnel", who, 1.0); r = InHand(who); Run(4); var fell = r.PointAt(0); took = Haul(who, 25, () => r.A.Tie != RopeTie.Loose || InHand(who) == null); Haul(who, 1, () => false);
            Check("over a branch it catches as well", r.A.Tie == RopeTie.World && r.A.Cell.Y == P(0, 5, 0).Y, $"fell {fell.X - o.X:0.0} over and {fell.Y - o.Y:0.0} up, after {took:0.0} s {r.A.Tie} at {(r.A.Cell == null ? "-" : $"{r.A.Cell.X - o.X} {r.A.Cell.Y - o.Y}")}, {r.Tension:0} N"); Clear(); ItemCoilGone(who);

            // Somebody else's parapet.
            for (int z = -4; z <= 4; z++) ba.SetBlock(0, P(6, 5, z)); Wall(true); var land = new LandClaim { OwnedByPlayerUid = "somebody-else", LastKnownOwnerName = "somebody else" }; land.Areas.Add(new Cuboidi(P(5, 0, -6), P(16, 12, 6))); sapi.World.Claims.Add(land); who = Thrower("burglar", Mid(P(0, 0, 0), y: 0), 62); Hand("ThrowGrapnel", who, 1.0); r = InHand(who); Run(4); bitten = false; took = Haul(who, 25, () => { bitten |= r.A.Tie != RopeTie.Loose; return InHand(who) == null; }); sapi.World.Claims.Remove(land); Check("on somebody else's land it does not bite", !bitten, $"bitten {bitten}, {took:0.0} s"); Clear();
            Tidy(); yield return .2;

            // A ship with a rail that drifts past: caught, and hauled in.
            var ship = atlas.CreateBody("boat", Mid(P(8, 1, 0), 0, 0, 0)); for (int x = -2; x <= 2; x++) for (int z = -2; z <= 2; z++) { ship.SetBlock(x, 0, z, "game:planks-oak-ud"); if (Math.Abs(x) == 2 || Math.Abs(z) == 2) ship.SetBlock(x, 1, z, "game:planks-oak-ud"); } Run(2); var p0 = ship.Position.Clone(); who = Thrower("boarder", Mid(P(0, 0, 0), y: 0), 45); Hand("ThrowGrapnel", who, .75); r = InHand(who); Run(4); var inIt = r.PointAt(0); var early = r.A.Tie == RopeTie.Body ? r.A.Cell : null; bool OnRail() => r.A.Tie == RopeTie.Body && r.A.BodyId == ship.Id && r.A.Cell.X == -2; took = Haul(who, 25, () => OnRail() || InHand(who) == null); bool hooked = OnRail(); ship.LinearVelocity = new Vec3d(.6, 0, 0); ship.Wake(); Run(1); double ran = ship.Position.X - p0.X; Haul(who, 6, () => InHand(who) == null);
            Check("it catches the near rail of a ship and holds on while she moves", hooked && OnRail(), $"first at {(early == null ? "nothing" : $"{early.X} {early.Y}")}, lay {inIt.X - o.X:0.0} over and {inIt.Y - o.Y:0.0} up, after {took:0.0} s {r.A.Tie}, she drifted {ran:0.00}, hauled to {ship.Position.X - p0.X:0.00}, {ship.Mass:0} kg, {r.Tension:0} N"); Clear();

            // The end with the grapnel, tied by hand: that is a knot, and holds whichever way it is pulled. The grapnel is over.
            Tidy(); yield return .1; Set("rock-granite", 6, 13, 0, 4, -4, 4); var stake = Set("rock-granite", 7, 5, 0); who = Thrower("knotter", Mid(P(8, 5, 0), x: 1, y: 0), 10); Hand("ThrowGrapnel", who, .4); r = InHand(who); Run(3); foreach (var s in who.Bar) if (s != who.Slot) s.Itemstack = null; ropes.Tie(who.Player, who.Slot, Top(stake)); bool firstEnd = r.B.Tie == RopeTie.World; Stand(who, r.PointAt(0).AddCopy(0, 0, .8)); Do(who, r, RopeAct.TakeEnd); r = InHand(who); bool led = r != null && Fluke.Has(r, true);
            var beam = Set("log-placed-oak-ns", 9, 5, 2); Stand(who, Mid(beam, x: 1, y: 0)); Run(.3); if (r != null) ropes.Tie(who.Player, who.Slot, Top(beam)); int over = Grapnels(who); var tied = atlas.Ropes.FirstOrDefault(); bool plain = tied != null && !Fluke.On(tied) && tied.B.Tie == RopeTie.World; Check("the end with the grapnel, tied by hand, is a knot, and the grapnel is in the bag again", firstEnd && led && plain && over == 1, $"first end tied {firstEnd}, led {led}, a knot {plain}, {over} grapnels, told {who.Told.LastOrDefault()}"); Clear(); ItemCoilGone(who);

            // A lifting hook on the end in the hand comes back as well.
            Tidy(); yield return .1; who = Thrower("hooker", Mid(P(0, 0, 0), y: 0), 30); Hand("ThrowGrapnel", who, .5); r = InHand(who); Run(3); r.Note = HookOps.AddToken(r.Note, HookOps.HookBToken); took = Haul(who, 25, () => InHand(who) == null); int hooksBack = who.Bar.Where(s => HookOps.IsHookItem(s.Itemstack)).Sum(s => s.StackSize); Check("a lifting hook on the end in the hand comes back when all is hauled in", InHand(who) == null && hooksBack == 1 && Grapnels(who) == 1, $"after {took:0.0} s {hooksBack} hooks, {Grapnels(who)} grapnels"); Clear(); ItemCoilGone(who);

            // In creative mode none is used up. What counts is how it was thrown, and not who hauls it in.
            Tidy(); yield return .1; var counts = new List<int>(); foreach (var (threw, hauls) in new[] { (EnumGameMode.Survival, EnumGameMode.Creative), (EnumGameMode.Creative, EnumGameMode.Survival), (EnumGameMode.Creative, EnumGameMode.Creative) })
            {
                who = Thrower("moody", Mid(P(0, 0, 0), y: 0), 30); who.Mode = threw; Hand("ThrowGrapnel", who, .5); Run(3); if (threw == EnumGameMode.Survival) who.Bar[1].Itemstack = new ItemStack(sapi.World.GetItem(new AssetLocation("ropewerks:grapnel"))); who.Mode = hauls; Haul(who, 25, () => InHand(who) == null); counts.Add(InHand(who) == null ? Grapnels(who) : -1); Clear(); ItemCoilGone(who);
            }
            Check("a grapnel that was used up comes back, and one that was not does not", counts.SequenceEqual(new[] { 2, 1, 1 }), $"thrown in survival and hauled in creative {counts[0]} of 2, the other way round {counts[1]} of 1, all in creative {counts[2]} of 1");

            // Everybody leaves while it hangs there under its own weight. It still hangs when somebody comes back.
            Set("rock-granite", 6, 6, 0, 5, -4, 4); Set("rock-granite", 7, 9, 0, 4, -4, 4); var hookAt = new Vec3d(P(7, 0, 0).X + .04, P(0, 6, 0).Y + .04, P(0, 0, 0).Z + .5); var waits = atlas.AddRope(Coil("iron").Spec, RopeEnd.ToWorld(hookAt, P(6, 5, 0)), RopeEnd.Loose(), 6, 6, new[] { hookAt, hookAt.AddCopy(-1.1, .04, 0), hookAt.AddCopy(-1.12, -5, 0) }); waits.Note = Fluke.A; Run(3); double hangs = waits.Tension; bool before1 = waits.A.Tie == RopeTie.World; yield return 1; var main = (Vintagestory.Server.ServerMain)sapi.World; int cy = o.Y / 32; var strip = Enumerable.Range((o.X - 20) >> 5, ((o.X + 20) >> 5) - ((o.X - 20) >> 5) + 1).SelectMany(x => Enumerable.Range((o.Z - 20) >> 5, ((o.Z + 20) >> 5) - ((o.Z - 20) >> 5) + 1).Select(z => (x, z))).ToList();
            foreach (var c in strip) main.RemoveChunkColumnFromForceLoadedList(main.WorldMap.MapChunkIndex2D(c.x, c.z)); bool Away() => ba.GetChunkAtBlockPos(P(6, 5, 0)) == null; for (int i = 0; i < 400 && !Away(); i++) yield return .1; bool away = Away(); Run(3); bool meanwhile = waits.A.Tie == RopeTie.World; double kept = waits.Tension;
            foreach (var c in strip) sapi.WorldManager.LoadChunkColumnPriority(c.x, c.z, new ChunkLoadOptions { KeepLoaded = true }); for (int i = 0; i < 300 && strip.Any(c => ba.GetChunk(c.x, cy, c.z) == null); i++) yield return .1; Run(3); Check("a grapnel that hangs where nobody is still hangs when somebody comes back", before1 && hangs > 20 && away && kept > 20 && meanwhile && waits.A.Tie == RopeTie.World, $"pulls {hangs:0} N, away {away}, then {kept:0} N and {(meanwhile ? "holds" : "fell")}, afterwards {waits.A.Tie}"); Clear();

            // What does it cost while it hangs there?
            { var x = Hooked(Mid(P(2, 1, 0)), 8); var t = AccessTools.Method(typeof(RopeSystem), "Flukes"); Run(2); var took2 = new List<double>(); for (int i = 0; i < 2000; i++) { long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); t.Invoke(ropes, new object[] { x, .05 }); took2.Add((System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1e6 / System.Diagnostics.Stopwatch.Frequency); } took2.Sort(); Check("a grapnel out there costs next to nothing", took2[1000] < 5, $"{took2[1000]:0.00} microseconds a look"); Clear(); }
        }

        static void ItemCoilGone(Guest who) { foreach (var s in who.Bar) s.Itemstack = null; }
    }
}
