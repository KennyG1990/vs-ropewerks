using System;
using Cairo;
using Vintagestory.API.Client;

namespace RealRopes
{
    /// <summary>The pictures in the rigging manual: loads on ropes, and somebody who gives hand signals. Drawn, so that they are sharp at any size and need no words.</summary>
    static class RiggingArt
    {
        static readonly double[] Panel = { .07, .055, .045, .55 }, Ink = { .93, .86, .72, 1 }, Faint = { .93, .86, .72, .4 }, Rope = { .83, .68, .42, 1 }, Wood = { .45, .32, .2, 1 }, Stone = { .47, .48, .5, 1 }, Good = { .55, .78, .42, 1 }, Bad = { .9, .42, .28, 1 }, Move = { .38, .77, .86, 1 };

        /// <summary>One picture into a square of size s, everything measured in parts of it.</summary>
        internal sealed class Page
        {
            readonly Context c; public Page(Context c) => this.c = c;
            void Set(double[] col) => c.SetSourceRGBA(col[0], col[1], col[2], col[3]);
            public void Line(double[] col, double w, params double[] p) { c.NewPath(); c.MoveTo(p[0], p[1]); for (int i = 2; i < p.Length; i += 2) c.LineTo(p[i], p[i + 1]); c.LineWidth = w; Set(col); c.Stroke(); }
            public void Fill(double[] col, params double[] p) { c.NewPath(); c.MoveTo(p[0], p[1]); for (int i = 2; i < p.Length; i += 2) c.LineTo(p[i], p[i + 1]); c.ClosePath(); Set(col); c.Fill(); }
            public void Dot(double[] col, double x, double y, double r) { c.NewPath(); c.Arc(x, y, r, 0, Math.PI * 2); Set(col); c.Fill(); }
            public void Ring(double[] col, double w, double x, double y, double r, double from = 0, double to = 360) { c.NewPath(); c.Arc(x, y, r, from * Math.PI / 180, to * Math.PI / 180); c.LineWidth = w; Set(col); c.Stroke(); }
            public void Arrow(double[] col, double w, double x1, double y1, double x2, double y2) { double a = Math.Atan2(y2 - y1, x2 - x1), h = w * 3.2; Line(col, w, x1, y1, x2 - Math.Cos(a) * h * .8, y2 - Math.Sin(a) * h * .8); Fill(col, x2, y2, x2 - h * Math.Cos(a - .5), y2 - h * Math.Sin(a - .5), x2 - h * Math.Cos(a + .5), y2 - h * Math.Sin(a + .5)); }
            public void Words(string s, double x, double y, double size, double[] col) { c.SelectFontFace(GuiStyle.StandardFontName, FontSlant.Normal, FontWeight.Bold); c.SetFontSize(size); var e = c.TextExtents(s); Set(col); c.MoveTo(x - e.Width / 2 - e.XBearing, y - e.Height / 2 - e.YBearing); c.ShowText(s); }
            public void Tick(double x, double y, double r, bool good) { if (good) Line(Good, r * .4, x - r, y, x - r * .3, y + r * .7, x + r, y - r * .8); else { Line(Bad, r * .4, x - r * .8, y - r * .8, x + r * .8, y + r * .8); Line(Bad, r * .4, x - r * .8, y + r * .8, x + r * .8, y - r * .8); } }
            public void Hook(double x, double y) { Line(Ink, .014, x, y - .07, x, y - .02); Ring(Ink, .014, x, y, .02); }
            /// <summary>A load of planks with its middle at x, y, turned by some degrees, and perhaps a stone at its left end.</summary>
            public void Load(double x, double y, double w, double h, double turn = 0, bool stone = false)
            {
                c.Save(); c.Translate(x, y); c.Rotate(turn * Math.PI / 180); Fill(Wood, -w / 2, -h / 2, w / 2, -h / 2, w / 2, h / 2, -w / 2, h / 2); for (double k = -w / 2 + h; k < w / 2 - .01; k += h) Line(new[] { 0, 0, 0, .35 }, .006, k, -h / 2, k, h / 2);
                if (stone) Fill(Stone, -w / 2, -h / 2, -w / 2 + h, -h / 2, -w / 2 + h, h / 2, -w / 2, h / 2); c.Restore();
            }
            public (double X, double Y) At(double x, double y, double turn, double dx, double dy) { double a = turn * Math.PI / 180; return (x + dx * Math.Cos(a) - dy * Math.Sin(a), y + dx * Math.Sin(a) + dy * Math.Cos(a)); }
            public void Weight(double x, double y) { Dot(Ink, x, y, .022); c.NewPath(); c.MoveTo(x, y); c.Arc(x, y, .017, 0, Math.PI / 2); c.ClosePath(); c.MoveTo(x, y); c.Arc(x, y, .017, Math.PI, Math.PI * 1.5); c.ClosePath(); Set(new[] { .07, .055, .045, 1 }); c.Fill(); }
        }

