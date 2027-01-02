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
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace RopeWerks
{
    /// <summary>
    /// A drum with a brake and a crank, for the ground or a deck. The rope that is out is real. What is on the drum is a number and a picture.
    /// A click takes the brake off or puts it on, holding winds in, Shift and holding pays out slowly, Ctrl and a click takes the coil off.
    /// With a shaft at its end a click lets the shaft wind it in, and Shift and a click takes the brake off.
    /// </summary>
    public sealed class BlockWinch : BlockMPBase
    {
        public override bool HasMechPowerConnectorAt(IWorldAccessor world, BlockPos pos, BlockFacing face, BlockMPBase forBlock) => face.Axis == WinchPower.End(world.BlockAccessor.GetBlock(pos) is BlockWinch b ? b : this).Axis;
        public override void DidConnectAt(IWorldAccessor world, BlockPos pos, BlockFacing face) { }
        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer by, ItemStack stack, BlockSelection sel, ref string failure)
        {
            if (!base.TryPlaceBlock(world, by, stack, sel, ref failure)) return false;
            if (world.BlockAccessor.GetBlock(sel.Position) is BlockWinch placed) { placed.tryConnect(world, by, sel.Position, WinchPower.End(placed)); placed.tryConnect(world, by, sel.Position, WinchPower.End(placed).Opposite); }
            return true;
        }

        /// <summary>A click shorter than this works the brake. Held longer, it cranks.</summary>
        const float Tap = .3f;
        /// <summary>Which of its boxes is the brake screw. All the others are the lever and the crank.</summary>
        public const int Screw = 1;

        static WinchEntity Of(IWorldAccessor world, BlockSelection sel) => sel == null ? null : world.BlockAccessor.GetBlockEntity(sel.Position) as WinchEntity;

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer by, BlockSelection sel)
        {
            if (RopeSystem.Rests(world.Api)) return false;
            if (Of(world, sel) is not { } winch || !world.Claims.TryAccess(by, sel.Position, EnumBlockAccessFlags.Use)) return false;
            var slot = by.InventoryManager.ActiveHotbarSlot; winch.BeginInteract(by);
            if (sel.SelectionBoxIndex == Screw) { if (world.Side == EnumAppSide.Server) winch.Set(winch.Notch + (by.Entity.Controls.ShiftKey || by.Entity.Controls.Sneak ? -1 : 1)); winch.MarkDone(by); return true; }
            if (slot?.Itemstack?.Collectible is ItemCoil coil && ItemCoil.RopeOf(slot.Itemstack) == null) { if (world.Side == EnumAppSide.Server) winch.PutOn((IServerPlayer)by, slot, coil); winch.MarkDone(by); return true; }
            if (by.Entity.Controls.CtrlKey) { if (world.Side == EnumAppSide.Server) winch.TakeOff((IServerPlayer)by); winch.MarkDone(by); return true; }
            return true;
        }

        public override bool OnBlockInteractStep(float seconds, IWorldAccessor world, IPlayer by, BlockSelection sel)
        {
            if (RopeSystem.Rests(world.Api)) return false;
            if (Of(world, sel) is not { } winch) return false;
            if (seconds > Tap && world.Side == EnumAppSide.Server && !winch.IsDone(by)) winch.Hold((IServerPlayer)by, by.Entity.Controls.ShiftKey || by.Entity.Controls.Sneak);
            return true;
        }

        public override void OnBlockInteractStop(float seconds, IWorldAccessor world, IPlayer by, BlockSelection sel)
        {
            if (RopeSystem.Rests(world.Api)) return;
            if (Of(world, sel) is not { } winch) return;
            if (world.Side == EnumAppSide.Server)
            {
                if (seconds <= Tap && !winch.IsDone(by)) winch.Lever(by.Entity.Controls.ShiftKey || by.Entity.Controls.Sneak);
                winch.LetGo(by);
            }
            winch.FinishInteract(by);
        }

        public override bool OnBlockInteractCancel(float seconds, IWorldAccessor world, IPlayer by, BlockSelection sel, EnumItemUseCancelReason why)
        {
            if (Of(world, sel) is { } winch)
            {
                if (world.Side == EnumAppSide.Server) winch.LetGo(by);
                winch.FinishInteract(by);
            }
            return true;
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection sel, IPlayer by)
        {
            if (RopeSystem.Rests(world.Api)) return Array.Empty<WorldInteraction>();
            WorldInteraction Say(string what, string key = null) => new() { ActionLangCode = "ropewerks:winch-" + what, MouseButton = EnumMouseButton.Right, HotKeyCode = key };
            if (Of(world, sel) is { } w && sel.SelectionBoxIndex == Screw) return new[] { Say("help-looser"), Say("help-tighter", "shift") };
            if (Of(world, sel) is not { } winch || winch.Rope == null) return new[] { Say("help-put") };
            return winch.Power is { Joined: true } ? new[] { Say("help-shaft"), Say("help-free", "shift"), Say("help-wind"), Say("help-slow", "shift"), Say("help-take", "ctrl") } : new[] { Say("help-brake"), Say("help-wind"), Say("help-slow", "shift"), Say("help-take", "ctrl") };
        }
    }

    public sealed class WinchEntity : BlockEntity
    {
        /// <summary>On the rope's note: it runs on a winch, so its end B never leaves it.</summary>
        public const string Mark = "winch";
        /// <summary>What the brake holds before it slips, and what a loose drum still rubs, in newtons.</summary>
        public const double BrakeHolds = 6 * 9810, Loose = 60;
        /// <summary>One person at the crank: how hard, how fast without a load, and how much of both together.</summary>
        public const double Crank = 1.1 * 9810, CrankSpeed = .9, CrankPower = 700, Slow = .6;
        /// <summary>The brake screw. On release whatever hangs on the winch comes down no faster than this, in blocks a second, be it a basket or a bridge. At the last notch nothing holds it back, as for an anchor.</summary>
        public static readonly double[] Lets = { .3, .6, 1.2, 2.4, double.PositiveInfinity };
        public int Notch { get; private set; } = 2;
        /// <summary>Where the lever stands: 1 reels in, 0 is locked, -1 releases.</summary>
        public int Gear => Winding ? 1 : Braked ? 0 : -1;

        public bool Braked { get; private set; } = true;
        /// <summary>The shaft winds it in, for as long as it is left to.</summary>
        public bool Winding { get; private set; }
        /// <summary>Persisted inter-mod bridge order: -1 lowering (open), 0 idle, +1 raising (shut).</summary>
        public int AutoOrder { get; private set; }
        public string AutoStuck { get; private set; } = "";
        public WinchPower Power => power ??= GetBehavior<WinchPower>(); WinchPower power;
        readonly WinchHold hands = new();
        IAtlasPhysicsApi atlas; Guid id; double still, stands, carried, autoStill, autoStands, autoCarried, autoNoWind; bool primed, atLevel; long heavySince; double heavyAt, lay, heaves; bool came; WinchView view; double lastOut = -1; long creaked;

        public void BeginInteract(IPlayer by) => hands.Begin(by?.PlayerUID);
        public void MarkDone(IPlayer by) => hands.MarkDone(by?.PlayerUID);
        public bool IsDone(IPlayer by) => hands.IsDone(by?.PlayerUID);
        public void FinishInteract(IPlayer by) => hands.Finish(by?.PlayerUID);

        /// <summary>The rope on it. On the client it is found by where it is tied.</summary>
        public IRope Rope
        {
            get
            {
                if (atlas == null) return null;
                if (id != default && atlas.GetRope(id) is { } r && Mine(r)) return r;
                return Among(atlas.Ropes);
            }
        }
        bool empty; RopeSystem system;
        IRope Among(IEnumerable<IRope> ropes) { id = default; empty = false; foreach (var o in ropes) if (Mine(o)) { id = o.Id; return o; } empty = true; return null; }
        /// <summary>
        /// The same for the look ten times a second. Every fresh list of all ropes is a copy, and a winch that is known to be empty can do with the one that all share. That is a twentieth of a second old at most.
        /// After loading, and right after its rope was cut, it wants the fresh one: the piece on the drum is another rope by then, and without a rope it would forget its order.
        /// </summary>
        IRope Look() => id == default && empty ? Among((system ??= Api.ModLoader.GetModSystem<RopeSystem>()).Now) : Rope;

        /// <summary>The winch that a rope runs on, ashore or aboard. Null when it runs on none.</summary>
        public static WinchEntity Of(ICoreAPI api, IAtlasPhysicsApi atlas, IRope r)
        {
            if (!RopeSystem.OnWinch(r) || r.B.Cell is not { } c) return null;
            var pos = r.B.Tie == RopeTie.World ? c : r.B.Tie == RopeTie.Body ? atlas.LivePos(r.B.BodyId, c.X, c.Y, c.Z) : null; return pos == null ? null : api.World.BlockAccessor.GetBlockEntity(pos) as WinchEntity;
        }

        bool Mine(IRope r)
        {
            if (!RopeSystem.OnWinch(r) || r.B.Cell == null) return false;
            if (atlas.TryFindAboard(Pos, out var body, out var cell)) return r.B.Tie == RopeTie.Body && r.B.BodyId == body.Id && r.B.Cell.X == cell.X && r.B.Cell.Y == cell.Y && r.B.Cell.Z == cell.Z;
            return r.B.Tie == RopeTie.World && r.B.Cell.Equals(Pos);
        }

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (RopeSystem.Rests(api))
            {
                if (api is ICoreClientAPI restCapi) view = new WinchView(restCapi, this);
                return;
            }
            atlas = api.ObjectCache.TryGetValue("atlasphysics.api", out var raw) ? raw as IAtlasPhysicsApi : null;
            if (api is ICoreServerAPI) RegisterGameTickListener(Turn, 100);
            else if (api is ICoreClientAPI capi) view = new WinchView(capi, this);
        }

        Vec3i Front => (BlockFacing.FromCode(Block?.Variant["side"]) ?? BlockFacing.NORTH).Normali;

        // ------------------------------------------------------------ what hands do

        public void PutOn(IServerPlayer by, ItemSlot slot, ItemCoil coil)
        {
            if (coil.Ladder) { Tell(by, "winch-no-ladder"); return; }
            if (Rope != null) { Tell(by, "winch-full"); return; }
            // It leaves the drum at its rim, clear of the frame.
            double full = ItemCoil.LengthOf(slot.Itemstack); var f = Front; var at = new Vec3d(.5 + f.X * .38, .56, .5 + f.Z * .38); RopeEnd end; Vec3d from, to;
            if (atlas.TryFindAboard(Pos, out var body, out var c)) { var l = new Vec3d(c.X + at.X, c.Y + at.Y, c.Z + at.Z); end = RopeEnd.ToBody(body.Id, l, c.Copy()); from = body.LocalToWorld(l); to = body.LocalToWorld(l.AddCopy(f.X * .6, -.2, f.Z * .6)); }
            else { from = new Vec3d(Pos.X + at.X, Pos.Y + at.Y, Pos.Z + at.Z); end = RopeEnd.ToWorld(from, Pos.Copy()); to = from.AddCopy(f.X * .6, -.2, f.Z * .6); }
            bool spliced = ItemCoil.IsSpliced(slot.Itemstack);
            var made = atlas.AddRope(coil.SpecOf(slot.Itemstack), RopeEnd.Loose(), end, Math.Min(.7, full), full, new[] { to, from });
            if (made == null) return;
            made.Note = spliced ? HookOps.AddToken(Mark, HookOps.SpliceAToken) : Mark; id = made.Id; Braked = true; slot.Itemstack = null; slot.MarkDirty(); MarkDirty(); Turn(0);
        }

        public void TakeOff(IServerPlayer by)
        {
            if (Rope is not { } r) return;
            if (r.A.Tie != RopeTie.Loose || HookOps.CountHookedToRope(atlas, r.Id, false) > 0) { Tell(by, "winch-tied"); return; }
            if (r.Tension > RopeSystem.Untie) { Tell(by, "under-load", (r.Tension / 9.81).ToString("0")); return; }
            if (Api.World.GetItem(new AssetLocation(r.Spec.Kind)) is not ItemCoil coil) return;
            int hooks = (HookOps.HasHook(r, false) ? 1 : 0) + (HookOps.HasHook(r, true) ? 1 : 0);
            var stack = coil.Roll(r.Full, coil.StrandsOf(r), HookOps.HasSplice(r, false)); atlas.RemoveRope(r.Id); id = default;
            if (!by.InventoryManager.TryGiveItemstack(stack, true)) Api.World.SpawnItemEntity(stack, atlas.PosInWorld(by.Entity).XYZ.Add(0, .5, 0));
            HookOps.GiveHooks(Api.World, atlas, by, hooks); Api.ModLoader.GetModSystem<RopeSystem>().GiveGrapnel(r, by, atlas.PosInWorld(by.Entity).XYZ);
            AutoOrder = 0; AutoStuck = ""; hands.Clear(); Braked = true; MarkDirty();
        }

        /// <summary>A click: whatever it does, it stops. When it stands still, it starts: by the shaft if there is one, otherwise the rope runs free.</summary>
        public void Lever(bool free)
        {
            AutoOrder = 0; AutoStuck = "";
            if (!Braked || Winding || free || Power is not { Joined: true }) { Brake(!Braked || Winding); return; }
            if (Rope is not { } r) return;
            hands.YieldToLever();
            Winding = true; Braked = false; primed = true; Begin(r); MarkDirty(); Sound("effect/woodswitch"); Turn(0);
        }

        public void Set(int notch)
        {
            notch = Math.Clamp(notch, 0, Lets.Length - 1);
            if (notch == Notch) return; Notch = notch; MarkDirty(); Sound("effect/latch", 8); Turn(0);
        }

        public void Brake(bool on)
        {
            if (Rope == null) return;
            AutoOrder = 0; AutoStuck = "";
            hands.YieldToLever();
            Winding = false; Braked = on; MarkDirty(); Sound(on ? "effect/latch" : "effect/woodswitch"); Turn(0);
        }

        /// <summary>Inter-mod automated bridge order: -1 open (lower to level), +1 shut (raise), 0 stop. Survives server restarts.</summary>
        public void Order(int dir)
        {
            if (Rope is not { } r) return;
            dir = Math.Clamp(dir, -1, 1);
            hands.YieldToLever();
            AutoOrder = dir; AutoStuck = ""; autoStill = autoNoWind = 0; atLevel = false; primed = true; (autoStands, autoCarried) = (r.Length, r.Tension); Begin(r);
            if (dir == 0) { Winding = false; Braked = true; Sound("effect/latch"); }
            else if (dir < 0) { Winding = false; Braked = false; Sound("effect/woodswitch"); }
            else
            {
                Braked = false;
                if (Power is { Joined: true }) Winding = true;
                else Winding = false;
                Sound("effect/woodswitch");
            }
            MarkDirty(); Turn(0);
        }

        public void Hold(IServerPlayer by, bool payOut)
        {
            if (Rope is not { } r || Winding) return;
            if (Power is { Through: true }) { if (Api.World.ElapsedMilliseconds > creaked + 1500) { creaked = Api.World.ElapsedMilliseconds; Tell(by, "winch-no-crank"); } return; }
            long now = Api.World.ElapsedMilliseconds;
            if (!hands.TryHold(by?.PlayerUID, now, payOut, out bool fresh)) return;
            AutoOrder = 0; AutoStuck = "";
            // Tons that begin to move pull hard for a moment. Too heavy is what does not come in at all.
            if (payOut || r.Tension <= Crank || fresh || r.Length < heavyAt - .02) (heavySince, heavyAt) = (now, r.Length);
            else if (now > heavySince + 1200 && now > creaked + 1500) { creaked = now; Tell(by, "winch-too-heavy", (r.Tension / 9.81).ToString("0")); }
            Turn(0);
        }
        public void LetGo() => LetGo(null);
        public void LetGo(IPlayer by) { if (!hands.LetGo(by?.PlayerUID)) return; Braked = true; MarkDirty(); Turn(0); }

        // ------------------------------------------------------------ what the drum does

        /// <summary>What hangs on the rope pulls it off a loose drum. The rope's own weight alone does not, or a chain would run out to its end behind whatever it lets down, and no brake could catch that again.</summary>
        RopeDrive free; static RopeDrive Free(IRope r, RopeDrive was, double lets) { double own = r.Spec.KgPerBlock * 9.81 * 1.1; lets = Math.Min(lets, 60); return was != null && was.OutAtMost == lets && Math.Abs(was.HoldsPerBlock - own) < 1e-6 ? was : new() { Holds = Loose, HoldsPerBlock = own, OutAtMost = lets }; }
        static readonly RopeDrive stopped = new() { Holds = BrakeHolds }, caught = new() { Holds = BrakeHolds, OutAtMost = 0 }, slow = new() { Holds = Loose, OutAtMost = Slow }, wound = new() { Holds = Loose, OutAtMost = 0, Pulls = Crank, InAtMost = CrankSpeed, Power = CrankPower };

        /// <summary>An empty lifting hook pulls its rope off a loose drum until it lies on something. The rope is reckoned without the hook, so its own weight does it here, and only as long as the hook hangs.</summary>
        static readonly RopeDrive[] light = Lets.Select(l => new RopeDrive { Holds = 0, OutAtMost = Math.Min(l, Easy) }).ToArray(); static readonly RopeDrive lightSlow = new() { Holds = 0, OutAtMost = Slow };
        /// <summary>No faster than this with nothing on the hook, or the drum runs on when the hook lies down and throws the rope after it.</summary>
        const double Easy = 2.4;
        static bool Hooked(IRope r) => r.A.Tie == RopeTie.Loose && r.Length < r.Full - .01 && HookOps.HasHook(r, false);
        /// <summary>The rope is straight all the way, or it goes over an edge and the last piece above the hook is tight and steep. Where the hook lies, that piece is the first to go slack.</summary>
        static bool Hangs(IRope r)
        {
            if (Apart(r) > r.Length - .2) return true;
            double s = Math.Min(.3, r.Length); var low = r.PointAt(0); var up = r.PointAt(s); return up.Y - low.Y > .6 * s && up.DistanceTo(low) > .85 * s;
        }
        double fedAt = -1, fedHigh; bool stuck;
        /// <summary>What the drum gives has to let the hook down, or the rope only piles up in front of the winch: a hook that dangles over a rail does not pull a long piece of rope across the deck. Measured from the winch, so that a ship may roll.</summary>
        bool Sinks(IRope r)
        {
            double high = r.PointAt(0).Y - r.PointAt(r.Length).Y;
            if (fedAt < 0 || r.Length < fedAt || high < fedHigh - .1) (fedAt, fedHigh, stuck) = (r.Length, high, false); else if (r.Length > fedAt + .3) stuck = true;
            return !stuck;
        }
        /// <summary>No rope on the hook. The list that all share does for that: it is a twentieth of a second old at most, and a winch left loose copies nothing.</summary>
        bool Bare(IRope r) => HookOps.CountHookedToRope((system ??= Api.ModLoader.GetModSystem<RopeSystem>()).Now, r.Id, false) == 0;
        bool Empty(IRope r) => Hooked(r) && Hangs(r) && Sinks(r) && Bare(r);
        /// <summary>How fast a loose drum may run. An empty hook that has just come to lie there does not make it run on.</summary>
        double Most(IRope r) => Walked(r) ? 60 : Hooked(r) && !(Hangs(r) && Sinks(r)) && Bare(r) ? Math.Min(Lets[Notch], Easy) : Lets[Notch];

        /// <summary>Somebody on their feet walks off with the end. The brake is for what hangs on the rope, not for them.</summary>
        bool Walked(IRope r) => r.A.Tie == RopeTie.Hand && Api.World.GetEntityById(r.A.EntityId) is { } who && (who.OnGround || r.Tension < 300);

        void FinishAuto(string stuck = "")
        {
            if (Power != null) Power.Pull = 0;
            Winding = false; Braked = true; AutoOrder = 0; AutoStuck = stuck; autoStill = autoNoWind = 0; atLevel = false;
            MarkDirty(); Sound("effect/latch");
        }

        /// <summary>What a bridge says that is to be raised by hand while no hands are there.</summary>
        public const string Nobody = "nobody at the crank";
        /// <summary>Somebody of another mod's people within reach of the crank. Players turn it themselves, and neither beasts nor drifters turn anything.</summary>
        bool Manned() => Api.World.GetNearestEntity(atlas.TryFindAboard(Pos, out var body, out var c) ? body.LocalToWorld(new Vec3d(c.X + .5, c.Y + .5, c.Z + .5)) : Pos.ToVec3d().Add(.5, .5, .5), 2.5f, 2.5f, e => e is EntityDressedHumanoid && e.Alive) != null;

        JointHandle BridgeAxle(IRope r, out ISubGridBody body)
        {
            body = r.A.Tie == RopeTie.Body ? atlas.GetBody(r.A.BodyId) : null;
            if (body == null) return null;
            var bid = body.Id;
            return atlas.GetAllJoints().FirstOrDefault(j => j.BodyAId == bid && j.Type == JointType.Axle);
        }

        /// <summary>How long a mill may heave at something that has not moved yet, in seconds. It starts from rest, and the pull is there long before the first hand's breadth has come in.</summary>
        const double Patience = 20;
        static double Apart(IRope r) => r.PointAt(0).DistanceTo(r.PointAt(r.Length));
        /// <summary>The shaft begins to wind. How far away what hangs on the rope is now shows later whether it has come.</summary>
        void Begin(IRope r) => (still, stands, carried, heaves, lay, came) = (0, r.Length, r.Tension, 0, Apart(r), false);

        void Turn(float dt)
        {
            if (Look() is not { } r)
            {
                if (Power != null) Power.Pull = 0;
                if (Winding || AutoOrder != 0 || !string.IsNullOrEmpty(AutoStuck)) { Winding = false; Braked = true; AutoOrder = 0; AutoStuck = ""; MarkDirty(); }
                return;
            }
            if (!primed) { primed = true; (autoStands, autoCarried, autoStill) = (r.Length, r.Tension, 0); Begin(r); }
            if (AutoOrder > 0 && Power is { Joined: true } && !Winding) { Winding = true; Braked = false; Begin(r); MarkDirty(); }

            if (Winding)
            {
                var axle = BridgeAxle(r, out _);
                // All of it in: the brake goes on by itself. Without a shaft it does so too, or the load would run away.
                if (Power is not { Joined: true } p || r.Length < .75 || (AutoOrder > 0 && axle != null && axle.CurrentAngleRad >= 76 * GameMath.DEG2RAD))
                {
                    if (AutoOrder > 0) { FinishAuto(Power is not { Joined: true } ? "no shaft" : ""); atlas.DriveRope(r.Id, stopped); }
                    else { if (Power != null) Power.Pull = 0; Brake(true); }
                    return;
                }
                if (AutoOrder > 0)
                {
                    if (p.Turns < .1 && (came || !p.Driven)) { if ((autoNoWind += dt) > 4) AutoStuck = "no wind"; }
                    else { autoNoWind = 0; AutoStuck = ""; }
                }
                // Something came to its stop: it was coming, now it stands, and the pull has shot up. The lever goes back by itself before the mill tears something, and the shaft is free for whatever else it drives.
                // When only the wind drops, the pull does not rise, and it stays in gear. What has not moved at all yet gets more time: slack that came in says nothing about the load.
                if (!came && Math.Abs(Apart(r) - lay) > .1) came = true;
                if (Math.Abs(r.Length - stands) > .02) { stands = r.Length; still = heaves = 0; carried += (r.Tension - carried) * Math.Min(1, dt * 2); }
                else if ((still += dt) > 1 && (came ? r.Tension > carried * 1.5 + 1000 : (heaves += p.Driven && r.Tension > 500 ? dt : 0) > Patience))
                {
                    if (AutoOrder > 0)
                    {
                        bool reached = r.Length < .85 || (axle != null && axle.CurrentAngleRad >= 70 * GameMath.DEG2RAD);
                        FinishAuto(reached ? "" : "too heavy");
                        atlas.DriveRope(r.Id, stopped);
                    }
                    else { p.Pull = 0; Brake(true); }
                    return;
                }
                // The shaft says how fast, and the load says how fast the shaft can turn. When it is too much the shaft stands still, and the pawl holds what has come in.
                // It never pulls harder than the brake will have to hold afterwards, nor as hard as the rope bears.
                p.Pull = r.Tension; atlas.DriveRope(r.Id, p.Turns < .1 ? caught : new RopeDrive { Holds = Loose, OutAtMost = 0, Pulls = Math.Min(BrakeHolds, .75 * r.Spec.Breaks), InAtMost = p.Reels }); Creak(r); return;
            }
            if (Power != null) Power.Pull = 0;

            if (AutoOrder > 0)
            {
                // No shaft: somebody has to turn the crank. Until they are there the brake holds, and the order stands. Another winch may have raised the bridge meanwhile.
                bool manned = Manned(); if (!manned && BridgeAxle(r, out _) is { } lifted && lifted.CurrentAngleRad >= 70 * GameMath.DEG2RAD) { FinishAuto(); atlas.DriveRope(r.Id, stopped); return; }
                if (!manned) { if (AutoStuck != Nobody) { AutoStuck = Nobody; MarkDirty(); } autoStill = 0; Braked = true; atlas.DriveRope(r.Id, stopped); return; }
                if (AutoStuck == Nobody) { AutoStuck = ""; Braked = false; (autoStands, autoCarried) = (r.Length, r.Tension); MarkDirty(); }
                var axle = BridgeAxle(r, out _);
                if (r.Length < .75 || (axle != null && axle.CurrentAngleRad >= 76 * GameMath.DEG2RAD))
                {
                    FinishAuto();
                    atlas.DriveRope(r.Id, stopped);
                    return;
                }
                if (Math.Abs(r.Length - autoStands) > .02) { autoStands = r.Length; autoStill = 0; autoCarried += (r.Tension - autoCarried) * Math.Min(1, dt * 2); }
                else
                {
                    autoStill += dt;
                    if (autoStill > 1.2 && r.Tension > autoCarried * 1.5 + 1000 && axle != null && axle.CurrentAngleRad >= 70 * GameMath.DEG2RAD) { FinishAuto(); atlas.DriveRope(r.Id, stopped); return; }
                    if (autoStill > 3.5) { FinishAuto(r.Tension > Crank * .85 ? "too heavy" : "blocked"); atlas.DriveRope(r.Id, stopped); return; }
                }
                atlas.DriveRope(r.Id, wound);
                Creak(r);
                return;
            }

            if (AutoOrder < 0)
            {
                // Automated lowering: release at the brake screw's controlled rate until the bridge settles flat and becomes blocks again.
                Braked = false;
                if (r.A.Tie == RopeTie.World)
                {
                    FinishAuto();
                    atlas.DriveRope(r.Id, stopped);
                    return;
                }
                var axle = BridgeAxle(r, out var body);
                if (axle != null && Math.Abs(axle.CurrentAngleRad) < .02)
                {
                    if (!atLevel) { atLevel = true; autoStill = 0; }
                    // Stay loose briefly so HingeEntity.Swing sees zero rope pull and turns the bridge back into blocks; finish cleanly after 6 s even if walkers keep the body awake.
                    if ((autoStill += dt) > 6) { FinishAuto(); atlas.DriveRope(r.Id, stopped); return; }
                }
                else
                {
                    atLevel = false;
                    if (Math.Abs(r.Length - autoStands) > .02) { autoStands = r.Length; autoStill = 0; }
                    else if ((autoStill += dt) > 4.5) { FinishAuto("blocked"); atlas.DriveRope(r.Id, stopped); return; }
                }
                atlas.DriveRope(r.Id, free = Free(r, free, Lets[Notch]));
                Creak(r);
                return;
            }

            if (hands.Poll(Api.World.ElapsedMilliseconds, out bool held)) { Braked = true; MarkDirty(); }
            if (Braked && !held) fedAt = -1;
            atlas.DriveRope(r.Id, held ? hands.Paying ? Empty(r) ? lightSlow : slow : wound : Braked ? stopped : Empty(r) ? light[Notch] : free = Free(r, free, Most(r)));
            Creak(r);
        }
        void Creak(IRope r) { if (Math.Abs(r.Length - lastOut) > .45) { lastOut = r.Length; Sound("effect/woodswitch", 12); } }

        void Sound(string name, float range = 16)
        {
            var at = atlas.TryFindAboard(Pos, out var body, out var c) ? body.LocalToWorld(new Vec3d(c.X + .5, c.Y + .5, c.Z + .5)) : Pos.ToVec3d().Add(.5, .5, .5);
            Api.World.PlaySoundAt(new AssetLocation("game:sounds/" + name), at.X, at.Y, at.Z, null, true, range, .6f);
        }

        void Tell(IServerPlayer p, string what, params object[] with) => p.SendIngameError("ropewerks-" + what, Lang.GetL(p.LanguageCode, "ropewerks:" + what, with));

        /// <summary>The block is broken: a coil that nobody holds on to falls out, a rope that is tied elsewhere hangs there with all that was on the drum.</summary>
        public override void OnBlockBroken(IPlayer by = null)
        {
            if (Api?.Side == EnumAppSide.Server && Rope is { } r)
            {
                bool hasKids = HookOps.CountHookedToRope(atlas, r.Id, false) > 0;
                if (r.A.Tie == RopeTie.Loose && !hasKids && Api.World.GetItem(new AssetLocation(r.Spec.Kind)) is ItemCoil coil)
                {
                    var at = r.PointAt(r.Length);
                    int hooks = (HookOps.HasHook(r, false) ? 1 : 0) + (HookOps.HasHook(r, true) ? 1 : 0);
                    Api.World.SpawnItemEntity(coil.Roll(r.Full, coil.StrandsOf(r), HookOps.HasSplice(r, false)), at.AddCopy(0, .3, 0));
                    HookOps.GiveHooks(Api.World, atlas, null, hooks, at.AddCopy(0, .3, 0)); Api.ModLoader.GetModSystem<RopeSystem>().GiveGrapnel(r, null, at.AddCopy(0, .3, 0));
                    atlas.RemoveRope(r.Id);
                }
                else { r.Note = HookOps.RemoveToken(r.Note, Mark); atlas.DriveRope(r.Id, null); atlas.ClearRopeGuides(r.Id); atlas.SetRopeLength(r.Id, r.Full, r.Full); atlas.TieRope(r.Id, true, RopeEnd.Loose()); Api.ModLoader.GetModSystem<RopeSystem>().Falls(r); }
            }
            base.OnBlockBroken(by);
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            if (Rope is not { } r) { dsc.AppendLine(Lang.Get("ropewerks:winch-empty")); return; }
            string name = Api.World.GetItem(new AssetLocation(r.Spec.Kind)) is { } i ? Lang.GetMatching(i.Code.Domain + ":item-" + i.Code.Path) : r.Spec.Kind;
            dsc.AppendLine(Lang.Get("ropewerks:winch-info", name, r.Length.ToString("0.#"), r.Full.ToString("0.#"))); if (Winding && Power != null) dsc.AppendLine(Lang.Get("ropewerks:winch-winding", Power.Turns.ToString("0"), (Power.Turns < .5 ? 0 : Power.Reels).ToString("0.0#"))); else dsc.AppendLine(Lang.Get(Braked ? "ropewerks:winch-braked" : "ropewerks:winch-loose"));
            if (!Winding && Power is { Joined: true } s) dsc.AppendLine(Lang.Get("ropewerks:winch-shaft", s.Turns.ToString("0"))); dsc.AppendLine(double.IsFinite(Lets[Notch]) ? Lang.Get("ropewerks:winch-notch", Notch + 1, Lets.Length, Lets[Notch].ToString("0.0")) : Lang.Get("ropewerks:winch-notch-free", Notch + 1, Lets.Length)); dsc.AppendLine(Lang.Get("ropewerks:winch-load", (r.Tension / 9.81).ToString("0"), Math.Round(r.Strain * 100).ToString("0")));
        }

        public override void ToTreeAttributes(ITreeAttribute t) { base.ToTreeAttributes(t); t.SetBool("braked", Braked); t.SetBool("winding", Winding); t.SetInt("notch", Notch); t.SetInt("autoOrder", AutoOrder); t.SetString("autoStuck", AutoStuck ?? ""); }
        public override void FromTreeAttributes(ITreeAttribute t, IWorldAccessor world) { base.FromTreeAttributes(t, world); Braked = t.GetBool("braked", true); Winding = t.GetBool("winding"); Notch = Math.Clamp(t.GetInt("notch", 2), 0, Lets.Length - 1); AutoOrder = Math.Clamp(t.GetInt("autoOrder", 0), -1, 1); AutoStuck = t.GetString("autoStuck", ""); primed = false; atLevel = false; }
        public override void OnBlockRemoved() { hands.Clear(); view?.Dispose(); view = null; base.OnBlockRemoved(); }
        public override void OnBlockUnloaded() { hands.Clear(); view?.Dispose(); view = null; base.OnBlockUnloaded(); }
    }

    /// <summary>Per-player interaction and crank-hold coordination so a second player clicking the screw or lever never corrupts or reverses the first player's action.</summary>
    internal sealed class WinchHold
    {
        readonly HashSet<string> done = new(StringComparer.Ordinal);
        public string Holder { get; private set; }
        public long Until { get; private set; }
        public bool Paying { get; private set; }

        static string Key(string uid) => uid ?? "";
        public void Begin(string uid) => done.Remove(Key(uid));
        public void MarkDone(string uid) => done.Add(Key(uid));
        public bool IsDone(string uid) => done.Contains(Key(uid));
        public void Finish(string uid) => done.Remove(Key(uid));

        public bool TryHold(string uid, long now, bool payOut, out bool fresh)
        {
            string k = Key(uid);
            if (done.Contains(k)) { fresh = false; return false; }
            if (Until > now && Holder != null && Holder != k) { fresh = false; return false; }
            fresh = now > Until || Holder != k;
            Holder = k; Until = now + 250; Paying = payOut;
            return true;
        }

        public void YieldToLever()
        {
            if (Holder != null) done.Add(Holder);
            Holder = null; Until = 0; Paying = false;
        }

        public bool LetGo(string uid = null)
        {
            if (Until == 0) return false;
            if (uid != null && Holder != null && Holder != Key(uid)) return false;
            Holder = null; Until = 0; Paying = false;
            return true;
        }

        public bool Poll(long now, out bool held)
        {
            held = Until > now;
            if (Until != 0 && !held) { Holder = null; Until = 0; Paying = false; return true; }
            return false;
        }

        public void Clear() { done.Clear(); Holder = null; Until = 0; Paying = false; }
    }
}
