using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RopeWerks
{
    /// <summary>Tied to a ship, a sled or anything else that moves on both sides of something that stands on it, a rope goes over that and holds it down.</summary>
    static class Lashing
    {
        /// <summary>What a lashing carries in its note, so that others can tell it from a rope that only happens to have both ends aboard.</summary>
        public const string Token = "lash:1";
        const double Gap = .035, Longest = 24, UnderExtend = 2.5; const int Most = 8, UnderDepth = 8;

        internal readonly struct Box2
        {
            public readonly double S0, S1, Low, Top;
            public readonly BlockPos Cell;
            public Box2(double s0, double s1, double low, double top, BlockPos cell) => (S0, S1, Low, Top, Cell) = (s0, s1, low, top, cell);
        }

        internal static double Clearance(double thickness) => Math.Max(Gap, thickness * .5 + .01);

        /// <summary>The edges that the rope bends over (or under, when led beneath a hull), from the first knot to the second. Empty when nothing stands in between.</summary>
        public static List<(Vec3d At, BlockPos Cell)> Over(IAtlasPhysicsApi atlas, IBlockAccessor blocks, ISubGridBody body, RopeEnd from, RopeEnd to, double thickness = 0, IReadOnlyList<Vec3d> worldPoints = null) =>
            Over(atlas, blocks, body, from, to, out _, thickness, worldPoints);

        /// <summary>The edges that the rope bends over (or under, when led beneath a hull), reporting in <paramref name="under"/> whether the led path ran underneath the hull.</summary>
        public static List<(Vec3d At, BlockPos Cell)> Over(IAtlasPhysicsApi atlas, IBlockAccessor blocks, ISubGridBody body, RopeEnd from, RopeEnd to, out bool under, double thickness = 0, IReadOnlyList<Vec3d> worldPoints = null)
        {
            under = false;
            Vec3d a = from.At, b = to.At; var bends = new List<(Vec3d, BlockPos)>(); double dx = b.X - a.X, dz = b.Z - a.Z, len = Math.Sqrt(dx * dx + dz * dz); if (len < .3) return bends;
            under = IsLedUnder(body, a, b, worldPoints);
            if (len > Longest) return bends;
            double gap = Clearance(thickness);
            if (under) return Under(atlas, blocks, body, from, to, len, gap);
            // Every box that the straight line from knot to knot goes through, seen from above.
            var all = new List<Box2>(); int y0 = (int)Math.Floor(Math.Min(a.Y, b.Y)) - 1, y1 = (int)Math.Floor(Math.Max(a.Y, b.Y)) + 6;
            for (int x = (int)Math.Floor(Math.Min(a.X, b.X)); x <= (int)Math.Floor(Math.Max(a.X, b.X)); x++) for (int z = (int)Math.Floor(Math.Min(a.Z, b.Z)); z <= (int)Math.Floor(Math.Max(a.Z, b.Z)); z++)
            {
                if (!Through(a.X, a.Z, dx, dz, x, z, x + 1, z + 1, out _, out _)) continue;
                for (int y = y0; y <= y1; y++)
                {
                    if (body.GetBlockCode(x, y, z) == null || atlas.LivePos(body.Id, x, y, z) is not { } live) continue;
                    // A rope hangs from its hook, its ring or its pulley, and not over it.
                    var block = blocks.GetBlock(live); if (block is BlockHook or BlockRing or BlockPulley && (from.Cell?.Equals(x, y, z) == true || to.Cell?.Equals(x, y, z) == true)) continue;
                    foreach (var q in block.GetCollisionBoxes(blocks, live) ?? Array.Empty<Cuboidf>())
                        if (q != null && !Holds(a, x, y, z, q) && !Holds(b, x, y, z, q) && Through(a.X, a.Z, dx, dz, x + q.X1, z + q.Z1, x + q.X2, z + q.Z2, out double t0, out double t1)) all.Add(new Box2(t0 * len, t1 * len, y + q.Y1, y + q.Y2, new BlockPos(x, y, z, 0)));
                }
            }
            foreach (var h in RouteOver(len, a.Y, b.Y, all, gap, y1)) bends.Add((new Vec3d(a.X + dx * h.S / len, h.Y, a.Z + dz * h.S / len), h.Cell));
            return bends;
        }

        /// <summary>When the rope was led underneath the hull, wrap its bends along the underside instead of flipping it over the deck.</summary>
        static List<(Vec3d At, BlockPos Cell)> Under(IAtlasPhysicsApi atlas, IBlockAccessor blocks, ISubGridBody body, RopeEnd from, RopeEnd to, double len, double gap)
        {
            Vec3d a = from.At, b = to.At; var bends = new List<(Vec3d, BlockPos)>();
            double ux = (b.X - a.X) / len, uz = (b.Z - a.Z) / len, span = len + 2 * UnderExtend;
            double ax = a.X - ux * UnderExtend, az = a.Z - uz * UnderExtend, rdx = ux * span, rdz = uz * span;
            double bx = ax + rdx, bz = az + rdz;
            int y0 = (int)Math.Floor(Math.Min(a.Y, b.Y)) - UnderDepth, y1 = (int)Math.Floor(Math.Max(a.Y, b.Y)) + 1;
            var all = new List<Box2>();
            for (int x = (int)Math.Floor(Math.Min(ax, bx)); x <= (int)Math.Floor(Math.Max(ax, bx)); x++)
                for (int z = (int)Math.Floor(Math.Min(az, bz)); z <= (int)Math.Floor(Math.Max(az, bz)); z++)
                {
                    if (!Through(ax, az, rdx, rdz, x, z, x + 1, z + 1, out _, out _)) continue;
                    for (int y = y0; y <= y1; y++)
                    {
                        if (body.GetBlockCode(x, y, z) == null || atlas.LivePos(body.Id, x, y, z) is not { } live) continue;
                        var block = blocks.GetBlock(live); if (block is BlockHook or BlockRing or BlockPulley && (from.Cell?.Equals(x, y, z) == true || to.Cell?.Equals(x, y, z) == true)) continue;
                        foreach (var q in block.GetCollisionBoxes(blocks, live) ?? Array.Empty<Cuboidf>())
                            if (q != null && !Holds(a, x, y, z, q) && !Holds(b, x, y, z, q) && Through(ax, az, rdx, rdz, x + q.X1, z + q.Z1, x + q.X2, z + q.Z2, out double u0, out double u1))
                                all.Add(new Box2(u0 * span - UnderExtend, u1 * span - UnderExtend, y + q.Y1, y + q.Y2, new BlockPos(x, y, z, 0)));
                    }
                }
            foreach (var h in RouteUnder(len, a.Y, b.Y, all, gap, y0, UnderExtend)) bends.Add((new Vec3d(a.X + ux * h.S, h.Y, a.Z + uz * h.S), h.Cell));
            return bends;
        }

        internal static bool IsLedUnder(ISubGridBody body, Vec3d a, Vec3d b, IReadOnlyList<Vec3d> worldPoints)
        {
            if (worldPoints == null || worldPoints.Count == 0) return false;
            var local = new List<Vec3d>(worldPoints.Count);
            for (int i = 0; i < worldPoints.Count; i++) local.Add(body.WorldToLocal(worldPoints[i]));
            return HasPointUnderHull(a, b, local, (x, y, z) => body.GetBlockCode(x, y, z) != null);
        }

        /// <summary>Length assigned when tying the second knot: preserves led length when taut or when an under-hull route could not be auto-lashed.</summary>
        internal static double TiedLength(double far, double full, double currentLength, double tension, bool lashed, bool under)
        {
            double length = Math.Max(.5, Math.Min(full, far * 1.003 + .02));
            if ((tension > 60 || under) && !lashed) length = Math.Max(length, currentLength);
            return Math.Min(full, length);
        }

        /// <summary>Interior sample points along a rope's current simulated path, in world space.</summary>
        public static List<Vec3d> Sample(IRope rope)
        {
            if (rope == null || rope.Length < .3) return null;
            int n = Math.Clamp((int)Math.Ceiling(rope.Length / .35), 4, 80);
            var pts = new List<Vec3d>(n - 1);
            for (int i = 1; i < n; i++) pts.Add(rope.PointAt(rope.Length * i / n));
            return pts;
        }

        /// <summary>True when at least one interior point of the led rope lies below a solid hull column with no hull block at or beneath it.</summary>
        internal static bool HasPointUnderHull(Vec3d a, Vec3d b, IEnumerable<Vec3d> localPoints, System.Func<int, int, int, bool> hasBlock)
        {
            if (localPoints == null) return false;
            double dx = b.X - a.X, dz = b.Z - a.Z, lenSq = dx * dx + dz * dz; if (lenSq < 1e-4) return false;
            double minKnotY = Math.Min(a.Y, b.Y); int topScan = (int)Math.Floor(Math.Max(a.Y, b.Y)) + 1;
            foreach (var q in localPoints)
            {
                if (q.Y >= minKnotY - .08) continue;
                double t = ((q.X - a.X) * dx + (q.Z - a.Z) * dz) / lenSq;
                if (t < -.25 || t > 1.25) continue;
                int cx = (int)Math.Floor(q.X), cz = (int)Math.Floor(q.Z), qy = (int)Math.Floor(q.Y - .05);
                bool above = false;
                for (int y = qy + 1; y <= topScan; y++) if (hasBlock(cx, y, cz)) { above = true; break; }
                if (!above) continue;
                bool below = false;
                for (int y = qy - 12; y <= qy; y++) if (hasBlock(cx, y, cz)) { below = true; break; }
                if (!below) return true;
            }
            return false;
        }

        /// <summary>Upper convex hull over cargo/obstacles between two knots on one body.</summary>
        internal static List<(double S, double Y, BlockPos Cell)> RouteOver(double len, double aY, double bY, IReadOnlyList<Box2> all, double gap, int maxY)
        {
            var bends = new List<(double S, double Y, BlockPos Cell)>();
            // What the line itself runs into, and whatever stands on that. Not the roof high above it.
            double At(double s) => aY + (bY - aY) * (s / len);
            var on = all.Where(q => Math.Min(At(q.S0), At(q.S1)) < q.Top && Math.Max(At(q.S0), At(q.S1)) > q.Low).ToList();
            var rest = all.Except(on).ToList();
            for (bool more = on.Count > 0; more;)
            {
                var next = rest.Where(q => on.Any(o => q.S0 < o.S1 && q.S1 > o.S0 && q.Low < o.Top + .12 && q.Top > o.Top)).ToList();
                more = next.Count > 0; on.AddRange(next); rest = rest.Except(next).ToList();
            }
            if (on.Count == 0 || on.Any(q => q.Cell.Y >= maxY)) return bends;          // nothing in between, or a mast or a wall that no rope is thrown over
            // Pulled tight it touches only the outermost edges.
            var points = new List<(double S, double Y, BlockPos Cell)> { (0, aY, null), (len, bY, null) };
            foreach (var q in on) { points.Add((Math.Max(.001, q.S0 - gap), q.Top + gap, q.Cell)); points.Add((Math.Min(len - .001, q.S1 + gap), q.Top + gap, q.Cell)); }
            var hull = new List<(double S, double Y, BlockPos Cell)>();
            foreach (var p in points.OrderBy(p => p.S).ThenBy(p => p.Y)) { while (hull.Count > 1 && Cross(hull[^2], hull[^1], p) >= -1e-6) hull.RemoveAt(hull.Count - 1); hull.Add(p); }
            while (hull.Count - 2 > Most) { int least = 1; for (int i = 2; i < hull.Count - 1; i++) if (-Cross(hull[i - 1], hull[i], hull[i + 1]) < -Cross(hull[least - 1], hull[least], hull[least + 1])) least = i; hull.RemoveAt(least); }
            // Something else is in the way up there, a deck close above the cargo for one: then nobody gets a rope over it.
            for (int i = 1; i < hull.Count; i++) foreach (var q in rest) if (HitsBox(hull[i - 1].S, hull[i - 1].Y, hull[i].S, hull[i].Y, q)) return bends;
            foreach (var h in hull) if (h.Cell != null) bends.Add(h);
            return bends;
        }

        /// <summary>Lower convex hull underneath a ship's hull and keel, stepping out over stepped or tumblehome gunwales when knots sit inboard.</summary>
        internal static List<(double S, double Y, BlockPos Cell)> RouteUnder(double len, double aY, double bY, IReadOnlyList<Box2> all, double gap, int minY, double ext)
        {
            var bends = new List<(double S, double Y, BlockPos Cell)>();
            if (all.Count == 0) return bends;

            bool FindOutward(double knotS, double knotY, int dir, out List<(double S, double Y, BlockPos Cell)> corners)
            {
                corners = new List<(double S, double Y, BlockPos Cell)>();
                if (!all.Any(q => q.S0 < knotS + .01 && q.S1 > knotS - .01 && q.Low < knotY - .01)) return true;
                double edgeS = knotS;
                for (bool moved = true; moved;)
                {
                    moved = false;
                    foreach (var q in all)
                    {
                        if (q.S0 >= edgeS + .02 || q.S1 <= edgeS - .02 || q.Low >= knotY + .15) continue;
                        if (q.Top > knotY + .15) return false;          // a bulwark or wall taller than the knot blocks leading straight out
                        double next = dir < 0 ? Math.Min(edgeS, q.S0) : Math.Max(edgeS, q.S1);
                        if (Math.Abs(next - edgeS) > 1e-4) { edgeS = next; moved = true; }
                    }
                }
                if (dir < 0 ? edgeS <= -ext + .05 : edgeS >= len + ext - .05) return false;
                double edgeTop = double.NegativeInfinity; BlockPos edgeCell = null;
                foreach (var q in all)
                {
                    if (q.Low >= knotY + .15 || q.Top > knotY + .15) continue;
                    bool atEdge = dir < 0 ? Math.Abs(q.S0 - edgeS) < .03 : Math.Abs(q.S1 - edgeS) < .03;
                    if (atEdge && q.Top > edgeTop) { edgeTop = q.Top; edgeCell = q.Cell; }
                }
                if (edgeCell == null) return false;
                // Upper convex hull going outward from knotS to edgeS so stepped / tumblehome rails clear cleanly.
                double dEnd = dir * (edgeS - knotS) + gap;
                var pts = new List<(double S, double Y, BlockPos Cell)> { (0, knotY, null), (dEnd, edgeTop + gap, edgeCell) };
                foreach (var q in all)
                {
                    if (q.Low >= knotY + .15 || q.Top > knotY + .15) continue;
                    bool inBand = dir < 0 ? q.S1 > edgeS - .01 && q.S0 < knotS + .01 : q.S0 < edgeS + .01 && q.S1 > knotS - .01;
                    if (!inBand) continue;
                    double outS = dir < 0 ? q.S0 : q.S1;
                    if (Math.Abs(outS - edgeS) < .03) continue;
                    double d = dir * (outS - knotS);
                    if (d > 1e-4) pts.Add((Math.Min(dEnd - .001, d + gap), q.Top + gap, q.Cell));
                }
                var outHull = new List<(double S, double Y, BlockPos Cell)>();
                foreach (var p in pts.OrderBy(p => p.S).ThenBy(p => p.Y)) { while (outHull.Count > 1 && Cross(outHull[^2], outHull[^1], p) >= -1e-6) outHull.RemoveAt(outHull.Count - 1); outHull.Add(p); }
                foreach (var h in outHull) if (h.Cell != null) corners.Add((knotS + dir * h.S, h.Y, h.Cell));
                return corners.Count > 0;
            }

            if (!FindOutward(0, aY, -1, out var enter) || !FindOutward(len, bY, 1, out var exit)) return bends;
            exit.Reverse();
            double startS = enter.Count > 0 ? enter[^1].S : 0, startY = enter.Count > 0 ? enter[^1].Y : aY;
            double endS = exit.Count > 0 ? exit[0].S : len, endY = exit.Count > 0 ? exit[0].Y : bY;
            double topCut = Math.Max(startY, endY) - .01;
            var on = all.Where(q => q.S1 > startS + 1e-4 && q.S0 < endS - 1e-4 && q.Low < topCut).ToList();
            if (on.Count == 0 || on.Any(q => q.Cell.Y <= minY)) return bends;

            int budget = Most - enter.Count - exit.Count;
            if (budget < 1) return bends;

            var points = new List<(double S, double Y, BlockPos Cell)> { (startS, startY, null), (endS, endY, null) };
            foreach (var q in on)
            {
                points.Add((Math.Max(startS + .001, q.S0 - gap), q.Low - gap, q.Cell));
                points.Add((Math.Min(endS - .001, q.S1 + gap), q.Low - gap, q.Cell));
            }
            var hull = new List<(double S, double Y, BlockPos Cell)>();
            foreach (var p in points.OrderBy(p => p.S).ThenBy(p => p.Y)) { while (hull.Count > 1 && Cross(hull[^2], hull[^1], p) <= 1e-6) hull.RemoveAt(hull.Count - 1); hull.Add(p); }
            while (hull.Count - 2 > budget) { int least = 1; for (int i = 2; i < hull.Count - 1; i++) if (Cross(hull[i - 1], hull[i], hull[i + 1]) < Cross(hull[least - 1], hull[least], hull[least + 1])) least = i; hull.RemoveAt(least); }

            // Check the full polyline (including rail-to-gunwale steps) against every box so nothing clips through the hull.
            var full = new List<(double S, double Y, BlockPos Cell)> { (0, aY, null) };
            full.AddRange(enter);
            foreach (var h in hull) if (h.Cell != null) full.Add(h);
            full.AddRange(exit);
            full.Add((len, bY, null));
            for (int i = 1; i < full.Count; i++) foreach (var q in all) if (HitsBox(full[i - 1].S, full[i - 1].Y, full[i].S, full[i].Y, q)) return bends;
            for (int i = 1; i < full.Count - 1; i++) bends.Add(full[i]);
            return bends;
        }

        static double Cross((double S, double Y, BlockPos) p, (double S, double Y, BlockPos) q, (double S, double Y, BlockPos) r) => (q.S - p.S) * (r.Y - p.Y) - (q.Y - p.Y) * (r.S - p.S);

        static bool HitsBox(double sA, double yA, double sB, double yB, Box2 q)
        {
            double loS = Math.Min(sA, sB), hiS = Math.Max(sA, sB);
            if (hiS - loS < .02)
            {
                double midS = .5 * (sA + sB);
                return midS > q.S0 + .02 && midS < q.S1 - .02 && Math.Max(yA, yB) > q.Low + .02 && Math.Min(yA, yB) < q.Top - .02;
            }
            double s0 = Math.Max(loS, q.S0), s1 = Math.Min(hiS, q.S1);
            if (s1 - s0 < .02) return false;
            double Y(double s) => yA + (yB - yA) * (s - sA) / (sB - sA);
            return Math.Max(Y(s0), Y(s1)) > q.Low + .02 && Math.Min(Y(s0), Y(s1)) < q.Top - .02;
        }

        /// <summary>A knot inside a box is not tied round it from outside.</summary>
        static bool Holds(Vec3d p, int x, int y, int z, Cuboidf q) => p.X > x + q.X1 && p.X < x + q.X2 && p.Y > y + q.Y1 && p.Y < y + q.Y2 && p.Z > z + q.Z1 && p.Z < z + q.Z2;

        /// <summary>From where to where a line on the map crosses a rectangle, as parts of its length.</summary>
        static bool Through(double x, double z, double dx, double dz, double x1, double z1, double x2, double z2, out double t0, out double t1)
        {
            t0 = 0; t1 = 1; return Cut(x, dx, x1, x2, ref t0, ref t1) && Cut(z, dz, z1, z2, ref t0, ref t1) && t1 - t0 > 1e-4;
            static bool Cut(double at, double d, double lo, double hi, ref double t0, ref double t1)
            {
                if (Math.Abs(d) < 1e-9) return at > lo && at < hi; double p = (lo - at) / d, q = (hi - at) / d; if (p > q) (p, q) = (q, p);
                t0 = Math.Max(t0, p); t1 = Math.Min(t1, q); return t0 < t1;
            }
        }
    }
}
