using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using RopeWerks;
using Vintagestory.API.MathTools;

namespace RopeHands
{
    public sealed partial class Hands
    {
        // ------------------------------------------------------------ a rope between two posts, and one of its knots goes to a third

        IEnumerable<double> Knot()
        {
            foreach (var w in Site(-90, new Vec3d(.5, 0, 2.6))) yield return w;
            foreach (var w in Server(() => { foreach (var (x, z) in new[] { (0, 0), (6, 0), (6, 6) }) for (int y = 0; y < 2; y++) Set("log-placed-oak-ud", x, y, z); Give("ropewerks:coil-flax 12"); })) yield return w; yield return 1.5;
            IRope R() => Known.Ropes.FirstOrDefault(); bool Tied() => R() is { } x && x.A.Tie == RopeTie.World && x.B.Tie == RopeTie.World; foreach (var w in Take(0)) yield return w;
            foreach (var w in Use(() => At(.5, 1.5, .98), () => RopeInHand, "to tie one end")) yield return w; foreach (var w in Walk(At(6.5, 0, 2.4))) yield return w; foreach (var w in Use(() => At(6.5, 1.5, .98), Tied, "to tie the other end")) yield return w;
            Check("the rope hangs between two posts", Tied() && !RopeInHand, $"{R()?.A.Tie} and {R()?.B.Tie}"); if (!Tied()) yield break; yield return 1.5;
            // The end that is nearer to whoever stands here, wherever it is on the rope.
            Vec3d Knot2() { var x = R(); return x.PointAt(x.PointAt(0).DistanceTo(Me.Pos.XYZ) < x.PointAt(x.Length).DistanceTo(Me.Pos.XYZ) ? .05 : x.Length - .05); }
            foreach (var w in Take(5)) yield return w; for (int i = 0; i < 6; i++) { Look(Knot2()); yield return .05; } foreach (var w in Shot("k1-the-knot", true)) yield return w;
            Key("sneak", true); yield return .3; foreach (var w in Use(Knot2, () => RopeInHand, "to open the knot")) yield return w; Key("sneak", false); yield return .5; bool open = RopeInHand && R()?.A.Tie == RopeTie.World && R().A.Cell.X == x0;
            Check("Shift and a click open that knot, the end is in the hand, and the other knot holds", open, $"{R()?.A.Tie} at {R()?.A.Cell?.X - x0}, {R()?.B.Tie}, {Known.Ropes.Count} ropes"); foreach (var w in Shot("k2-in-the-hand", true)) yield return w; if (!open) yield break;
            foreach (var w in Walk(At(4.4, 0, 5.2))) yield return w; foreach (var w in Use(() => At(6.02, 1.5, 6.5), Tied, "to tie it to the third post")) yield return w; yield return 1.5; Check("and it hangs at the third post", Tied() && R().B.Cell.Z == z0 + 6 && Known.Ropes.Count == 1 && !RopeInHand && Math.Abs(R().Full - 12) < .01, $"{R()?.A.Tie} and {R()?.B.Tie}, {R()?.Full:0.0} blocks"); Look(At(3, 1, 3)); foreach (var w in Shot("k3-third-post", true)) yield return w;
        }
    }
}
