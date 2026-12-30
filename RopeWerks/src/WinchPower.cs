using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent.Mechanics;

namespace RopeWerks
{
    /// <summary>
    /// The end of the drum that an axle can drive. The game counts speed and strength in numbers of its own. Here they become turns a minute and newton metres,
    /// so what a windmill lifts, and how fast, follows from the wind, the sails, the gears and the load. The load pulls back on the shaft just as hard.
    /// The shaft runs right through, so winches can stand in a row and share one.
    /// </summary>
    public sealed class WinchPower : BEBehaviorMPBase
    {
        /// <summary>How fast a shaft turns at speed 1, in radians a second. That is how the game draws it: 48 turns a minute.</summary>
        public const double Turning = 5;
        /// <summary>What torque 1 is in newton metres. A windmill with four sails on each arm then gives about five kilowatts in a stiff wind, as a small real one does.</summary>
        public const double Strength = 12000;
        /// <summary>From the middle of the drum to the middle of the rope, in blocks.</summary>
        public const double Drum = .2;

        public WinchPower(BlockEntity be) : base(be) { }

        /// <summary>What the rope pulls on the drum with while it winds, in newtons.</summary>
        public double Pull;
        double speed => Math.Abs((Network?.Speed ?? 0) * GearedRatio);
        /// <summary>Is there a shaft at all, and how many turns a minute it makes.</summary>
        public bool Joined => Network != null;
        /// <summary>Whether anything drives the shaft. It may stand still all the same, because the load is too much for it.</summary>
        public bool Driven => Math.Abs(Network?.NetworkTorque ?? 0) > .001f;
        public double Turns => speed * Turning * 60 / GameMath.TWOPI;
        /// <summary>How fast rope comes in at that, in blocks a second.</summary>
        public double Reels => speed * Turning * Drum;
        /// <summary>The side the shaft comes from: the one without the crank.</summary>
        public static BlockFacing End(Block b) => (BlockFacing.FromCode(b?.Variant["side"]) ?? BlockFacing.NORTH).GetCCW();

        /// <summary>Another axle or winch where the crank would be: then there is none.</summary>
        public bool Through { get { var far = End(Block).Opposite; var pos = Position.AddCopy(far); return Api?.World.BlockAccessor.GetBlock(pos) is IMechanicalPowerBlock b && b.HasMechPowerConnectorAt(Api.World, pos, far.Opposite, Block as BlockMPBase); } }

        public override void SetOrientations() => AxisSign = End(Block).Axis == EnumAxis.X ? new[] { -1, 0, 0 } : new[] { 0, 0, -1 };
        public override float GetResistance() => (float)(.002 + Pull * Drum / Strength);
        protected override CompositeShape GetShape() => new() { Base = new AssetLocation("ropewerks:shapes/block/winch-stub.json"), rotateY = Block.Shape.rotateY };
        /// <summary>Only the stub turns with the shaft. Frame and drum are drawn as always.</summary>
        public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator) { base.OnTesselation(mesher, tesselator); return false; }
        public override void GetBlockInfo(IPlayer forPlayer, System.Text.StringBuilder sb) { }
    }
}