        static void Draw(Context c, double x, double y, double s, Action<Page> what)
        {
            c.Save(); c.Translate(x, y); c.Scale(s, s); c.LineCap = LineCap.Round; c.LineJoin = LineJoin.Round;
            const double r = .04; c.NewPath(); c.Arc(1 - r, r, r, -Math.PI / 2, 0); c.Arc(1 - r, 1 - r, r, 0, Math.PI / 2); c.Arc(r, 1 - r, r, Math.PI / 2, Math.PI); c.Arc(r, r, r, Math.PI, Math.PI * 1.5); c.ClosePath(); c.SetSourceRGBA(Panel[0], Panel[1], Panel[2], Panel[3]); c.Fill();
            what(new Page(c)); c.Restore();
        }

        // ------------------------------------------------------------ loads

        static void Angles(Page p)
        {
            int i = 0; foreach (var (deg, times, good) in new[] { (60, "1.15", true), (45, "1.4", true), (30, "2", true), (15, "3.9", false) })
            {
                double x = i % 2 * .5 + .25, y = i / 2 * .5 + .36, half = .15, high = half * Math.Tan(deg * Math.PI / 180); i++;
                p.Load(x, y + .03, half * 2, .06); p.Line(Rope, .012, x - half, y, x, y - high, x + half, y); p.Hook(x, y - high - .02); p.Ring(Faint, .006, x - half, y, .07, -deg, 0); p.Words(deg + "°", x - .085, y + .098, .045, Ink); p.Words("× " + times, x + .06, y + .098, .05, good ? Good : Bad);
            }
        }

        static void Diagonal(Page p)
        {
            // the load from above, with the line from corner to corner, and beside it one rope of the same length
            p.Fill(Wood, .1, .2, .5, .2, .5, .6, .1, .6); foreach (double k in new[] { .2, .3, .4 }) p.Line(new[] { 0, 0, 0, .35 }, .006, k, .2, k, .6); p.Line(Move, .014, .1, .2, .5, .6); foreach (var (x, y) in new[] { (.1, .2), (.5, .2), (.5, .6), (.1, .6) }) p.Dot(Rope, x, y, .018);
            double len = .4 * Math.Sqrt(2), at = .72; double hx = at + .0, foot = at - len / 2, up = len * Math.Sin(Math.PI / 3); p.Load(at, .9, len * .92, .05); p.Line(Rope, .012, foot + .02, .875, hx, .875 - up, hx + len / 2 - .02, .875); p.Line(Move, .014, foot + .02, .875, hx, .875 - up); p.Hook(hx, .875 - up - .02); p.Words("60°", foot + .13, .84, .045, Ink);
        }

        static void Balance(Page p)
        {
            // left: the hook over the middle of the load. right: over its weight
            { double x = .25, y = .62, turn = -17; var a = p.At(x, y, turn, -.19, -.035); var b = p.At(x, y, turn, .19, -.035); p.Load(x, y, .38, .07, turn, true); var w = p.At(x, y, turn, -.09, 0); double hx = w.X, hy = .22; p.Line(Faint, .006, hx, hy, hx, w.Y); p.Line(Rope, .012, a.X, a.Y, hx, hy, b.X, b.Y); p.Hook(hx, hy - .02); p.Weight(w.X, w.Y); p.Tick(.25, .9, .035, false); }
            { double x = .76, y = .62; p.Load(x, y, .38, .07, 0, true); double wx = x - .09; p.Line(Faint, .006, wx, .22, wx, y); p.Line(Rope, .012, x - .19, y - .035, wx, .22, x + .19, y - .035); p.Hook(wx, .2); p.Weight(wx, y); p.Tick(.76, .9, .035, true); }
            p.Line(Faint, .004, .5, .1, .5, .92);
        }

