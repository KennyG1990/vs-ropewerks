using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AtlasCore.Api;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace RopeWerks
{
    /// <summary>Client side of the cableways: draws rope, wheels and buckets, says what a line does, and turns clicks on buckets into deeds.</summary>
    public sealed class CableView : ModSystem, IRenderer
    {
        ICoreClientAPI capi; IClientNetworkChannel net; readonly Dictionary<Guid, Seen> lines = new(); MultiTextureMeshRef bucket, load, wheel; readonly Matrixf model = new(); RopeHint hint; (Guid Line, CableBucket Bucket) aimed; Seen planned; string plan = "";
        /// <summary>A line as it is drawn: how far it has gone round by our own clock, what a block of either side weighed when its rope was made, and a piece of rope for every span and wheel.</summary>
        sealed class Seen { public Cable Line; public double Gone, There, Home; public List<(MeshRef Mesh, Vec3d At)> Rope; public int Skin; public long Made; }

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;
        public override double ExecuteOrder() => .65;
        public double RenderOrder => .5; public int RenderRange => 256;
        public string Hint => hint?.Shown ?? "";
        public IEnumerable<Cable> Lines => lines.Values.Select(s => s.Line);
        public Cable LineAt(BlockPos p) => lines.Values.Select(s => s.Line).FirstOrDefault(l => l.Stands.Any(s => CableSystem.CellOf(s).Equals(p)));
        /// <summary>How a saddle has to be turned for the rope that lies on it.</summary>
        public float? TurnAt(BlockPos p) => turns.TryGetValue(p, out float t) ? t : null;
        /// <summary>The game draws land on a thread of its own and asks from there. So it gets a finished list each time, and never one that is being changed.</summary>
        volatile Dictionary<BlockPos, float> turns = new();
        void Turn() { var all = new Dictionary<BlockPos, float>(); foreach (var s in lines.Values) for (int i = 0; i < s.Line.Stands.Length; i++) { var r = s.Line.Right(i); all[CableSystem.CellOf(s.Line.Stands[i])] = (float)Math.Atan2(-r.Z, r.X); } turns = all; }

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api; if (RopeSystem.Rests(api)) return; net = api.Network.GetChannel("ropewerks").SetMessageHandler<CableNews>(News); api.Event.RegisterRenderer(this, EnumRenderStage.Opaque, "ropewerks-cable"); api.Event.MouseDown += Down;
            api.Event.RegisterGameTickListener(_ => Aim(), 50); api.Event.LevelFinalize += () => hint = new RopeHint(capi, "ropewerks-cablehint");
        }

        void News(CableNews n)
        {
            if (n.Which > 0) { if (lines.TryGetValue(n.Id, out var has) && n.Which <= has.Line.Buckets.Count && n.Bucket != null) { has.Line.Buckets[n.Which - 1] = n.Bucket; has.Line.Weigh(); } return; }
            if (n.Moves) { if (lines.TryGetValue(n.Id, out var s)) { (s.Line.Gone, s.Line.Speed) = (n.Gone, n.Speed); if (Math.Abs(s.Gone - n.Gone) > 3) s.Gone = n.Gone; } return; }
            var before = lines.TryGetValue(n.Id, out var old) ? old : null; if (n.Line == null) { lines.Remove(n.Id); Forget(before); Turn(); Redraw(before?.Line); return; }
            // The rope is only made again when it hangs in another way.
            var now = new Seen { Line = n.Line, Gone = before != null && Math.Abs(before.Gone - n.Line.Gone) < 3 ? before.Gone : n.Line.Gone }; if (before != null && before.Line.Flat.SequenceEqual(n.Line.Flat) && before.Line.Notch == n.Line.Notch) (now.Rope, now.Skin, now.There, now.Home) = (before.Rope, before.Skin, before.There, before.Home); else Forget(before); lines[n.Id] = now;
            if (before == null || !before.Line.Flat.SequenceEqual(n.Line.Flat)) { Turn(); Redraw(before?.Line); Redraw(n.Line); }
        }
        void Redraw(Cable l) { if (l != null) foreach (var s in l.Stands) capi.World.BlockAccessor.MarkBlockDirty(CableSystem.CellOf(s)); }
        static void Forget(Seen s) { if (s?.Rope == null) return; foreach (var (m, _) in s.Rope) m.Dispose(); s.Rope = null; }

        // ------------------------------------------------------------ laying one

        /// <summary>With a coil in the hand that is led over stands already: how the line would hang from there to the wheel or saddle one looks at.</summary>
        string Planned()
        {
            var held = capi.World.Player.InventoryManager.ActiveHotbarSlot?.Itemstack; var cells = CableLaying.Of(held); if (cells.Count == 0 || held.Collectible is not ItemCoil coil) { Forget(planned); planned = null; plan = ""; return ""; }
            var ba = capi.World.BlockAccessor; if (capi.World.Player.CurrentBlockSelection is { } sel && ba.GetBlock(sel.Position) is BlockCableWheel or BlockCableSaddle && !cells.Any(c => c.At.Equals(sel.Position)) && !CableSystem.TooSteep(cells[^1].At, sel.Position)) cells.Add((sel.Position.Copy(), ba.GetBlock(sel.Position) is BlockCableWheel)); var stands = cells.Select(c => CableSystem.StandAt(c.At, c.Wheel)).ToList(); if (stands.Count < 2) { Forget(planned); planned = null; plan = ""; return Lang.Get("ropewerks:cable-help-next"); }
            string now = string.Join(";", cells) + held.Collectible.Code + ItemCoil.StrandsOf(held); if (now != plan) { plan = now; Forget(planned); var spec = coil.SpecOf(held); var l = new Cable { KgPerBlock = spec.KgPerBlock, Breaks = spec.Breaks, Thickness = spec.Thickness, Texture = spec.Texture, Strands = ItemCoil.StrandsOf(held) }; l.SetStands(stands); planned = new Seen { Line = l }; }
            double have = 0; foreach (var name in new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName }) if (capi.World.Player.InventoryManager.GetOwnInventory(name) is { } inv) foreach (var s in inv) if (s?.Itemstack?.Collectible == coil && ItemCoil.StrandsOf(s.Itemstack) == planned.Line.Strands && ItemCoil.RopeOf(s.Itemstack) == null) have += ItemCoil.LengthOf(s.Itemstack) * s.Itemstack.StackSize;
            double deep = 0; foreach (var p in planned.Line.Pieces) deep = Math.Max(deep, planned.Line.Sag(p, planned.Line.Weight(p.Back))); return Lang.Get("ropewerks:cable-laying", stands.Count, Math.Ceiling(Cable.Takes(stands)).ToString("0"), Math.Floor(have).ToString("0"), deep.ToString("0.0"));
        }

        // ------------------------------------------------------------ drawing

        MultiTextureMeshRef Part(string shape, CollectibleObject of) { if (Shape.TryGet(capi, "ropewerks:shapes/" + shape + ".json") is not { } s || of == null) return null; MeshData m; if (of is Item i) capi.Tesselator.TesselateShape(i, s, out m); else capi.Tesselator.TesselateShape((Block)of, s, out m); return capi.Render.UploadMultiTextureMesh(m); }

        /// <summary>A tube along one piece of the loop, as it hangs.</summary>
        (MeshRef, Vec3d) Tube(Cable l, Cable.Piece p, double weight, TextureAtlasPosition tex)
        {
            const int round = 6; double sag = l.Sag(p, weight); int n = p.Round != null ? 10 : Math.Clamp((int)Math.Ceiling(p.Length * 1.5), 4, 120); var o = p.A; float thick = (float)(l.Thickness / 2);
            var m = new MeshData(4 * round * n, 6 * round * n).WithColorMaps().WithRenderpasses().WithXyzFaces(); m.Rgba = new byte[4 * round * n * 4]; m.Flags = new int[4 * round * n]; float u0 = tex.x1, u1 = tex.x2, v0 = tex.y1, v1 = tex.y2; int k = 0;
            (Vec3d At, Vec3d Side, Vec3d Up) Ring(int i) { var at = Cable.Place(p, p.Length * i / n, sag, out var a); double flat = Math.Max(1e-6, Math.Sqrt(a.X * a.X + a.Z * a.Z)); var side = new Vec3d(-a.Z / flat, 0, a.X / flat); var up = new Vec3d(-a.X * a.Y / flat, flat, -a.Z * a.Y / flat); return (at, side, up); }
            var was = Ring(0); for (int i = 0; i < n; i++)
            {
                var next = Ring(i + 1); for (int q = 0; q < round; q++)
                {
                    float a = GameMath.TWOPI * q / round, b = GameMath.TWOPI * (q + 1) / round, mid = (a + b) / 2; float nx = (float)(was.Side.X * Math.Cos(mid) + was.Up.X * Math.Sin(mid)), ny = (float)(was.Up.Y * Math.Sin(mid)), nz = (float)(was.Side.Z * Math.Cos(mid) + was.Up.Z * Math.Sin(mid)); int flags = VertexFlags.PackNormal(nx, ny, nz);
                    foreach (var (r, w, u, v) in new[] { (was, a, u0, v0), (next, a, u0, v1), (next, b, u1, v1), (was, b, u1, v0) }) m.AddVertexWithFlags((float)(r.At.X - o.X + (r.Side.X * Math.Cos(w) + r.Up.X * Math.Sin(w)) * thick), (float)(r.At.Y - o.Y + r.Up.Y * Math.Sin(w) * thick), (float)(r.At.Z - o.Z + (r.Side.Z * Math.Cos(w) + r.Up.Z * Math.Sin(w)) * thick), u, v, -1, flags);
                    m.AddIndices(new[] { k, k + 1, k + 2, k, k + 2, k + 3 }); k += 4;
                }
                was = next;
            }
            return (capi.Render.UploadMesh(m), o);
        }

        /// <summary>Whether a rope hangs so differently by now that one would see it. Making it again takes the time of a frame, and on a loaded line every bucket that comes round moves it: once in two seconds is enough.</summary>
        static bool Moved(Cable l, double w, double was, bool back) { if (Math.Abs(w / was - 1) <= .03) return false; foreach (var p in l.Pieces) if (p.Back == back && Math.Abs(l.Sag(p, w) - l.Sag(p, was)) > .05) return true; return false; }

        public void OnRenderFrame(float dt, EnumRenderStage stage)
        {
            if (lines.Count == 0 && planned == null) return; var render = capi.Render; var cam = capi.World.Player.Entity.CameraPos; bucket ??= Part("item/cablebucket", capi.World.GetItem(new AssetLocation("ropewerks:cablebucket"))); load ??= Part("item/cablebucket-load", capi.World.GetItem(new AssetLocation("ropewerks:cablebucket"))); wheel ??= Part("block/cablewheel-disc", capi.World.GetBlock(new AssetLocation("ropewerks:cablewheel")));
            render.GlDisableCullFace(); render.GlToggleBlend(true); double far = Math.Min(256, capi.World.Player.WorldData.DesiredViewDistance + 32);
            foreach (var s in planned == null ? lines.Values : lines.Values.Append(planned))
            {
                var l = s.Line; s.Gone += l.Speed * dt; l.Gone += l.Speed * dt; s.Gone += (l.Gone - s.Gone) * Math.Min(1, dt * 2); var stands = l.Stands; if (l.Off(cam) > far) continue;
                // Full buckets that change sides pull one rope down and let the other up.
                l.Weigh(); double w1 = l.Weight(false), w2 = l.Weight(true); if (s.Rope != null && capi.ElapsedMilliseconds - s.Made > 2000 && (Moved(l, w1, s.There, false) || Moved(l, w2, s.Home, true))) Forget(s);
                if (s.Rope == null) { s.Rope = new(); s.Made = capi.ElapsedMilliseconds; (s.There, s.Home) = (w1, w2); var name = new AssetLocation(l.Texture); var tex = capi.BlockTextureAtlas[name]; if (tex != null || capi.BlockTextureAtlas.GetOrInsertTexture(name, out _, out tex)) { s.Skin = tex.atlasTextureId; foreach (var p in l.Pieces) s.Rope.Add(Tube(l, p, p.Back ? w2 : w1, tex)); } }
                void Draw(object mesh, Vec3d at, double x, double y, double z, float turn)
                {
                    if (mesh == null) return; var prog = render.PreparedStandardShader((int)Math.Floor(at.X), (int)Math.Floor(at.Y), (int)Math.Floor(at.Z)); model.Identity().Translate(at.X - cam.X, at.Y - cam.Y, at.Z - cam.Z); if (turn != 0) model.RotateY(turn); model.Translate(x, y, z);
                    prog.ModelMatrix = model.Values; prog.ViewMatrix = render.CameraMatrixOriginf; prog.ProjectionMatrix = render.CurrentProjectionMatrix; if (mesh is MeshRef rope) { prog.Tex2D = s.Skin; render.RenderMesh(rope); } else render.RenderMultiTextureMesh((MultiTextureMeshRef)mesh, "tex"); prog.Stop();
                }
                // A long span is in sight with its middle when both of its ends are not.
                bool Seen(Vec3d at) => at.DistanceTo(cam) <= far; var pieces = l.Pieces; for (int i = 0; i < s.Rope.Count && i < pieces.Count; i++) if (Cable.Off(pieces[i].A, pieces[i].B, cam) <= far) Draw(s.Rope[i].Mesh, s.Rope[i].At, 0, 0, 0, 0);
                float turned = (float)(s.Gone / Cable.Radius % GameMath.TWOPI); if (s != planned) foreach (int i in new[] { 0, stands.Length - 1 }) if (Seen(stands[i])) Draw(wheel, stands[i], -.5, -BlockCableWheel.High, -.5, turned);
                foreach (var b in l.Buckets) { double u = l.Around(b.At + s.Gone); var p = l.On(u); var at = Cable.Place(p, u - p.Start, l.Sag(p, p.Back ? s.Home : s.There), out var along); if (!Seen(at)) continue; float turn = (float)Math.Atan2(along.X, along.Z); Draw(bucket, at, -.5, -Cable.Deep, -.5, turn); if (b.Kg > 0) Draw(load, at, -.5, -Cable.Deep, -.5, turn); }
            }
            render.GlEnableCullFace();
        }

        // ------------------------------------------------------------ words

        /// <summary>What a wheel or a saddle says about its line.</summary>
        public string Tell(BlockPos p)
        {
            if (LineAt(p) is not { } l) return Lang.Get("ropewerks:cable-bare"); var text = new StringBuilder(); string N(double v, string f = "0.#") => v.ToString(f, System.Globalization.CultureInfo.InvariantCulture); double deep = 0, w1 = l.Weight(false), w2 = l.Weight(true), longest = 0; foreach (var q in l.Pieces) if (q.Round == null) { deep = Math.Max(deep, l.Sag(q, q.Back ? w2 : w1)); longest = Math.Max(longest, q.Length); }
            text.AppendLine(Lang.Get("ropewerks:cable-info", Lang.Get("ropewerks:item-" + new AssetLocation(l.Kind).Path), N(l.Loop, "0"), N(deep), N(longest, "0")));
            text.AppendLine(Lang.Get("ropewerks:cable-pull", N(l.Most(out _) / 9810, "0.0"), N(l.Breaks / 9810), l.Notch + 1, Cable.Pulls.Length));
            double needs = l.Needs(l.Gear == 0 ? 1 : l.Gear); text.AppendLine(Lang.Get(needs < 0 ? "ropewerks:cable-gives" : "ropewerks:cable-needs", N(Math.Abs(needs) / 9.81, "0"), N(l.Holds(l.Gear == 0 ? 1 : l.Gear) / 9.81, "0")));
            if (l.Buckets.Count > 0) text.AppendLine(Lang.Get("ropewerks:cable-buckets", l.Buckets.Count, N(l.Buckets.Sum(b => b.Kg), "0"), N(Math.Abs(l.Speed) * 3600 / l.Loop * l.Buckets.Count, "0")));
            text.Append(l.Gear == 0 ? Lang.Get("ropewerks:cable-stands") : l.Stuck == "" ? Lang.Get("ropewerks:cable-runs", N(Math.Abs(l.Speed), "0.0")) : Stuck(l)); return text.ToString();
        }

        string Stuck(Cable l) { var w = l.Stuck.Split(' '); if (w[0] != "ground") return Lang.Get("ropewerks:cable-" + w[0]); var spawn = capi.World.DefaultSpawnPosition.AsBlockPos; return Lang.Get("ropewerks:cable-ground", int.Parse(w[1]) - spawn.X, w[2], int.Parse(w[3]) - spawn.Z); }

        // ------------------------------------------------------------ hands

        (Vec3d Eye, Vec3d Look, double Reach) Sight() { var me = capi.World.Player.Entity; var v = me.Pos.GetViewVector(); var eye = me.Pos.XYZ.Add(me.LocalEyePos.X, me.LocalEyePos.Y, me.LocalEyePos.Z); double reach = Math.Min(RopeSystem.Reach, capi.World.Player.WorldData.PickingRange + .5); if (me.BlockSelection is { HitPosition: { } h } b) reach = Math.Min(reach, b.Position.ToVec3d().Add(h).DistanceTo(eye) + .3); return (eye, new Vec3d(v.X, v.Y, v.Z), reach); }

        void Aim()
        {
            aimed = default; if (hint == null || capi.World?.Player?.Entity is not { Alive: true }) return; var laying = Planned(); if (laying != "" || lines.Count == 0) { hint.Say(laying); return; } var (eye, look, reach) = Sight(); double best = .5;
            foreach (var s in lines.Values) foreach (var b in s.Line.Buckets)
            {
                var to = s.Line.Place(b.At + s.Gone, out _).Add(0, -.95, 0) - eye; double away = to.X * look.X + to.Y * look.Y + to.Z * look.Z; if (away < .1 || away > reach + .3) continue; double beside = (to - look * away).Length(); if (beside < best) (best, aimed) = (beside, (s.Line.Id, b));
            }
            hint.Say(aimed.Bucket == null ? "" : Bucket(aimed.Bucket));
        }

        string Bucket(CableBucket b) { var goods = CableBoxes.Read(b.Goods, capi.World); return goods.Count == 0 ? Lang.Get("ropewerks:cable-bucket-empty") : Lang.Get("ropewerks:cable-bucket", string.Join(", ", goods.Select(s => s.StackSize + " " + s.GetName())), b.Kg.ToString("0")); }

        void Down(MouseEvent e)
        {
            if (e.Handled || e.Button != EnumMouseButton.Right || !capi.Input.MouseGrabbed || lines.Count == 0 || capi.World.Player?.Entity is not { Alive: true } me) return; Aim(); var held = capi.World.Player.InventoryManager.ActiveHotbarSlot; var c = me.Controls;
            if (held?.Itemstack?.Collectible.Code is { Domain: "ropewerks", Path: "cablebucket" } && !(c.ShiftKey || c.Sneak))
            {
                // The place on the rope that the eye rests on.
                var (eye, look, reach) = Sight(); (Cable Line, double At) best = default; double least = .6; foreach (var s in lines.Values) for (double t = .5; t <= reach; t += .25) { double u = s.Line.Nearest(eye + look * t, out double away); if (away < least) (least, best) = (away, (s.Line, u)); if (away > 12) t += away - 6; }
                if (best.Line == null) return; e.Handled = true; net.SendPacket(new CableDeed { Line = best.Line.Id, What = CableAct.Clamp, At = best.At }); return;
            }
            if (aimed.Bucket == null || !lines.TryGetValue(aimed.Line, out var seen)) return; e.Handled = true; bool shift = c.ShiftKey || c.Sneak; double at = seen.Line.Around(aimed.Bucket.At + seen.Gone);
            net.SendPacket(new CableDeed { Line = aimed.Line, At = at, What = held?.Empty == false ? CableAct.Put : shift ? CableAct.Unclamp : CableAct.Take, All = !shift });
        }

        public override void Dispose() { foreach (var s in lines.Values) Forget(s); lines.Clear(); Forget(planned); planned = null; bucket?.Dispose(); load?.Dispose(); wheel?.Dispose(); bucket = load = wheel = null; if (capi != null) capi.Event.UnregisterRenderer(this, EnumRenderStage.Opaque); base.Dispose(); }
    }
}
