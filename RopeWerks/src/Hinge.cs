using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AtlasCore.Api;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RopeWerks
{
    /// <summary>
    /// A beam that turns. A row of them between two solid blocks is one axle, and what is built onto its front swings on it: a drawbridge, a ramp, a hatch.
    /// It is built of ordinary blocks and stays that until a rope pulls on it. Then it comes loose and has weight, and when it lies in its place again and nothing pulls, it is blocks again and costs nothing.
    /// </summary>
    public sealed class HingeEntity : BlockEntity
    {
        /// <summary>How long a deck and its counterweight can be, how high what stands on it, and how wide the row.</summary>
        public const int Longest = 12, Tail = 4, High = 3, Widest = 9;
        /// <summary>A rope that pulls harder than this wants it up. With less than half of it on every rope it may lie down for good, in newtons.</summary>
        const double Tug = 100 * 9.81;
        /// <summary>It stops short of upright, or it would stay up there when the rope is let go.</summary>
        const double Stop = 80 * GameMath.DEG2RAD;

        IAtlasPhysicsApi atlas; RopeSystem system; double quiet;
        IReadOnlyCollection<IRope> Ropes => (system ??= Api.ModLoader.GetModSystem<RopeSystem>())?.Now ?? atlas.Ropes;
        /// <summary>When true, the hinge stops at level (0 degrees) so a drawbridge in the air carries walkers without a far bank.</summary>
        public bool LevelStop { get; private set; }

        public void SetLevelStop(bool on)
        {
            if (Api?.World?.BlockAccessor is not { } ba) { LevelStop = on; return; }
            if (Pos.dimension == 0 && Block is BlockHinge)
            {
                foreach (var p in Row())
                    if (ba.GetBlockEntity(p) is HingeEntity h) { h.LevelStop = on; h.MarkDirty(true); }
            }
            else { LevelStop = on; MarkDirty(true); }
        }

        internal List<BlockPos> RowBlocks() => Row();
        internal List<BlockPos> SwingBlocks(List<BlockPos> row) => Swings(row);
        internal Vec3i FacingDir => Front;
        internal static bool IsHeld(IBlockAccessor ba, BlockPos first, BlockPos last, Vec3i front) => Held(ba, first, last, Side(front));

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (RopeSystem.Rests(api)) return;
            atlas = api.ObjectCache.TryGetValue("atlasphysics.api", out var raw) ? raw as IAtlasPhysicsApi : null;
            if (atlas != null && api is ICoreServerAPI) RegisterGameTickListener(Watch, 250, api.World.Rand.Next(250));
        }

        // ------------------------------------------------------------ what belongs to it

        Vec3i Front => (BlockFacing.FromCode(Block?.Variant["side"]) ?? BlockFacing.NORTH).Normali;
        /// <summary>Along the row.</summary>
        static Vec3i Side(Vec3i f) => new(Math.Abs(f.Z), 0, Math.Abs(f.X));
        static BlockPos Go(BlockPos p, Vec3i d, int n) => p.AddCopy(d.X * n, d.Y * n, d.Z * n);
        static bool Free(Block b) => b == null || b.Id == 0 || b.IsLiquid() || b.CollisionBoxes is not { Length: > 0 };
        /// <summary>The ground, what grows on it and lies about. It is never part of a bridge.</summary>
        static bool Land(Block b) => b.BlockMaterial is EnumBlockMaterial.Soil or EnumBlockMaterial.Gravel or EnumBlockMaterial.Sand or EnumBlockMaterial.Plant or EnumBlockMaterial.Leaves or EnumBlockMaterial.Snow or EnumBlockMaterial.Ice or EnumBlockMaterial.Mantle || b.Code.Path.StartsWith("rock-");

        /// <summary>The whole row, from its first block on. Every block of it finds the same one.</summary>
        List<BlockPos> Row()
        {
            var ba = Api.World.BlockAccessor; var side = Side(Front); bool Same(BlockPos p) => ba.GetBlock(p).Id == Block.Id;
            var p = Pos.Copy(); for (int i = 0; i < Widest && Same(Go(p, side, -1)); i++) p = Go(p, side, -1);
            var row = new List<BlockPos>(); for (; row.Count < Widest && Same(p); p = Go(p, side, 1)) row.Add(p.Copy());
            return row;
        }

        /// <summary>Its ends lie in something solid.</summary>
        static bool Held(IBlockAccessor ba, BlockPos first, BlockPos last, Vec3i side) => !Free(ba.GetBlock(Go(first, side, -1))) && !Free(ba.GetBlock(Go(last, side, 1)));

        /// <summary>
        /// What would swing: in front everything as wide as the row, as far as the first gap or up to and with the first blocks that lie on something. Behind, the counterweight,
        /// but only as far as there is a pit below it, as deep as it has to go down. The floor of a gatehouse stays where it is.
        /// </summary>
        List<BlockPos> Swings(List<BlockPos> row)
        {
            var ba = Api.World.BlockAccessor; var f = Front; var all = new List<BlockPos>(row);
            bool Rank(int k, List<BlockPos> into, out bool lies)
            {
                lies = false; bool any = false;
                foreach (var h in row)
                {
                    var p = Go(h, f, k); var b = ba.GetBlock(p); if (Free(b) || Land(b)) continue; any = true; into.Add(p); if (!Free(ba.GetBlock(p.DownCopy()))) lies = true;
                    for (int up = 1; up <= High; up++) { var q = p.UpCopy(up); if (ba.GetBlock(q) is not { Id: not 0 } on || on.IsLiquid() || Land(on)) break; into.Add(q); }
                }
                return any;
            }
            for (int k = 1; k <= Longest && Rank(k, all, out bool lies) && !lies; k++) { }
            if (all.Count == row.Count) return all;
            for (int k = 1; k <= Tail; k++)
            {
                var rank = new List<BlockPos>(); if (!Rank(-k, rank, out bool lies) || lies) break;
                bool room = true; foreach (var h in row) for (int d = 1; d <= k && room; d++) room = Free(ba.GetBlock(Go(h, f, -k).DownCopy(d)));
                if (!room) break; all.AddRange(rank);
            }
            return all;
        }

        // ------------------------------------------------------------ loose and fast again

        void Watch(float dt)
        {
            if (Block is not BlockHinge) return;
            if (atlas.TryFindAboard(Pos, out var body, out var cell)) Swing(body, cell, dt); else if (Pos.dimension == 0) Rest();
        }

        /// <summary>It is blocks. Does a rope want it up?</summary>
        void Rest()
        {
            var o = Pos; var ropes = Ropes; if (ropes.Count == 0) return; bool near = false;
            foreach (var r in ropes) if (r.Tension > Tug && (Near(r.A) || Near(r.B))) { near = true; break; }
            bool Near(RopeEnd e) => e.Tie == RopeTie.World && e.Cell != null && Math.Abs(e.Cell.X - o.X) + Math.Abs(e.Cell.Z - o.Z) <= Longest + Widest && Math.Abs(e.Cell.Y - o.Y) <= High;
            if (!near) return;
            var row = Row(); if (row.Count == 0 || !row[0].Equals(Pos)) return;             // the first of the row speaks for all
            var parts = Swings(row); var set = new HashSet<BlockPos>(parts); if (parts.Count == row.Count || !Held(Api.World.BlockAccessor, row[0], row[^1], Side(Front))) return;
            foreach (var r in ropes) if (r.Tension > Tug && (Tied(r.A) != Tied(r.B))) { Loosen(parts); return; }
            bool Tied(RopeEnd e) => e.Tie == RopeTie.World && e.Cell != null && set.Contains(e.Cell);
        }

        void Loosen(List<BlockPos> parts)
        {
            var f = Front; var at = Pos.ToVec3d().Add(.5, .5, .5); var along = new Vec3d(-f.Z, 0, f.X); var api = Api; var home = atlas;
            // From here on this block entity is another one, aboard.
            var ba = api.World.BlockAccessor;
            bool stopLevel = LevelStop || Row().Any(p => (ba.GetBlockEntity(p) as HingeEntity)?.LevelStop == true);
            var body = home.Assemble("bridge", parts); if (body == null) return;
            home.TryCreateJoint(new JointSpec { Type = JointType.Axle, BodyAId = body.Id, LocalAnchorA = new Vec3d(.5, .5, .5), LocalAnchorB = at, LocalAxisA = along, LocalAxisB = along.Clone(), MinLimit = stopLevel ? 0 : -GameMath.PIHALF, MaxLimit = Stop }, out _, out _);
            api.World.PlaySoundAt(new AssetLocation("game:sounds/block/woodcreak_1"), at.X, at.Y, at.Z, null, true, 24);
        }

        void Swing(ISubGridBody body, BlockPos cell, float dt)
        {
            if (cell.X != 0 || cell.Y != 0 || cell.Z != 0) return;
            var axle = atlas.GetAllJoints().FirstOrDefault(j => j.BodyAId == body.Id && j.Type == JointType.Axle); if (axle == null) return;
            var ends = body.GetBlockPositions().Where(p => body.GetBlockCode(p.X, p.Y, p.Z) == Block.Code.ToString()).ToList(); var side = Side(Front);
            BlockPos World(BlockPos p) => body.LocalToWorld(new Vec3d(p.X + .5, p.Y + .5, p.Z + .5)).AsBlockPos;
            var first = World(ends.MinBy(p => p.X * side.X + p.Z * side.Z)); var last = World(ends.MaxBy(p => p.X * side.X + p.Z * side.Z));
            if (axle.Struck > 1) { var at = body.LocalToWorld(new Vec3d(Front.X * 6 + .5, .5, Front.Z * 6 + .5)); Api.World.PlaySoundAt(new AssetLocation(axle.Struck > 4 ? "game:sounds/block/largedoor-close" : "game:sounds/block/planks"), at.X, at.Y, at.Z, null, .6f, 48, Math.Min(1, (float)axle.Struck / 8)); axle.Struck = 0; }
            // The wall that held its end is gone.
            if (Api.World.BlockAccessor.GetChunkAtBlockPos(first) != null && Api.World.BlockAccessor.GetChunkAtBlockPos(last) != null && !Held(Api.World.BlockAccessor, first, last, side)) { atlas.RemoveJoint(axle.Id); return; }
            bool pulled = false;
            foreach (var r in Ropes) if (r.Tension > Tug / 2 && (r.A.Tie == RopeTie.Body && r.A.BodyId == body.Id || r.B.Tie == RopeTie.Body && r.B.BodyId == body.Id)) { pulled = true; break; }
            quiet = body.IsSleeping && !pulled && Math.Abs(axle.CurrentAngleRad) < 1e-6 ? quiet + dt : 0; if (quiet < 1) return;
            quiet = 0; var home = Api; var where = body.LocalToWorld(new Vec3d(.5, .5, .5)); if (atlas.SetDown(body.Id)) home.World.PlaySoundAt(new AssetLocation("game:sounds/effect/latch"), where.X, where.Y, where.Z, null, true, 16);
        }

        /// <summary>The last beam of a deck is broken: nothing holds it any more.</summary>
        public override void OnBlockBroken(IPlayer by = null)
        {
            if (Api?.Side == EnumAppSide.Server && atlas?.TryFindAboard(Pos, out var body, out var cell) == true && atlas.GetAllJoints().FirstOrDefault(j => j.BodyAId == body.Id && j.Type == JointType.Axle) is { } axle && (cell.X == 0 && cell.Y == 0 && cell.Z == 0 || body.GetBlockPositions().Count(p => body.GetBlockCode(p.X, p.Y, p.Z) == Block.Code.ToString()) < 2)) atlas.RemoveJoint(axle.Id);
            base.OnBlockBroken(by);
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            if (Api is not ICoreClientAPI || atlas == null || atlas.TryFindAboard(Pos, out _, out _)) return;
            var row = Row(); if (row.Count == 0) return; var ba = Api.World.BlockAccessor; if (!Held(ba, row[0], row[^1], Side(Front))) { dsc.AppendLine(Lang.Get("ropewerks:hinge-ends")); return; }
            var parts = Swings(row); if (parts.Count == row.Count) { dsc.AppendLine(Lang.Get("ropewerks:hinge-empty")); return; }
            if (atlas.Model(parts.Select(p => (p, ba.GetBlock(p))).ToList()) is not { } model) return;
            // What it would take at the outer end to lift it: that is what a chain has to do, and what a counterweight saves.
            var f = Front; int far = parts.Max(p => (p.X - Pos.X) * f.X + (p.Z - Pos.Z) * f.Z); double lever = (model.Position.X - Pos.X - .5) * f.X + (model.Position.Z - Pos.Z - .5) * f.Z, end = model.Mass * lever / Math.Max(1, far);
            dsc.AppendLine(Lang.Get("ropewerks:hinge-info", parts.Count, (model.Mass / 1000).ToString("0.0"))); dsc.AppendLine(end > 0 ? Lang.Get("ropewerks:hinge-lift", end.ToString("0")) : Lang.Get("ropewerks:hinge-heavy-tail"));
            dsc.AppendLine(Lang.Get(LevelStop ? "ropewerks:hinge-stop-on" : "ropewerks:hinge-stop-off"));
        }

        public override void ToTreeAttributes(ITreeAttribute tree) { base.ToTreeAttributes(tree); tree.SetBool("levelStop", LevelStop); }
        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world) { base.FromTreeAttributes(tree, world); LevelStop = tree.GetBool("levelStop"); }
    }

    public sealed class BlockHinge : Block
    {
        public override void OnBlockPlaced(IWorldAccessor world, BlockPos blockPos, ItemStack byItemStack = null)
        {
            base.OnBlockPlaced(world, blockPos, byItemStack);
            if (world.Side != EnumAppSide.Server || blockPos == null || blockPos.dimension != 0) return;
            if (world.BlockAccessor.GetBlockEntity(blockPos) is not HingeEntity placed) return;
            if (placed.RowBlocks().Any(p => !p.Equals(blockPos) && (world.BlockAccessor.GetBlockEntity(p) as HingeEntity)?.LevelStop == true))
                placed.SetLevelStop(true);
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer by, BlockSelection sel)
        {
            if (RopeSystem.Rests(world.Api) || sel?.Position == null) return false;
            // Require an empty hand so placing planks or extra hinge beams onto a hinge works normally.
            if (by?.InventoryManager?.ActiveHotbarSlot?.Empty == false) return false;
            if (sel.Position.dimension != 0)
            {
                if (world.Side == EnumAppSide.Server && by is IServerPlayer spRaise && spRaise.ConnectionState == EnumClientState.Playing)
                    spRaise.SendIngameError("ropewerks-hinge-raised", Lang.GetL(spRaise.LanguageCode ?? "en", "ropewerks:hinge-stop-lower-first"));
                return true;
            }
            if (world.BlockAccessor.GetBlockEntity(sel.Position) is not HingeEntity hinge) return false;
            var row = hinge.RowBlocks();
            if (by != null && (row.Count == 0 ? !world.Claims.TryAccess(by, sel.Position, EnumBlockAccessFlags.Use) : row.Any(p => !world.Claims.TryAccess(by, p, EnumBlockAccessFlags.Use))))
                return false;
            if (world.Side == EnumAppSide.Server)
            {
                bool next = !hinge.LevelStop;
                hinge.SetLevelStop(next);
                world.PlaySoundAt(new AssetLocation("game:sounds/effect/latch"), sel.Position.X + .5, sel.Position.Y + .5, sel.Position.Z + .5, null, true, 16);
                if (by is IServerPlayer sp && sp.ConnectionState == EnumClientState.Playing)
                    sp.SendMessage(GlobalConstants.InfoLogChatGroup, Lang.GetL(sp.LanguageCode ?? "en", next ? "ropewerks:hinge-stop-on" : "ropewerks:hinge-stop-off"), EnumChatType.Notification);
            }
            return true;
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection sel, IPlayer by) =>
            RopeSystem.Rests(world.Api) || sel?.Position?.dimension != 0 ? Array.Empty<WorldInteraction>() : new[] { new WorldInteraction { ActionLangCode = "ropewerks:hinge-help-stop", MouseButton = EnumMouseButton.Right, RequireFreeHand = true } };
    }
}