        static void Foot(Page p)
        {
            { p.Fill(Wood, .2, .42, .3, .42, .3, .8, .2, .8); p.Fill(Stone, .2, .42, .3, .42, .3, .52, .2, .52); p.Line(Rope, .012, .2, .77, .16, .4, .25, .17, .34, .4, .3, .77); p.Hook(.25, .15); p.Weight(.25, .53); p.Ring(Bad, .012, .25, .6, .19, 200, 250); p.Ring(Bad, .012, .25, .6, .19, 20, 70); p.Tick(.25, .92, .03, false); }
            { p.Fill(Wood, .7, .42, .8, .42, .8, .8, .7, .8); p.Fill(Stone, .7, .42, .8, .42, .8, .52, .7, .52); p.Line(Rope, .012, .7, .43, .75, .17, .8, .43); p.Hook(.75, .15); p.Weight(.75, .53); p.Tick(.75, .92, .03, true); }
            p.Line(Faint, .004, .5, .1, .5, .92);
        }

        static void Hitches(Page p)
        {
            // straight, under the load and back, round it and through its own eye
            p.Line(Rope, .014, .18, .2, .18, .56); p.Hook(.18, .18); p.Fill(Wood, .08, .56, .28, .56, .28, .76, .08, .76); p.Words("× 1", .18, .88, .055, Good);
            p.Hook(.5, .18); p.Fill(Wood, .4, .56, .6, .56, .6, .76, .4, .76); p.Line(Rope, .014, .5, .2, .392, .55, .392, .768, .608, .768, .608, .55, .5, .2); p.Words("× 2", .5, .88, .055, Good);
            p.Hook(.82, .18); p.Dot(Wood, .82, .66, .1); p.Ring(Rope, .014, .82, .66, .106); p.Line(Rope, .014, .82, .2, .82, .5, .75, .575); p.Ring(Rope, .014, .815, .53, .022); p.Words("× ¾", .82, .88, .055, Good);
        }

        static void Two(Page p)
        {
            { p.Load(.26, .62, .4, .07, 24); p.Line(Rope, .012, .19, .545, .22, .2, .245, .68); p.Hook(.22, .18); p.Tick(.26, .9, .035, false); }
            { p.Load(.75, .62, .4, .07); foreach (double x in new[] { .64, .86 }) p.Line(Rope, .012, x, .66, x, .58, .75, .2); p.Line(Rope, .012, .64, .66, .665, .66); p.Line(Rope, .012, .86, .66, .835, .66); p.Hook(.75, .18); p.Tick(.75, .9, .035, true); }
            p.Line(Faint, .004, .5, .1, .5, .92);
        }

        static void Trail(Page p)
        {
            foreach (double y in new[] { .12, .22 }) p.Arrow(Move, .01, .1, y, .24, y);
            p.Line(Rope, .012, .3, .18, .34, .74); p.Hook(.3, .16); p.Fill(Stone, .29, .74, .4, .75, .39, .86, .28, .85); p.Line(Faint, .006, .3, .18, .3, .92);
            p.Line(Rope, .012, .56, .18, .74, .56); p.Hook(.56, .16); p.Line(Faint, .006, .56, .18, .56, .92); p.Line(Ink, .012, .67, .6, .82, .53, .89, .68, .74, .75, .67, .6); p.Line(Faint, .008, .67, .6, .89, .68); p.Line(Faint, .008, .82, .53, .74, .75);
        }

        // ------------------------------------------------------------ hand signals

