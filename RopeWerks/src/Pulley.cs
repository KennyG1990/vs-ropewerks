using System;
using System.Text;
using AtlasCore.Api;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace RopeWerks
{
    /// <summary>Shared helpers for pulley blocks and multi-sheave block-and-tackle statistics.</summary>
    public static class PulleyOps
    {
        /// <summary>Bearing friction loss per pass over an iron sheave (~4%).</summary>
        public const double SheaveFriction = 0.04;

        /// <summary>Counts ropes reeved through or tied to this pulley block, total line parts, and combined tension in kg.</summary>
        public static (int Ropes, int Parts, double LoadKg) StatsOnBlock(IAtlasPhysicsApi atlas, ISubGridBody aboard, BlockPos cell)
        {
            if (atlas == null || cell == null) return (0, 0, 0);
            int ropes = 0, parts = 0;
            double pullN = 0;
            foreach (var r in atlas.Ropes)
            {
                bool touched = false;
                if (Match(r.A)) { parts++; pullN += r.Tension; touched = true; }
                if (Match(r.B)) { parts++; pullN += r.Tension; touched = true; }
                var guides = r.Guides;
                if (guides != null)
                {
                    for (int i = 0; i < guides.Count; i++)
                    {
                        if (!Match(guides[i].At)) continue;
                        parts += 2;
                        pullN += r.Tension * 2.0;
                        touched = true;
                    }
                }
                if (touched) ropes++;
            }
            return (ropes, parts, pullN / 9.81);

            bool Match(RopeEnd e)
            {
                if (e?.Cell == null) return false;
                if (aboard != null) return e.Tie == RopeTie.Body && e.BodyId == aboard.Id && e.Cell.X == cell.X && e.Cell.Y == cell.Y && e.Cell.Z == cell.Z;
                return e.Tie == RopeTie.World && e.Cell.Equals(cell);
            }
        }
    }

    /// <summary>
    /// Wooden-cheek pulley block with a grooved iron sheave wheel and a dead-end becket eye.
    /// Bolt onto beams, crane jibs, ship yardarms, or ringed loose cargo loads to build 2:1, 3:1, 4:1, or 6:1 block-and-tackle rigs.
    /// Right-click with a tied coil to reeve the rope through the sheave; Shift + right-click to tie off on the becket eye.
    /// </summary>
    public sealed class BlockPulley : Block
    {
        public BlockFacing Side => BlockFacing.FromCode(Variant?["side"]) ?? BlockFacing.DOWN;

        /// <summary>Center of the grooved iron sheave wheel (6.9/16 along the pulley axis from its bolted base).</summary>
        public Vec3d SheaveOffset()
        {
            var n = Side.Normalf;
            return new Vec3d(0.5 - n.X * 0.07, 0.5 - n.Y * 0.07, 0.5 - n.Z * 0.07);
        }

        /// <summary>Dead-end becket eye at the nose of the cheek frame (12.2/16 along the pulley axis).</summary>
        public Vec3d BecketOffset()
        {
            var n = Side.Normalf;
            return new Vec3d(0.5 + n.X * 0.26, 0.5 + n.Y * 0.26, 0.5 + n.Z * 0.26);
        }

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            if (blockSel?.Position == null) return false;
            var face = blockSel.Face ?? BlockFacing.DOWN;
            var hostPos = blockSel.Position.AddCopy(face.Opposite);
            var host = world.BlockAccessor.GetBlock(hostPos, BlockLayersAccess.MostSolid);
            if (WeightOps.IsFree(host))
            {
                failureCode = "ropewerks-pulley-needs-solid";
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

        public override string GetPlacedBlockInfo(IWorldAccessor world, BlockPos pos, IPlayer forPlayer)
        {
            var sb = new StringBuilder(base.GetPlacedBlockInfo(world, pos, forPlayer));
            if (RopeSystem.Rests(world.Api)) return sb.ToString();
            var atlas = world.Api?.ObjectCache?.TryGetValue("atlasphysics.api", out var raw) == true ? raw as IAtlasPhysicsApi : null;
            if (atlas == null) return sb.ToString();
            bool aboard = atlas.TryFindAboard(pos, out var ship, out var cell);
            var (ropes, parts, loadKg) = PulleyOps.StatsOnBlock(atlas, aboard ? ship : null, aboard ? cell : pos);
            if (ropes == 0) sb.AppendLine(Lang.Get("ropewerks:pulley-info-empty"));
            else sb.AppendLine(Lang.Get("ropewerks:pulley-info-load", ropes, parts, loadKg.ToString("0")));
            return sb.ToString();
        }
    }
}
