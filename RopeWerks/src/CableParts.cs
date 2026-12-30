using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent.Mechanics;

namespace RopeWerks
{
    /// <summary>What a coil in the hand remembers while somebody walks along the stands of a cableway.</summary>
    public static class CableLaying
    {
        public const string Way = "cable"; public const int MostStands = 24;
        /// <summary>The stands so far, and which of them are wheels: the first ones may be out of sight long before the last.</summary>
        public static List<(BlockPos At, bool Wheel)> Of(ItemStack s) { var all = new List<(BlockPos, bool)>(); if ((s?.Attributes[Way] as IntArrayAttribute)?.value is { } v) for (int i = 0; i + 3 < v.Length; i += 4) all.Add((new BlockPos(v[i], v[i + 1], v[i + 2], 0), v[i + 3] == 1)); return all; }
        static void Keep(ItemSlot slot, List<(BlockPos At, bool Wheel)> all) { if (all.Count == 0) slot.Itemstack.Attributes.RemoveAttribute(Way); else slot.Itemstack.Attributes[Way] = new IntArrayAttribute(all.SelectMany(p => new[] { p.At.X, p.At.Y, p.At.Z, p.Wheel ? 1 : 0 }).ToArray()); slot.MarkDirty(); }

        /// <summary>A click with a coil on a wheel or a saddle. True when the coil was meant for the cableway.</summary>
        public static bool Click(IWorldAccessor world, IPlayer by, BlockPos at, bool wheel)
        {
            var slot = by.InventoryManager.ActiveHotbarSlot; if (slot?.Itemstack?.Collectible is not ItemCoil { Ladder: false } || ItemCoil.RopeOf(slot.Itemstack) != null) return false; if (by is not IServerPlayer who) return true;
            void Say(string key, params object[] a) => who.SendIngameError("ropewerks-" + key, Lang.GetL(who.LanguageCode, "ropewerks:" + key, a)); var all = Of(slot.Itemstack); var system = world.Api.ModLoader.GetModSystem<CableSystem>();
            // What was taken away meanwhile is not on the way any more. Without its first wheel one begins again.
            if (all.Count > 0 && CableSystem.Stands(world.BlockAccessor, all[0].At) == false) all.Clear(); all.RemoveAll(p => CableSystem.Stands(world.BlockAccessor, p.At) == false);
            if (all.Count == 0) { slot.Itemstack.Attributes.RemoveAttribute(Way); if (!wheel) { Say("cable-first-wheel"); return true; } if (system.LineAt(at) != null) { Say("cable-taken"); return true; } Keep(slot, new() { (at.Copy(), true) }); world.PlaySoundAt(new AssetLocation("game:sounds/effect/ropestretch"), at.X + .5, at.Y + .5, at.Z + .5); return true; }
            if (all[0].At.Equals(at)) { Keep(slot, new()); Say("cable-again"); return true; }
            if (all.Any(p => p.At.Equals(at))) { Say("cable-has-it"); return true; } if (CableSystem.TooSteep(all[^1].At, at)) { Say("cable-steep"); return true; } if (!wheel && all.Count >= MostStands - 1) { Say("cable-most", MostStands); return true; } all.Add((at.Copy(), wheel)); if (!wheel) { Keep(slot, all); world.PlaySoundAt(new AssetLocation("game:sounds/effect/ropestretch"), at.X + .5, at.Y + .5, at.Z + .5); return true; }
            slot.Itemstack.Attributes.RemoveAttribute(Way); string why = system.Lay(who, all, slot); if (why == null) return true; if (slot.Itemstack != null) { all.RemoveAt(all.Count - 1); Keep(slot, all); } if (why != "") Say(why); return true;
        }
    }

    /// <summary>A wheel that lies flat and turns the rope of a cableway round. A shaft from above or below drives it. The screw on top is for the whole line, and either wheel's will do.</summary>
    public sealed class BlockCableWheel : BlockMPBase
    {
        public const double High = .5; public const int Screw = 1;
        public override bool HasMechPowerConnectorAt(IWorldAccessor world, BlockPos pos, BlockFacing face, BlockMPBase forBlock) => face.IsVertical;
        public override void DidConnectAt(IWorldAccessor world, BlockPos pos, BlockFacing face) { }
        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer by, ItemStack stack, BlockSelection sel, ref string failure)
        {
            if (!base.TryPlaceBlock(world, by, stack, sel, ref failure)) return false; tryConnect(world, by, sel.Position, BlockFacing.DOWN); tryConnect(world, by, sel.Position, BlockFacing.UP); return true;
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer by, BlockSelection sel)
        {
            if (RopeSystem.Rests(world.Api) || !world.Claims.TryAccess(by, sel.Position, EnumBlockAccessFlags.Use)) return false; if (CableLaying.Click(world, by, sel.Position, true)) return true;
            if (world.Side == EnumAppSide.Client) return world.Api.ModLoader.GetModSystem<CableView>()?.LineAt(sel.Position) != null; var system = world.Api.ModLoader.GetModSystem<CableSystem>(); if (system.LineAt(sel.Position) is not { } line) return false; var c = by.Entity.Controls; bool shift = c.ShiftKey || c.Sneak;
            if (c.CtrlKey) { system.Fetch(line, (IServerPlayer)by); return true; }
            if (sel.SelectionBoxIndex == Screw) { if (!system.MayRun(line, (IServerPlayer)by)) return true; system.Screw(line, line.Notch + (shift ? -1 : 1)); world.PlaySoundAt(new AssetLocation("game:sounds/effect/latch"), sel.Position.X + .5, sel.Position.Y + .5, sel.Position.Z + .5); return true; }
            system.Lever(line, line.Gear != 0 ? 0 : shift ? -1 : 1); world.PlaySoundAt(new AssetLocation("game:sounds/effect/latch"), sel.Position.X + .5, sel.Position.Y + .5, sel.Position.Z + .5); return true;
        }

