using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using ProtoBuf;
using Vintagestory.API.MathTools;

namespace RopeWerks
{
    /// <summary>A bucket on a cableway: where on the loop it is clamped, and what is in it.</summary>
    [ProtoContract]
    public sealed class CableBucket
    {
        /// <summary>Its place on the loop when the loop has not gone round at all, in blocks.</summary>
        [ProtoMember(1)] public double At;
        /// <summary>What is in it, one after the other, as the game writes stacks.</summary>
        [ProtoMember(2)] public byte[] Goods;
        /// <summary>What that weighs.</summary>
        [ProtoMember(3)] public double Kg;
    }

    /// <summary>
    /// A loop of rope over wheels and saddles, and the sums for it. Nothing here moves by itself, and nothing knows of the world: server and client work with the same numbers.
    /// The way there lies to the right of the stands, the way back to the left. All lengths are measured along the straight lines between the stands: what the sag adds is a few in a hundred.
    /// </summary>
    [ProtoContract]
    public sealed class Cable
    {
        /// <summary>From the middle of a wheel to its rope, in blocks: both ropes hang twice that apart.</summary>
        public const double Radius = .8;
        /// <summary>What the rollers take of all weight, and how much harder the tight side of a wheel can pull than the slack one before the rope slips: half a turn on wood.</summary>
        public const double Rollers = .02, Grip = 2.2;
        /// <summary>An empty bucket in kilograms, how deep it hangs below the rope, and how close two can follow each other.</summary>
        public const double Empty = 25, Deep = 1.4, Closest = 2;
        /// <summary>What the screw pulls the rope with, as a share of what it bears.</summary>
        public static readonly double[] Pulls = { .08, .15, .25, .4, .6 };
        /// <summary>A line that runs downhill by its own weight is held back to this, in blocks a second.</summary>
        public const double Governed = 2;
        const double G = 9.81;

        [ProtoMember(1)] public Guid Id;
        /// <summary>The middle of the first wheel, of every saddle and of the second wheel, at the height of the rope.</summary>
        [ProtoMember(2)] public double[] Flat = Array.Empty<double>();
        [ProtoMember(3)] public string Kind;
        [ProtoMember(4)] public int Strands = 1;
        [ProtoMember(5)] public double KgPerBlock;
        [ProtoMember(6)] public double Breaks;
        [ProtoMember(7)] public double Thickness;
        [ProtoMember(8)] public string Texture;
        /// <summary>How much rope went into it. That much comes back.</summary>
        [ProtoMember(9)] public double Rope;
        [ProtoMember(10, IsRequired = true)] public int Notch = 1;          // a nought would be left out otherwise, and then it is 1 again
        /// <summary>The lever: 0 holds it, 1 and -1 let it run one way or the other.</summary>
        [ProtoMember(11)] public int Gear;
        /// <summary>How far it has gone round, and how fast it goes, in blocks and blocks a second.</summary>
        [ProtoMember(12)] public double Gone;
        [ProtoMember(13)] public double Speed;
        [ProtoMember(14)] public List<CableBucket> Buckets = new();
        /// <summary>Why it stands still although the lever says otherwise, and where.</summary>
        [ProtoMember(15)] public string Stuck = "";
        /// <summary>Whether the shaft is at the second wheel, the one with the screw, and not at the first.</summary>
        [ProtoMember(16)] public bool DrivenAtScrew;

        /// <summary>A straight piece of the loop, or half a turn round a wheel.</summary>
        public sealed class Piece { public double Start, Length; public Vec3d A, B, Round; public bool Back; public int Span; }
        List<Piece> pieces; Vec3d[] stands; double loop, there, home; bool weighed;

        /// <summary>Buckets have gone from one side to the other, or something was put in or taken out: what a block of either side weighs is worked out again when somebody asks.</summary>
        public void Weigh() => weighed = false;

        public Vec3d[] Stands { get { if (stands is { } s) return s; s = new Vec3d[Flat.Length / 3]; for (int i = 0; i < s.Length; i++) s[i] = new Vec3d(Flat[3 * i], Flat[3 * i + 1], Flat[3 * i + 2]); return stands = s; } }
        public void SetStands(IEnumerable<Vec3d> all) { Flat = all.SelectMany(p => new[] { p.X, p.Y, p.Z }).ToArray(); stands = null; pieces = null; weighed = false; }

