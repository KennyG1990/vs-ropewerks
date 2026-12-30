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
        const double Gap = .035, Longest = 24; const int Most = 8;

        /// <summary>The edges that the rope bends over, from the first knot to the second. Empty when nothing stands in between.</summary>
        public static List<(Vec3d At, BlockPos Cell)> Over(IAtlasPhysicsApi atlas, IBlockAccessor blocks, ISubGridBody body, RopeEnd from, RopeEnd to)
        {
            Vec3d a = from.At, b = to.At; var bends = new List<(Vec3d, BlockPos)>(); double dx = b.X - a.X, dz = b.Z - a.Z, len = Math.Sqrt(dx * dx + dz * dz); if (len < .3 || len > Longest) return bends;
            // Every box that the straight line from knot to knot goes through, seen from above.
            var all = new List<(double T0, double T1, double Low, double Top, BlockPos Cell)>(); int y0 = (int)Math.Floor(Math.Min(a.Y, b.Y)) - 1, y1 = (int)Math.Floor(Math.Max(a.Y, b.Y)) + 6;
            for (int x = (int)Math.Floor(Math.Min(a.X, b.X)); x <= (int)Math.Floor(Math.Max(a.X, b.X)); x++) for (int z = (int)Math.Floor(Math.Min(a.Z, b.Z)); z <= (int)Math.Floor(Math.Max(a.Z, b.Z)); z++)
            {
                if (!Through(a.X, a.Z, dx, dz, x, z, x + 1, z + 1, out _, out _)) continue;
                for (int y = y0; y <= y1; y++)
                {
                    if (body.GetBlockCode(x, y, z) == null || atlas.LivePos(body.Id, x, y, z) is not { } live) continue;
                    // A rope hangs from its hook, its ring or its pulley, and not over it.
                    var block = blocks.GetBlock(live); if (block is BlockHook or BlockRing or BlockPulley && (from.Cell?.Equals(x, y, z) == true || to.Cell?.Equals(x, y, z) == true)) continue;
                    foreach (var q in block.GetCollisionBoxes(blocks, live) ?? Array.Empty<Cuboidf>())
                        if (q != null && !Holds(a, x, y, z, q) && !Holds(b, x, y, z, q) && Through(a.X, a.Z, dx, dz, x + q.X1, z + q.Z1, x + q.X2, z + q.Z2, out double t0, out double t1)) all.Add((t0, t1, y + q.Y1, y + q.Y2, new BlockPos(x, y, z, 0)));
                }
            }
            // What the line itself runs into, and whatever stands on that. Not the roof high above it.
            double At(double t) => a.Y + (b.Y - a.Y) * t; var on = all.Where(q => Math.Min(At(q.T0), At(q.T1)) < q.Top && Math.Max(At(q.T0), At(q.T1)) > q.Low).ToList(); var rest = all.Except(on).ToList();
            for (bool more = on.Count > 0; more;) { var next = rest.Where(q => on.Any(o => q.T0 < o.T1 && q.T1 > o.T0 && q.Low < o.Top + .12 && q.Top > o.Top)).ToList(); more = next.Count > 0; on.AddRange(next); rest = rest.Except(next).ToList(); }
            if (on.Count == 0 || on.Any(q => q.Cell.Y >= y1)) return bends;          // nothing in between, or a mast or a wall that no rope is thrown over
            // Pulled tight it touches only the outermost edges.
            var points = new List<(double S, double Y, BlockPos Cell)> { (0, a.Y, null), (len, b.Y, null) }; foreach (var q in on) { points.Add((Math.Max(.001, q.T0 * len - Gap), q.Top + Gap, q.Cell)); points.Add((Math.Min(len - .001, q.T1 * len + Gap), q.Top + Gap, q.Cell)); }
            var hull = new List<(double S, double Y, BlockPos Cell)>(); double Bend((double S, double Y, BlockPos) p, (double S, double Y, BlockPos) q, (double S, double Y, BlockPos) r) => (q.S - p.S) * (r.Y - p.Y) - (q.Y - p.Y) * (r.S - p.S);
            foreach (var p in points.OrderBy(p => p.S).ThenBy(p => p.Y)) { while (hull.Count > 1 && Bend(hull[^2], hull[^1], p) >= -1e-6) hull.RemoveAt(hull.Count - 1); hull.Add(p); }
            while (hull.Count - 2 > Most) { int least = 1; for (int i = 2; i < hull.Count - 1; i++) if (-Bend(hull[i - 1], hull[i], hull[i + 1]) < -Bend(hull[least - 1], hull[least], hull[least + 1])) least = i; hull.RemoveAt(least); }
            // Something else is in the way up there, a deck close above the cargo for one: then nobody gets a rope over it.
            for (int i = 1; i < hull.Count; i++) foreach (var q in rest) { double s0 = Math.Max(hull[i - 1].S, q.T0 * len), s1 = Math.Min(hull[i].S, q.T1 * len); if (s1 - s0 < .02) continue; double Y(double s) => hull[i - 1].Y + (hull[i].Y - hull[i - 1].Y) * (s - hull[i - 1].S) / (hull[i].S - hull[i - 1].S); if (Math.Max(Y(s0), Y(s1)) > q.Low + .02 && Math.Min(Y(s0), Y(s1)) < q.Top - .02) return bends; }
            foreach (var h in hull) if (h.Cell != null) bends.Add((new Vec3d(a.X + dx * h.S / len, h.Y, a.Z + dz * h.S / len), h.Cell)); return bends;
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
