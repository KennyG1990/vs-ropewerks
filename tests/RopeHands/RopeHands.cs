using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using AtlasCore.Api;
using HarmonyLib;
using RopeWerks;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RopeHands
{
    /// <summary>The server's side of the same game: the building site, and what the player is given. What the player is to do, it never does.</summary>
    public sealed class Yard : ModSystem
    {
        public static ICoreServerAPI Sapi;
        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        public override double ExecuteOrder() => 0;
        public override void StartServerSide(ICoreServerAPI api) => Sapi = api;
        public override void Dispose() => Sapi = null;
        public static int Id(string code) => code == null ? 0 : Sapi.World.GetBlock(new AssetLocation(code.Contains(':') ? code : "game:" + code))?.Id ?? throw new Exception("no block " + code);
        public static IServerPlayer Player => (IServerPlayer)Sapi.World.AllOnlinePlayers[0];
    }

    /// <summary>Plays like a person in survival: looks, walks, and presses the same keys and mouse buttons, through the game's own input handlers. What it checks is what the server then has.</summary>
    public sealed partial class Hands : ModSystem
    {
        ICoreClientAPI capi; object game; MethodInfo down, up, mouse; Harmony harmony; static Hands me; IEnumerator<double> run; double wait; readonly HashSet<string> held = new();
        static IAtlasPhysicsApi Known => Yard.Sapi.ObjectCache["atlasphysics.api"] as IAtlasPhysicsApi;
        IAtlasPhysicsApi Seen => capi.ObjectCache["atlasphysics.api"] as IAtlasPhysicsApi;
        EntityPlayer Me => capi.World.Player.Entity;
        ItemStack Holds => capi.World.Player.InventoryManager.ActiveHotbarSlot?.Itemstack;
        bool RopeInHand => Holds?.Attributes.GetString("rope") != null;
        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;
        public override double ExecuteOrder() => 1;
        void Log(FormattableString s) => capi.Logger.Notification("[hands] " + FormattableString.Invariant(s));
        void Check(string name, bool ok, FormattableString what) => capi.Logger.Notification($"[hands] {(ok ? "PASS" : "FAIL")} {name}: " + FormattableString.Invariant(what));

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api; me = this; game = api.World; var t = game.GetType(); down = t.GetMethod("OnKeyDown", new[] { typeof(KeyEvent) }); up = t.GetMethod("OnKeyUp", new[] { typeof(KeyEvent) }); mouse = t.GetMethod("UpdateMouseButtonState", new[] { typeof(EnumMouseButton), typeof(bool) });
            api.Event.RegisterGameTickListener(dt =>
            {
                if (run != null) Centre(); if (run == null || (wait -= dt) > 0) return;
                try { if (run.MoveNext()) wait = run.Current; else { run = null; Log($"DONE"); } } catch (Exception e) { capi.Logger.Notification("[hands] FAIL exception " + e); run = null; Log($"DONE"); }
            }, 10);
            api.Event.InGameError += (_, code, text) => { if (run != null) Log($"the game says: {code} {text}"); };
            // A window without a screen never holds the mouse. For the player's hands it has to look as if it did.
            harmony = new Harmony("ropehands"); var clicks = AccessTools.TypeByName("Vintagestory.Client.NoObf.SystemMouseInWorldInteractions"); foreach (var name in new[] { "OnFinalizeFrame", "OnGameTick" }) harmony.Patch(AccessTools.Method(clicks, name), prefix: new HarmonyMethod(typeof(Hands), nameof(ClicksReachTheWorld)));
            harmony.Patch(AccessTools.Method("Vintagestory.Client.NoObf.SystemPlayerControl:SendServerPackets"), prefix: new HarmonyMethod(typeof(Hands), nameof(KeysReachThePlayer))); harmony.Patch(AccessTools.PropertyGetter(capi.Input.GetType(), "MouseGrabbed"), postfix: new HarmonyMethod(typeof(Hands), nameof(HoldsTheMouse)));
            api.ChatCommands.Create("hands").WithArgs(api.ChatCommands.Parsers.Word("part")).HandleWith(a =>
            {
                capi.Settings.Bool["immersiveMouseMode"] = true; capi.Input.MouseWorldInteractAnyway = true; run = ((string)a[0] switch { "cargo" => Cargo(), "winch" => Winch(), "bridge" => Bridge(), "animal" => Animal(), "cable" => Cable(), "grapnel" => Grapnel(), "lift" => Lift(), "knife" => Knife(), "zip" => Zip(), "watch" => Watch(), "busy" => Busy(), "knot" => Knot(), "past" => Past(), _ => throw new Exception("no such part") }).GetEnumerator(); wait = 0; return TextCommandResult.Success("ok");
            });
        }
        public override void Dispose() { harmony?.UnpatchAll("ropehands"); me = null; }
        static void HoldsTheMouse(ref bool __result) { if (me?.run != null) __result = true; }
        static void ClicksReachTheWorld() { if (me?.run == null) return; me.Centre(); me.capi.Input.MouseWorldInteractAnyway = true; }
        /// <summary>Jumping, sneaking and sprinting only count while the game holds the mouse. Set them just before they are sent, so that the server hears the same.</summary>
        static void KeysReachThePlayer(EntityControls now) { if (me?.run == null || me.Me.MountedOn != null) return; now.Jump = me.held.Contains("jump") && me.Me.PrevFrameCanStandUp; now.Sneak = me.held.Contains("sneak"); now.Sprint = me.held.Contains("sprint"); now.ShiftKey = now.Sneak; now.CtrlKey = now.Sprint; }
        void Centre()
        {
            foreach (var (name, v) in new[] { ("MouseCurrentX", capi.Render.FrameWidth / 2), ("MouseCurrentY", capi.Render.FrameHeight / 2) })
            { var t = game.GetType(); var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic; if (t.GetField(name, flags) is { } f) f.SetValue(game, v); else t.GetProperty(name, flags)?.SetValue(game, v); }
        }

        // ------------------------------------------------------------ what a person does

        void Key(string hotkey, bool press) { if (press == held.Contains(hotkey)) return; if (press) held.Add(hotkey); else held.Remove(hotkey); (press ? down : up).Invoke(game, new object[] { new KeyEvent { KeyCode = capi.Input.GetHotKeyByCode(hotkey).CurrentMapping.KeyCode } }); }
        void Look(Vec3d at)
        {
            var eye = Me.Pos.XYZ.Add(0, Me.LocalEyePos.Y, 0); double dx = at.X - eye.X, dy = at.Y - eye.Y, dz = at.Z - eye.Z; float yaw = (float)Math.Atan2(dx, dz), pitch = (float)(Math.PI - Math.Atan2(dy, Math.Sqrt(dx * dx + dz * dz)));
            Me.Pos.Yaw = yaw; Me.Pos.Pitch = pitch; capi.Input.MouseYaw = yaw; capi.Input.MousePitch = pitch;
        }
        void Press(bool on) => mouse.Invoke(game, new object[] { EnumMouseButton.Right, on });
        IEnumerable<double> Click() { Press(true); yield return .12; Press(false); yield return .5; }
        /// <summary>Looks at a place and clicks, and again as anybody would, until it is done.</summary>
        IEnumerable<double> Use(Func<Vec3d> at, Func<bool> done, string what, int times = 5) { for (int k = 0; k < times && !done(); k++) { for (int i = 0; i < 6; i++) { Look(at()); yield return .05; } if (k is 0 or 3) Log($"{what}: looking at {Aim()}"); foreach (var w in Click()) yield return w; yield return .3; } }
        /// <summary>Keeps the button down while looking there.</summary>
        IEnumerable<double> Hold(Func<Vec3d> at, Func<bool> done, double seconds) { Look(at()); yield return .2; Press(true); for (double t = 0; t < seconds && !done(); t += .1) { Look(at()); yield return .1; } Press(false); yield return .5; }
        IEnumerable<double> Walk(Vec3d t, double near = .3)
        {
            var was = Me.Pos.XYZ; bool left = true;
            for (int i = 0; i < 400; i++)
            {
                if (i % 30 == 29) { if (was.DistanceTo(Me.Pos.XYZ) < .3) { string side = left ? "walkleft" : "walkright"; left = !left; Key(side, true); yield return .4; Key(side, false); } was = Me.Pos.XYZ; }
                double dx = t.X - Me.Pos.X, dz = t.Z - Me.Pos.Z; if (Math.Sqrt(dx * dx + dz * dz) < near) break; Look(new Vec3d(t.X, Me.Pos.Y + Me.LocalEyePos.Y - .3, t.Z)); Key("walkforward", true); yield return .02;
            }
            Key("walkforward", false); yield return .3;
        }
        IEnumerable<double> Take(int slot) { capi.World.Player.InventoryManager.ActiveHotbarSlotNumber = slot; yield return .35; }
        IEnumerable<double> Shot(string n, bool text = false) { var f = game.GetType().GetField("ShouldRender2DOverlays"); f.SetValue(game, text); yield return .3; Log($"SHOT {n}"); yield return 1.4; f.SetValue(game, true); }
        string Aim() { var q = capi.World.Player.CurrentBlockSelection; if (q == null) return "nothing"; return (Seen.TryFindAboard(q.Position, out var b, out var c) ? b.GetBlockCode(c.X, c.Y, c.Z) + " aboard" : q.Block?.Code?.ToString()) + ", " + q.Face?.Code + ", box " + q.SelectionBoxIndex; }

        // ------------------------------------------------------------ the building site

        int x0, y0, z0;
        /// <summary>A place on the site: so many blocks east, up from the ground, and south.</summary>
        Vec3d At(double x, double up, double z) => new(x0 + x, y0 + up, z0 + z);
        BlockPos P(int x, int up, int z) => new(x0 + x, y0 + up, z0 + z, 0);
        static T Is<T>(BlockPos p) where T : BlockEntity => Yard.Sapi.World.BlockAccessor.GetBlockEntity(p) as T;
        /// <summary>The game's test rotor stands at three of ten when it is set down, and that is too weak for a stone.</summary>
        static void Strong(BlockPos rotor) { var b = Yard.Sapi.World.BlockAccessor.GetBlockEntity(rotor).Behaviors.First(q => q.GetType().Name == "BEBehaviorMPCreativeRotor"); HarmonyLib.AccessTools.Field(b.GetType(), "powerSetting").SetValue(b, 10); }
        void Set(string code, int x, int up, int z) => Yard.Sapi.World.BlockAccessor.SetBlock(Yard.Id(code), P(x, up, z));
        void Set(string code, int xa, int xb, int ya, int yb, int za, int zb) { int id = Yard.Id(code); var ba = Yard.Sapi.World.GetBlockAccessorBulkUpdate(true, true); for (int x = xa; x <= xb; x++) for (int y = ya; y <= yb; y++) for (int z = za; z <= zb; z++) ba.SetBlock(id, P(x, y, z)); ba.Commit(); }
        /// <summary>Has the server do something, in its own time.</summary>
        IEnumerable<double> Server(Action what) { bool done = false; Exception why = null; Yard.Sapi.Event.EnqueueMainThreadTask(() => { try { what(); } catch (Exception e) { why = e; } done = true; }, "ropehands"); while (!done) yield return .05; if (why != null) throw why; }
        void Give(params string[] what)
        {
            var bar = Yard.Player.InventoryManager.GetHotbarInventory();
            for (int i = 0; i < 10; i++)
            {
                ItemStack s = null; if (i < what.Length && what[i] is { } code) s = code.StartsWith("ropewerks:coil-") ? ((ItemCoil)Yard.Sapi.World.GetItem(new AssetLocation(code.Split(' ')[0]))).Roll(double.Parse(code.Split(' ')[1])) : Yard.Sapi.World.GetItem(new AssetLocation(code.Split(' ')[0])) is { } it ? new ItemStack(it, code.Contains(' ') ? int.Parse(code.Split(' ')[1]) : 1) : new ItemStack(Yard.Sapi.World.GetBlock(new AssetLocation(code)) ?? throw new Exception("nothing called " + code));
                bar[i].Itemstack = s; bar[i].MarkDirty();
            }
        }
        /// <summary>Grass, free air above it, and no windows in the picture.</summary>
        IEnumerable<double> Site(int at, Vec3d stand)
        {
            yield return 1; capi.Settings.Int["viewDistance"] = 160; foreach (var g in capi.Gui.OpenedGuis.ToArray()) if (g.GetType().Name is var gn && new[] { "Chat", "Map", "Tutorial", "Help", "Discovery", "FirstLaunch" }.Any(gn.Contains)) g.TryClose();
            var spawn = Yard.Sapi.World.DefaultSpawnPosition.AsBlockPos; (x0, z0) = (spawn.X + at, spawn.Z); bool there = false;
            foreach (var w in Server(() => Yard.Sapi.WorldManager.LoadChunkColumnPriority((x0 - 24) >> 5, (z0 - 24) >> 5, (x0 + 24) >> 5, (z0 + 24) >> 5, new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => there = true }))) yield return w; for (int i = 0; i < 400 && !there; i++) yield return .1;
            foreach (var w in Server(() => { y0 = Yard.Sapi.World.BlockAccessor.GetTerrainMapheightAt(new BlockPos(x0, 0, z0, 0)) + 1; Set("soil-medium-normal", -14, 18, -1, -1, -14, 14); Set(null, -14, 18, 0, 16, -14, 14); })) yield return w;
            foreach (var w in Server(() => Yard.Player.Entity.TeleportToDouble(x0 + stand.X, y0 + stand.Y + .1, z0 + stand.Z))) yield return w; yield return 2.5;
        }

        // ------------------------------------------------------------ a raft on the grass, timber on it, and a rope over the timber

        IEnumerable<double> Cargo()
        {
            foreach (var w in Site(20, new Vec3d(-1.6, 0, 1.5))) yield return w;
            foreach (var w in Server(() =>
            {
                // Blocks of the game only: what another mod builds a sled of is its own affair and may change.
                var b = Known.CreateBody("raft", At(0, 0, 0)); for (int x = 0; x <= 2; x++) for (int y = 0; y <= 1; y++) for (int z = 0; z <= 2; z++) b.SetBlock(x, y, z, "game:planks-oak-ud"); b.SetBlock(1, 2, 1, "game:chest-east"); foreach (int y in new[] { 2, 3 }) b.SetBlock(2, y, 1, "game:planks-oak-ud");
                b.GetType().GetProperty("Position").SetValue(b, b.Position + (At(.5, .52, .5) - b.LocalToWorld(new Vec3d(.5, .5, .5)))); Give("ropewerks:coil-flax 14");
            })) yield return w; yield return 1.5;
            yield return 2; ISubGridBody raft = Known.GetAllBodies().FirstOrDefault(); Check("the raft lies on the grass, cargo and all", raft?.BlockCount == 21 && Math.Abs(raft.LocalToWorld(new Vec3d(.5, .5, .5)).Y - At(0, .5, 0).Y) < .1, $"{raft?.BlockCount} blocks, {raft?.Mass:0} kg"); if (raft == null) yield break;
            // One knot at the deck on this side, round the back, one on the other side.
            IRope rope = null; var stood = raft.LocalToWorld(new Vec3d()); foreach (var spot in new[] { At(-1.8, 0, -1.8), At(2.5, 0, -1.8) }) foreach (var w in Walk(spot)) yield return w; foreach (var w in Take(0)) yield return w;
            foreach (var w in Use(() => At(2.5, 1.2, 0), () => RopeInHand, "the first knot")) yield return w; Check("one click ties the first knot", RopeInHand, $"holds {Holds?.Collectible.Code}"); foreach (var w in Shot("c1-first-knot")) yield return w;
            foreach (var spot in new[] { At(-2, 0, -1.8), At(-2, 0, 4.8), At(2.5, 0, 4.8) }) foreach (var w in Walk(spot)) yield return w;
            foreach (var w in Use(() => At(2.5, 1.2, 3), () => !RopeInHand, "the second knot")) yield return w; yield return 2; rope = Known.Ropes.FirstOrDefault(); double top = rope == null ? 0 : Enumerable.Range(0, 60).Max(i => raft.WorldToLocal(rope.PointAt(rope.Length * i / 59)).Y);
            Check("the second click takes the rope over the timber, and the raft does not move", rope is { Guides.Count: >= 2 } && top > raft.WorldToLocal(At(2.5, 3.95, 1.5)).Y && rope.B.Tie == RopeTie.Body && rope.Tension < 400 && raft.LocalToWorld(new Vec3d()).DistanceTo(stood) < .1, $"{rope?.Guides.Count} bends, {top - raft.WorldToLocal(At(2.5, 0, 1.5)).Y:0.00} above the grass at the top, {rope?.Length:0.0} blocks long, pulls {rope?.Tension:0} N, the raft moved {raft.LocalToWorld(new Vec3d()).DistanceTo(stood):0.00}");
            foreach (var w in Walk(At(5.4, 0, 5))) yield return w; Look(At(1.6, 2.2, 1.5)); foreach (var w in Shot("c2-over-the-timber")) yield return w; foreach (var w in Walk(At(5.6, 0, 1.5))) yield return w; Look(At(1.6, 2.4, 1.5)); foreach (var w in Shot("c3-from-the-front")) yield return w;
            // And off again, by hand.
            foreach (var w in Walk(At(5.2, 0, 4.6))) yield return w; foreach (var w in Walk(At(2.5, 0, 4.6))) yield return w; foreach (var w in Take(5)) yield return w; Key("sprint", true); yield return .3; foreach (var w in Use(() => rope.PointAt(rope.Length - .05), () => Known.Ropes.Count == 0, "to untie it")) yield return w; Key("sprint", false); yield return .5;
            double back = Yard.Player.InventoryManager.GetHotbarInventory().Where(s => s.Itemstack?.Collectible is ItemCoil).Sum(s => ItemCoil.LengthOf(s.Itemstack)); Check("untied by hand, the whole coil is back in the bag", Known.Ropes.Count == 0 && Math.Abs(back - 14) < .01, $"{Known.Ropes.Count} ropes, {back:0.0} blocks in the bag"); foreach (var w in Server(() => Known.RemoveBody(raft.Id))) yield return w;
        }

        // ------------------------------------------------------------ an animal in harness behind a rope

        IEnumerable<double> Animal()
        {
            foreach (var w in Site(-40, new Vec3d(.5, 0, -1.3))) yield return w; IRope before = null; EntityAgent goat = null;
            foreach (var w in Server(() =>
            {
                foreach (int x in new[] { -2, 2 }) Set("stonebricks-granite", x, 0, 0); foreach (var (x, z) in new[] { (-1, 1), (1, 1), (0, 2) }) Set("stonebricks-granite", x, 0, z); Set("stonebricks-granite", 3, 0, -2); Give("ropewerks:coil-flax 10");
                var flax = (ItemCoil)Yard.Sapi.World.GetItem(new AssetLocation("ropewerks:coil-flax")); before = Known.AddRope(flax.SpecOf(flax.Roll(5)), RopeEnd.ToWorld(At(-1.5, 1.05, .5), P(-2, 0, 0)), RopeEnd.ToWorld(At(2.5, 1.05, .5), P(2, 0, 0)), 4.05, 4.05);
                var type = Yard.Sapi.World.GetEntityType(new AssetLocation("game:goat-mountain-adult-female")); goat = (EntityAgent)Yard.Sapi.World.ClassRegistry.CreateEntity(type); goat.Pos.SetPos(At(.5, 0, 1.6)); goat.PositionBeforeFalling.Set(goat.Pos.XYZ); goat.WatchedAttributes.SetBool("atlasHarnessed", true); Yard.Sapi.World.SpawnEntity(goat); goat.SidedProperties.Behaviors.RemoveAll(b => b.PropertyName() == "taskai");
            })) yield return w; yield return 2;
            foreach (var w in Take(0)) yield return w; bool Hers(RopeEnd e) => e.Tie == RopeTie.Entity && e.EntityId == goat.EntityId; IRope Lead() => Known.Ropes.FirstOrDefault(r => Hers(r.A) || Hers(r.B)); Vec3d Middle() => before.PointAt(before.Length / 2); string Beast() => capi.World.Player.CurrentEntitySelection?.Entity?.Code?.Path ?? "nothing";
            for (int i = 0; i < 6; i++) { Look(Middle()); yield return .05; } Log($"through the rope in front: {Beast()}, the rope is {Middle().DistanceTo(Me.Pos.XYZ.Add(0, Me.LocalEyePos.Y, 0)):0.0} away"); foreach (var w in Shot("a1-goat-behind-a-rope", true)) yield return w;
            foreach (var w in Use(Middle, () => Lead() != null, "to tie the coil to the goat", 2)) yield return w; Check("a click on an animal in harness ties to the animal, also with a rope in front of it", Lead() != null && Known.GetRope(before.Id) != null, $"{Known.Ropes.Count} ropes, {(Lead() == null ? "none" : "one")} at the goat, looking at {Beast()}"); if (Lead() == null) yield break;
            foreach (var w in Use(() => At(3.5, .9, -1.2), () => !RopeInHand, "to tie the other end to a post")) yield return w; foreach (var w in Shot("a2-tied-to-a-post", true)) yield return w; var lead = Lead(); bool post = lead.A.Tie == RopeTie.World || lead.B.Tie == RopeTie.World; foreach (var w in Take(5)) yield return w; Key("sprint", true); yield return .3;
            foreach (var w in Use(() => lead.PointAt(lead.A.Tie == RopeTie.Entity ? .05 : lead.Length - .05), () => Lead() == null, "to untie it from the goat")) yield return w; Key("sprint", false); Check("with an empty hand its rope can still be taken off the animal", post && Lead() == null, $"the other end at a post {post}, {Known.Ropes.Count} ropes left, looking at {Beast()}");
        }

        // ------------------------------------------------------------ a winch on a wall, and a chest on its chain

        IEnumerable<double> Winch()
        {
            foreach (var w in Site(70, new Vec3d(-3.5, 7, .5))) yield return w; const int H = 7;
            foreach (var w in Server(() => { Set("stonebricks-granite", -5, 0, 0, H - 1, -3, 3); Set("planks-oak-ud", 2, H - 1, 0); Set("chest-east", 2, H, 0); Set("ropewerks:ring-up", 2, H + 1, 0); Give("ropewerks:winch-north", "ropewerks:coil-iron 20"); Yard.Player.Entity.TeleportToDouble(x0 - 3.5, y0 + H + .1, z0 + .5); })) yield return w; yield return 2;
            var at = P(0, H, 0); WinchEntity W() => Is<WinchEntity>(at); Vec3d Drum() => At(.5, H + .55, .5);
            foreach (var w in Walk(At(-1.9, H, .5))) yield return w; foreach (var w in Take(0)) yield return w; foreach (var w in Use(() => At(.5, H, .5), () => W() != null, "to put the winch down")) yield return w; Check("the winch stands at the edge, its front to the drop", W()?.Block.Code.Path == "winch-east", $"{W()?.Block.Code}"); if (W() == null) yield break;
            foreach (var w in Take(1)) yield return w; foreach (var w in Use(Drum, () => W().Rope != null, "to put the chain on")) yield return w; var r = W().Rope; Check("a click puts the chain on it", r != null, $"{r?.Full:0} blocks"); if (r == null) yield break; foreach (var w in Shot("w1-chain-on")) yield return w;
            foreach (var w in Take(5)) yield return w; foreach (var w in Use(Drum, () => W().Gear < 0, "to let the drum run")) yield return w; yield return .5; foreach (var w in Walk(At(.65, H, 1.75), .15)) yield return w; Log($"the end hangs {r.PointAt(0).X - x0:0.00} {r.PointAt(0).Y - y0 - H:0.00} {r.PointAt(0).Z - z0:0.00}, {r.Length:0.00} out"); Look(r.PointAt(0)); foreach (var w in Shot("w1b-the-end")) yield return w;
            foreach (var w in Use(() => r.PointAt(.05), () => RopeInHand, "to take the end")) yield return w; r = W().Rope; Check("an empty hand takes the end of the chain", RopeInHand, $"end {r.A.Tie}"); if (!RopeInHand) yield break; foreach (var w in Use(() => At(2.5, H + 1.25, .5), () => r.A.Tie == RopeTie.World, "to tie it to the ring")) yield return w;
            Check("and ties it to the ring on the chest", r.A.Tie == RopeTie.World && !RopeInHand, $"end {r.A.Tie}"); foreach (var w in Walk(At(-1.9, H, .5))) yield return w; foreach (var w in Use(Drum, () => W().Gear == 0, "to brake")) yield return w;
            foreach (var w in Server(() => Yard.Sapi.World.BlockAccessor.BreakBlock(P(2, H - 1, 0), null))) yield return w; yield return 3; var chest = r.A.Tie == RopeTie.Body ? Known.GetBody(r.A.BodyId) : null; double hung = r.Length;
            Check("without the plank below it the chest hangs on the chain, and the brake holds it", chest != null && r.A.Tie == RopeTie.Body && W().Gear == 0, $"{chest?.Mass:0} kg on {r.Length:0.0} blocks"); if (chest == null) yield break; foreach (var w in Walk(At(.75, H, 3.4), .15)) yield return w; Look(At(1.2, H - 1.2, .5)); foreach (var w in Shot("w2-hanging")) yield return w; foreach (var w in Walk(At(-1.9, H, .5))) yield return w;
            foreach (var w in Use(Drum, () => W().Gear < 0, "to let it down")) yield return w; for (int i = 0; i < 100 && r.Length < hung + 3; i++) yield return .1; foreach (var w in Use(Drum, () => W().Gear == 0, "to stop it")) yield return w; yield return 1; double low = r.Length; yield return 3;
            Check("a click lets it down, another one stops it, and it stays there", low > hung + 2.5 && Math.Abs(r.Length - low) < .05, $"{low - hung:0.0} blocks down, slipped {r.Length - low:0.00}"); foreach (var w in Walk(At(.75, H, 3.4), .15)) yield return w; Look(At(1.3, H - 3, .5)); foreach (var w in Shot("w3-let-down")) yield return w; foreach (var w in Walk(At(-1.9, H, .5))) yield return w;
            foreach (var w in Hold(Drum, () => r.Length < low - 2, 25)) yield return w; double high = r.Length; yield return 2; Check("holding the button winds it up again, and let go it stays", low - high > 1.5 && Math.Abs(r.Length - high) < .1, $"{low - high:0.0} blocks up, slipped {r.Length - high:0.00}");
        }

        // ------------------------------------------------------------ hands that are busy with something else

        IEnumerable<double> Busy()
        {
            foreach (var w in Site(180, new Vec3d(1.2, 0, 3.5))) yield return w; Guid id = default; bool busy = false; Func<bool> says = () => busy; var touch = capi.ModLoader.GetModSystem<RopeTouch>(); touch.HandsFull += says;
            foreach (var w in Server(() => { foreach (int z in new[] { -3, 3 }) Set("log-placed-oak-ud", 3, 3, 0, 0, z, z); Give(); id = Known.AddRope(((ItemCoil)Yard.Sapi.World.GetItem(new AssetLocation("ropewerks:coil-flax"))).Spec, RopeEnd.ToWorld(At(3.5, 1.04, -2.5), P(3, 0, -3)), RopeEnd.ToWorld(At(3.5, 1.04, 3.5), P(3, 0, 3)), 14, 14).Id; })) yield return w; yield return 2; foreach (var w in Take(5)) yield return w;
            double Long() => Known.GetRope(id).Length; Vec3d Knot() => Seen.GetRope(id).PointAt(Seen.GetRope(id).Length - .05); IEnumerable<double> For(double s) { for (double t = 0; t < s; t += .05) { Look(Knot()); yield return .05; } } foreach (var w in For(.4)) yield return w; bool sees = touch.Aimed?.Id == id; foreach (var w in Shot("h1-the-knot")) yield return w; double first = Long(); Press(true); foreach (var w in For(1.2)) yield return w; double hauled = Long();
            busy = true; foreach (var w in For(1.5)) yield return w; double from = Long(); foreach (var w in For(1.2)) yield return w; double stays = Long(); busy = false; foreach (var w in For(1)) yield return w; double after = Long(); Press(false); yield return .3; busy = true; Press(true); foreach (var w in For(1)) yield return w; Press(false); double click = Long(); busy = false; yield return .3; Press(true); foreach (var w in For(1.2)) yield return w; Press(false); yield return .3; double again = Long(); touch.HandsFull -= says;
            Check("whoever has a rope in their hands and takes the helm lets go of it, and no click takes a rope while the hands are busy", sees && first - hauled > .1 && Math.Abs(stays - from) < .01 && Math.Abs(after - from) < .01 && Math.Abs(click - from) < .01 && click - again > .1, $"the knot in view {sees}, {first:0.00} long, hauled to {hauled:0.00}, busy {from:0.00} then {stays:0.00}, free again but not pressed anew {after:0.00}, pressed while busy {click:0.00}, pressed afterwards {again:0.00}");
        }

        // ------------------------------------------------------------ a slack rope in the way

        /// <summary>A rope lies over a chest and in the grass. What it can do nothing with goes on to what is behind it. A rope that hangs is climbed, also with a torch in the hand.</summary>
        IEnumerable<double> Past()
        {
            foreach (var w in Site(240, new Vec3d(.5, 0, 2.6))) yield return w; Guid id = default, down2 = default; const string Plank = "planks-oak-ud"; var touch = capi.ModLoader.GetModSystem<RopeTouch>(); var says = new List<string>(); capi.Event.InGameError += (_, code, _) => says.Add(code); RopeSpec Flax() => ((ItemCoil)Yard.Sapi.World.GetItem(new AssetLocation("ropewerks:coil-flax"))).Spec;
            foreach (var w in Server(() =>
            {
                foreach (int x in new[] { -4, 4 }) Set("log-placed-oak-ud", x, 0, 0); Set("chest-east", 0, 0, 0); Set("stonebricks-granite", 7, 9, 0, 5, -4, -4); Set("log-placed-oak-ud", 8, 5, -3); Give(Plank, "torch-basic-lit-up");
                id = Known.AddRope(Flax(), RopeEnd.ToWorld(At(-3.5, 1.04, .5), P(-4, 0, 0)), RopeEnd.ToWorld(At(4.5, 1.04, .5), P(4, 0, 0)), 11, 11).Id; down2 = Known.AddRope(Flax(), RopeEnd.ToWorld(At(8.5, 4.96, -2.5), P(8, 5, -3)), RopeEnd.ToWorld(At(8.5, .2, -2.5), P(8, -1, -3)), 4.8, 4.8).Id; Known.TieRope(down2, true, RopeEnd.Loose());
            })) yield return w; yield return 3;
            int Planks() { int n = 0; for (int x = -7; x <= 7; x++) for (int y = 0; y < 3; y++) for (int z = -3; z <= 4; z++) if (Yard.Sapi.World.BlockAccessor.GetBlock(P(x, y, z)).Code?.Path == Plank) n++; return n; }
            // The place on it that comes nearest to one on the site.
            Vec3d On(Vec3d near) { var r = Seen.GetRope(id); Vec3d best = r.PointAt(1); for (double s = 1; s < r.Length - 1; s += .05) if (r.PointAt(s) is var q && q.DistanceTo(near) < best.DistanceTo(near)) best = q; return best; } Vec3d Tip() => Seen.GetRope(id).PointAt(Seen.GetRope(id).Length - .05);
            IEnumerable<double> Once(Func<Vec3d> at, Action<bool> sees) { for (int i = 0; i < 8; i++) { Look(at()); yield return .05; } sees(touch.Aimed != null); foreach (var w in Click()) yield return w; yield return .4; }
            // The chest, with an empty hand.
            foreach (var w in Take(5)) yield return w; bool sees1 = false; foreach (var w in Once(() => On(At(.5, .9, .6)), v => sees1 = v)) yield return w; bool opened = Is<Vintagestory.GameContent.BlockEntityContainer>(P(0, 0, 0))?.Inventory.HasOpened(Yard.Player) == true; foreach (var w in Shot("t1-the-chest", true)) yield return w; foreach (var g in capi.Gui.OpenedGuis.ToArray()) if (g.GetType().Name.Contains("Inventory")) g.TryClose(); yield return .5;
            Check("a chest under a slack rope opens with an empty hand", sees1 && opened, $"the rope in view {sees1}, open {opened}, told {string.Join(" ", says)}"); says.Clear();
            // The grass, with a block in the hand: once in the middle of the rope, once at its loose end.
            foreach (var w in Walk(At(-2, 0, 2.6))) yield return w; foreach (var w in Take(0)) yield return w; int none = Planks(); bool sees2 = false, sees3 = false; foreach (var w in Once(() => On(At(-2, 0, .8)), v => sees2 = v)) yield return w; int one = Planks(); foreach (var w in Shot("t2-in-the-grass")) yield return w;
            // The end is put down in the grass first. On top of the log one looks past it, and nothing behind it is in reach.
            foreach (var w in Server(() => { Give(Plank, "torch-basic-lit-up"); Known.TieRope(id, true, RopeEnd.ToWorld(At(2.6, .1, 1.7), P(2, -1, 1))); })) yield return w; yield return 1.5; foreach (var w in Server(() => Known.TieRope(id, true, RopeEnd.Loose()))) yield return w; yield return 1.5;
            foreach (var w in Walk(new Vec3d(Tip().X, y0, Tip().Z + 1.8))) yield return w; string behind = ""; var end = Tip(); foreach (var w in Once(Tip, v => { sees3 = v && touch.End == 2; behind = Aim(); })) yield return w; int two = Planks(); bool lies = Known.GetRope(id).B.Tie == RopeTie.Loose; foreach (var w in Shot("t2-at-the-end")) yield return w;
            Check("where a rope lies one can build, in its middle and at its loose end", sees2 && sees3 && none == 0 && one == 1 && two == 2 && lies && says.Count == 0, $"the rope in view {sees2} {sees3}, {none} then {one} then {two} planks, the end lies {lies} at {end.X - x0:0.0} {end.Y - y0:0.00} {end.Z - z0:0.0} with {behind} behind it, told {string.Join(" ", says)}"); says.Clear();
            foreach (var w in Server(() => Set(null, 1, 4, 0, 1, 1, 2))) yield return w; foreach (var w in Take(5)) yield return w; yield return 1; foreach (var w in Use(Tip, () => RopeInHand, "to pick up the end")) yield return w; Check("with an empty hand the loose end is picked up as before", RopeInHand, $"told {string.Join(" ", says)}"); says.Clear();
            // A rope that hangs, a wall behind it, and a torch in the hand.
            foreach (var w in Walk(At(8.5, 0, -.8))) yield return w; foreach (var w in Take(1)) yield return w; bool sees4 = false; foreach (var w in Once(() => Seen.GetRope(down2).PointAt(3), v => sees4 = v)) yield return w; bool climbs = Seen.Climbing?.Id == down2, kept = Yard.Player.InventoryManager.GetHotbarInventory()[1].Itemstack?.Block?.Code.Path.StartsWith("torch-") == true; foreach (var w in Shot("t3-with-a-torch")) yield return w; Key("jump", true); yield return .2; Key("jump", false);
            Check("a hanging rope is climbed with a torch in the hand, and the torch stays there", sees4 && climbs && kept, $"the rope in view {sees4}, on it {climbs}, the torch in the hand {kept}, told {string.Join(" ", says)}"); says.Clear();
            // A short click with a knife on a knot. The rope stays as long as it is.
            Guid tight = default; EntityAgent goat = null; foreach (var w in Take(5)) yield return w; foreach (var w in Server(() =>
            {
                Known.RemoveRope(id); Give("knife-generic-iron"); tight = Known.AddRope(Flax(), RopeEnd.ToWorld(At(-3.5, 1.04, .5), P(-4, 0, 0)), RopeEnd.ToWorld(At(4.5, 1.04, .5), P(4, 0, 0)), 11, 11).Id;
                // And a goat on a lead, for what comes afterwards.
                Set("log-placed-oak-ud", -7, 0, 0); var type = Yard.Sapi.World.GetEntityType(new AssetLocation("game:goat-mountain-adult-female")); goat = (EntityAgent)Yard.Sapi.World.ClassRegistry.CreateEntity(type); goat.Pos.SetPos(At(-9.5, 0, .5)); goat.PositionBeforeFalling.Set(goat.Pos.XYZ); goat.WatchedAttributes.SetBool("atlasHarnessed", true); Yard.Sapi.World.SpawnEntity(goat); goat.SidedProperties.Behaviors.RemoveAll(b => b.PropertyName() == "taskai");
                Known.AddRope(Flax(), RopeEnd.ToEntity(goat.EntityId, new Vec3d(0, .9, 0), 0), RopeEnd.ToWorld(At(-6.5, 1.04, .5), P(-7, 0, 0)), 3.4, 5);
            })) yield return w; yield return 2;
            foreach (var w in Walk(At(-3.2, 0, 2.6))) yield return w; foreach (var w in Take(0)) yield return w; Vec3d Knot1() => Seen.GetRope(tight).PointAt(.05); bool sees5 = false; double long1 = Known.GetRope(tight).Length; foreach (var w in Once(Knot1, v => sees5 = v && touch.Aimed.Id == tight && touch.End == 1)) yield return w; for (int i = 0; i < 30; i++) { Look(Knot1()); yield return .05; } double long2 = Known.GetRope(tight)?.Length ?? 0; string does = Seen.Climbing?.Id == tight ? "hangs on it" : says.LastOrDefault(s => s is "lies-flat" or "no-room") ?? "nothing"; if (Seen.Climbing != null) { Key("jump", true); yield return .2; Key("jump", false); }
            Check("a short click with a knife on a knot does not haul the rope in", sees5 && does != "nothing" && Math.Abs(long2 - long1) < .01, $"the knot in view {sees5}, {long1:0.00} long, afterwards {long2:0.00}, the click: {does}"); says.Clear();
            // Shift and a click where a rope is tied to an animal. It must not reach the animal: there it could take the harness off.
            foreach (var w in Take(5)) yield return w; foreach (var w in Walk(At(-9.2, 0, 3))) yield return w; IRope Lead() => Seen.Ropes.FirstOrDefault(r => r.A.Tie == RopeTie.Entity || r.B.Tie == RopeTie.Entity); Key("sneak", true); yield return .3; bool sees6 = false; for (int i = 0; i < 8 && Lead() != null; i++) { Look(Lead().PointAt(Lead().A.Tie == RopeTie.Entity ? .05 : Lead().Length - .05)); yield return .05; } sees6 = touch.Aimed != null && touch.Aimed.Id == Lead()?.Id && touch.End != 0; string line = touch.Hint.Replace("\n", " / ");
            bool keeps = (bool)mouse.Invoke(game, new object[] { EnumMouseButton.Right, true }); yield return .12; Press(false); yield return .4; Key("sneak", false); foreach (var w in Shot("t4-at-a-goat", true)) yield return w;
            Check("Shift and a click on a rope at an animal stays with the rope and says how it comes off", sees6 && keeps && Lead() != null && says.SequenceEqual(new[] { "knot-animal" }), $"the end in view {sees6}, kept {keeps}, still tied {Lead() != null}, told {string.Join(" ", says)}, the hint: {line}");
        }

        // ------------------------------------------------------------ a drawbridge

        IEnumerable<double> Bridge()
        {
            foreach (var w in Site(120, new Vec3d(-10, 0, 1.5))) yield return w; const int H = 5; const string Wall = "stonebricks-granite"; var at = P(-1, H + 5, 1);
            foreach (var w in Server(() =>
            {
                Set(Wall, -9, -3, 0, H, -1, 4); foreach (int z in new[] { -1, 4 }) { Set(Wall, -2, 0, 0, H, z, z); Set(Wall, -1, -1, H + 1, H + 4, z, z); } Set(Wall, -1, -1, H + 4, H + 4, 0, 3); Set("soil-medium-normal", 8, 14, 0, H, -3, 6); Set("soil-medium-normal", 7, 7, 0, H - 1, -3, 6);
                for (int z = 0; z < 4; z++) { Set("ropewerks:hinge-east", 0, H, z); for (int x = 1; x <= 7; x++) Set("plankslab-walnut-down-free", x, H, z); Set(Wall, -1, H, z); Set(Wall, -2, H, z); }
                Set("ropewerks:winch-east", -1, H + 5, 1); Give("ropewerks:coil-iron 20"); Yard.Player.Entity.TeleportToDouble(x0 - 5.5, y0 + H + 1.1, z0 + 1.5);
            })) yield return w; yield return 2.5;
            WinchEntity W() => Is<WinchEntity>(at); Vec3d Drum() => At(-.75, H + 5.45, 1.4); double Up() => Known.GetAllBodies().FirstOrDefault(b => b.Name == "bridge") is { } d && d.DirectionToWorld(new Vec3d(1, 0, 0)) is var e ? Math.Atan2(e.Y, e.X) * GameMath.RAD2DEG : 0;
            foreach (var w in Walk(At(-3.4, H + 1, 1.5))) yield return w; foreach (var w in Take(0)) yield return w; foreach (var w in Use(Drum, () => W().Rope != null, "to put the chain on")) yield return w; var r = W().Rope; Check("the chain goes onto the winch above the gate", r != null, $"{r?.Full:0} blocks"); if (r == null) yield break;
            foreach (var w in Take(5)) yield return w; foreach (var w in Use(Drum, () => W().Gear < 0, "to let the drum run")) yield return w; yield return 1; foreach (var w in Walk(At(1.6, H + .6, 1.5))) yield return w; foreach (var w in Use(() => r.PointAt(.05), () => RopeInHand, "to take the end", 8)) yield return w; r = W().Rope;
            Check("from below the gate an empty hand takes the end", RopeInHand, $"end {r.A.Tie}, {r.PointAt(0).DistanceTo(Me.Pos.XYZ.Add(0, 1.6, 0)):0.0} away"); foreach (var w in Walk(At(5.8, H + .6, 1.6))) yield return w; foreach (var w in Use(() => At(7.5, H + .5, 1.5), () => r.A.Tie == RopeTie.World, "to tie it to the end of the deck")) yield return w;
            Check("the chain is tied to the far end of the deck", r.A.Tie == RopeTie.World, $"end {r.A.Tie}, {r.Length:0.0} blocks out"); foreach (var w in Walk(At(-3.4, H + 1, 1.5))) yield return w; Look(At(4, H + 2, 1.5)); foreach (var w in Shot("b1-tied")) yield return w;
            foreach (var w in Use(Drum, () => W().Gear == 0, "to brake")) yield return w; foreach (var w in Hold(Drum, () => Up() > 74, 90)) yield return w; foreach (var w in Shot("b2-up-from-inside")) yield return w; double up = Up(); int calm = 0, waited = 0; for (; waited < 60 && calm < 6; waited++) { yield return .5; calm = Math.Abs(Up() - up) < .4 ? calm + 1 : 0; up = Up(); } yield return 5; Check("holding the button raises it, and let go it swings a little and stays up", calm == 6 && up > 70 && Math.Abs(Up() - up) < 1, $"calm after {waited * .5:0.0} s at {up:0.0} degrees, {Up():0.0} five seconds later");
            foreach (var w in Server(() => { Set(Wall, 10, 10, 0, H, 12, 12); Yard.Player.Entity.TeleportToDouble(x0 + 10.5, y0 + H + 1.1, z0 + 12.5); })) yield return w; yield return 1.5; Look(At(1, H + 3, 1.5)); foreach (var w in Shot("b3-up-from-outside")) yield return w; foreach (var w in Server(() => Yard.Player.Entity.TeleportToDouble(x0 - 3.4, y0 + H + 1.1, z0 + 1.5))) yield return w; yield return 1.5;
            foreach (var w in Use(Drum, () => W().Gear < 0, "to let it down")) yield return w; int Decks() => Known.GetAllBodies().Count(b => b.Name == "bridge"); for (int i = 0; i < 1500 && Decks() > 0; i++) yield return .1; var end = Yard.Sapi.World.BlockAccessor.GetBlock(P(7, H, 1)).Code.Path;
            Check("a click lets it down, and it is firm blocks again", Decks() == 0 && end.StartsWith("plankslab"), $"{Decks()} bridges off the ground, {Up():0.0} degrees, {end}"); foreach (var w in Use(Drum, () => W().Gear == 0, "to brake")) yield return w; foreach (var w in Walk(At(9.5, H + 1, 1.5))) yield return w; Check("one walks across", Me.Pos.X - x0 > 8 && Me.Pos.Y - y0 > H + .4, $"at {Me.Pos.X - x0:0.0}, {Me.Pos.Y - y0:0.0} up"); Look(At(0, H + 2, 1.5)); foreach (var w in Shot("b4-down-again")) yield return w;
        }
    }
}
