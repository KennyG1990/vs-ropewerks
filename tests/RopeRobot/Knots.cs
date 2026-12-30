using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using HarmonyLib;
using RopeWerks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RopeRobot
{
    public sealed partial class Robot
    {
        // ------------------------------------------------------------ open one knot, and the other one holds

        IEnumerable<double> Knots()
        {
            yield return .05; var a = Set("rock-granite", 0, 0, 0); var b = Set("rock-granite", 6, 0, 0); var c = Set("rock-granite", 3, 0, 6); var who = new Guest(sapi, "opener"); int told = 0; List<string> Said() { var s = who.Told.Skip(told).ToList(); told = who.Told.Count; return s; }
            IRope Between(BlockPos p, BlockPos q, double length) { foreach (var s in who.Bar) s.Itemstack = null; who.Slot.Itemstack = Coil("flax").Roll(length); Stand(who, Mid(p, y: 0, z: 1.5)); ropes.Tie(who.Player, who.Slot, Top(p)); var x = InHand(who); Walk(who, Mid(q, y: 0, z: 1.5)); ropes.Tie(who.Player, who.Slot, Top(q)); Run(4); Said(); return x; }
            bool At(RopeEnd e, BlockPos p) => e.Tie == RopeTie.World && p.Equals(e.Cell); bool Whole(IRope x) => x != null && Math.Abs(x.Full - 10) < 1e-6; bool Both(IRope x) => x != null && At(x.A, a) && At(x.B, b) && atlas.Ropes.Count == 1;

            // At the end that was tied last.
            var r = Between(a, b, 10); bool tied = Both(r); double pull = 0; if (r == null) { Check("a rope hangs between two posts", false, $"none"); yield break; }
            Do(who, r, RopeAct.OpenKnot, true); r = InHand(who); bool one = tied && Whole(r) && At(r.A, a) && r.B.Tie == RopeTie.Hand && ItemCoil.LengthOf(who.Slot.Itemstack) is > 9.99 and < 10.01; Run(2, () => pull = Math.Max(pull, r?.Tension ?? 0)); bool keeps = r != null && InHand(who) == r;
            Check("one knot is opened, that end lies in the hand with the whole coil, and the other knot holds", one && keeps && pull < 700 && Said().Count == 0, $"tied before {tied}, then {r?.A.Tie} and {r?.B.Tie}, {r?.Full:0.0} blocks, two seconds later in the hand {keeps}, {pull:0} N at most"); if (r == null) yield break;
            Walk(who, Mid(c, y: 0, z: 1.5)); ropes.Tie(who.Player, who.Slot, Top(c)); Run(4); Check("and it is tied to a third post", At(r.A, a) && At(r.B, c) && who.Slot.Empty && Whole(r) && atlas.Ropes.Count == 1, $"{r.A.Tie} and {r.B.Tie}, {r.Full:0.0} blocks, told {string.Join(" ", Said())}");
            // At the end that was tied first. The rest of the coil lies at the other one.
            Stand(who, Mid(a, y: 0, z: 1.5)); Do(who, r, RopeAct.OpenKnot); r = InHand(who); bool first = Whole(r) && At(r.A, c) && r.B.Tie == RopeTie.Hand; Run(1); if (r != null) { Walk(who, Mid(b, y: 0, z: 1.5)); ropes.Tie(who.Player, who.Slot, Top(b)); Run(4); }
            bool there = r != null && At(r.A, c) && At(r.B, b); if (r != null) Do(who, r, RopeAct.CoilUp, true); Check("the knot that was tied first opens as well, and coiled up nothing is missing", first && there && atlas.Ropes.Count == 0 && Math.Abs(who.Rope - 10) < 1e-6, $"in the hand {first}, tied again {there}, {who.Rope:0.0} blocks in the bag, {atlas.Ropes.Count} ropes left, told {string.Join(" ", Said())}"); Clear();

            // What refuses it. Both knots hold, and nothing has come into the hand.
            r = Between(a, b, 10); var no = new List<string>(); void Try(string name, bool endB, string says) { Do(who, r, RopeAct.OpenKnot, endB); var s = Said(); if (InHand(who) != null || !Both(r) || string.Join(" ", s) != says) no.Add($"{name}: {r.A.Tie} and {r.B.Tie}, told '{string.Join(" ", s)}'"); }
            who.Slot.Itemstack = Coil("reed").Roll(3); Try("something in the hand", true, "ropewerks-hand-full"); if (Math.Abs(ItemCoil.LengthOf(who.Slot.Itemstack) - 3) > 1e-6) no.Add("what was in the hand is gone"); who.Slot.Itemstack = null;
            { var mod = sapi.ModLoader.Systems.First(m => m.GetType().Name == "AtlasPhysicsModSystem"); var lines = AccessTools.Field(mod.GetType(), "ropes").GetValue(mod); var climber = new Guest(sapi, "hangs"); double half = r.Length / 2; Stand(climber, r.PointAt(half).AddCopy(0, -1.1, 0));
              AccessTools.Method(lines.GetType(), "Grip").Invoke(lines, new object[] { climber.Body.EntityId, new AtlasCore.Net.AtlasGripPacket { RopeId = r.Id.ToString("N"), Along = (float)half } }); Guests.Online.Add(climber); try { Try("somebody hangs on it", true, "ropewerks-in-use"); } finally { AccessTools.Method(lines.GetType(), "LetGo").Invoke(lines, new object[] { climber.Body.EntityId }); Guests.Online.Clear(); } }
            { var land = new LandClaim { OwnedByPlayerUid = "somebody-else", LastKnownOwnerName = "somebody else" }; land.Areas.Add(new Cuboidi(P(5, 0, -2), P(8, 4, 2))); sapi.World.Claims.Add(land); try { Try("a knot on somebody else's land", true, "noprivilege-use-landclaimed"); } finally { sapi.World.Claims.Remove(land); }
              land.Areas.Clear(); land.Areas.Add(new Cuboidi(P(-2, 0, -2), P(2, 4, 2))); sapi.World.Claims.Add(land); try { Try("the other knot on somebody else's land", true, "noprivilege-use-landclaimed"); } finally { sapi.World.Claims.Remove(land); } }
            { var mark = r.Note; r.Note = HookOps.AddToken(r.Note, WinchEntity.Mark); Try("the rope of a winch", true, ""); r.Note = mark; }
            { double was = r.Length; for (int i = 0; i < 400 && r.Tension < 1200; i++) { atlas.SetRopeLength(r.Id, r.Length - .002, r.Full); Run(.05); } double n = r.Tension; Try($"{n:0} N in it", true, "ropewerks-under-load"); atlas.SetRopeLength(r.Id, was, r.Full); Run(1); }
            // All of it is out, and somebody stands behind the post: it would slip away at once. From the other side it opens.
            Clear(); r = Between(a, b, 6.2); Stand(who, Mid(b, x: 2.2, y: 0)); Try("too short to reach the hand", true, "ropewerks-knot-short"); Check("nobody opens a knot with a full hand, under load, under somebody who hangs there, on foreign land, on a winch, or when the end would slip away", no.Count == 0, $"{(no.Count == 0 ? "both knots held every time" : string.Join("; ", no))}");
            Stand(who, Mid(b, x: -1.2, y: 0)); Do(who, r, RopeAct.OpenKnot, true); bool near = InHand(who) == r; Run(2); Check("from the side of the other knot a rope that is all out opens, and stays in the hand", near && InHand(who) == r && At(r.A, a), $"in the hand {near}, two seconds later {InHand(who) == r}, told {string.Join(" ", Said())}"); Clear();

            // Two people: what one of them holds, the other one does not open at its knot.
            foreach (var s in who.Bar) s.Itemstack = null; who.Slot.Itemstack = Coil("flax").Roll(10); Stand(who, Mid(a, y: 0, z: 1.5)); ropes.Tie(who.Player, who.Slot, Top(a)); r = InHand(who); Walk(who, Mid(a, x: 3, y: 0, z: 1.5)); var other = new Guest(sapi, "meddler"); Stand(other, Mid(a, y: 0, z: -1)); Do(other, r, RopeAct.OpenKnot); Run(.5);
            Check("while somebody holds the end, nobody opens the knot at the other one", InHand(who) == r && At(r.A, a) && other.Slot.Empty && other.Told.LastOrDefault() == "ropewerks-held", $"{r.A.Tie} and {r.B.Tie}, told {other.Told.LastOrDefault()}"); Clear(); foreach (var s in who.Bar) s.Itemstack = null; Run(.2);

            // Somebody has crossed on a rope with a grapnel. Over there they open the end that bites, and tie it to a post.
            { var over = AnchorAt(b); var home = AnchorAt(a); r = atlas.AddRope(Coil("flax").Spec, over, home, 6.3, 10, new[] { over.At, home.At }); r.Note = Fluke.A; Stand(who, Mid(b, y: 0, z: 1.2)); Do(who, r, RopeAct.OpenKnot); var held = InHand(who); int got = Grapnels(who); bool plain = held != null && !Fluke.On(held) && At(held.A, a) && Whole(held); Run(2); Walk(who, Mid(c, y: 0, z: 1.5)); ropes.Tie(who.Player, who.Slot, Top(c)); Run(3);
              Check("the end with the grapnel opens too: the grapnel is in the bag, and the rope ties to a post over there", plain && got == 1 && Grapnels(who) == 1 && held != null && At(held.A, a) && At(held.B, c), $"an ordinary rope in the hand {plain}, {got} grapnels, then {held?.A.Tie} and {held?.B.Tie}, told {string.Join(" ", Said())}"); Clear(); foreach (var s in who.Bar) s.Itemstack = null; }
            RopeEnd AnchorAt(BlockPos p) => RopeEnd.ToWorld(new Vec3d(p.X + .5, p.Y + 1.04, p.Z + .5), p);
        }
    }
}