        public override void OnBlockRemoved(IWorldAccessor world, BlockPos pos) { if (world.Side == EnumAppSide.Server && !RopeSystem.Rests(world.Api)) world.Api.ModLoader.GetModSystem<CableSystem>().StandGone(pos); base.OnBlockRemoved(world, pos); }
        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection sel, IPlayer by)
        {
            if (RopeSystem.Rests(world.Api)) return Array.Empty<WorldInteraction>(); WorldInteraction Say(string what, string key = null) => new() { ActionLangCode = "ropewerks:cable-help-" + what, MouseButton = EnumMouseButton.Right, HotKeyCode = key };
            if (world.Api.ModLoader.GetModSystem<CableView>()?.LineAt(sel.Position) == null) return new[] { Say("rope") }; return sel.SelectionBoxIndex == Screw ? new[] { Say("tighter"), Say("looser", "shift") } : new[] { Say("lever"), Say("back", "shift"), Say("down", "ctrl") };
        }
        public override string GetPlacedBlockInfo(IWorldAccessor world, BlockPos pos, IPlayer forPlayer) => RopeSystem.Rests(world.Api) ? "" : world.Api.ModLoader.GetModSystem<CableView>()?.Tell(pos) ?? "";
    }

    /// <summary>The shaft of a cable wheel. What the rope needs brakes it, and a line that runs downhill drives it.</summary>
    public sealed class CablePower : BEBehaviorMPBase
    {
        public CablePower(BlockEntity be) : base(be) { }
        /// <summary>What the rope wants at the wheel, in newtons. Below nothing the rope drives the shaft.</summary>
        public double Pull;
        public bool Joined => Network != null;
        double Turning => Math.Abs((Network?.Speed ?? 0) * GearedRatio) * WinchPower.Turning;
        /// <summary>Turns a minute, and how fast the rope runs at that, in blocks a second.</summary>
        public double Turns => Turning * 60 / GameMath.TWOPI;
        public double Runs => Turning * Cable.Radius;
        public override void SetOrientations() => AxisSign = new[] { 0, 1, 0 };
        public override float GetResistance() => (float)(.002 + Math.Max(0, Pull) * Cable.Radius / WinchPower.Strength);
        public override float GetTorque(long tick, float speed, out float resistance)
        {
            resistance = GetResistance(); if (Pull >= 0) return 0; double fast = Math.Abs(speed) * WinchPower.Turning * Cable.Radius, most = Cable.Governed;
            // A brake at the wheel holds a line that runs by itself, so that it does not run away with the mill.
            if (fast > most) resistance += (float)Math.Min(.8, (fast - most) * .5); return (float)(-Pull * Cable.Radius / WinchPower.Strength * Math.Clamp(2 - fast / most, 0, 1)) * (speed < 0 ? -1 : 1);
        }
        protected override CompositeShape GetShape() => new() { Base = new AssetLocation("ropewerks:shapes/block/cablewheel-stub.json") };
        public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator) { base.OnTesselation(mesher, tesselator); return false; }
        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder sb) { }
    }

    public sealed class CableWheelEntity : BlockEntity { }

    /// <summary>Two rollers on a beam, on top of a pylon. It turns itself to the rope that lies on it.</summary>
    public sealed class BlockCableSaddle : Block
    {
        public const double High = .8;
        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer by, ItemStack stack, BlockSelection sel, ref string failure)
        {
            if (!base.TryPlaceBlock(world, by, stack, sel, ref failure)) return false; if (world.BlockAccessor.GetBlockEntity(sel.Position) is CableSaddleEntity e) { e.Turned = (float)(Math.Round(by.Entity.Pos.Yaw / GameMath.PIHALF) * GameMath.PIHALF); e.MarkDirty(true); } return true;
        }
        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer by, BlockSelection sel) => !RopeSystem.Rests(world.Api) && world.Claims.TryAccess(by, sel.Position, EnumBlockAccessFlags.Use) && CableLaying.Click(world, by, sel.Position, false);
        public override void OnBlockRemoved(IWorldAccessor world, BlockPos pos) { if (world.Side == EnumAppSide.Server && !RopeSystem.Rests(world.Api)) world.Api.ModLoader.GetModSystem<CableSystem>().StandGone(pos); base.OnBlockRemoved(world, pos); }
        public override string GetPlacedBlockInfo(IWorldAccessor world, BlockPos pos, IPlayer forPlayer) => RopeSystem.Rests(world.Api) ? "" : world.Api.ModLoader.GetModSystem<CableView>()?.Tell(pos) ?? "";
    }

    public sealed class CableSaddleEntity : BlockEntity
    {
        public float Turned;
        public override void ToTreeAttributes(ITreeAttribute tree) { base.ToTreeAttributes(tree); tree.SetFloat("turned", Turned); }
        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world) { base.FromTreeAttributes(tree, world); Turned = tree.GetFloat("turned"); }
        public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator)
        {
            float turn = Turned; if (Api.ModLoader.GetModSystem<CableView>()?.TurnAt(Pos) is { } along) turn = along; if ((Api as ICoreClientAPI)?.TesselatorManager.GetDefaultBlockMesh(Block) is not { } mesh) return false; mesher.AddMeshData(mesh.Clone().Rotate(new Vec3f(.5f, .5f, .5f), 0, turn, 0)); return true;
        }
    }

    /// <summary>Stands beside a cableway: the chute fills the buckets from the box behind or above it, the tipping post empties them into the box below the rope.</summary>
    public sealed class BlockCablePost : Block
    {
        public bool Tips => Variant["kind"] == "tip";
        /// <summary>Where the box is that a chute takes from.</summary>
        public BlockFacing Behind => BlockFacing.FromCode(Variant["side"]) ?? BlockFacing.NORTH;

        /// <summary>A chute turns its back to the box it was put on or stands beside, a tipping post its arm to the rope. Otherwise both look the way their builder looks.</summary>
        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer by, ItemStack stack, BlockSelection sel, ref string failure)
        {
            if (!CanPlaceBlock(world, by, sel, ref failure)) return false; var at = sel.Position;
            // Under somebody's line a post would empty every bucket that comes by.
            if (by is IServerPlayer who && world.Api.ModLoader.GetModSystem<CableSystem>() is { } system && system.Lines.Any(l => l.Nearest(at.ToVec3d().Add(.5, .5, .5), out double away) >= 0 && away < 4 && !system.MayTouch(l, who, at))) { failure = "__ignore__"; return false; }
            bool Box(BlockFacing f) => CableBoxes.BoxAt(world.BlockAccessor, at.AddCopy(f)) != null; BlockFacing side = null;
            if (!Tips) side = sel.Face.IsHorizontal && Box(sel.Face.Opposite) ? sel.Face.Opposite : BlockFacing.HORIZONTALS.FirstOrDefault(Box);
            else
            {
                var all = world.Side == EnumAppSide.Server ? world.Api.ModLoader.GetModSystem<CableSystem>().Lines : world.Api.ModLoader.GetModSystem<CableView>().Lines; double near = 4; var mid = at.ToVec3d().Add(.5, .5, .5);
                foreach (var l in all) { double u = l.Nearest(mid, out double away); if (away >= near) continue; near = away; var to = l.Place(u, out _) - mid; side = BlockFacing.FromVector(to.X, 0, to.Z); }
            }
            side ??= SuggestedHVOrientation(by, sel)[0]; return world.GetBlock(CodeWithVariant("side", side.Code)).DoPlaceBlock(world, by, sel, stack);
        }

        /// <summary>Which box it works with, and whether a line goes past it at all.</summary>
        public override string GetPlacedBlockInfo(IWorldAccessor world, BlockPos pos, IPlayer forPlayer)
        {
            if (RopeSystem.Rests(world.Api) || world.Api.ModLoader.GetModSystem<CableView>() is not { } view) return ""; Cable line = null; double at = 0, near = 3; var mid = pos.ToVec3d().Add(.5, .5, .5); foreach (var l in view.Lines) { double u = l.Nearest(mid, out double away); if (away < near) (line, at, near) = (l, u, away); }
            if (line == null) return Lang.Get("ropewerks:cable-post-no-line"); var box = CableBoxes.Find(world, pos, line, at, null, out string why); if (why != null) return Lang.Get("ropewerks:cable-post-" + why); if (box == null) return Lang.Get(Tips ? "ropewerks:cable-post-no-box-below" : "ropewerks:cable-post-no-box"); return Lang.Get(Tips ? "ropewerks:cable-post-into" : "ropewerks:cable-post-from", world.BlockAccessor.GetBlock(box).GetPlacedBlockName(world, box));
        }

        public override void OnBlockPlaced(IWorldAccessor world, BlockPos pos, ItemStack stack = null) { base.OnBlockPlaced(world, pos, stack); Told(world, pos); }
        public override void OnBlockRemoved(IWorldAccessor world, BlockPos pos) { base.OnBlockRemoved(world, pos); Told(world, pos); }
        static void Told(IWorldAccessor world, BlockPos pos) { if (world.Side == EnumAppSide.Server && !RopeSystem.Rests(world.Api)) world.Api.Event.EnqueueMainThreadTask(() => world.Api.ModLoader.GetModSystem<CableSystem>().PostsChanged(pos), "ropewerks-cablepost"); }
    }
}
