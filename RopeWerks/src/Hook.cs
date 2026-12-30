using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AtlasCore.Api;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RopeWerks
{
    /// <summary>
    /// Shared helpers for lifting hooks — both mounted hull/crane cargo hooks (<see cref="BlockHook"/>)
    /// and mid-air hoist hooks fitted onto a rope's loose end via note tokens ("hookA" / "hookB").
    /// </summary>
    public static class HookOps
    {
        public const int MaxRopes = 4;
        public const string HookAToken = "hookA";
        public const string HookBToken = "hookB";
        public const string SpliceAToken = "spliceA";
        public const string SpliceBToken = "spliceB";

        public static bool HasToken(string note, string token)
        {
            if (string.IsNullOrEmpty(note) || string.IsNullOrEmpty(token)) return false;
            int idx = 0;
            while (idx <= note.Length - token.Length)
            {
                int found = note.IndexOf(token, idx, StringComparison.Ordinal);
                if (found < 0) return false;
                bool leftOk = found == 0 || note[found - 1] == ';';
                int end = found + token.Length;
                bool rightOk = end == note.Length || note[end] == ';';
                if (leftOk && rightOk) return true;
                idx = found + 1;
            }
            return false;
        }

        public static string AddToken(string note, string token)
        {
            if (string.IsNullOrEmpty(token) || HasToken(note, token)) return note ?? "";
            return string.IsNullOrEmpty(note) ? token : note + ";" + token;
        }

        public static string RemoveToken(string note, string token)
        {
            if (string.IsNullOrEmpty(note) || string.IsNullOrEmpty(token) || !HasToken(note, token)) return note ?? "";
            var parts = note.Split(';', StringSplitOptions.RemoveEmptyEntries).Where(p => p != token);
            return string.Join(";", parts);
        }

        public static bool HasHook(IRope r, bool endB) => r != null && HasToken(r.Note, endB ? HookBToken : HookAToken);
        public static bool HasSplice(IRope r, bool endB) => r != null && HasToken(r.Note, endB ? SpliceBToken : SpliceAToken);
        public static bool IsHookItem(ItemStack stack) => stack?.Block is BlockHook;

        public static ItemStack MakeHookStack(IWorldAccessor world, int count = 1)
        {
            var blk = world?.GetBlock(new AssetLocation("ropewerks:hook-down"));
            return blk == null ? null : new ItemStack(blk, Math.Max(1, count));
        }

        public static void GiveHooks(IWorldAccessor world, IAtlasPhysicsApi atlas, IServerPlayer to, int count, Vec3d fallbackAt = null)
        {
            if (count <= 0) return;
            var stack = MakeHookStack(world, count);
            if (stack == null) return;
            // The game says yes already when only a part of it went in.
            to?.InventoryManager.TryGiveItemstack(stack, true); if (stack.StackSize <= 0) return;
            var at = fallbackAt ?? (to?.Entity != null ? (atlas?.PosInWorld(to.Entity)?.XYZ ?? to.Entity.Pos.XYZ).Add(0, 0.5, 0) : null);
            if (at != null) world.SpawnItemEntity(stack, at);
        }

        public static int CountHookedToRope(IAtlasPhysicsApi atlas, Guid parentRopeId, bool endB)
        {
            return atlas == null ? 0 : CountHookedToRope(atlas.Ropes, parentRopeId, endB);
        }

        internal static int CountHookedToRope(IEnumerable<IRope> ropes, Guid parentRopeId, bool endB)
        {
            int n = 0;
            foreach (var r in ropes)
            {
                if (r.A.Tie == RopeTie.Hook && r.A.HookRopeId == parentRopeId && r.A.HookEndB == endB) n++;
                if (r.B.Tie == RopeTie.Hook && r.B.HookRopeId == parentRopeId && r.B.HookEndB == endB) n++;
            }
            return n;
        }

        public static bool SameBlockEnd(RopeEnd e, RopeEnd target)
        {
            if (e == null || target == null || e.Tie != target.Tie || e.Cell == null || target.Cell == null) return false;
            if (e.Tie == RopeTie.World) return e.Cell.Equals(target.Cell);
            if (e.Tie == RopeTie.Body) return e.BodyId == target.BodyId && e.Cell.X == target.Cell.X && e.Cell.Y == target.Cell.Y && e.Cell.Z == target.Cell.Z;
            return false;
        }

        public static int CountHookedToBlock(IAtlasPhysicsApi atlas, RopeEnd target)
        {
            if (atlas == null || target == null) return 0;
            int n = 0;
            foreach (var r in atlas.Ropes)
            {
                if (SameBlockEnd(r.A, target)) n++;
                if (SameBlockEnd(r.B, target)) n++;
            }
            return n;
        }

        public static (int Count, double LoadKg) StatsOnBlock(IAtlasPhysicsApi atlas, ISubGridBody aboard, BlockPos cell)
        {
            if (atlas == null || cell == null) return (0, 0);
            int count = 0; double pullN = 0;
            foreach (var r in atlas.Ropes)
            {
                bool hitA = Match(r.A), hitB = Match(r.B);
                if (hitA) { count++; pullN += r.Tension; }
                if (hitB) { count++; pullN += r.Tension; }
            }
            return (count, pullN / 9.81);

            bool Match(RopeEnd e)
            {
                if (e?.Cell == null) return false;
                if (aboard != null) return e.Tie == RopeTie.Body && e.BodyId == aboard.Id && e.Cell.X == cell.X && e.Cell.Y == cell.Y && e.Cell.Z == cell.Z;
                return e.Tie == RopeTie.World && e.Cell.Equals(cell);
            }
        }

        /// <summary>True when clicking this rope end with an empty hand should immediately unclip a hook.</summary>
        public static bool CanOneClickUnclip(IAtlasPhysicsApi atlas, IRope r, bool endB)
        {
            if (atlas == null || r == null) return false;
            var e = endB ? r.B : r.A;
            if (e.Tie == RopeTie.Hook) return true;
            if (!HasHook(r, endB)) return false;
            if (e.Tie is RopeTie.World or RopeTie.Body) return true;
            if (e.Tie == RopeTie.Loose && CountHookedToRope(atlas, r.Id, endB) > 0) return true;
            return false;
        }
    }

    /// <summary>
    /// Forged iron lifting hook (ROPE-3).
    /// Bolt it under a ship hull or crane to hang up to four sling ropes from one point and release all of them with one click,
    /// OR right-click a loose rope end while holding it to fit a hanging cargo hook onto the end of that rope.
    /// </summary>
    public sealed class BlockHook : Block
    {
        public BlockFacing Side => BlockFacing.FromCode(Variant?["side"]) ?? BlockFacing.DOWN;

        /// <summary>Saddle attachment point right inside the curved J-hook bowl.</summary>
        public Vec3d KnotOffset()
        {
            var n = Side.Normalf;
            return new Vec3d(0.5 + n.X * 0.16, 0.5 + n.Y * 0.16, 0.5 + n.Z * 0.16);
        }

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            if (blockSel?.Position == null) return false;
            var face = blockSel.Face ?? BlockFacing.DOWN;
            var hostPos = blockSel.Position.AddCopy(face.Opposite);
            var host = world.BlockAccessor.GetBlock(hostPos, BlockLayersAccess.MostSolid);
            if (WeightOps.IsFree(host))
            {
                failureCode = "ropewerks-hook-needs-solid";
                return false;
            }
            if (byPlayer != null && blockSel.Position.dimension == 0 && !world.Claims.TryAccess(byPlayer, hostPos, EnumBlockAccessFlags.BuildOrBreak))
            {
                failureCode = "claimed";
                return false;
            }
            var oriented = world.GetBlock(CodeWithVariant("side", face.Code)) ?? this;
            if (!oriented.CanPlaceBlock(world, byPlayer, blockSel, ref failureCode)) return false;
            return oriented.DoPlaceBlock(world, byPlayer, blockSel, itemstack);
        }

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos)
        {
            var baseBlock = world.GetBlock(CodeWithVariant("side", "down")) ?? this;
            return new ItemStack(baseBlock);
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (RopeSystem.Rests(world.Api) || blockSel?.Position == null || byPlayer?.Entity == null) return false;
            // Empty-hand right-click (no Shift) immediately releases all ropes clipped to this cargo hook.
            if (byPlayer.InventoryManager?.ActiveHotbarSlot?.Empty == false) return false;
            if (byPlayer.Entity.Controls is { ShiftKey: true } or { Sneak: true }) return false;
            var atlas = world.Api?.ObjectCache?.TryGetValue("atlasphysics.api", out var raw) == true ? raw as IAtlasPhysicsApi : null;
            if (atlas == null) return false;

            bool aboard = atlas.TryFindAboard(blockSel.Position, out var ship, out var cell);
            if (!aboard && blockSel.Position.dimension == 0 && !world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use))
                return false;

            var targetCell = aboard ? cell : blockSel.Position;
            var (count, _) = HookOps.StatsOnBlock(atlas, aboard ? ship : null, targetCell);
            if (count == 0) return false;

            if (world.Side == EnumAppSide.Server)
            {
                int released = 0;
                foreach (var r in atlas.Ropes.ToList())
                {
                    bool hitA = Match(r.A), hitB = Match(r.B);
                    if (hitA) { atlas.TieRope(r.Id, false, RopeEnd.Loose()); released++; }
                    if (hitB && !RopeSystem.OnWinch(r)) { atlas.TieRope(r.Id, true, RopeEnd.Loose()); released++; }
                }
                if (released > 0)
                {
                    var at = aboard
                        ? ship.LocalToWorld(new Vec3d(cell.X + 0.5, cell.Y + 0.5, cell.Z + 0.5))
                        : blockSel.Position.ToVec3d().Add(0.5, 0.5, 0.5);
                    world.PlaySoundAt(new AssetLocation("game:sounds/effect/latch"), at.X, at.Y, at.Z, null, true, 18, 0.85f);
                }

                bool Match(RopeEnd e)
                {
                    if (e?.Cell == null) return false;
                    if (aboard) return e.Tie == RopeTie.Body && e.BodyId == ship.Id && e.Cell.X == cell.X && e.Cell.Y == cell.Y && e.Cell.Z == cell.Z;
                    return e.Tie == RopeTie.World && e.Cell.Equals(blockSel.Position);
                }
            }
            return true;
        }

        public override string GetPlacedBlockInfo(IWorldAccessor world, BlockPos pos, IPlayer forPlayer)
        {
            var sb = new StringBuilder(base.GetPlacedBlockInfo(world, pos, forPlayer));
            if (RopeSystem.Rests(world.Api)) return sb.ToString();
            var atlas = world.Api?.ObjectCache?.TryGetValue("atlasphysics.api", out var raw) == true ? raw as IAtlasPhysicsApi : null;
            if (atlas == null) return sb.ToString();
            bool aboard = atlas.TryFindAboard(pos, out var ship, out var cell);
            var (count, loadKg) = HookOps.StatsOnBlock(atlas, aboard ? ship : null, aboard ? cell : pos);
            sb.AppendLine(Lang.Get("ropewerks:hook-info-ropes", count, HookOps.MaxRopes));
            if (count > 0) sb.AppendLine(Lang.Get("ropewerks:hook-info-load", loadKg.ToString("0")));
            return sb.ToString();
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer) =>
            RopeSystem.Rests(world.Api) ? Array.Empty<WorldInteraction>() : new[]
            {
                new WorldInteraction { ActionLangCode = "ropewerks:hook-help-release", MouseButton = EnumMouseButton.Right, RequireFreeHand = true }
            };
    }
}