        /// <summary>To the right of the line at a stand, level. At a bend it lies halfway between the two directions.</summary>
        public Vec3d Right(int i)
        {
            var s = Stands; Vec3d Way(int k) { double x = s[k + 1].X - s[k].X, z = s[k + 1].Z - s[k].Z, l = Math.Max(1e-6, Math.Sqrt(x * x + z * z)); return new Vec3d(x / l, 0, z / l); }
            var a = Way(Math.Max(0, i - 1)); var b = Way(Math.Min(s.Length - 2, i)); double dx = a.X + b.X, dz = a.Z + b.Z, d = Math.Sqrt(dx * dx + dz * dz); if (d < .1) (dx, dz, d) = (b.X, b.Z, 1); return new Vec3d(-dz / d, 0, dx / d);
        }

        public List<Piece> Pieces
        {
            get
            {
                if (pieces != null) return pieces; var s = Stands; int n = s.Length - 1; var all = new List<Piece>(); double at = 0; if (n < 1) return pieces = all;
                Vec3d On(int i, bool back) => s[i] + Right(i) * (back ? -Radius : Radius);
                void Add(Piece p) { p.Start = at; at += p.Length; all.Add(p); }
                for (int i = 0; i < n; i++) { var a = On(i, false); var b = On(i + 1, false); Add(new Piece { A = a, B = b, Length = a.DistanceTo(b), Span = i }); }
                Add(new Piece { A = On(n, false), B = On(n, true), Round = s[n], Length = Math.PI * Radius, Span = n });
                for (int i = n; i > 0; i--) { var a = On(i, true); var b = On(i - 1, true); Add(new Piece { A = a, B = b, Length = a.DistanceTo(b), Back = true, Span = i - 1 }); }
                Add(new Piece { A = On(0, true), B = On(0, false), Round = s[0], Length = Math.PI * Radius, Back = true, Span = 0 }); loop = at; return pieces = all;
            }
        }

        public double Loop => Pieces.Count == 0 ? 0 : loop;
        public double Around(double u) { double l = Loop; return l <= 0 ? 0 : ((u % l) + l) % l; }
        /// <summary>Where on the loop a bucket is now.</summary>
        public double Now(CableBucket b) => Around(b.At + Gone);

        // ------------------------------------------------------------ the sums

        /// <summary>What the screw pulls each of the two ropes with, in newtons.</summary>
        public double Pull => Pulls[Math.Clamp(Notch, 0, Pulls.Length - 1)] * Breaks;

        /// <summary>What a block of the way there or of the way back weighs, rope and buckets together, in newtons. Buckets count as if they were spread evenly over their side.</summary>
        public double Weight(bool back)
        {
            if (weighed) return back ? home : there; double l1 = 0, l2 = 0, kg1 = 0, kg2 = 0; foreach (var p in Pieces) if (p.Round == null) { if (p.Back) l2 += p.Length; else l1 += p.Length; }
            foreach (var b in Buckets) if (On(Now(b)).Back) kg2 += Empty + b.Kg; else kg1 += Empty + b.Kg; there = (KgPerBlock + kg1 / Math.Max(.1, l1)) * G; home = (KgPerBlock + kg2 / Math.Max(.1, l2)) * G; weighed = true; return back ? home : there;
        }
        public Piece On(double u) { var all = Pieces; int lo = 0, hi = all.Count - 1; while (lo < hi) { int mid = (lo + hi + 1) / 2; if (all[mid].Start <= u) lo = mid; else hi = mid - 1; } return all[lo]; }

        /// <summary>What pulls the rope at some height. The screw is at the last wheel, and what hangs below or above that comes off or on top.</summary>
        double PullAt(double height, double weight) => Math.Max(Pull * .02, Pull + weight * (height - Stands[^1].Y));

        /// <summary>A rope that is pulled with less than three quarters of what it weighs does not hold itself up any more, whatever its shape. Then it hangs a third of its span deep, and more with every bucket.</summary>
        const double Slackest = 1.3255, Deepest = .3376;

        /// <summary>
        /// How deep a straight piece hangs in its middle: as deep as a chain. Lightly loaded that is weight * length² / (8 * pull). Heavily loaded it is more, because the pull in its middle is less than at its ends.
        /// The share of the pull that is left in the middle solves share * cosh(q / 2 / share) = 1, with q for weight * length / pull. The root comes close to it: half a hundredth in the sag.
        /// </summary>
        public double Sag(Piece p, double weight)
        {
            if (p.Round != null || p.Length <= 0) return 0; double q = weight * p.Length / PullAt((p.A.Y + p.B.Y) / 2, weight); if (q < 1e-6) return 0; if (q > Slackest) return Deepest * p.Length * q / Slackest;
            double left = .5524 + .4476 * Math.Sqrt(1 - q * q / (Slackest * Slackest)); return p.Length * left / q * (Math.Cosh(q / 2 / left) - 1);
        }

