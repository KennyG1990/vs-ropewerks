using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using AtlasCore.Api;
using RopeWerks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace RopeOld
{
    /// <summary>
    /// Compiled against a version that is out already, and only ever run with that one: it builds what players have in their worlds. Only calls that every version has.
    /// The part 'upgraded' of the robot then opens the same world with the new version. What it needs to know is written into the save.
    /// </summary>
    public sealed class Maker : ModSystem
    {
        ICoreServerAPI sapi; IBlockAccessor ba; IAtlasPhysicsApi atlas; BlockPos o; IEnumerator<double> work; double wait;
        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        public override double ExecuteOrder() => 2;
        public override void StartServerSide(ICoreServerAPI api)
        {
            if (Environment.GetEnvironmentVariable("ROPE_TEST") != "1") return; sapi = api; ba = api.World.BlockAccessor;
            api.ChatCommands.Create("ropetest").WithDescription("Builds an old world").RequiresPrivilege(Privilege.controlserver).WithArgs(api.ChatCommands.Parsers.Word("parts")).HandleWith(_ => { atlas = (IAtlasPhysicsApi)api.ObjectCache["atlasphysics.api"]; work = Build().GetEnumerator(); api.Event.RegisterGameTickListener(Go, 20); return TextCommandResult.Success("begun"); });
        }
        void Go(float dt)
        {
            if (work == null || (wait -= dt) > 0) return;
            try { if (work.MoveNext()) { wait = work.Current; return; } } catch (Exception e) { Log("FAIL it threw: " + e); }
            work = null; Log("DONE");
        }
        void Log(string s) => sapi.Logger.Notification("[ropetest] " + s.Replace("{", "(").Replace("}", ")"));
        BlockPos P(int x, int y, int z) => o.AddCopy(x, y, z);
        static Vec3d Mid(BlockPos p, double y) => new(p.X + .5, p.Y + y, p.Z + .5);
        BlockPos Set(string code, int x, int y, int z) { var p = P(x, y, z); ba.SetBlock((sapi.World.GetBlock(new AssetLocation(code)) ?? throw new Exception("no block " + code)).Id, p); return p; }
        ItemCoil Coil(string of) => (ItemCoil)sapi.World.GetItem(new AssetLocation("ropewerks:coil-" + of));
        // Hooks and splices came with 0.1.0-rc.9. A version without them builds the same world without them.
        static readonly Type ops = typeof(ItemCoil).Assembly.GetType("RopeWerks.HookOps");
        static string Token(string field) => ops == null ? null : (string)ops.GetMethod("AddToken").Invoke(null, new[] { "", ops.GetField(field).GetValue(null) });
        static ItemStack Roll(ItemCoil c, double blocks, int strands = 1) => ops == null ? (ItemStack)typeof(ItemCoil).GetMethod("Roll", new[] { typeof(double), typeof(int) }).Invoke(c, new object[] { blocks, strands }) : (ItemStack)typeof(ItemCoil).GetMethod("Roll", new[] { typeof(double), typeof(int), typeof(bool) }).Invoke(c, new object[] { blocks, strands, true });
        static bool Spliced(ItemStack x) => ops != null && (bool)typeof(ItemCoil).GetMethod("IsSpliced").Invoke(null, new object[] { x });

        IEnumerable<double> Build()
        {
            int spawn = sapi.WorldManager.MapSizeX / 2, cx = spawn >> 5; sapi.WorldManager.LoadChunkColumnPriority(cx - 2, cx - 2, cx + 2, cx + 2, new ChunkLoadOptions { KeepLoaded = true }); for (int i = 0; i < 600 && Enumerable.Range(-2, 5).Any(x => Enumerable.Range(-2, 5).Any(z => ba.GetChunk(cx + x, 0, cx + z) == null)); i++) yield return .1;
            o = new BlockPos(spawn, ba.GetTerrainMapheightAt(new BlockPos(spawn, 1, spawn, 0)) + 1, spawn, 0); var told = new List<object> { o.X, o.Y, o.Z };
            // A stone hangs on a winch, with the screw one notch from loose. Only one block below the winch: what hangs in front of a whole pillar rubs against it, sticks, and drops into the chain.
            Set("game:rock-granite", -6, 10, 0); var at = Set("ropewerks:winch-south", -6, 11, 0); yield return .5; var w = (WinchEntity)ba.GetBlockEntity(at); w.PutOn(null, new DummySlot(Coil("iron").Roll(25)), Coil("iron")); var chain = w.Rope; w.Set(3); atlas.SetRopeLength(chain.Id, 6, 25);
            var drum = chain.PointAt(chain.Length); var stone = atlas.CreateBody("stone", drum); stone.SetBlock(0, 0, 0, "game:rock-granite"); stone.GetType().GetProperty("Position").SetValue(stone, stone.Position + (new Vec3d(drum.X, drum.Y - 6, drum.Z + .6) - stone.LocalToWorld(new Vec3d(.5, 1, .5)))); atlas.TieRope(chain.Id, false, RopeEnd.ToBody(stone.Id, new Vec3d(.5, 1, .5), new BlockPos(0, 0, 0, 0)));
            // Another winch, released, with nothing on its rope.
            for (int y = 0; y <= 3; y++) Set("game:rock-granite", -10, y, 0); var second = Set("ropewerks:winch-south", -10, 4, 0); yield return .5; var w2 = (WinchEntity)ba.GetBlockEntity(second); w2.PutOn(null, new DummySlot(Coil("flax").Roll(15)), Coil("flax")); var idle = w2.Rope; w2.Set(1); w2.Brake(false);
            // A rope of three strands with a splice, between two posts. Another one hangs down with a hook on its end.
            var a = Set("game:rock-granite", 0, 0, 6); var b = Set("game:rock-granite", 8, 0, 6); var roll = Roll(Coil("flax"), 9, 3); var thick = atlas.AddRope(Coil("flax").SpecOf(roll), RopeEnd.ToWorld(Mid(a, 1.05), a), RopeEnd.ToWorld(Mid(b, 1.05), b), 8.3, 9); thick.Note = Token("SpliceAToken") ?? thick.Note;
            var beam = Set("game:rock-granite", 4, 8, 0); var hang = atlas.AddRope(Coil("steel").Spec, RopeEnd.Loose(), RopeEnd.ToWorld(Mid(beam, -.04), beam), 5, 5, new[] { Mid(beam, -5.04), Mid(beam, -.04) }); hang.Note = Token("HookAToken") ?? hang.Note;
            // A ring that belongs to somebody, and one of every other block.
            Set("game:rock-granite", -2, 0, 6); var ring = (RingEntity)ba.GetBlockEntity(Set("ropewerks:ring-up", -2, 1, 6)); ring.OwnerUid = "saver"; ring.MarkDirty(); int n = 0; var others = sapi.World.Blocks.Where(q => q?.Code?.Domain == "ropewerks" && !q.Code.Path.StartsWith("winch") && !q.Code.Path.StartsWith("ring")).GroupBy(q => q.FirstCodePart()).Select(g => g.First().Code.ToString()).ToList(); foreach (var code in others) { Set("game:rock-granite", -10 + n, 0, 10); Set(code, -10 + n, 1, 10); n += 2; }
            // A chest with every thing this version has, and coils of odd lengths.
            var chest = (BlockEntityContainer)ba.GetBlockEntity(Set("game:chest-east", 8, 0, 0)); var things = new List<ItemStack> { Coil("flax").Roll(17.3), Roll(Coil("flax"), 7.4), Coil("reed").Roll(12.5, 3), Coil("leather").Roll(9.1, 2), Coil("iron").Roll(22.2), Coil("steel").Roll(31.7), ((ItemCoil)sapi.World.GetItem(new AssetLocation("ropewerks:ladder-flax"))).Roll(6.5) }; string coils = string.Join(",", things.Select(x => FormattableString.Invariant($"{x.Collectible.Code.Path}:{ItemCoil.LengthOf(x):0.00}:{((ItemCoil)x.Collectible).SpecOf(x).Breaks / 9810:0.00}{(Spliced(x) ? ":spliced" : "")}"))); things.AddRange(sapi.World.Items.Where(q => q?.Code?.Domain == "ropewerks" && q is not ItemCoil).Select(q => new ItemStack(q))); for (int i = 0; i < Math.Min(things.Count, chest.Inventory.Count); i++) chest.Inventory[i].Itemstack = things[i]; chest.MarkDirty();
            yield return 6;
            told.AddRange(new object[] { chain.Id, chain.Length, stone.Id, stone.Position.Y, thick.Id, thick.Spec.Breaks, hang.Id, string.Join(",", others), string.Join(",", Enumerable.Range(0, chest.Inventory.Count).Where(i => !chest.Inventory[i].Empty).Select(i => chest.Inventory[i].Itemstack.Collectible.Code)), coils, idle.Id, idle.Length, ops != null });
            sapi.WorldManager.SaveGame.StoreData("ropeold", Encoding.UTF8.GetBytes(string.Join(" ", told.Select(v => v is double d ? d.ToString("R", CultureInfo.InvariantCulture) : v.ToString()))));
            bool ok = atlas.GetRope(chain.Id)?.A.Tie == RopeTie.Body && atlas.Ropes.Count == 4 && w.Notch == 3 && w.Gear == 0 && w2.Gear == -1 && w2.Notch == 1 && things.Count <= chest.Inventory.Count; Log(FormattableString.Invariant($"{(ok ? "PASS" : "FAIL")} the old version builds its world: {atlas.Ropes.Count} ropes, {chain.Length:0.00} out on the winch at {chain.Tension:0} N, {others.Count} other blocks, {things.Count} things in the chest"));
        }
    }
}