        /// <summary>Somebody seen from the front. Arms from shoulder over elbow to hand, given for the picture's left and right.</summary>
        static void Man(Page p, double[] left, double[] right)
        {
            p.Dot(Ink, .5, .27, .065); p.Line(Ink, .05, .5, .4, .5, .62); p.Line(Ink, .04, .5, .62, .43, .9); p.Line(Ink, .04, .5, .62, .57, .9);
            p.Line(Ink, .036, .46, .4, left[0], left[1], left[2], left[3]); p.Line(Ink, .036, .54, .4, right[0], right[1], right[2], right[3]); p.Dot(Rope, left[2], left[3], .03); p.Dot(Rope, right[2], right[3], .03);
        }
        static double[] A(params double[] p) => p;
        static readonly (string Name, Action<Page> Draw)[] Signals =
        {
            ("hover", p => Man(p, A(.3, .4, .13, .4), A(.7, .4, .87, .4))),
            ("up", p => { Man(p, A(.3, .4, .15, .37), A(.7, .4, .85, .37)); p.Arrow(Move, .018, .14, .32, .14, .16); p.Arrow(Move, .018, .86, .32, .86, .16); }),
            ("down", p => { Man(p, A(.3, .4, .15, .43), A(.7, .4, .85, .43)); p.Arrow(Move, .018, .14, .49, .14, .65); p.Arrow(Move, .018, .86, .49, .86, .65); }),
            ("forward", p => { Man(p, A(.36, .42, .33, .27), A(.64, .42, .67, .27)); p.Ring(Move, .018, .2, .33, .09, 90, 250); p.Arrow(Move, .018, .175, .245, .25, .235); p.Ring(Move, .018, .8, .33, .09, -70, 90); p.Arrow(Move, .018, .825, .245, .75, .235); }),
            ("back", p => { Man(p, A(.38, .5, .34, .62), A(.62, .5, .66, .62)); p.Arrow(Move, .018, .27, .62, .2, .42); p.Arrow(Move, .018, .73, .62, .8, .42); }),
            ("right", p => { Man(p, A(.34, .3, .4, .15), A(.7, .4, .87, .4)); p.Ring(Move, .018, .5, .3, .24, 240, 300); p.Arrow(Move, .018, .6, .08, .68, .14); }),
            ("left", p => { Man(p, A(.3, .4, .13, .4), A(.66, .3, .6, .15)); p.Ring(Move, .018, .5, .3, .24, 240, 300); p.Arrow(Move, .018, .4, .08, .32, .14); }),
            ("hookup", p => { Man(p, A(.38, .28, .45, .1), A(.63, .33, .56, .19)); p.Arrow(Move, .018, .3, .3, .3, .12); p.Arrow(Move, .018, .7, .12, .7, .3); p.Line(Faint, .01, .505, .02, .505, .18); }),
            ("clear", p => { Man(p, A(.37, .29, .39, .14), A(.6, .53, .62, .66)); p.Ring(Move, .018, .39, .12, .09, 20, 330); p.Arrow(Move, .018, .5, .13, .66, .07); }),
            ("land", p => Man(p, A(.43, .53, .57, .66), A(.57, .53, .43, .66))),
            ("stop", p => Man(p, A(.38, .27, .57, .1), A(.62, .27, .43, .1))),
            ("release", p => { Man(p, A(.4, .52, .6, .5), A(.64, .44, .78, .4)); p.Arrow(Move, .018, .66, .49, .88, .49); p.Arrow(Move, .018, .88, .54, .66, .54); }),
        };

        public static void Register(ICoreClientAPI capi)
        {
            void Add(string name, Action<Page> what) => capi.Gui.Icons.CustomIcons["realropes-" + name] = (c, x, y, w, h, _) => Draw(c, x, y, Math.Min(w, h), what);
            foreach (var (name, what) in Pictures) Add(name, what);
        }
        static readonly (string, Action<Page>)[] Drawings = { ("angles", Angles), ("diagonal", Diagonal), ("balance", Balance), ("foot", Foot), ("hitches", Hitches), ("two", Two), ("trail", Trail) };
        internal static System.Collections.Generic.IEnumerable<(string Name, Action<Page> Draw)> Pictures { get { foreach (var d in Drawings) yield return d; foreach (var (n, d) in Signals) yield return ("signal-" + n, d); } }
        /// <summary>For whoever wants to see them without the game.</summary>
        internal static void Paint(Context c, string name, double x, double y, double s) { foreach (var (n, d) in Pictures) if (n == name) Draw(c, x, y, s, d); }
    }
}