        /// <summary>What has to pull at the driven wheel so that the loop runs that way, in newtons. Below nothing the line pulls by itself: more goes down than up.</summary>
        public double Needs(int way)
        {
            double there = 0, home = 0; foreach (var p in Pieces) if (p.Round == null) { if (p.Back) home += p.Length; else there += p.Length; }
            double w1 = Weight(false), w2 = Weight(true); return way * (w2 - w1) * (Stands[0].Y - Stands[^1].Y) + Rollers * (w1 * there + w2 * home);
        }

        /// <summary>What the driven wheel can pull before the rope slips on it. At the screw the drive takes from one side what it gives the other.</summary>
        public double Holds(int way)
        {
            if (DrivenAtScrew) return 2 * Pull * (Grip - 1) / (Grip + 1);
            double slack = Math.Min(PullAt(Stands[0].Y, Weight(false)), PullAt(Stands[0].Y, Weight(true))); return slack * (Grip - 1);
        }

        /// <summary>The hardest pull anywhere in the rope, and at which stand.</summary>
        public double Most(out int where)
        {
            double w = Math.Max(Weight(false), Weight(true)), most = 0; where = 0; var s = Stands; for (int i = 0; i < s.Length; i++) { double t = PullAt(s[i].Y, w); if (t > most) (most, where) = (t, i); }
            return most + (Gear == 0 ? 0 : Math.Max(0, Needs(Gear)));
        }

        /// <summary>A place on the loop as it hangs, and which way it runs there.</summary>
        public Vec3d Place(double u, out Vec3d along) { var p = On(u = Around(u)); return Place(p, u - p.Start, p.Round != null ? 0 : Sag(p, Weight(p.Back)), out along); }

        public static Vec3d Place(Piece p, double far, double sag, out Vec3d along)
        {
            double t = p.Length <= 0 ? 0 : Math.Clamp(far / p.Length, 0, 1);
            if (p.Round is { } c)
            {
                // Half a turn from A over the far side of the wheel to B.
                double x = p.A.X - c.X, z = p.A.Z - c.Z, a = Math.PI * t, cos = Math.Cos(a), sin = Math.Sin(a); var at = new Vec3d(c.X + x * cos + z * sin, c.Y, c.Z + z * cos - x * sin); along = new Vec3d((z * cos - x * sin) / Radius, 0, (-x * cos - z * sin) / Radius); return at;
            }
            double dx = p.B.X - p.A.X, dy = p.B.Y - p.A.Y, dz = p.B.Z - p.A.Z, l = Math.Max(1e-6, p.Length); along = new Vec3d(dx / l, (dy - 4 * sag * (1 - 2 * t)) / l, dz / l);
            return new Vec3d(p.A.X + dx * t, p.A.Y + dy * t - 4 * sag * t * (1 - t), p.A.Z + dz * t);
        }

        /// <summary>The place on the loop that is nearest to a point, and how far away it is.</summary>
        public double Nearest(Vec3d to, out double away)
        {
            double best = 0; away = double.MaxValue; double w1 = Weight(false), w2 = Weight(true);
            foreach (var p in Pieces) { double sag = Sag(p, p.Back ? w2 : w1); int n = Math.Max(4, (int)Math.Ceiling(p.Length * 4)); for (int i = 0; i <= n; i++) { double d = Place(p, p.Length * i / n, sag, out _).DistanceTo(to); if (d < away) (away, best) = (d, Around(p.Start + p.Length * i / n)); } }
            return best;
        }

        /// <summary>How far something is from the line, seen from above. Quick, and never more than it really is.</summary>
        public double Off(Vec3d at) { double best = double.MaxValue; var s = Stands; for (int i = 1; i < s.Length; i++) best = Math.Min(best, Off(s[i - 1], s[i], at)); return best; }
        public static double Off(Vec3d a, Vec3d b, Vec3d at) { double dx = b.X - a.X, dz = b.Z - a.Z, l = dx * dx + dz * dz, t = l < 1e-9 ? 0 : Math.Clamp(((at.X - a.X) * dx + (at.Z - a.Z) * dz) / l, 0, 1), x = a.X + dx * t - at.X, z = a.Z + dz * t - at.Z; return Math.Sqrt(x * x + z * z); }

        /// <summary>How much rope a line over these stands takes: there and back, round both wheels, and a hundredth for the sag.</summary>
        public static double Takes(IReadOnlyList<Vec3d> stands) { double way = 0; for (int i = 1; i < stands.Count; i++) way += stands[i].DistanceTo(stands[i - 1]); return Math.Ceiling((2 * way * 1.01 + 2 * Math.PI * Radius) * 10) / 10; }
    }
}
