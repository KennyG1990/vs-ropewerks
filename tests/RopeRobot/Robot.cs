using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AtlasCore.Api;
using HarmonyLib;
using RopeWerks;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RopeRobot
{
    /// <summary>
    /// Works RopeWerks the way a player does, on a server without players: /ropetest tie,ring. The physics is stepped from here, so many seconds of it at a time, and does not wait for the clock.
    /// What only happens by itself (axles, blocks that settle) gets real time with a yield.
    /// </summary>
    public sealed partial class Robot : ModSystem
    {
        const double G = 9.81;
        ICoreServerAPI sapi; IAtlasPhysicsApi atlas; RopeSystem ropes; IBlockAccessor ba;
        Action<float> physics, hands; MethodInfo deed; IEnumerator<double> work; double wait, clock; int good, bad, step;
        /// <summary>The middle of the plot of the part that runs, on top of the ground. Every part has its own.</summary>
        BlockPos o;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        public override double ExecuteOrder() => 2;

        /// <summary>What Kin and Craft leaves behind for a mod that somebody has switched off: a name for the code, and a word for the recipes.</summary>
        public override void StartPre(ICoreAPI api)
        {
            if (Environment.GetEnvironmentVariable("ROPE_TEST") != "1" || api.Side != EnumAppSide.Server) return; bool off = Environment.GetEnvironmentVariable("ROPE_RESTS") == "1";
            if (off) api.ObjectCache["villagers.off"] = new[] { "ropewerks" }; api.World.Config.SetString("villagersOff-ropewerks", off ? "true" : "false");
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            if (Environment.GetEnvironmentVariable("ROPE_TEST") != "1") return;
            sapi = api; ba = api.World.BlockAccessor;
            api.ChatCommands.Create("ropetest").WithDescription("Checks RopeWerks").RequiresPrivilege(Privilege.controlserver).WithArgs(api.ChatCommands.Parsers.Word("parts")).HandleWith(a =>
            {
                atlas = (IAtlasPhysicsApi)api.ObjectCache["atlasphysics.api"]; ropes = api.ModLoader.GetModSystem<RopeSystem>();
                var sys = api.ModLoader.Systems.First(m => m.GetType().Name == "AtlasPhysicsModSystem"); T Call<T>(object on, string name) where T : Delegate => (T)Delegate.CreateDelegate(typeof(T), on, AccessTools.Method(on.GetType(), name));
                physics = Call<Action<float>>(sys, "OnServerTick"); hands = Call<Action<float>>(ropes, "Hands"); deed = AccessTools.Method(typeof(RopeSystem), "Do");
                Guests.Hook(api); Clock.Hook(api); work = All(((string)a[0]).Split(',')).GetEnumerator(); api.Event.RegisterGameTickListener(Go, 20); return TextCommandResult.Success("begun");
            });
        }

        void Go(float dt)
        {
            if (work == null || (wait -= dt) > 0) return;
            Clock.Mine = true; try { if (work.MoveNext()) { wait = work.Current; return; } } catch (Exception e) { bad++; Log("FAIL it threw: " + e); } finally { Clock.Mine = false; }
            work = null; Log($"DONE {good} passed, {bad} failed");
        }

        IEnumerable<double> All(string[] parts)
        {
            var spawn = sapi.WorldManager.MapSizeX / 2; int cx = spawn >> 5; sapi.WorldManager.LoadChunkColumnPriority(cx - 3, cx - 3, cx + 3, cx + 3, new ChunkLoadOptions { KeepLoaded = true });
            for (int i = 0; i < 600 && Enumerable.Range(-3, 7).Any(x => Enumerable.Range(-3, 7).Any(z => ba.GetChunk(cx + x, 0, cx + z) == null)); i++) yield return .1;
            Calm(); int at = 0;
            foreach (var name in parts)
            {
                int x = spawn - 80 + 40 * (at % 5), z = spawn - 40 + 40 * (at / 5); at++; o = new BlockPos(x, ba.GetTerrainMapheightAt(new BlockPos(x, 1, z, 0)) + 1, z, 0); clock = 0; var began = System.Diagnostics.Stopwatch.StartNew();
                var part = name switch { "tie" => Tying(), "knot" => Knots(), "cut" => Cutting(), "haul" => Hauling(), "lash" => Lashings(), "snug" => Snugs(), "winch" => Winching(), "shaft" => Shafts(), "ring" => Rings(), "hook" => Hooks(), "bridge" => Bridges(), "cost" => Costs(), "cable" => Cables(), "ropeway" => Ropeways(), "boxes" => Boxes(), "grapnel" => Grapnel(), "before" => Before(), "after" => After(), "resting" => Resting(), "upgraded" => Upgraded(), _ => throw new Exception("no part " + name) };
                Log($"--- {name}"); foreach (var w in Safe(part, name)) yield return w;
                if (name is not ("before" or "resting")) { Clear(); Tidy(); }
                Log($"    {clock:0} s of physics in {began.Elapsed.TotalSeconds:0.0} s");
            }
        }

        /// <summary>One part that throws does not take the others with it.</summary>
        IEnumerable<double> Safe(IEnumerable<double> part, string name)
        {
            using var e = part.GetEnumerator();
            while (true) { double w; try { if (!e.MoveNext()) yield break; w = e.Current; } catch (Exception x) { bad++; Log($"FAIL {name} threw: {x}"); yield break; } yield return w; }
        }

        void Log(string s) => sapi.Logger.Notification("[ropetest] " + s.Replace("{", "(").Replace("}", ")"));
        void Check(string what, bool ok, FormattableString seen) { if (ok) good++; else bad++; Log($"{(ok ? "PASS" : "FAIL")} {what}: {FormattableString.Invariant(seen)}"); }

        // ------------------------------------------------------------ the world

        readonly List<BlockPos> built = new();
        Block B(string code) => sapi.World.GetBlock(new AssetLocation(code.Contains(':') ? code : "game:" + code)) ?? throw new Exception("no block " + code);
        /// <summary>A place on the plot: so many blocks east, up and south of its middle.</summary>
        BlockPos P(int x, int y, int z) => o.AddCopy(x, y, z);
        BlockPos Set(string code, int x, int y, int z) { var p = P(x, y, z); ba.SetBlock(B(code).Id, p); built.Add(p); return p; }
        void Set(string code, int x0, int x1, int y0, int y1, int z0, int z1) { for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++) Set(code, x, y, z); }
        string Code(BlockPos p) => ba.GetBlock(p).Code.ToString();
        T Is<T>(BlockPos p) where T : BlockEntity => ba.GetBlockEntity(p) as T;
        void Tidy() { foreach (var p in built) ba.SetBlock(0, p); built.Clear(); for (int x = -18; x <= 18; x++) for (int z = -18; z <= 18; z++) for (int y = 0; y <= 30; y++) { var p = P(x, y, z); if (ba.GetBlock(p).Id != 0) ba.SetBlock(0, p); } }
        void Clear() { foreach (var r in atlas.Ropes.ToList()) atlas.RemoveRope(r.Id); foreach (var b in atlas.GetAllBodies().ToList()) atlas.RemoveBody(b.Id); }
        static Vec3d Mid(BlockPos p, double x = .5, double y = .5, double z = .5) => new(p.X + x, p.Y + y, p.Z + z);
        static void Place(ISubGridBody b, Vec3d to) => b.GetType().GetProperty("Position").SetValue(b, to);

        /// <summary>No wind, neither for ropes nor for loads.</summary>
        void Calm() { Still.Hook(ba); dynamic weather = sapi.ModLoader.Systems.First(m => m.GetType().Name == "WeatherSystemServer"); foreach (var sim in weather.weatherSimByMapRegion.Values) { sim.SetWindPattern("still", true); sim.TickEvery25ms(.025f); } }

        /// <summary>So many seconds pass for ropes, loads, hands, winches and rings.</summary>
        void Run(double seconds, Action each = null)
        {
            List<Action<float>> winches = new(), rings = new(), hinges = new();
            void Look() { winches.Clear(); rings.Clear(); hinges.Clear(); foreach (var p in built.Concat(aboard())) if (ba.GetBlockEntity(p) is { } e) { if (e is WinchEntity) winches.Add(Tick(e, "Turn")); else if (e is RingEntity or AnchorEntity) rings.Add(Tick(e, "Watch")); else if (e is HingeEntity) hinges.Add(Tick(e, "Watch")); } }
            IEnumerable<BlockPos> aboard() => atlas.GetAllBodies().SelectMany(b => b.GetBlockPositions().Select(c => atlas.LivePos(b.Id, c.X, c.Y, c.Z)).Where(p => p != null));
            Look(); int bodies = atlas.GetAllBodies().Count;
            for (int i = 0; i < seconds * 20 - 1e-6; i++)
            {
                physics(.05f); clock += .05; Clock.Ahead += 50; hands(.05f); step++; if (step % 2 == 0) foreach (var w in winches) w(.1f); if (step % 4 == 0) foreach (var r in rings) r(.2f); if (step % 5 == 0) foreach (var x in hinges) x(.25f);
                if (atlas.GetAllBodies().Count != bodies) { bodies = atlas.GetAllBodies().Count; Look(); }
                each?.Invoke();
            }
        }
        static Action<float> Tick(BlockEntity e, string name) => (Action<float>)Delegate.CreateDelegate(typeof(Action<float>), e, AccessTools.Method(e.GetType(), name));

        // ------------------------------------------------------------ people and what they do

        ItemCoil Coil(string of) => (ItemCoil)sapi.World.GetItem(new AssetLocation("ropewerks:coil-" + of));
        ItemStack Tool(EnumTool t) => new(sapi.World.Items.First(i => i.Code?.Domain == "game" && i.Tool == t && i.Durability > 50 && i.Code.Path.Contains("copper")));
        static BlockSelection Sel(BlockPos p, BlockFacing face, double x, double y, double z, int box = 0) => new() { Position = p.Copy(), Face = face, HitPosition = new Vec3d(x, y, z), SelectionBoxIndex = box };
        static BlockSelection Top(BlockPos p) => Sel(p, BlockFacing.UP, .5, 1, .5);
        static void Stand(Guest who, Vec3d at) => who.Body.Pos.SetPos(at.X, at.Y, at.Z);
        /// <summary>On foot, four blocks a second. Whoever has a rope in the hand and is suddenly somewhere else has torn it off.</summary>
        void Walk(Guest who, Vec3d to) { var from = who.Body.Pos.XYZ; int n = Math.Max(1, (int)Math.Ceiling(from.DistanceTo(to) / .2)); for (int i = 1; i <= n; i++) { Stand(who, from + (to - from) * ((double)i / n)); Run(.05); } }
        IRope InHand(Guest who) => ItemCoil.RopeOf(who.Slot.Itemstack) is { } id ? atlas.GetRope(id) : null;
        void Do(Guest who, IRope r, RopeAct what, bool endB = false, double along = 0) => deed.Invoke(ropes, new object[] { who.Player, new RopeDeed { Rope = r.Id.ToString("N"), What = what, EndB = endB, Along = along } });
        void Click(Guest who, BlockPos p, bool shift = false, bool ctrl = false, int box = 0)
        {
            var b = ba.GetBlock(p); var s = Sel(p, BlockFacing.UP, .5, .5, .5, box); var c = who.Body.Controls; (c.ShiftKey, c.Sneak, c.CtrlKey) = (shift, shift, ctrl);
            if (b.OnBlockInteractStart(sapi.World, who.Player, s)) b.OnBlockInteractStop(.1f, sapi.World, who.Player, s); (c.ShiftKey, c.Sneak, c.CtrlKey) = (false, false, false);
        }
        /// <summary>Keeps the button down on a winch for so many seconds.</summary>
        void Crank(Guest who, BlockPos p, double seconds, bool shift = false)
        {
            var b = ba.GetBlock(p); var s = Sel(p, BlockFacing.UP, .5, .5, .5); var c = who.Body.Controls; b.OnBlockInteractStart(sapi.World, who.Player, s); (c.ShiftKey, c.Sneak) = (shift, shift);
            Run(seconds, () => b.OnBlockInteractStep(1, sapi.World, who.Player, s)); b.OnBlockInteractStop((float)seconds, sapi.World, who.Player, s); (c.ShiftKey, c.Sneak) = (false, false);
        }

        /// <summary>A load of these blocks, hung with the middle of its top at a place.</summary>
        ISubGridBody Load(Vec3d top, params string[] codes)
        {
            var b = atlas.CreateBody("load", top); for (int i = 0; i < codes.Length; i++) b.SetBlock(0, -i, 0, codes[i].Contains(':') ? codes[i] : "game:" + codes[i]);
            Place(b, b.Position + (top - b.LocalToWorld(new Vec3d(.5, 1, .5)))); return b;
        }
        static RopeEnd TopOf(ISubGridBody b) => RopeEnd.ToBody(b.Id, new Vec3d(.5, 1, .5), new BlockPos(0, 0, 0, 0));
    }

    /// <summary>While the robot works, the game's clock goes with the physics it steps. A hand that hauls sixty times a second would otherwise have to wait for the real one.</summary>
    static class Clock
    {
        public static long Ahead; public static bool Mine; static bool hooked;
        public static void Hook(ICoreServerAPI api) { if (hooked) return; hooked = true; new Harmony("roperobot.clock").Patch(AccessTools.PropertyGetter(api.World.GetType(), "ElapsedMilliseconds"), postfix: new HarmonyMethod(typeof(Clock), nameof(Add))); }
        static void Add(ref long __result) { if (Mine) __result += Ahead; }
    }

    /// <summary>The air stands still.</summary>
    static class Still
    {
        static bool hooked;
        public static void Hook(IBlockAccessor ba) { if (hooked) return; hooked = true; new Harmony("roperobot.wind").Patch(AccessTools.Method(ba.GetType(), "GetWindSpeedAt", new[] { typeof(Vec3d) }).GetDeclaredMember(), postfix: new HarmonyMethod(typeof(Still), nameof(None))); }
        static void None(ref Vec3d __result) => __result = new Vec3d();
    }
}
