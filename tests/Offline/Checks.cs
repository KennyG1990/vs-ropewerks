// Offline unit checks for RopeWerks pure geometry, ownership, and multiplayer winch coordination (no game server required).
using System;
using System.Collections.Generic;
using System.Linq;
using RopeWerks;
using Vintagestory.API.MathTools;

static class OfflineChecks
{
    static int passed, failed;

    static void Check(string name, bool ok, string detail)
    {
        if (ok) passed++; else failed++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}: {detail}");
    }

    static double PolyLen(double aY, double bY, double len, IReadOnlyList<(double S, double Y, BlockPos Cell)> bends)
    {
        double total = 0, ps = 0, py = aY;
        foreach (var h in bends) { total += Math.Sqrt((h.S - ps) * (h.S - ps) + (h.Y - py) * (h.Y - py)); (ps, py) = (h.S, h.Y); }
        total += Math.Sqrt((len - ps) * (len - ps) + (bY - py) * (bY - py));
        return total;
    }

    static int Main()
    {
        // --- #43: Under-hull detection & routing vs over-deck lashing ---
        {
            // Flat raft: x in [-3..3], y = 0, z in [-2..2]. Knots on top of port/stbd rails at (0.5, 1.05, -1.5) and (0.5, 1.05, 2.5).
            bool RaftHas(int x, int y, int z) => y == 0 && x >= -3 && x <= 3 && z >= -2 && z <= 2;
            var a = new Vec3d(.5, 1.05, -1.5);
            var b = new Vec3d(.5, 1.05, 2.5);

            bool underClear = Lashing.HasPointUnderHull(a, b, new[] { new Vec3d(.5, -.3, 0.5) }, RaftHas);
            bool underSnug = Lashing.HasPointUnderHull(a, b, new[] { new Vec3d(.5, .02, 0.5) }, RaftHas);
            bool onDeck = Lashing.HasPointUnderHull(a, b, new[] { new Vec3d(.5, 1.05, .5), new Vec3d(2.0, 1.2, .5) }, RaftHas);
            bool offSide = Lashing.HasPointUnderHull(a, b, new[] { new Vec3d(4.5, -.8, .5) }, RaftHas);
            Check("under-hull detector triggers under hull (clear & snug) and ignores deck/off-side slack",
                underClear && underSnug && !onDeck && !offSide,
                $"clear={underClear}, snug={underSnug}, onDeck={onDeck}, offSide={offSide}");

            // Hold / enclosed deck negative case: floor at y=0, ceiling at y=2, knots on bulwark at y=2.05, rope resting on deck at y=0.97..1.05.
            bool HoldHas(int x, int y, int z) => (y == 0 || y == 2) && x >= -3 && x <= 3 && z >= -2 && z <= 2;
            bool inHold = Lashing.HasPointUnderHull(new Vec3d(.5, 2.05, -1.5), new Vec3d(.5, 2.05, 2.5), new[] { new Vec3d(.5, .97, .5), new Vec3d(.5, 1.05, .5) }, HoldHas);
            Check("under-hull detector ignores ropes resting on a deck inside a hold", !inHold, $"inHold={inHold}");

            // Flat raft with 2-high cargo boxes on deck (y=1,2 at z=0): RouteUnder wraps under the hull (4 bends) and ignores deck cargo.
            var boxes = new List<Lashing.Box2>();
            for (int z = -2; z <= 2; z++) boxes.Add(new Lashing.Box2(z - (-1.5), z + 1 - (-1.5), 0, 1, new BlockPos(0, 0, z, 0)));
            boxes.Add(new Lashing.Box2(1.5, 2.5, 1, 2, new BlockPos(0, 1, 0, 0)));
            boxes.Add(new Lashing.Box2(1.5, 2.5, 2, 3, new BlockPos(0, 2, 0, 0)));
            double gap = Lashing.Clearance(.035);
            var under = Lashing.RouteUnder(4.0, 1.05, 1.05, boxes, gap, -7, 2.5);
            double underLen = PolyLen(1.05, 1.05, 4.0, under);
            Check("rail-to-rail under-hull lashing wraps around both gunwales and under the hull, ignoring deck cargo",
                under.Count == 4 && under.Min(h => h.Y) < -.01 && under.Max(h => h.Y) < 1.2 && underLen > 8.0 && underLen < 8.8,
                $"{under.Count} bends, minY={under.Min(h => h.Y):0.000}, maxY={under.Max(h => h.Y):0.000}, len={underLen:0.00}");

            // Same raft with normal over-deck lashing still goes over the 2-high cargo boxes (2 bends).
            var overBoxes = boxes.Where(q => q.S1 > 0 && q.S0 < 4.0)
                .Select(q => new Lashing.Box2(Math.Max(0, q.S0), Math.Min(4.0, q.S1), q.Low, q.Top, q.Cell)).ToList();
            var over = Lashing.RouteOver(4.0, 1.05, 1.05, overBoxes, gap, 7);
            Check("normal over-deck lashing still routes over the two cargo boxes",
                over.Count == 2 && over.All(h => h.Y > 3.0 && h.Y < 3.1),
                $"{over.Count} bends, maxY={(over.Count > 0 ? over.Max(h => h.Y) : 0):0.000}");

            // Hull with deep keel (y=-1 at z=0) and knots on OUTER faces (z=-2.05, z=+3.05 -> len=5.10).
            var keelBoxes = new List<Lashing.Box2>();
            for (int z = -2; z <= 2; z++) keelBoxes.Add(new Lashing.Box2(z - (-2.05), z + 1 - (-2.05), 0, 1, new BlockPos(0, 0, z, 0)));
            keelBoxes.Add(new Lashing.Box2(0 - (-2.05), 1 - (-2.05), -1, 0, new BlockPos(0, -1, 0, 0)));
            var keel = Lashing.RouteUnder(5.10, .5, .5, keelBoxes, gap, -8, 2.5);
            Check("outer-face hull with keel wraps around bilges and keel without extra gunwale corners",
                keel.Count == 4 && keel.Min(h => h.Y) < -1.01 && keel.All(h => h.S > 0 && h.S < 5.10),
                $"{keel.Count} bends, minY={keel.Min(h => h.Y):0.000}");

            // Negative: hull deeper than 8 blocks below rails returns empty (never snaps over top).
            var deepBoxes = new List<Lashing.Box2>(boxes) { new Lashing.Box2(1.5, 2.5, -8, -7, new BlockPos(0, -8, 0, 0)) };
            var tooDeep = Lashing.RouteUnder(4.0, 1.05, 1.05, deepBoxes, gap, -7, 2.5);
            Check("hull deeper than scan depth returns empty rather than flipping over deck", tooDeep.Count == 0, $"{tooDeep.Count} bends");

            // Negative: tall bulwark outside rail knot blocks gunwale step-out cleanly.
            var walledBoxes = new List<Lashing.Box2>(boxes) { new Lashing.Box2(-1.5, -.5, 0, 2.5, new BlockPos(0, 1, -3, 0)) };
            var blocked = Lashing.RouteUnder(4.0, 1.05, 1.05, walledBoxes, gap, -7, 2.5);
            Check("tall bulwark outside rail blocks gunwale step-out cleanly", blocked.Count == 0, $"{blocked.Count} bends");

            // Thick multi-strand clearance (#44 lashing offset).
            double thinGap = Lashing.Clearance(.035), thickGap = Lashing.Clearance(.09);
            var thickOver = Lashing.RouteOver(4.0, 1.05, 1.05, overBoxes, thickGap, 7);
            Check("thick multi-strand rope widens lashing corner clearance",
                Math.Abs(thinGap - .035) < 1e-6 && Math.Abs(thickGap - .055) < 1e-6 && thickOver.Count == 2 && thickOver[0].Y > over[0].Y + .015,
                $"thinGap={thinGap:0.000}, thickGap={thickGap:0.000}, yOver={over[0].Y:0.000}->{thickOver[0].Y:0.000}");

            // Stepped / tumblehome hull (B1): lower hull y=0..1 S=[-1.5, 3.5], upper rail y=1..2 S=[-0.5, 2.5], knots at (0, 2.05) and (2, 2.05).
            var tumble = new List<Lashing.Box2>();
            for (int i = 0; i < 5; i++) tumble.Add(new Lashing.Box2(-1.5 + i, -.5 + i, 0, 1, new BlockPos(0, 0, i - 2, 0)));
            for (int i = 0; i < 3; i++) tumble.Add(new Lashing.Box2(-.5 + i, .5 + i, 1, 2, new BlockPos(0, 1, i - 1, 0)));
            var tumbleBends = Lashing.RouteUnder(2.0, 2.05, 2.05, tumble, gap, -6, 2.5);
            double tumbleLen = PolyLen(2.05, 2.05, 2.0, tumbleBends);
            Check("stepped / tumblehome hull steps over both upper rail and lower chine without clipping",
                tumbleBends.Count == 6 && tumbleBends.Min(h => h.Y) < -.01 && tumbleBends.Max(h => h.Y) > 2.0 && tumbleBends[0].S < -.5 && tumbleBends[1].S < -1.5 && tumbleBends[^1].S > 2.5 && tumbleLen > 10.0,
                $"{tumbleBends.Count} bends, minY={tumbleBends.Min(h => h.Y):0.000}, maxY={tumbleBends.Max(h => h.Y):0.000}, len={tumbleLen:0.00}");

            // Asymmetric knot heights (aY=2.05 on raised poop deck, bY=1.05 on main deck) with deck cargo on the lower deck.
            var asym = new List<Lashing.Box2>();
            for (int i = 0; i < 5; i++) asym.Add(new Lashing.Box2(-1.5 + i, -.5 + i, 0, 1, new BlockPos(0, 0, i - 2, 0)));
            asym.Add(new Lashing.Box2(-.5, .5, 1, 2, new BlockPos(0, 1, -1, 0)));
            asym.Add(new Lashing.Box2(1.0, 2.0, 1, 2, new BlockPos(0, 1, 1, 0))); // cargo box on lower deck
            var asymBends = Lashing.RouteUnder(3.0, 2.05, 1.05, asym, gap, -7, 2.5);
            Check("asymmetric knot heights wrap cleanly under hull and ignore deck cargo on the lower deck",
                asymBends.Count == 5 && asymBends.Min(h => h.Y) < -.01 && asymBends[0].Y > 2.0 && asymBends[^1].Y < 1.1 && asymBends[^1].S > 3.5,
                $"{asymBends.Count} bends, minY={(asymBends.Count > 0 ? asymBends.Min(h => h.Y) : 9):0.000}, first=({(asymBends.Count > 0 ? asymBends[0].S : 0):0.00},{ (asymBends.Count > 0 ? asymBends[0].Y : 0):0.00}), last=({(asymBends.Count > 0 ? asymBends[^1].S : 0):0.00},{(asymBends.Count > 0 ? asymBends[^1].Y : 0):0.00})");

            // Slack unroutable under-hull ropes preserve their led length instead of shrinking to straight-line chord (B2).
            double slackUnder = Lashing.TiedLength(4.0, 16.0, 11.5, 10.0, lashed: false, under: true);
            double slackOver = Lashing.TiedLength(4.0, 16.0, 11.5, 10.0, lashed: false, under: false);
            double tautOver = Lashing.TiedLength(4.0, 16.0, 11.5, 90.0, lashed: false, under: false);
            double lashedUnder = Lashing.TiedLength(8.28, 16.0, 11.5, 10.0, lashed: true, under: true);
            double clampedFull = Lashing.TiedLength(4.0, 10.0, 11.5, 10.0, lashed: false, under: true);
            Check("slack unroutable under-hull rope keeps led length instead of shrinking to chord",
                Math.Abs(slackUnder - 11.5) < 1e-6 && slackOver < 4.1 && Math.Abs(tautOver - 11.5) < 1e-6 && lashedUnder < 8.4 && Math.Abs(clampedFull - 10.0) < 1e-6,
                $"slackUnder={slackUnder:0.00}, slackOver={slackOver:0.00}, tautOver={tautOver:0.00}, lashedUnder={lashedUnder:0.00}, clamped={clampedFull:0.00}");
        }

        // --- #45: Owned ring / anchor break guard aboard ships ---
        {
            bool stranger = WeightOps.MayBreakOwned("owner", "stranger", false, _ => false);
            bool otherGroup = WeightOps.MayBreakOwned("owner", "other", false, _ => false);
            bool emptyActor = WeightOps.MayBreakOwned("owner", "", false, _ => false);
            bool ownerOk = WeightOps.MayBreakOwned("owner", "owner", false, _ => false);
            bool sameGroupOk = WeightOps.MayBreakOwned("owner", "mate", false, uid => uid == "owner");
            bool adminOk = WeightOps.MayBreakOwned("owner", "stranger", true, _ => false);
            bool unownedOk = WeightOps.MayBreakOwned(null, "stranger", false, _ => false);
            Check("ring/anchor aboard break rules deny strangers/other groups and allow owner/group/admin/unowned",
                !stranger && !otherGroup && !emptyActor && ownerOk && sameGroupOk && adminOk && unownedOk,
                $"stranger={stranger}, otherGroup={otherGroup}, emptyActor={emptyActor}, owner={ownerOk}, group={sameGroupOk}, admin={adminOk}, unowned={unownedOk}");
        }

        // --- #37: Two players at one winch ---
        {
            var h = new WinchHold();
            // P1 holds crank, P2 adjusts brake screw -> P1 continues uninterrupted, P2 LetGo does NOT lock brake.
            h.Begin("p1");
            bool p1Hold1 = h.TryHold("p1", 1000, false, out bool fresh1);
            h.Begin("p2"); h.MarkDone("p2");
            bool p2ScrewLetGo = h.LetGo("p2");
            h.Finish("p2");
            bool p1StillActive = !h.IsDone("p1") && h.TryHold("p1", 1100, false, out bool fresh2) && !fresh2 && h.Holder == "p1";
            Check("second player adjusting brake screw does not abort first player's crank hold",
                p1Hold1 && fresh1 && !p2ScrewLetGo && p1StillActive,
                $"p1Hold1={p1Hold1}, fresh1={fresh1}, p2ScrewLetGo={p2ScrewLetGo}, p1StillActive={p1StillActive}");

            // P2 tries simultaneous hold -> denied, and P2 LetGo does not break P1's hold.
            h.Begin("p2");
            bool p2Hijack = h.TryHold("p2", 1150, true, out _);
            bool p2Cancel = h.LetGo("p2");
            h.Finish("p2");
            Check("second player cannot hijack or cancel first player's active crank hold",
                !p2Hijack && !p2Cancel && h.Holder == "p1" && !h.Paying,
                $"p2Hijack={p2Hijack}, p2Cancel={p2Cancel}, holder={h.Holder}");

            // P2 clicks lever to release while P1 holds crank -> YieldToLever yields P1's hold, P2 LetGo and P1 LetGo do NOT slam brake back on.
            h.Begin("p2");
            h.YieldToLever();
            bool p2LeverLetGo = h.LetGo("p2");
            h.Finish("p2");
            bool p1FightLever = h.TryHold("p1", 1200, false, out _);
            bool p1ReleaseAfterLever = h.LetGo("p1");
            h.Finish("p1");
            h.Begin("p1");
            bool p1FreshAgain = h.TryHold("p1", 1500, false, out bool freshAfter) && freshAfter;
            Check("lever release yields active crank hold cleanly without either player's LetGo re-braking",
                !p2LeverLetGo && !p1FightLever && !p1ReleaseAfterLever && p1FreshAgain,
                $"p2LeverLetGo={p2LeverLetGo}, p1FightLever={p1FightLever}, p1ReleaseAfterLever={p1ReleaseAfterLever}, p1FreshAgain={p1FreshAgain}");

            // Timeout auto-rebrakes cleanly.
            bool stillHeld = h.Poll(1600, out bool held1);
            bool timedOut = h.Poll(1800, out bool held2);
            Check("stale crank hold auto-locks after timeout",
                !stillHeld && held1 && timedOut && !held2 && h.Holder == null,
                $"before=({stillHeld},{held1}), after=({timedOut},{held2})");

            // Deterministic drum angle: two clients seeing the same rope length get identical angle.
            float a1 = WinchView.DrumAngle(4.25), a2 = WinchView.DrumAngle(4.25), a3 = WinchView.DrumAngle(4.50);
            Check("drum angle is deterministic from rope length across clients",
                a1 == a2 && Math.Abs(a3 - a1) > 1.0f,
                $"at 4.25: {a1:0.0000} == {a2:0.0000}, at 4.50: {a3:0.0000}");
        }

        Console.WriteLine($"OFFLINE_SUMMARY {passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
