using System;
using AtlasCore.Api;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RopeWerks
{
    /// <summary>Draws what turns: the drum with its crank, and the rope on it, thicker the more there is. How far it has turned follows from how much rope is out, so everybody sees the same.</summary>
    internal sealed class WinchView : IRenderer
    {
        const float Axle = 9 / 16f, Core = 2.2f / 16f, Rim = 5.6f / 16f, Half = 4.4f / 16f;
        readonly ICoreClientAPI capi; readonly WinchEntity winch; MeshRef drum, crank, coil, lever, screw; readonly Matrixf model = new(), sun = new(); string wound = ""; float looked; bool through; int step = -1; float angle, lean, twist = float.NaN;

        internal static float DrumAngle(double length) => (float)((length / (Core + .06f)) % GameMath.TWOPI);

        public WinchView(ICoreClientAPI capi, WinchEntity winch)
        {
            (this.capi, this.winch) = (capi, winch);
            var shape = Shape.TryGet(capi, "ropewerks:shapes/block/winch-drum.json"); if (shape == null) return;
            capi.Tesselator.TesselateShape(winch.Block, shape, out var mesh); drum = capi.Render.UploadMesh(mesh);
            if (Shape.TryGet(capi, "ropewerks:shapes/block/winch-crank.json") is { } arm) { capi.Tesselator.TesselateShape(winch.Block, arm, out mesh); crank = capi.Render.UploadMesh(mesh); }
            MeshRef Part(string name) { if (Shape.TryGet(capi, "ropewerks:shapes/block/winch-" + name + ".json") is not { } s) return null; capi.Tesselator.TesselateShape(winch.Block, s, out var m); return capi.Render.UploadMesh(m); }
            lever = Part("lever"); screw = Part("screw");
            capi.Event.RegisterRenderer(this, EnumRenderStage.Opaque, "ropewerks-winch");
            foreach (var s in new[] { EnumRenderStage.ShadowFar, EnumRenderStage.ShadowNear }) capi.Event.RegisterRenderer(this, s, "ropewerks-winch");
        }

        public double RenderOrder => .5;
        public int RenderRange => 32;

        /// <summary>A roll of rope between the rims, as wide as they stand apart.</summary>
        void Wind(IRope r)
        {
            double share = Math.Clamp((r.Full - r.Length) / ItemCoil.Longest * Math.Sqrt(r.Spec.Thickness / .07), 0, 1); int now = r.Full - r.Length < .3 ? 0 : 1 + (int)Math.Round(share * 11);
            if (now == step && wound == r.Spec.Texture) return;
            (step, wound) = (now, r.Spec.Texture); coil?.Dispose(); coil = null; if (now == 0) return;
            var pos = capi.BlockTextureAtlas[new AssetLocation(r.Spec.Texture)]; if (pos == null && !capi.BlockTextureAtlas.GetOrInsertTexture(new AssetLocation(r.Spec.Texture), out _, out pos)) return;
            float thick = Core + (Rim - .4f / 16 - Core) * (float)Math.Sqrt(now / 12.0); const int round = 12, turns = 5; var m = new MeshData(4 * round * turns, 6 * round * turns).WithColorMaps().WithRenderpasses().WithXyzFaces(); m.Rgba = new byte[4 * round * turns * 4]; m.Flags = new int[4 * round * turns];
            float u0 = pos.x1, u1 = pos.x2, v0 = pos.y1, v1 = pos.y2; int n = 0;
            for (int t = 0; t < turns; t++) for (int i = 0; i < round; i++)
            {
                float x0 = .5f - Half + 2 * Half * t / turns, x1 = .5f - Half + 2 * Half * (t + 1) / turns, a = GameMath.TWOPI * i / round, b = GameMath.TWOPI * (i + 1) / round, mid = (a + b) / 2;
                int flags = VertexFlags.PackNormal(0, MathF.Cos(mid), MathF.Sin(mid));
                foreach (var (x, q, u, v) in new[] { (x0, a, u0, v0), (x1, a, u1, v0), (x1, b, u1, v0 + (v1 - v0) * .5f), (x0, b, u0, v0 + (v1 - v0) * .5f) }) m.AddVertexWithFlags(x, Axle + MathF.Cos(q) * thick, .5f + MathF.Sin(q) * thick, u, v, -1, flags);
                m.AddIndices(new[] { n, n + 1, n + 2, n, n + 2, n + 3 }); n += 4;
            }
            coil = capi.Render.UploadMesh(m);
        }

        public void OnRenderFrame(float dt, EnumRenderStage stage)
        {
            if (drum == null) return;
            // Where an axle runs on to the next winch there is no room for a crank.
            if ((looked -= dt) < 0) { looked = .5f; through = winch.Power is { Through: true }; }
            bool handle = crank != null && !through; var r = winch.Rope; var pos = winch.Pos; bool shadow = stage != EnumRenderStage.Opaque;
            if (!shadow)
            {
                if (r != null) { Wind(r); angle = DrumAngle(r.Length); }
                else if (coil != null) { coil.Dispose(); coil = null; step = -1; }
            }
            // The lever goes over within a moment, and so does the screw.
            if (!shadow) { float to = winch.Gear * 34 * GameMath.DEG2RAD, by = winch.Notch * 67.5f * GameMath.DEG2RAD, go = Math.Min(1, dt * 9); lean += (to - lean) * go; twist = float.IsNaN(twist) ? by : twist + (by - twist) * go; }
            float turn = (winch.Block.Variant["side"]) switch { "east" => 270, "south" => 180, "west" => 90, _ => 0 } * GameMath.DEG2RAD;
            var render = capi.Render; var cam = capi.World.Player.Entity.CameraPos;
            Matrixf Stand() => model.Identity().Translate(pos.X - cam.X, pos.InternalY - cam.Y, pos.Z - cam.Z).Translate(.5f, 0, .5f).RotateY(turn).Translate(-.5f, 0, -.5f);
            Matrixf Lever() => Stand().Translate(0, 11.4f / 16, .5f).RotateX(lean).Translate(0, -11.4f / 16, -.5f); Matrixf Turned() => Stand().Translate(2.1f / 16, 0, .5f).RotateY(twist).Translate(-2.1f / 16, 0, -.5f);
            model.Identity().Translate(pos.X - cam.X, pos.InternalY - cam.Y, pos.Z - cam.Z).Translate(.5f, Axle, .5f).RotateY(turn).RotateX(-angle).Translate(-.5f, -Axle, -.5f);
            if (shadow)
            {
                var dark = render.CurrentActiveShader; dark.UniformMatrix("mvpMatrix", sun.Set(render.CurrentProjectionMatrix).Mul(render.CurrentModelviewMatrix).Mul(model.Values).Values); dark.BindTexture2D("tex2d", capi.BlockTextureAtlas.AtlasTextures[0].TextureId, 0);
                render.RenderMesh(drum); if (handle) render.RenderMesh(crank); if (coil != null) render.RenderMesh(coil);
                foreach (var (part, at) in new[] { (lever, 0), (screw, 1) }) if (part != null) { if (at == 0) Lever(); else Turned(); dark.UniformMatrix("mvpMatrix", sun.Set(render.CurrentProjectionMatrix).Mul(render.CurrentModelviewMatrix).Mul(model.Values).Values); render.RenderMesh(part); }
                return;
            }
            render.GlDisableCullFace(); render.GlToggleBlend(true);
            try
            {
                var prog = render.PreparedStandardShader(pos.X, pos.Y, pos.Z); prog.Tex2D = capi.BlockTextureAtlas.AtlasTextures[0].TextureId; prog.ModelMatrix = model.Values; prog.ViewMatrix = render.CameraMatrixOriginf; prog.ProjectionMatrix = render.CurrentProjectionMatrix;
                render.RenderMesh(drum); if (handle) render.RenderMesh(crank); if (coil != null) render.RenderMesh(coil);
                if (lever != null) { prog.ModelMatrix = Lever().Values; render.RenderMesh(lever); }
                if (screw != null) { prog.ModelMatrix = Turned().Values; render.RenderMesh(screw); }
                prog.Stop();
            }
            finally
            {
                render.GlEnableCullFace();
            }
        }

        public void Dispose()
        {
            foreach (var s in new[] { EnumRenderStage.Opaque, EnumRenderStage.ShadowFar, EnumRenderStage.ShadowNear }) capi.Event.UnregisterRenderer(this, s);
            drum?.Dispose(); crank?.Dispose(); coil?.Dispose(); lever?.Dispose(); screw?.Dispose(); drum = crank = coil = lever = screw = null;
        }
    }
}
