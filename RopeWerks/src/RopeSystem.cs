using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RopeWerks
{
    public enum RopeAct { TakeEnd, HaulIn, LetOut, CoilUp, Cut, TieCloth, FitHook, ClipToHook, UnclipHook, WrapTurn, UnwrapTurn, WrapPost, OpenKnot }

    [ProtoContract]
    public sealed class RopeDeed
    {
        [ProtoMember(1)] public string Rope;
        [ProtoMember(2)] public RopeAct What;
        [ProtoMember(3)] public bool EndB;
        /// <summary>Where along it, for a cut.</summary>
        [ProtoMember(4)] public double Along;
        [ProtoMember(5)] public string Cloth;
        [ProtoMember(6)] public int Corner;
        [ProtoMember(7)] public string TargetRope;
        [ProtoMember(8)] public bool TargetEndB;
        [ProtoMember(9)] public int BlockX;
        [ProtoMember(10)] public int BlockY;
        [ProtoMember(11)] public int BlockZ;
        [ProtoMember(12)] public int FaceIndex;
        [ProtoMember(13)] public float HitX;
        [ProtoMember(14)] public float HitY;
        [ProtoMember(15)] public float HitZ;
        [ProtoMember(16)] public int BlockDim;
    }

    /// <summary>Server side: tying, throwing, hauling in and coiling up. How the rope then behaves is Atlas Core's business.</summary>
    public sealed partial class RopeSystem : ModSystem
    {
        /// <summary>What one person can pull on a rope, and what they can still untie, in newtons.</summary>
        public const double Pull = 700, Untie = 1500;
        /// <summary>Strength efficiency of knotted vs eye-spliced fiber ropes (chains and winch drums keep 1.0).</summary>
        public const double KnottedEfficiency = 0.65, SplicedEfficiency = 0.95;
        /// <summary>How far a hand reaches for a rope, also in creative mode, where the game lets you click things a hundred blocks away.</summary>
        public const double Reach = 5.5;

        ICoreServerAPI sapi;
        BridgeApi bridgeApi;
        public IAtlasPhysicsApi Atlas { get; private set; }

        public override double ExecuteOrder() => .5;

        public static bool Rests(ICoreAPI api) => api?.ObjectCache != null && api.ObjectCache.TryGetValue("villagers.off", out var off) && off is string[] mods && Array.IndexOf(mods, "ropewerks") >= 0;

        public override void Start(ICoreAPI api)
        {
            api.RegisterItemClass("RopeWerks.Coil", typeof(ItemCoil));
            api.RegisterItemClass("RopeWerks.Trolley", typeof(ItemTrolley)); api.RegisterItemClass("RopeWerks.Grapnel", typeof(ItemGrapnel));
            api.RegisterBlockClass("RopeWerks.Winch", typeof(BlockWinch)); api.RegisterBlockEntityClass("RopeWerks.Winch", typeof(WinchEntity)); api.RegisterBlockEntityBehaviorClass("RopeWerks.WinchPower", typeof(WinchPower)); api.RegisterBlockClass("RopeWerks.Hinge", typeof(BlockHinge)); api.RegisterBlockEntityClass("RopeWerks.Hinge", typeof(HingeEntity)); api.RegisterBlockClass("RopeWerks.Ring", typeof(BlockRing)); api.RegisterBlockEntityClass("RopeWerks.Ring", typeof(RingEntity)); api.RegisterBlockClass("RopeWerks.Anchor", typeof(BlockAnchor)); api.RegisterBlockEntityClass("RopeWerks.Anchor", typeof(AnchorEntity)); api.RegisterBlockClass("RopeWerks.Hook", typeof(BlockHook)); api.RegisterBlockClass("RopeWerks.Pulley", typeof(BlockPulley));
            api.RegisterBlockClass("RopeWerks.CableWheel", typeof(BlockCableWheel)); api.RegisterBlockEntityClass("RopeWerks.CableWheel", typeof(CableWheelEntity)); api.RegisterBlockEntityBehaviorClass("RopeWerks.CablePower", typeof(CablePower));
            api.RegisterBlockClass("RopeWerks.CableSaddle", typeof(BlockCableSaddle)); api.RegisterBlockEntityClass("RopeWerks.CableSaddle", typeof(CableSaddleEntity)); api.RegisterBlockClass("RopeWerks.CablePost", typeof(BlockCablePost));
            api.Network.RegisterChannel("ropewerks").RegisterMessageType<RopeDeed>().RegisterMessageType<CableDeed>().RegisterMessageType<CableNews>();
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            if (Rests(api)) { api.Logger.Notification("[ropewerks] resting (switched off by Kin & Craft)."); return; }
            Atlas = api.ObjectCache.TryGetValue("atlasphysics.api", out var raw) ? raw as IAtlasPhysicsApi : null;
            if (Atlas == null) { api.Logger.Error("[ropewerks] Atlas Core is missing, ropes will not work"); return; }
            api.Network.GetChannel("ropewerks").SetMessageHandler<RopeDeed>(Do);
            api.Event.RegisterGameTickListener(Hands, 50);
            api.Event.BreakBlock += OnBreakBlock;
            Atlas.RopeBroke += (a, b) =>
            {
                // Whoever was drawing it in has nothing in the hands any more. What pulled at it sits at end B, and that is on the other half now.
                if (drawn.Remove(a.Id, out var hands) && hands.By != null) Atlas.DriveRope(b.Id, null);
                // Preserve Fang & Forge harpoon note on Piece 2 so both halves stay cuttable and protected from CoilUp/TakeEnd.
                if (IsHarpoonRope(a))
                {
                    string hTok = HarpoonNoteOf(a.Note);
                    if (!string.IsNullOrEmpty(hTok) && !IsHarpoonRope(b))
                        b.Note = string.IsNullOrEmpty(b.Note) ? hTok : hTok + ";" + b.Note;
                }
                // Winch drum, hookB and spliceB belong to original end B -> transfer to b; hookA and spliceA stay on a; freshly cut/snapped ends have no splice.
                if (HookOps.HasToken(a.Note, WinchEntity.Mark)) { a.Note = HookOps.RemoveToken(a.Note, WinchEntity.Mark); b.Note = HookOps.AddToken(b.Note, WinchEntity.Mark); Falls(a); }
                if (HookOps.HasToken(a.Note, HookOps.HookBToken)) { a.Note = HookOps.RemoveToken(a.Note, HookOps.HookBToken); b.Note = HookOps.AddToken(b.Note, HookOps.HookBToken); }
                if (HookOps.HasToken(a.Note, HookOps.SpliceBToken)) { a.Note = HookOps.RemoveToken(a.Note, HookOps.SpliceBToken); b.Note = HookOps.AddToken(b.Note, HookOps.SpliceBToken); }
                if (HookOps.HasToken(a.Note, Fluke.B)) { a.Note = HookOps.RemoveToken(a.Note, Fluke.B); b.Note = HookOps.AddToken(b.Note, Fluke.B); if (HookOps.HasToken(a.Note, Fluke.Free)) { a.Note = HookOps.RemoveToken(a.Note, Fluke.Free); b.Note = HookOps.AddToken(b.Note, Fluke.Free); } if (thrown.Remove(a.Id, out var threw)) thrown[b.Id] = threw; }
                // Severed rope halves with a freshly cut/snapped loose end slip off sheaves/posts: clear orphaned guides cleanly.
                foreach (var half in new[] { a, b })
                {
                    if (half.Guides.Count > 0 && (half.A.Tie == RopeTie.Loose || half.B.Tie == RopeTie.Loose)) Atlas.ClearRopeGuides(half.Id);
                    half.Note = HookOps.RemoveToken(half.Note, Lashing.Token);
                }
                // If RopeYard.Break is about to prune a < 0.6 b loose stump, recover any fitted lifting hook(s) on that stump.
                void DropStumpHooks(IRope bit, Vec3d dropAt)
                {
                    if (bit.Full >= 0.6 || (bit.A.Tie != RopeTie.Loose && bit.B.Tie != RopeTie.Loose)) return;
                    GiveGrapnel(bit, null, dropAt); int hc = (HookOps.HasHook(bit, false) ? 1 : 0) + (HookOps.HasHook(bit, true) ? 1 : 0);
                    if (hc <= 0) return;
                    bit.Note = HookOps.RemoveToken(HookOps.RemoveToken(bit.Note, HookOps.HookAToken), HookOps.HookBToken);
                    HookOps.GiveHooks(sapi.World, Atlas, null, hc, dropAt);
                }
                DropStumpHooks(a, a.PointAt(0));
                DropStumpHooks(b, b.PointAt(b.Length));
                Sound("effect/roperip", a.PointAt(a.Length), 32);
            };
            Atlas.RopeCameOff += (r, _) => Sound("effect/ropestretch", r.PointAt(0), 16);
            bridgeApi = new BridgeApi(api, Atlas);
            bridgeApi.Register();
        }

        public override void Dispose()
        {
            if (sapi != null) sapi.Event.BreakBlock -= OnBreakBlock;
            bridgeApi?.Unregister();
            base.Dispose();
        }

        void OnBreakBlock(IServerPlayer by, BlockSelection sel, ref float dropQuantityMultiplier, ref EnumHandling handling)
        {
            if (sel?.Position == null || Atlas == null || sapi == null) return;
            if (sapi.World.BlockAccessor.GetBlock(sel.Position) is not (BlockRing or BlockAnchor)) return;
            if (WeightOps.MayBreakAboard(sapi, sapi.World, sel.Position, by, tell: true)) return;
            handling = EnumHandling.PreventDefault;
            sapi.World.BlockAccessor.MarkBlockDirty(sel.Position);
        }

        void Sound(string name, Vec3d at, float range = 16) => sapi.World.PlaySoundAt(new AssetLocation("game:sounds/" + name), at.X, at.Y, at.Z, null, true, range);
        static void Tell(IServerPlayer p, string what, params object[] with) => p.SendIngameError("ropewerks-" + what, Lang.GetL(p.LanguageCode, "ropewerks:" + what, with));

        ItemCoil ItemOf(IRope r) => sapi.World.GetItem(new AssetLocation(r.Spec.Kind)) as ItemCoil;

        /// <summary>What a click on a block ties to: the block itself, or the ship it is part of.</summary>
        RopeEnd EndAt(IServerPlayer by, BlockSelection sel, bool forPulleySheave = false)
        {
            var n = sel.Face.Normalf; var hit = sel.HitPosition ?? new Vec3d(.5, .5, .5);
            // A rope is thick: closer to the wall, and what hangs down along it would never come to rest.
            const double off = .08; var on = new Vec3d(hit.X + n.X * off, hit.Y + n.Y * off, hit.Z + n.Z * off);
            var block = sapi.World.BlockAccessor.GetBlock(sel.Position);
            if (block == null || block.Id == 0 || block.GetCollisionBoxes(sapi.World.BlockAccessor, sel.Position) is not { Length: > 0 }) { Tell(by, "cannot-tie"); return null; }
            if (block is BlockRing ringBlock) on = ringBlock.KnotOffset();
            else if (block is BlockHook hookBlock) on = hookBlock.KnotOffset();
            else if (block is BlockPulley pulleyBlock) on = forPulleySheave ? pulleyBlock.SheaveOffset() : pulleyBlock.BecketOffset();
            else if (block is BlockAnchor) on = BlockAnchor.KnotOffset.Clone();
            float facing = (float)Math.Atan2(-n.X, n.Z);
            if (n.X == 0 && n.Z == 0) facing = by.Entity.Pos.Yaw;
            // A ladder's rungs lie across the way it faces.
            facing = sel.Face.IsHorizontal ? (sel.Face.Axis == EnumAxis.Z ? 0 : GameMath.PIHALF) : GameMath.PIHALF * MathF.Round(facing / GameMath.PIHALF);
            RopeEnd madeEnd;
            if (Atlas.TryFindAboard(sel.Position, out var ship, out var cell)) madeEnd = Faced(RopeEnd.ToBody(ship.Id, new Vec3d(cell.X + on.X, cell.Y + on.Y, cell.Z + on.Z), cell), facing);
            else
            {
                var needAccess = WeightOps.RequiresBuildAccessToTie(sapi.World, Atlas, sel.Position) ? EnumBlockAccessFlags.BuildOrBreak : EnumBlockAccessFlags.Use;
                if (!sapi.World.Claims.TryAccess(by, sel.Position, needAccess)) return null;
                madeEnd = Faced(RopeEnd.ToWorld(new Vec3d(sel.Position.X + on.X, sel.Position.Y + on.Y, sel.Position.Z + on.Z), sel.Position), facing);
            }
            if (block is BlockHook && HookOps.CountHookedToBlock(Atlas, madeEnd) >= HookOps.MaxRopes) { Tell(by, "hook-full"); return null; }
            return madeEnd;
        }
        static RopeEnd Faced(RopeEnd e, float f) { e.Facing = f; return e; }

        bool Cloth(RopeEnd e)
        {
            if (e?.Cell == null) return false;
            var b = e.Tie == RopeTie.Body ? Atlas.GetBody(e.BodyId)?.GetBlockCode(e.Cell.X, e.Cell.Y, e.Cell.Z) is { } code ? sapi.World.GetBlock(new AssetLocation(code)) : null : e.Tie == RopeTie.World ? sapi.World.BlockAccessor.GetBlock(e.Cell) : null;
            return b?.Attributes?["atlasCloth"].AsBool() == true;
        }

        static Vec3d EntityHitchWorld(Entity e, Vec3d localOffset)
        {
            var p = e.Pos;
            if (localOffset == null) return new Vec3d(p.X, p.Y + 0.9, p.Z);
            double s = Math.Sin(p.Yaw), c = Math.Cos(p.Yaw);
            return new Vec3d(p.X + s * localOffset.Z - c * localOffset.X, p.Y + localOffset.Y, p.Z + c * localOffset.Z + s * localOffset.X);
        }

        Vec3d Where(RopeEnd e) => e.Tie == RopeTie.Body ? Atlas.GetBody(e.BodyId)?.LocalToWorld(e.At)
            : e.Tie == RopeTie.World ? e.At
            : e.Tie == RopeTie.Cloth ? Atlas.GetCloth(e.ClothId)?.CornerAt(e.Corner)
            : e.Tie == RopeTie.Hook && Atlas.GetRope(e.HookRopeId) is { } hr ? hr.PointAt(e.HookEndB ? hr.Length : 0)
            : e.Tie == RopeTie.Entity && sapi.World.GetEntityById(e.EntityId) is { Alive: true } te ? EntityHitchWorld(te, e.At)
            : null;

        /// <summary>Total polyline distance through all active pulley/capstan guides from the fixed end to <paramref name="dest"/>.</summary>
        double PathLength(IRope r, Vec3d dest, bool toEndA = false)
        {
            var guides = r.Guides;
            if (guides is not { Count: > 0 })
            {
                var from = toEndA ? (Where(r.B) ?? r.PointAt(r.Length)) : (Where(r.A) ?? r.PointAt(0));
                return from.DistanceTo(dest);
            }
            double total = 0;
            if (toEndA)
            {
                var prev = dest;
                for (int i = 0; i < guides.Count; i++)
                {
                    if (Where(guides[i].At) is not { } gp) continue;
                    total += prev.DistanceTo(gp);
                    prev = gp;
                }
                total += prev.DistanceTo(Where(r.B) ?? r.PointAt(r.Length));
            }
            else
            {
                var prev = Where(r.A) ?? r.PointAt(0);
                for (int i = 0; i < guides.Count; i++)
                {
                    if (Where(guides[i].At) is not { } gp) continue;
                    total += prev.DistanceTo(gp);
                    prev = gp;
                }
                total += prev.DistanceTo(dest);
            }
            return total;
        }

        /// <summary>Total capstan turns active at an end (end post turns + any intermediate capstan post guides, clamped to 4).</summary>
        public static int TotalCapstanTurns(IRope r, bool endB)
        {
            if (r == null) return 0;
            int n = endB ? r.B.Turns : r.A.Turns;
            var guides = r.Guides;
            if (guides != null)
                for (int i = 0; i < guides.Count; i++) n += guides[i].Turns;
            return Math.Clamp(n, 0, 4);
        }

        public void Tie(IServerPlayer by, ItemSlot slot, BlockSelection sel, bool tiePulleyBecket = false)
        {
            if (slot.Itemstack?.Collectible is not ItemCoil coil || Atlas == null) return;
            var targetBlock = sapi.World.BlockAccessor.GetBlock(sel.Position);
            bool held = ItemCoil.RopeOf(slot.Itemstack) != null;
            bool reevePulley = held && targetBlock is BlockPulley && !tiePulleyBecket;
            if (EndAt(by, sel, forPulleySheave: reevePulley) is not { } end) return;
            double full = ItemCoil.LengthOf(slot.Itemstack); var at = Where(end); if (at == null) return;
            bool fiber = !coil.Spec.Chain && !coil.Ladder;
            if (ItemCoil.RopeOf(slot.Itemstack) is { } id)
            {
                // Its rope was coiled up or torn from the hand a moment ago: there is nothing left here to tie.
                if (Atlas.GetRope(id) is not { } rope || !InHandOf(rope, by)) { Forget(by, id); return; }
                bool onWinch = OnWinch(rope);
                if (!MayTeam(by, rope, end)) return;
                if (reevePulley)
                {
                    double farPulley = PathLength(rope, at, onWinch);
                    if (farPulley > rope.Full + .02) { Tell(by, "too-short", rope.Full.ToString("0.#"), farPulley.ToString("0.#")); return; }
                    if (!Atlas.AddRopeGuide(id, new RopeGuide { At = end, Friction = PulleyOps.SheaveFriction, Turns = 0 })) { Tell(by, "pulley-limit"); return; }
                    double wantLen = Math.Min(rope.Full, Math.Max(rope.Length, farPulley + .35));
                    if (wantLen > rope.Length + .05) Atlas.SetRopeLength(id, wantLen, rope.Full);
                    Sound("effect/latch", at);
                    return;
                }
                bool hookedClip = (targetBlock is BlockRing && HookOps.HasHook(rope, !onWinch)) || targetBlock is BlockHook;
                if (onWinch)
                {
                    // The other end runs on a drum, which gives as much as it takes.
                    double farW = PathLength(rope, at, true);
                    if (farW > rope.Full + .02) { Tell(by, "too-short", rope.Full.ToString("0.#"), farW.ToString("0.#")); return; }
                    end.KnotFactor = !fiber ? 1.0 : HookOps.HasSplice(rope, false) ? SplicedEfficiency : KnottedEfficiency;
                    Atlas.TieRope(id, false, end);
                    double wantW = Math.Max(.5, Math.Min(rope.Full, farW * 1.003 + .02));
                    if (wantW > rope.Length) Atlas.SetRopeLength(id, wantW, rope.Full);
                    slot.Itemstack = null; slot.MarkDirty(); Sound(hookedClip ? "effect/latch" : "effect/ropestretch", at); return;
                }
                // Both knots on the same ship or sled, and something in between: the rope goes over (or under) it.
                bool lashed = false;
                if (BendsOver(rope, end, fiber, out double way, out bool under) is { } bends)
                {
                    if (way > rope.Full + .02) { Tell(by, "too-short", rope.Full.ToString("0.#"), way.ToString("0.#")); return; }
                    lashed = LayOver(rope, end.BodyId, bends);
                }
                double far = PathLength(rope, at, false);
                if (far > rope.Full + .02) { Tell(by, "too-short", rope.Full.ToString("0.#"), far.ToString("0.#")); return; }
                // Led round a corner or under a hull the way is longer than it looks. Then it stays as long as it was pulled out.
                double length = Lashing.TiedLength(far, rope.Full, rope.Length, rope.Tension, lashed, under);
                end.KnotFactor = !fiber ? 1.0 : HookOps.HasSplice(rope, true) ? SplicedEfficiency : KnottedEfficiency;
                if (rope.Guides.Count == 0 && !Fluke.Has(rope, false) && Cloth(rope.A) != Cloth(end) && rope.A.Tie is RopeTie.World or RopeTie.Body && length < 24 && Where(rope.A) is { } low)
                {
                    // A stay between a balloon and what hangs from it. It is always tight, so it needs no bends.
                    var s = rope.Spec;
                    var madeStay = Atlas.AddRope(new RopeSpec { Kind = s.Kind, Texture = s.Texture, Thickness = s.Thickness, KgPerBlock = s.KgPerBlock, Breaks = s.Breaks, Stretch = s.Stretch, Chain = s.Chain, Grip = s.Grip, Straight = true }, rope.A, end, length, rope.Full, new[] { low, at });
                    if (madeStay == null) return;
                    if (HookOps.HasSplice(rope, false)) madeStay.Note = HookOps.AddToken(madeStay.Note, HookOps.SpliceAToken);
                    if (HookOps.HasSplice(rope, true)) madeStay.Note = HookOps.AddToken(madeStay.Note, HookOps.SpliceBToken);
                    int hc = (HookOps.HasHook(rope, false) ? 1 : 0) + (HookOps.HasHook(rope, true) ? 1 : 0);
                    if (hc > 0) HookOps.GiveHooks(sapi.World, Atlas, by, hc, at); GiveGrapnel(rope, by, at);
                    Atlas.RemoveRope(id);
                }
                else { Knot(rope, by, at); Atlas.TieRope(id, true, end); if (lashed) Atlas.SetRopeLength(id, length, rope.Full); else DrawIn(id, length); }
                slot.Itemstack = null; slot.MarkDirty();
                Sound(hookedClip ? "effect/latch" : "effect/ropestretch", at);
                return;
            }
            if (coil.Ladder)
            {
                // It rolls down over the side the player clicked.
                var n = sel.Face.IsHorizontal ? sel.Face.Normalf : Atlas.PosInWorld(by.Entity).GetViewVector(); double w = Math.Max(1e-3, Math.Sqrt(n.X * n.X + n.Z * n.Z));
                var from = at.AddCopy(n.X / w * .12, .02, n.Z / w * .12);
                if (Atlas.TryFindAboard(sel.Position, out var ship, out _) && sel.Face.IsHorizontal) { var d = ship.DirectionToWorld(new Vec3d(n.X, 0, n.Z)); from = at.AddCopy(d.X * .12, 0, d.Z * .12); }
                var made = Atlas.AddRope(coil.SpecOf(slot.Itemstack), end, RopeEnd.Loose(), full, full, new[] { at, from, from.AddCopy(0, -full, 0) });
                if (made == null) return;
                Unroll(made, at, from, full);
            }
            else
            {
                bool spliced = ItemCoil.IsSpliced(slot.Itemstack);
                end.KnotFactor = !fiber ? 1.0 : spliced ? SplicedEfficiency : KnottedEfficiency;
                var made = Atlas.AddRope(coil.SpecOf(slot.Itemstack), end, RopeEnd.InHand(by.Entity.EntityId), Math.Min(full, Math.Max(.6, at.DistanceTo(Atlas.PosInWorld(by.Entity).XYZ.Add(0, 1.1, 0)) * 1.05 + .3)), full);
                if (made == null) return;
                if (spliced) made.Note = HookOps.AddToken(HookOps.AddToken(made.Note, HookOps.SpliceAToken), HookOps.SpliceBToken);
                slot.Itemstack.Attributes.RemoveAttribute(CableLaying.Way); slot.Itemstack.Attributes.SetString(ItemCoil.Tied, made.Id.ToString("N")); slot.MarkDirty();
                Sound("effect/ropestretch", at);
                return;
            }
            slot.Itemstack = null; slot.MarkDirty();
            Sound("effect/ropestretch", at);
        }

        // ------------------------------------------------------------ tied down over something

        /// <summary>Where a rope between two knots on one body bends over (or under) what stands between them. Null when nothing does.</summary>
        List<(Vec3d At, BlockPos Cell)> BendsOver(IRope rope, RopeEnd end, bool fiber, out double way, out bool under)
        {
            way = 0; under = false; if (rope.A.Tie != RopeTie.Body || end.Tie != RopeTie.Body || rope.A.BodyId != end.BodyId || rope.Guides.Count > 0 || Atlas.GetBody(end.BodyId) is not { } body) return null;
            var pts = Lashing.Sample(rope);
            if (!fiber) { under = Lashing.IsLedUnder(body, rope.A.At, end.At, pts); return null; }
            var bends = Lashing.Over(Atlas, sapi.World.BlockAccessor, body, rope.A, end, out under, rope.Spec?.Thickness ?? 0, pts); if (bends.Count == 0) return null;
            var last = rope.A.At; foreach (var (to, _) in bends) { way += last.DistanceTo(to); last = to; } way += last.DistanceTo(end.At); return bends;
        }

        /// <summary>All the bends or none. No hands draw it in any further afterwards: it has just the length of its way.</summary>
        bool LayOver(IRope rope, Guid body, List<(Vec3d At, BlockPos Cell)> bends)
        {
            LetBe(rope.Id);
            foreach (var (to, cell) in bends) if (!Atlas.AddRopeGuide(rope.Id, new RopeGuide { At = RopeEnd.ToBody(body, to, cell), Friction = .25, Turns = 0 })) { Atlas.ClearRopeGuides(rope.Id); return false; }
            rope.Note = HookOps.AddToken(rope.Note, Lashing.Token); return true;
        }

        /// <summary>One knot came off, or everything it lay over is gone: it is an ordinary rope again, and nobody takes it for a lashing.</summary>
        void Unlash(IRope r)
        {
            bool loose = r.A.Tie == RopeTie.Loose || r.B.Tie == RopeTie.Loose; if (!loose && r.Guides.Count > 0 || !HookOps.HasToken(r.Note, Lashing.Token)) return;
            if (r.Guides.Count > 0) Atlas.ClearRopeGuides(r.Id); r.Note = HookOps.RemoveToken(r.Note, Lashing.Token);
        }

        readonly HashSet<Guid> apart = new();
        /// <summary>Tied down while the ship or the sled was still blocks in the world: once that is one body, the rope lies over the cargo like any other lashing.</summary>
        void Joined(IRope r)
        {
            if (r.A.Tie != RopeTie.Body || r.B.Tie != RopeTie.Body || r.A.BodyId != r.B.BodyId) { if (r.A.Tie == RopeTie.World && r.B.Tie == RopeTie.World) apart.Add(r.Id); else apart.Remove(r.Id); return; }
            if (!apart.Remove(r.Id) || r.Spec == null || r.Spec.Grip == RopeGrip.Ladder || r.Spec.Straight || OnWinch(r)) return;
            if (BendsOver(r, r.B, !r.Spec.Chain, out double way, out _) is not { } bends || way > r.Full || r.Length > way * 2 + 1) return;
            if (LayOver(r, r.B.BodyId, bends)) Atlas.SetRopeLength(r.Id, Math.Min(r.Full, way * 1.003 + .02), r.Full);
        }

        // ------------------------------------------------------------ hand over hand

        /// <summary>A rope that somebody draws in: how long it was when they began and how short it is to be, how long it was when they last looked and for how many seconds it has not moved since, and when they give up.</summary>
        sealed class Drawing { public double From, To, Seen, Stood, Held; public long Until; public RopeDrive By; }
        readonly Dictionary<Guid, Drawing> drawn = new();
        /// <summary>Before the knot takes over they hold it for so many seconds: what a tug has done to the whole rope is only felt a moment later.</summary>
        const double HandOverHand = .15, Snug = 200, Grip = .5;
        /// <summary>
        /// Two hands at a rope that gives way at neither end. They pull so hard and no harder, and what pulls a quarter harder slips through them. A length taken in blindly would be tons there.
        /// What hardly stretches or is extra stiff comes in slowly: it is tight all at once, and hands take a moment to stop.
        /// </summary>
        static RopeDrive Grasp(IRope r, double pull) => new() { Pulls = pull, InAtMost = Math.Clamp(3 * r.Spec.Stretch * r.Length * Math.Min(1, 133000 / Math.Max(1, r.Spec.Breaks)), .03, 2), Holds = pull * 1.25, OutAtMost = 1 };

        /// <summary>
        /// Makes a rope this long. More of it runs out at once. Less of it takes two hands and a moment, and they stop as long as it does not come easily:
        /// a rope that lies round a sled or under a hull would otherwise throw it about.
        /// </summary>
        public void DrawIn(Guid id, double to)
        {
            if (Atlas?.GetRope(id) is not { } r) return; to = Math.Min(to, r.Full);
            if (to >= r.Length - (Fixed(r) ? 0 : HandOverHand)) { LetBe(id); Atlas.SetRopeLength(id, to, r.Full); }
            else Take(r, to, 20000, Snug);
        }

        void Take(IRope r, double to, int ms, double pull)
        {
            if (!drawn.TryGetValue(r.Id, out var d)) drawn[r.Id] = d = new() { From = r.Length }; else if (d.By == null) d.From = r.Length;
            (d.To, d.Seen, d.Stood, d.Held, d.Until, d.By) = (to, r.Length, 0, 0, sapi.World.ElapsedMilliseconds + ms, Fixed(r) ? Grasp(r, pull) : null); if (d.By != null) Atlas.DriveRope(r.Id, d.By);
        }

        /// <summary>Nobody draws it in any longer. Whoever does something else to a rope says so first. In the last moment a little too much may have come in, and that goes out again. Much less rope than that was somebody else's doing.</summary>
        void LetBe(Guid id)
        {
            if (!drawn.Remove(id, out var d) || d.By == null || Atlas.GetRope(id) is not { } r) return;
            Atlas.DriveRope(id, null); if (r.Length < d.To && r.Length > d.To - .5) Atlas.SetRopeLength(id, Math.Min(d.To, r.Full), r.Full);
        }

        void Draw(float dt)
        {
            if (drawn.Count == 0) return;
            foreach (var (id, d) in drawn.ToList())
            {
                if (Atlas.GetRope(id) is not { } r || r.A.Tie == RopeTie.Loose || r.B.Tie == RopeTie.Loose || (d.By != null) != Fixed(r)) { LetBe(id); continue; }
                // Too hard for them it slips back through their hands, but no more of it than they have taken in: the knot holds the rest, whoever climbs onto it now.
                if (d.By != null && r.Length > d.From + .001) { LetBe(id); Atlas.SetRopeLength(id, d.From, r.Full); continue; }
                bool there = r.Length <= d.To + .001 || sapi.World.ElapsedMilliseconds > d.Until;
                if (d.By != null)
                {
                    if (Math.Abs(r.Length - d.Seen) < .002) d.Stood += dt; else { d.Stood = 0; d.Seen = r.Length; }
                    if (d.Held == 0 && !there && d.Stood <= 1) continue;
                    if (d.Held == 0) Atlas.DriveRope(id, new RopeDrive { Holds = d.By.Holds, OutAtMost = d.By.OutAtMost });
                    // Whether it still slips shows in its length. How hard it pulls says nothing: the top of a tall chain carries the chain as well.
                    d.Held = d.Stood > 0 ? d.Held + dt : dt; if (d.Held > Grip) LetBe(id); continue;
                }
                if (there) { LetBe(id); continue; }
                if (Math.Abs(r.Length - d.Seen) > .001) { LetBe(id); continue; }          // somebody else had it in hand meanwhile
                if (r.Tension < Snug) { Atlas.SetRopeLength(id, Math.Max(d.To, r.Length - HandOverHand), r.Full); d.Seen = r.Length; }
            }
        }

        /// <summary>Tied at both ends to places that do not come nearer, however hard somebody pulls. The cables of a rope bridge are its own affair: how long they are, the whole bridge decides.</summary>
        bool Fixed(IRope r) => r.A.Tie is RopeTie.World or RopeTie.Body && r.B.Tie is RopeTie.World or RopeTie.Body && !r.Spec.Straight && !OnWinch(r) && !HasMovableBody(r) && BridgeOf(r) == null;
        /// <summary>The bridge whose cable a rope is. Null for every other rope.</summary>
        ISpan BridgeOf(IRope r) => Atlas.Spans.FirstOrDefault(s => s.LeftRopeId == r.Id || s.RightRopeId == r.Id);

        /// <summary>
        /// A harness belongs to whoever put it on, and to their group, and the owner of the animal itself always may. The animal says so in its watched attributes, without a reference to the mod that harnesses it:
        /// atlasHarnessOwner is a player id, atlasHarnessGroups the ids of groups with commas between. A group counts as it is now: whoever joins later is a friend, whoever has left is none. The groups on the harness only speak for an owner that this server knows nothing about.
        /// When nobody's name is on the harness, everybody may. The animal's own owner is what the game writes: ownedby, uid.
        /// </summary>
        bool MayHitch(IServerPlayer by, Entity animal)
        {
            string owner = animal.WatchedAttributes.GetString("atlasHarnessOwner"); if (string.IsNullOrEmpty(owner) || owner == by.PlayerUID || by.WorldData?.CurrentGameMode == EnumGameMode.Creative || animal.WatchedAttributes.GetTreeAttribute("ownedby")?.GetString("uid") == by.PlayerUID) return true;
            return Friends(by, owner, animal.WatchedAttributes.GetString("atlasHarnessGroups"));
        }

        /// <summary>Whether somebody shares a group with an owner as it is now. The ids of groups that were written down with the owner only speak for one that this server knows nothing about.</summary>
        bool Friends(IServerPlayer by, string owner, string crew)
        {
            if (sapi.PlayerData?.GetPlayerDataByUid(owner)?.PlayerGroupMemberships != null) return WeightOps.SameGroup(sapi, by, owner);
            var groups = crew?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries); return groups?.Length > 0 && by.Groups?.Any(g => groups.Contains(g.GroupUid.ToString()) && !WeightOps.OpenToAll(sapi, g.GroupUid)) == true;
        }

        /// <summary>
        /// Whether the land lets somebody handle a rope at an animal. Their own animal in their own harness asks nobody: whoever drives through a town they have no rights in would else stand there with a team that they cannot untie.
        /// What the other end is tied to is asked as ever, and a sled as well: <see cref="MayTeam"/>.
        /// </summary>
        bool LandLets(IServerPlayer by, Entity animal)
        {
            var says = animal.WatchedAttributes; string master = says.GetTreeAttribute("ownedby")?.GetString("uid");
            if (says.GetBool("atlasHarnessed") && says.GetString("atlasHarnessOwner") == by.PlayerUID && (string.IsNullOrEmpty(master) || master == by.PlayerUID)) return true;
            return sapi.World.Claims.TryAccess(by, animal.Pos.AsBlockPos, EnumBlockAccessFlags.Use);
        }

        /// <summary>
        /// Whether a rope may join these two ends. Only for an animal before a sled or a cart: that stands on somebody's land as a chest does, and a stranger's animal before it would keep its own people from it.
        /// Whoever readied a sled or a cart or drove it last may always, and so may the owner of a ship: <see cref="TheirSled"/>.
        /// Nobody is given for a grapnel whose thrower is not here any more: then it may only where the land is nobody's.
        /// </summary>
        bool MayTeam(IServerPlayer by, RopeEnd one, RopeEnd other)
        {
            if (one.Tie == RopeTie.Body) (one, other) = (other, one);
            if (one.Tie != RopeTie.Entity || other.Tie != RopeTie.Body || Atlas.GetBody(other.BodyId) is not { } sled) return true;
            if (TheirSled(by, sled)) return true; var land = Land(other);
            return by != null ? sapi.World.Claims.TryAccess(by, land, EnumBlockAccessFlags.Use) : sapi.World.Claims.Get(land) is not { Length: > 0 };
        }

        /// <summary>
        /// Whether somebody readied this sled or cart or drove it last, or owns this ship, alone or with their group. SledWerks and Horizons &amp; Hulls write that on it, and nothing else is needed from them.
        /// On a ship with an owner the last driver has no say: they may have sat down there while she was open to everybody.
        /// </summary>
        bool TheirSled(IServerPlayer by, ISubGridBody sled) => by != null && (ShipOwner(sled) is { } ship ? ship.Uid == by.PlayerUID || Friends(by, ship.Uid, ship.Crew) : Drivers(sled).Contains(by.PlayerUID));

        /// <summary>Whether a vehicle says nowhere whose it is, or is a ship that her owner has opened to everybody.</summary>
        static bool Nobodys(ISubGridBody sled) => ShipOwner(sled) is { } ship ? ship.Open : !Drivers(sled).Any();
        static IEnumerable<string> Drivers(ISubGridBody sled) => new[] { "sledwerks.readiedby", "sledwerks.drivenby", "horizonshulls.lastdriver" }.Select(tag => sled.Tags.TryGetValue(tag, out var who) ? who : null).Where(who => !string.IsNullOrEmpty(who));

        /// <summary>The owner of a ship as Horizons &amp; Hulls writes it: 1 when she is open to everybody, the ids of the owner's groups with commas between, and the player id, with semicolons between the three.</summary>
        static (bool Open, string Crew, string Uid)? ShipOwner(ISubGridBody body) => body.Tags.TryGetValue("horizonshulls.owner", out var text) && text?.Split(';', 3) is { Length: 3 } says && says[2] != "" ? (says[0] == "1", says[1], says[2]) : null;

        /// <summary>The place on the land that an end is tied at. Of something aboard it is the place where it is now.</summary>
        BlockPos Land(RopeEnd e)
        {
            if (e.Tie == RopeTie.World && e.Cell != null) return e.Cell;
            var at = e.Tie == RopeTie.Body && e.Cell is { } c ? Atlas.GetBody(e.BodyId)?.LocalToWorld(new Vec3d(c.X + .5, c.Y + .5, c.Z + .5)) : Where(e);
            return at == null ? null : new BlockPos((int)Math.Floor(at.X), (int)Math.Floor(at.Y), (int)Math.Floor(at.Z), 0);
        }

        /// <summary>
        /// Whether somebody may take this rope off an animal, by rolling it up or by cutting it. Only whoever may hitch an animal lets it go: on open land anybody could else take one out of a team.
        /// Three may although it is not theirs, or it would stand in their way for good: whoever the sled, cart or ship before it belongs to, whoever may build on claimed land where one of the ends is, and whoever has an animal of their own at the other end.
        /// Of a vehicle that says nowhere whose it is, and of a ship that is open to everybody, everybody takes an animal off. Its owner would else never get rid of one that somebody tied there.
        /// An animal that only hangs on a hook of this rope is not asked about. It keeps its lead, and nobody else gets that into the hand. Nor is one that a harpoon has hit: that line is no lead.
        /// </summary>
        bool MayFree(IServerPlayer by, IRope r)
        {
            if (IsHarpoonRope(r)) return true;
            var ends = new[] { r.A, r.B }; var animals = ends.Where(e => e.Tie == RopeTie.Entity).Select(e => sapi.World.GetEntityById(e.EntityId)).Where(a => a != null).ToList();
            if (animals.All(a => MayHitch(by, a)) || animals.Any(a => !string.IsNullOrEmpty(a.WatchedAttributes.GetString("atlasHarnessOwner")) && MayHitch(by, a))) return true;
            foreach (var e in ends)
            {
                if (e.Tie == RopeTie.Body && Atlas.GetBody(e.BodyId) is { } sled && (TheirSled(by, sled) || Nobodys(sled))) return true;
                if (Land(e) is { } land && sapi.World.Claims.Get(land) is { Length: > 0 } && sapi.World.Claims.TestAccess(by, land, EnumBlockAccessFlags.BuildOrBreak) == EnumWorldAccessResponse.Granted) return true;
            }
            Tell(by, "animal-not-yours"); return false;
        }

        /// <summary>Whether a rope may get one more end or one more bend there, for everything that it is joined to already.</summary>
        bool MayTeam(IServerPlayer by, IRope r, RopeEnd end) => Together(r).All(e => MayTeam(by, e, end));

        /// <summary>Whether somebody may have an end of this rope in the hand. An animal follows whoever has its lead, and pulls what that is tied to next.</summary>
        bool MayLead(IServerPlayer by, IRope r)
        {
            foreach (var e in Together(r)) if (e.Tie == RopeTie.Entity && sapi.World.GetEntityById(e.EntityId) is { } animal && !MayHitch(by, animal)) { Tell(by, "animal-not-yours"); return false; }
            return true;
        }

        /// <summary>
        /// Everything a rope is joined to: both of its ends and what it runs round, and the same of every rope that hangs on it by a hook or that it hangs on.
        /// An animal pulls all of that together, so who asks only about the other end is told nothing about an animal behind a hook.
        /// </summary>
        List<RopeEnd> Together(IRope r)
        {
            var all = new List<RopeEnd>(); var seen = new HashSet<Guid>(); var next = new Stack<IRope>(); next.Push(r);
            while (next.Count > 0)
            {
                if (next.Pop() is not { } rope || !seen.Add(rope.Id)) continue;
                all.Add(rope.A); all.Add(rope.B); if (rope.Guides != null) foreach (var way in rope.Guides) all.Add(way.At);
                if (rope.A.Tie == RopeTie.Hook) next.Push(Atlas.GetRope(rope.A.HookRopeId)); if (rope.B.Tie == RopeTie.Hook) next.Push(Atlas.GetRope(rope.B.HookRopeId));
                if (HookOps.HasHook(rope, false) || HookOps.HasHook(rope, true)) foreach (var on in Atlas.Ropes) if (on.A.Tie == RopeTie.Hook && on.A.HookRopeId == rope.Id || on.B.Tie == RopeTie.Hook && on.B.HookRopeId == rope.Id) next.Push(on);
            }
            return all;
        }

        /// <summary>Ties a coil of rope or chain directly to a harnessed draft animal (zero-DLL via WatchedAttributes).</summary>
        public bool TieToEntity(IServerPlayer by, ItemSlot slot, Entity target)
        {
            if (by?.Entity == null || !by.Entity.Alive || Atlas == null || target == null || !target.Alive) return false;
            if (slot?.Itemstack?.Collectible is not ItemCoil coil || coil.Ladder) return false;
            if (!target.WatchedAttributes.GetBool("atlasHarnessed")) { Tell(by, "animal-not-harnessed"); return false; }
            if (!MayHitch(by, target)) { Tell(by, "animal-not-yours"); return false; }
            if (!LandLets(by, target)) return false;
            double hitchY = GameMath.Clamp(target.WatchedAttributes.GetDouble("atlasHitchY", 0.9), 0.2, 3.0);
            var end = RopeEnd.ToEntity(target.EntityId, new Vec3d(0, hitchY, 0), 0);
            var at = Where(end);
            if (at == null) return false;
            double full = ItemCoil.LengthOf(slot.Itemstack);
            bool fiber = !coil.Spec.Chain && !coil.Ladder;

            if (ItemCoil.RopeOf(slot.Itemstack) is { } id)
            {
                if (Atlas.GetRope(id) is not { } rope || !InHandOf(rope, by)) { Forget(by, id); return false; }
                bool onWinch = OnWinch(rope);
                var farEnd = onWinch ? rope.B : rope.A;
                if (farEnd.Tie == RopeTie.Entity && farEnd.EntityId == target.EntityId) return false;
                if (!MayTeam(by, rope, end)) return false;
                double far = PathLength(rope, at, onWinch);
                if (far > rope.Full + .02) { Tell(by, "too-short", rope.Full.ToString("0.#"), far.ToString("0.#")); return false; }
                double length = Math.Max(.8, Math.Min(rope.Full, far * 1.003 + .05));
                if (rope.Tension > 60) length = Math.Max(length, rope.Length);
                end.KnotFactor = !fiber ? 1.0 : HookOps.HasSplice(rope, !onWinch) ? SplicedEfficiency : KnottedEfficiency;
                if (!onWinch) Knot(rope, by, at); Atlas.TieRope(id, !onWinch, end);
                DrawIn(id, length);
                slot.Itemstack = null; slot.MarkDirty();
                Sound("effect/ropestretch", at);
                return true;
            }
            bool spliced = ItemCoil.IsSpliced(slot.Itemstack);
            end.KnotFactor = !fiber ? 1.0 : spliced ? SplicedEfficiency : KnottedEfficiency;
            double initLen = Math.Min(full, Math.Max(.8, at.DistanceTo(Atlas.PosInWorld(by.Entity).XYZ.Add(0, 1.1, 0)) * 1.05 + .3));
            var made = Atlas.AddRope(coil.SpecOf(slot.Itemstack), end, RopeEnd.InHand(by.Entity.EntityId), initLen, full);
            if (made == null) return false;
            if (spliced) made.Note = HookOps.AddToken(HookOps.AddToken(made.Note, HookOps.SpliceAToken), HookOps.SpliceBToken);
            slot.Itemstack.Attributes.RemoveAttribute(CableLaying.Way); slot.Itemstack.Attributes.SetString(ItemCoil.Tied, made.Id.ToString("N"));
            slot.MarkDirty();
            Sound("effect/ropestretch", at);
            return true;
        }

        /// <summary>Wraps a capstan turn (1..4) around a solid post/beam while holding a tied coil or winch line.</summary>
        public bool WrapPost(IServerPlayer by, ItemSlot slot, BlockSelection sel)
        {
            if (by?.Entity == null || !by.Entity.Alive || Atlas == null || sel?.Position == null || sel.Face == null) return false;
            if (slot?.Itemstack?.Collectible is not ItemCoil || ItemCoil.RopeOf(slot.Itemstack) is not { } id) return false;
            if (Atlas.GetRope(id) is not { } rope || !InHandOf(rope, by) || rope.Spec.Grip == RopeGrip.Ladder) return false;
            var blk = sapi.World.BlockAccessor.GetBlock(sel.Position);
            if (blk is BlockPulley) { Tell(by, "capstan-not-pulley"); return false; }
            if (EndAt(by, sel) is not { } end || Where(end) is not { } at) return false;
            bool onWinch = OnWinch(rope);
            if (!MayTeam(by, rope, end)) return false;
            double far = PathLength(rope, at, onWinch);
            if (far > rope.Full + .02) { Tell(by, "too-short", rope.Full.ToString("0.#"), far.ToString("0.#")); return false; }
            double mu = rope.Spec.Chain ? 0.14 : 0.22;
            if (!Atlas.AddRopeGuide(id, new RopeGuide { At = end, Friction = mu, Turns = 1 })) { Tell(by, "capstan-max"); return false; }
            double wantLen = Math.Min(rope.Full, Math.Max(rope.Length, far + .35));
            if (wantLen > rope.Length + .05) Atlas.SetRopeLength(id, wantLen, rope.Full);
            Sound("effect/ropestretch", at);
            return true;
        }

        /// <summary>Lays it in a small heap just over the edge; its own weight unrolls it.</summary>
        void Unroll(IRope r, Vec3d at, Vec3d from, double full)
        {
            Atlas.RemoveRope(r.Id);
            var way = new List<Vec3d> { at, from }; var out2 = from - at; double w = Math.Max(1e-3, out2.Length()); out2 = out2 * (1 / w);
            for (double s = .5; s < full; s += .5) way.Add(from.AddCopy(out2.X * .1 * (s % 1 < .5 ? 1 : 0), -Math.Min(s, 1 + s * .08), out2.Z * .1 * (s % 1 < .5 ? 1 : 0)));
            Atlas.AddRope(r.Spec, r.A, RopeEnd.Loose(), full, full, way);
        }

        public void Throw(IServerPlayer by, ItemSlot slot, double how)
        {
            if (ItemCoil.RopeOf(slot.Itemstack) is not { } id || Atlas?.GetRope(id) is not { } rope || !InHandOf(rope, by)) return;
            if (OnWinch(rope)) { Atlas.ClearRopeGuides(id); Atlas.TieRope(id, false, RopeEnd.Loose()); slot.Itemstack = null; slot.MarkDirty(); return; }
            var stand = Atlas.PosInWorld(by.Entity); var look = stand.GetViewVector(); double v = 15 * how;
            // Everything that is left of the coil flies along.
            Atlas.SetRopeLength(id, rope.Full, rope.Full);
            Atlas.TieRope(id, true, RopeEnd.Loose());
            if (!Fluke.On(rope) && !HookOps.HasHook(rope, true) && ItemGrapnel.In(by)) { rope.Note = HookOps.AddToken(rope.Note, Fluke.B); UseUp(rope, by); } if (Fluke.On(rope)) { var t = Of(id); t.By = by.PlayerUID; t.Deaf = .3; t.Skip = 0; t.SkipCell = null; }
            // It flies as fast as whoever throws it moves along, wherever the other end is tied.
            var with = Atlas.Aboard(by.Entity) is { } ship ? ship.VelocityAt(stand.XYZ) : new Vec3d();
            Atlas.ThrowRope(id, new Vec3d(look.X * v + with.X, look.Y * v + 3 + with.Y, look.Z * v + with.Z));
            slot.Itemstack = null; slot.MarkDirty();
            Sound("effect/swoosh", stand.XYZ);
        }

        // ------------------------------------------------------------ ropes in somebody's hand

        /// <summary>All ropes as they were at most a twentieth of a second ago. Asking for them copies the whole list, and every ring, winch and hinge would do that for itself.</summary>
        IReadOnlyCollection<IRope> now;
        internal IReadOnlyCollection<IRope> Now => now ?? (Atlas?.Ropes ?? Array.Empty<IRope>());
        int pruneTick;
        readonly List<Guid> deadThrown = new();

        /// <summary>The end that somebody led away from a winch falls: the winch is gone, or the rope is cut between them.</summary>
        internal void Falls(IRope r)
        {
            if (r.A.Tie != RopeTie.Hand) return; var who = (sapi.World.GetEntityById(r.A.EntityId) as EntityPlayer)?.Player as IServerPlayer;
            Atlas.TieRope(r.Id, false, RopeEnd.Loose()); if (who != null) Forget(who, r.Id);
        }

        void Hands(float dt)
        {
            Draw(dt);
            if (++pruneTick >= 40)
            {
                pruneTick = 0;
                if (apart.Count > 0) apart.RemoveWhere(id => Atlas.GetRope(id) == null);
                if (thrown.Count > 0)
                {
                    deadThrown.Clear();
                    foreach (var id in thrown.Keys) if (Atlas.GetRope(id) == null) deadThrown.Add(id);
                    foreach (var id in deadThrown) thrown.Remove(id);
                }
            }
            now = Atlas.Ropes;
            foreach (var r in now)
            {
                Joined(r); if (!string.IsNullOrEmpty(r.Note)) { Unlash(r); if (Fluke.On(r)) Flukes(r, dt); }
                if (r.A.Tie == RopeTie.Hand && OnWinch(r))
                {
                    var holder = (sapi.World.GetEntityById(r.A.EntityId) as EntityPlayer)?.Player as IServerPlayer;
                    double wHoldLimit = Pull * 1.6 * RopeEnd.CapstanMultiplier(TotalCapstanTurns(r, false), r.Spec.Chain);
                    if (holder != null && holder.Entity.Alive && ItemCoil.RopeOf(holder.InventoryManager.ActiveHotbarSlot?.Itemstack) == r.Id && r.Tension < wHoldLimit) continue;
                    bool torn = holder != null && r.Tension >= wHoldLimit; Atlas.ClearRopeGuides(r.Id); Atlas.TieRope(r.Id, false, RopeEnd.Loose()); if (holder != null) { Forget(holder, r.Id); if (torn) Tell(holder, !Lets(r) ? "winch-slipped" : r.Length > r.Full - .1 ? "slipped" : "winch-slow"); }
                    continue;
                }
                if (r.B.Tie != RopeTie.Hand) continue;
                var who = (sapi.World.GetEntityById(r.B.EntityId) as EntityPlayer)?.Player as IServerPlayer;
                if (who == null || !who.Entity.Alive || ItemCoil.RopeOf(who.InventoryManager.ActiveHotbarSlot?.Itemstack) != r.Id)
                {
                    // Put away, dropped or logged out: the end falls where they stood, with all that was left of the coil.
                    Atlas.SetRopeLength(r.Id, r.Full, r.Full);
                    Atlas.TieRope(r.Id, true, RopeEnd.Loose());
                    if (who != null) Forget(who, r.Id);
                    continue;
                }
                if (Where(r.A) is not { } a) continue; bool grapnel = Fluke.Has(r, false);
                var handPos = who.Entity.Pos.XYZ.Add(0, 1.1, 0);
                double far = PathLength(r, handPos, false), want = GameMath.Clamp(far * 1.04 + .35, .6, r.Full);
                // Round a corner the straight way is too short: then it pays out by the pull on it.
                if (r.Tension > 250) want = Math.Min(r.Full, Math.Max(want, r.Length + .25));
                // What was hauled in behind a grapnel stays in, until it pulls harder than hands can hold.
                if (grapnel) want = r.Tension > Pull && sapi.World.ElapsedMilliseconds - Of(r.Id).Hauled > 300 ? Math.Min(r.Full, r.Length + .25) : Math.Min(want, r.Length);
                bool all = r.Length > r.Full - .05;           // before more is paid out: the pull is still the one of this length
                if (want > r.Length + .05 || want < r.Length - 1.2 && r.Tension < 120) DrawIn(r.Id, want);
                double holdLimit = Pull * 1.6 * RopeEnd.CapstanMultiplier(TotalCapstanTurns(r, true), r.Spec.Chain);
                // The rope ends in the hand, and that is in front of the body. Somebody who has turned their back to the knot has it all out sooner. Round a corner the straight way never gets as long as the rope: there the rope itself says that all of it is out.
                if (r.Tension < holdLimit || !all && far < r.Full && PathLength(r, HandOf(who.Entity), false) < r.Full) { strained.Remove(r.Id); continue; }
                // One jerk goes through the hand, for example when a ship rolls. It slips when it still pulls that hard a moment later, and at once from two fifths of what the rope bears: a tenth of a second too much tears it. Thin ropes forgive hardly any jerk. A chain hardly stretches, and a fast ship can still tear it between two looks.
                if (r.Tension < r.EffectiveBreaks * .4 && (strained[r.Id] = strained.GetValueOrDefault(r.Id) + 1) < 3) continue; strained.Remove(r.Id);
                Atlas.TieRope(r.Id, true, RopeEnd.Loose()); Forget(who, r.Id); Tell(who, "slipped");
            }
            foreach (var raw in sapi.World.AllOnlinePlayers)
                if (raw is IServerPlayer p && ItemCoil.RopeOf(p.InventoryManager?.ActiveHotbarSlot?.Itemstack) is { } id && (Atlas.GetRope(id) is not { } r || !InHandOf(r, p))) Forget(p, id);
        }

        /// <summary>Its end B sits on a winch and stays there. What hands do, they do to end A.</summary>
        public static bool OnWinch(IRope r) => r != null && HookOps.HasToken(r.Note, WinchEntity.Mark);
        /// <summary>Zero-DLL Fang &amp; Forge harpoon rope convention: Note starts with "fangforge:harpoon:".</summary>
        public static bool IsHarpoonRope(IRope r) => r?.Note != null && r.Note.StartsWith("fangforge:harpoon:", StringComparison.Ordinal);
        static string HarpoonNoteOf(string note)
        {
            if (string.IsNullOrEmpty(note)) return "";
            int semi = note.IndexOf(';');
            string head = semi >= 0 ? note.Substring(0, semi) : note;
            return head.StartsWith("fangforge:harpoon:", StringComparison.Ordinal) ? head : "";
        }
        /// <summary>Whether the winch of this rope is set to let it out.</summary>
        bool Lets(IRope r) => WinchEntity.Of(sapi, Atlas, r) is { Gear: < 0 };
        /// <summary>Where Atlas Core has the hand that holds a rope: in front of somebody, to the right, two thirds as high as the eyes.</summary>
        Vec3d HandOf(Entity e) { var p = Atlas.PosInWorld(e); double s = Math.Sin(p.Yaw), c = Math.Cos(p.Yaw); return new(p.X + s * .4 - c * .28, p.Y + (e.LocalEyePos?.Y ?? 1.6) * .68, p.Z + c * .4 + s * .28); }
        /// <summary>Whether an end of it is in the hand of somebody else.</summary>
        static bool HeldByOther(IRope r, IServerPlayer p) => r.A.Tie == RopeTie.Hand && r.A.EntityId != p.Entity?.EntityId || r.B.Tie == RopeTie.Hand && r.B.EntityId != p.Entity?.EntityId;
        static bool InHandOf(IRope r, IServerPlayer p) => (OnWinch(r) ? r.A : r.B) is { Tie: RopeTie.Hand } e && e.EntityId == p.Entity?.EntityId;

        /// <summary>The rest of a coil is only in the hand while its rope is.</summary>
        static void Forget(IServerPlayer p, Guid id)
        {
            foreach (var name in new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName, GlobalConstants.mousecursorInvClassName })
                if (p.InventoryManager.GetOwnInventory(name) is { } inv)
                    foreach (var s in inv) if (ItemCoil.RopeOf(s?.Itemstack) == id) { s.Itemstack = null; s.MarkDirty(); }
        }

        // ------------------------------------------------------------ what a hand does to a rope that hangs somewhere

        readonly Dictionary<Guid, int> strained = new();
        readonly Dictionary<string, long> lastPull = new();
        /// <summary>What somebody is hauling on, and how long the rope was when they began.</summary>
        readonly Dictionary<string, (Guid Rope, double From, long At)> hauls = new();
        readonly Dictionary<string, long> lastTold = new();

        void Do(IServerPlayer by, RopeDeed m)
        {
            if (by?.Entity == null || !by.Entity.Alive || Atlas == null || !Guid.TryParse(m?.Rope ?? "", out var id) || Atlas.GetRope(id) is not { } r) return;
            var eye = by.Entity.Pos.XYZ.Add(0, 1.6, 0);
            if (m.What == RopeAct.WrapPost)
            {
                var slotW = by.InventoryManager.ActiveHotbarSlot;
                if (slotW?.Itemstack?.Collectible is not ItemCoil || ItemCoil.RopeOf(slotW.Itemstack) != id || !InHandOf(r, by)) return;
                var bPos = new BlockPos(m.BlockX, m.BlockY, m.BlockZ, m.BlockDim);
                var face = BlockFacing.ALLFACES[GameMath.Clamp(m.FaceIndex, 0, 5)];
                var hit = new Vec3d(double.IsFinite(m.HitX) ? GameMath.Clamp(m.HitX, 0, 1) : 0.5, double.IsFinite(m.HitY) ? GameMath.Clamp(m.HitY, 0, 1) : 0.5, double.IsFinite(m.HitZ) ? GameMath.Clamp(m.HitZ, 0, 1) : 0.5);
                Vec3d wAt;
                if (Atlas.TryFindAboard(bPos, out var wShip, out var wCell))
                {
                    bPos = Atlas.LivePos(wShip.Id, wCell.X, wCell.Y, wCell.Z);
                    if (bPos == null) return;
                    wAt = wShip.LocalToWorld(new Vec3d(wCell.X + hit.X, wCell.Y + hit.Y, wCell.Z + hit.Z));
                }
                else
                {
                    if (m.BlockDim != 0) return;
                    wAt = new Vec3d(bPos.X + hit.X, bPos.Y + hit.Y, bPos.Z + hit.Z);
                }
                if (wAt.DistanceTo(eye) > Math.Min(by.WorldData.PickingRange, Reach) + 3) return;
                WrapPost(by, slotW, new BlockSelection { Position = bPos, Face = face, HitPosition = hit });
                return;
            }
            if (m.What == RopeAct.TieCloth)
            {
                var slotC = by.InventoryManager.ActiveHotbarSlot;
                if (slotC?.Itemstack?.Collectible is not ItemCoil || ItemCoil.RopeOf(slotC.Itemstack) != id || !InHandOf(r, by) || OnWinch(r)) return;
                if (r.A.Tie == RopeTie.Cloth) return;
                if (!Guid.TryParse(m.Cloth ?? "", out var cid) || Atlas.GetCloth(cid) is not { } cloth) return;
                int corner = GameMath.Clamp(m.Corner, 0, 3);
                var cAt = cloth.CornerAt(corner);
                if (cAt.DistanceTo(eye) > Math.Min(by.WorldData.PickingRange, Reach) + 3) return;
                foreach (var ce in cloth.Corners) if (ce.Tie == RopeTie.World && ce.Cell != null && !sapi.World.Claims.TryAccess(by, ce.Cell, EnumBlockAccessFlags.Use)) return;
                foreach (var existing in Atlas.Ropes)
                {
                    RopeEnd other = existing.A.Tie == RopeTie.Cloth && existing.A.ClothId == cid ? existing.B : existing.B.Tie == RopeTie.Cloth && existing.B.ClothId == cid ? existing.A : null;
                    if (other?.Tie == RopeTie.World && other.Cell != null && !sapi.World.Claims.TryAccess(by, other.Cell, EnumBlockAccessFlags.Use)) return;
                }
                double far = PathLength(r, cAt, false);
                if (far > r.Full + .02) { Tell(by, "too-short", r.Full.ToString("0.#"), far.ToString("0.#")); return; }
                double len = Math.Max(.5, Math.Min(r.Full, far * 1.003 + .02));
                if (r.Tension > 60) len = Math.Max(len, r.Length);
                LetBe(id); Knot(r, by, cAt); Atlas.TieRope(id, true, RopeEnd.ToCloth(cloth.Id, corner));
                Atlas.SetRopeLength(id, len, r.Full);
                slotC.Itemstack = null; slotC.MarkDirty();
                Sound("effect/ropestretch", cAt);
                return;
            }
            if (m.What == RopeAct.ClipToHook)
            {
                var slotH = by.InventoryManager.ActiveHotbarSlot;
                if (slotH?.Itemstack?.Collectible is not ItemCoil || ItemCoil.RopeOf(slotH.Itemstack) != id || !InHandOf(r, by) || OnWinch(r)) return;
                if (r.A.Tie is RopeTie.Cloth or RopeTie.Hook) return;
                if (HookOps.CountHookedToRope(Atlas, id, false) > 0 || HookOps.CountHookedToRope(Atlas, id, true) > 0) return;
                if (!Guid.TryParse(m.TargetRope ?? "", out var tid) || tid == id || Atlas.GetRope(tid) is not { } target) return;
                var targetEnd = m.TargetEndB ? target.B : target.A;
                if (targetEnd.Tie != RopeTie.Loose || !HookOps.HasHook(target, m.TargetEndB)) return;
                var hAt = target.PointAt(m.TargetEndB ? target.Length : 0);
                if (hAt.DistanceTo(eye) > Math.Min(by.WorldData.PickingRange, Reach) + 3) return;
                var targetFar = m.TargetEndB ? target.A : target.B;
                if (targetFar.Tie == RopeTie.Hook) return;
                if (!MayUse(by, targetFar) || !MayLead(by, target)) return;
                var ours = Together(r); if (!Together(target).All(e => ours.All(o => MayTeam(by, o, e)))) return;
                if (HookOps.CountHookedToRope(Atlas, tid, m.TargetEndB) >= HookOps.MaxRopes) { Tell(by, "hook-full"); return; }
                double far = PathLength(r, hAt, false);
                if (far > r.Full + .02) { Tell(by, "too-short", r.Full.ToString("0.#"), far.ToString("0.#")); return; }
                double len = Math.Max(.5, Math.Min(r.Full, far * 1.003 + .02));
                if (r.Tension > 60) len = Math.Max(len, r.Length);
                LetBe(id); Knot(r, by, hAt); Atlas.TieRope(id, true, RopeEnd.ToHook(tid, m.TargetEndB));
                Atlas.SetRopeLength(id, len, r.Full);
                slotH.Itemstack = null; slotH.MarkDirty();
                Sound("effect/latch", hAt);
                return;
            }
            var at = r.PointAt(m.What == RopeAct.Cut ? m.Along : m.EndB ? r.Length : 0);
            if (at.DistanceTo(eye) > Math.Min(by.WorldData.PickingRange, Reach) + 3) return;
            if (m.What == RopeAct.Cut) { Cut(by, r, m.Along); return; }
            var end = m.EndB ? r.B : r.A;
            if (end.Tie == RopeTie.World && end.Cell != null && !sapi.World.Claims.TryAccess(by, end.Cell, EnumBlockAccessFlags.Use)) return;
            if (end.Tie == RopeTie.Entity && sapi.World.GetEntityById(end.EntityId) is { } endEnt && !LandLets(by, endEnt)) return;
            switch (m.What)
            {
                case RopeAct.FitHook:
                    if (IsHarpoonRope(r) || end.Tie != RopeTie.Loose || ItemOf(r) is not { Ladder: false }) return;
                    if (HookOps.HasHook(r, m.EndB)) return; if (Fluke.Has(r, m.EndB)) { Tell(by, "grapnel-here"); return; }
                    var hSlot = by.InventoryManager.ActiveHotbarSlot;
                    if (!HookOps.IsHookItem(hSlot?.Itemstack)) return;
                    var otherFit = m.EndB ? r.A : r.B;
                    if (!MayUse(by, otherFit) || !MayLead(by, r)) return;
                    r.Note = HookOps.AddToken(r.Note, m.EndB ? HookOps.HookBToken : HookOps.HookAToken);
                    if (by.WorldData.CurrentGameMode != EnumGameMode.Creative) { hSlot.TakeOut(1); hSlot.MarkDirty(); }
                    Sound("effect/latch", at);
                    break;
                case RopeAct.UnclipHook:
                    if (end.Tie == RopeTie.Hook)
                    {
                        var childFar = m.EndB ? r.A : r.B;
                        if (childFar.Tie == RopeTie.World && childFar.Cell != null && !sapi.World.Claims.TryAccess(by, childFar.Cell, EnumBlockAccessFlags.Use)) return;
                        if (Atlas.GetRope(end.HookRopeId) is { } parentR)
                        {
                            var pFar = end.HookEndB ? parentR.A : parentR.B;
                            if (pFar.Tie == RopeTie.World && pFar.Cell != null && !sapi.World.Claims.TryAccess(by, pFar.Cell, EnumBlockAccessFlags.Use)) return;
                        }
                        Atlas.TieRope(id, m.EndB, RopeEnd.Loose());
                        Sound("effect/latch", at);
                        break;
                    }
                    if (!HookOps.HasHook(r, m.EndB)) return;
                    if (end.Tie is RopeTie.World or RopeTie.Body)
                    {
                        Atlas.TieRope(id, m.EndB, RopeEnd.Loose());
                        Sound("effect/latch", at);
                    }
                    else if (end.Tie == RopeTie.Loose)
                    {
                        var hoistFar = m.EndB ? r.A : r.B;
                        if (hoistFar.Tie == RopeTie.World && hoistFar.Cell != null && !sapi.World.Claims.TryAccess(by, hoistFar.Cell, EnumBlockAccessFlags.Use)) return;
                        int unclipped = 0;
                        foreach (var child in Atlas.Ropes.ToList())
                        {
                            if (child.A.Tie == RopeTie.Hook && child.A.HookRopeId == id && child.A.HookEndB == m.EndB)
                            {
                                if (child.B.Tie == RopeTie.World && child.B.Cell != null && !sapi.World.Claims.TryAccess(by, child.B.Cell, EnumBlockAccessFlags.Use)) continue;
                                Atlas.TieRope(child.Id, false, RopeEnd.Loose()); unclipped++;
                            }
                            if (child.B.Tie == RopeTie.Hook && child.B.HookRopeId == id && child.B.HookEndB == m.EndB)
                            {
                                if (child.A.Tie == RopeTie.World && child.A.Cell != null && !sapi.World.Claims.TryAccess(by, child.A.Cell, EnumBlockAccessFlags.Use)) continue;
                                Atlas.TieRope(child.Id, true, RopeEnd.Loose()); unclipped++;
                            }
                        }
                        if (unclipped > 0) Sound("effect/latch", at);
                    }
                    break;
                case RopeAct.WrapTurn or RopeAct.UnwrapTurn:
                    if (IsHarpoonRope(r) || OnWinch(r) || r.Spec.Straight || r.Spec.Grip == RopeGrip.Ladder) return;
                    if (end.Tie is not (RopeTie.World or RopeTie.Body)) return;
                    int nextTurns = m.What == RopeAct.WrapTurn ? end.Turns + 1 : end.Turns - 1;
                    if (Atlas.SetRopeTurns(id, m.EndB, nextTurns)) Sound("effect/ropestretch", at, 10);
                    break;
                case RopeAct.TakeEnd:
                    if (IsHarpoonRope(r) || end.Tie != RopeTie.Loose || ItemOf(r) is not { Ladder: false } kind) return;
                    if (HookOps.HasHook(r, m.EndB) && HookOps.CountHookedToRope(Atlas, id, m.EndB) > 0) return; if (!MayLead(by, r)) return;
                    var slot = by.InventoryManager.ActiveHotbarSlot;
                    if (slot?.Empty != true) { Tell(by, "hand-full"); return; }
                    // The coil is always at end B. A rope is not turned round in somebody's hand: one pair of hands holds it, and the other end waits.
                    if (!m.EndB && !OnWinch(r) && r.B.Tie == RopeTie.Hand) { Tell(by, "held"); return; }
                    // Only a short end hangs out of a winch. How far is it from the drum to the hand, and does as much come out?
                    double reach = OnWinch(r) ? r.PointAt(r.Length).DistanceTo(HandOf(by.Entity)) : 0;
                    if (OnWinch(r) && !Lets(r) && reach > r.Length + .02) { Tell(by, "winch-slipped"); return; } if (reach > r.Full + .3) { Tell(by, "slipped"); return; }
                    // As much comes off the drum as it takes to reach the hand, and some slack. Too short by a hand's breadth it would be tons, and an iron chain snaps.
                    if (OnWinch(r) && Lets(r) && reach > r.Length - .3) Atlas.SetRopeLength(id, Math.Min(reach * 1.04 + .35, r.Full), r.Full);
                    IntoHand(by, slot, kind, r, m.EndB);
                    break;
                case RopeAct.OpenKnot: OpenKnot(by, r, m.EndB); break;
                case RopeAct.HaulIn or RopeAct.LetOut:
                    if (IsHarpoonRope(r) || end.Tie == RopeTie.Loose || r.Spec.Grip == RopeGrip.Ladder) return;
                    if (OnWinch(r)) { long told0 = sapi.World.ElapsedMilliseconds; if (told0 - (lastTold.TryGetValue(by.PlayerUID, out var t9) ? t9 : 0) > 900) { lastTold[by.PlayerUID] = told0; Tell(by, "winch-use"); } return; }
                    long now = sapi.World.ElapsedMilliseconds, was = lastPull.TryGetValue(by.PlayerUID, out var w) ? w : 0; if (now - was < 60) return;
                    lastPull[by.PlayerUID] = now;
                    // Whoever pulls at one knot of a bridge changes all of it, so they need the right on every bank. It has no coil lying at one end, and it knows its cables by their ends: they stay as they are.
                    var bridge = BridgeOf(r);
                    if (bridge != null && new[] { bridge.ALeft, bridge.ARight, bridge.BLeft, bridge.BRight }.Any(e => e is { Tie: RopeTie.World, Cell: { } bank } && !sapi.World.Claims.TryAccess(by, bank, EnumBlockAccessFlags.Use))) return;
                    if (!m.EndB && bridge == null)
                    {
                        if (r.B.Tie == RopeTie.Hand) { Tell(by, "held"); return; }
                        if (r.Full - r.Length > .3) { Tell(by, "other-end"); return; }           // the coil lies at the other knot
                        LetBe(id); Turn(id);
                    }
                    int capTurns = TotalCapstanTurns(r, true);
                    double capMult = RopeEnd.CapstanMultiplier(capTurns, r.Spec.Chain);
                    double step = .085;
                    if (m.What == RopeAct.HaulIn)
                    {
                        // Fixed-post capstan friction opposes hauling in (no lifting advantage from wrapping a post).
                        double maxPull = Pull / capMult;
                        // Between two posts nothing gives way, and over a wall in between nobody can tell how much is left to take in: there the hands pull as hard as they can, and stop.
                        if (Fixed(r) && !HookOps.HasToken(r.Note, Lashing.Token))
                        {
                            if (r.Tension > maxPull * .97) { TooHeavy(by, r, now); return; }
                            if (r.Length <= .6) return;
                            double ahead = drawn.TryGetValue(id, out var d) && d.By != null ? Math.Min(d.To, r.Length) : r.Length; Take(r, Math.Max(.5, Math.Max(ahead - step, r.Length - .25)), 300, maxPull); break;
                        }
                        // It takes a moment until a tug has gone through the whole rope, and by then the next ones have been made. When it is more than hands can hold, it slips back through them: no further than what they have just taken in.
                        if (!hauls.TryGetValue(by.PlayerUID, out var haul) || haul.Rope != id || now - haul.At > 500) haul = (id, r.Length, now); hauls[by.PlayerUID] = (id, haul.From, now);
                        if (r.Tension > maxPull * 1.1 && r.Length < haul.From - .001) { Atlas.SetRopeLength(id, r.Length + Math.Min(haul.From - r.Length, (r.Tension - maxPull) * r.Spec.Stretch * r.Length / r.Spec.Breaks), r.Full); return; }
                        if (r.Tension > maxPull * .99) { TooHeavy(by, r, now); return; }
                        if (r.Length <= .6) return;
                        // Once a fixed-to-fixed line is tight, a hand's width would be tons: take in only what arms can stretch it.
                        // When hauling a movable body (e.g. a 3:1 pulley load), shortening lifts the load at steady tension while Tension stays under maxPull.
                        if (!HasMovableBody(r))
                            step = Math.Min(step, Slack(r) / 4 + (maxPull - r.Tension) * r.Spec.Stretch * r.Length / r.Spec.Breaks);
                        Atlas.SetRopeLength(id, Math.Max(.5, r.Length - step), r.Full);
                    }
                    else
                    {
                        double maxHold = Math.Max(Untie, Pull * capMult);
                        if (r.Tension > maxHold)
                        {
                            if (now - (lastTold.TryGetValue(by.PlayerUID, out var t1) ? t1 : 0) > 900) { lastTold[by.PlayerUID] = now; Tell(by, "capstan-too-heavy", (r.Tension / 9.81).ToString("0")); }
                            return;
                        }
                        LetBe(id); if (r.Length >= r.Full - .01) { Tell(by, "all-out"); return; }
                        Atlas.SetRopeLength(id, Math.Min(r.Full, r.Length + step), r.Full);
                    }
                    if ((now / 100) % 6 == 0) Sound("effect/ropestretch", at, 8);
                    break;
                case RopeAct.CoilUp: CoilUp(by, r, m.EndB); break;
            }
        }

        /// <summary>An end lies in the hand from now on, with all that is left of the coil. The coil is always at end B, except on a winch.</summary>
        void IntoHand(IServerPlayer by, ItemSlot slot, ItemCoil kind, IRope r, bool endB)
        {
            bool spliced = HookOps.HasSplice(r, endB), winch = OnWinch(r);
            if (!endB && !winch) Turn(r.Id);
            slot.Itemstack = kind.Roll(r.Full, kind.StrandsOf(r), spliced); slot.Itemstack.Attributes.SetString(ItemCoil.Tied, r.Id.ToString("N")); slot.MarkDirty();
            Atlas.TieRope(r.Id, !winch, RopeEnd.InHand(by.Entity.EntityId));
        }

        /// <summary>
        /// Opens one knot, and that end lies in the hand. The other knot stays. A grapnel at that end comes off, a fitted hook stays on.
        /// It is refused where coiling up is refused, with more pull in it than a hand bears, and when the rope is too short to reach the hand: it would slip away at once.
        /// The other end counts as well: a ship would drift off from somebody's pier, and an animal would follow whoever has its lead.
        /// </summary>
        void OpenKnot(IServerPlayer by, IRope r, bool endB)
        {
            if ((endB ? r.B : r.A).Tie is not (RopeTie.World or RopeTie.Body) || IsHarpoonRope(r) || OnWinch(r) || r.Spec.Straight || ItemOf(r) is not { Ladder: false } kind) return;
            if (by.InventoryManager.ActiveHotbarSlot is not { Empty: true } slot) { Tell(by, "hand-full"); return; }
            if (BridgeOf(r) != null) { Tell(by, "bridge-cable"); return; }
            if (r.A.Tie == RopeTie.Hand || r.B.Tie == RopeTie.Hand) { Tell(by, "held"); return; }
            var stays = endB ? r.A : r.B; if (!MayUse(by, stays)) return;
            if (!MayLead(by, r)) return;
            if (InUse(r)) { Tell(by, "in-use"); return; }
            // A lashing lies over the cargo only while both of its knots hold.
            bool lashed = HookOps.HasToken(r.Note, Lashing.Token); var hand = HandOf(by.Entity);
            // A turn round a post on the way holds for the hand, one at the knot does not.
            int turns = lashed ? 0 : r.Guides?.Sum(g => g.Turns) ?? 0; if (r.Tension > Math.Min(Untie, Pull * 1.6 * RopeEnd.CapstanMultiplier(turns, r.Spec.Chain))) { Tell(by, "under-load", (r.Tension / 9.81).ToString("0")); return; }
            double way = lashed && Where(stays) is { } other ? other.DistanceTo(hand) : PathLength(r, hand, !endB);
            if (way > r.Full) { Tell(by, "knot-short"); return; }
            var at = r.PointAt(endB ? r.Length : 0); bool grapnel = Fluke.Has(r, endB); LetBe(r.Id);
            if (lashed) { Atlas.ClearRopeGuides(r.Id); r.Note = HookOps.RemoveToken(r.Note, Lashing.Token); }
            // Too short by a hand's breadth it would jerk.
            if (way > r.Length - .3) Atlas.SetRopeLength(r.Id, Math.Min(way * 1.04 + .35, r.Full), r.Full);
            IntoHand(by, slot, kind, r, endB); if (grapnel) GiveGrapnel(r, by, at);
            Sound("effect/ropestretch", at);
        }

        // ------------------------------------------------------------ what other mods ask

        // BridgeWerks uses InUse and CoilUp, and Fluke.On for ropes with a grapnel. Names and meaning stay as they are.

        /// <summary>Whether somebody hangs on a rope or climbs it. With somebody given, those do not count.</summary>
        public bool InUse(IRope r, IServerPlayer but = null)
        {
            if (r == null || Atlas == null) return false;
            foreach (var p in sapi.World.AllOnlinePlayers) if (p?.Entity is { } e && p.PlayerUID != but?.PlayerUID && Atlas.IsOnRope(e.EntityId) && Near(r, Atlas.PosInWorld(e).XYZ.Add(0, Hold, 0), 1.5)) return true;
            return false;
        }

        /// <summary>
        /// Rolls a rope up from one of its ends, and hooks and grapnel come back with it. At a winch the end comes off its post, or a hook off the end, and the rope stays on the drum.
        /// Whoever may not do it is told why. Asked are claims at both ends, whose animal is tied to it, who hangs on it, who holds it and how hard it pulls. How far away they stand is not asked. True when something has been done.
        /// </summary>
        public bool CoilUp(IServerPlayer by, IRope r, bool endB)
        {
            if (by?.Entity == null || !by.Entity.Alive || r == null || Atlas?.GetRope(r.Id) == null || IsHarpoonRope(r) || ItemOf(r) is not { } item || !MayUse(by, endB ? r.B : r.A)) return false;
            var id = r.Id; var at = r.PointAt(endB ? r.Length : 0);
            // One cable less, and a bridge comes down under whoever stands on it.
            if (BridgeOf(r) != null) { Tell(by, "bridge-cable"); return false; }
            // Nobody coils up what somebody else holds in the hand.
            if (HeldByOther(r, by)) { Tell(by, "held"); return false; }
            if (!MayFree(by, r)) return false;
            // Off its post, or unhook the fitted hook on a loose winch end, while keeping the line on the drum.
            if (OnWinch(r))
            {
                if (endB) return false;
                if (r.A.Tie == RopeTie.Loose)
                {
                    if (!HookOps.HasHook(r, false)) return false;
                    if (HookOps.CountHookedToRope(Atlas, id, false) > 0) { Tell(by, "winch-tied"); return false; }
                    if (r.B.Tie == RopeTie.World && r.B.Cell != null && !sapi.World.Claims.TryAccess(by, r.B.Cell, EnumBlockAccessFlags.Use)) return false;
                    r.Note = HookOps.RemoveToken(r.Note, HookOps.HookAToken);
                    HookOps.GiveHooks(sapi.World, Atlas, by, 1, at);
                    Sound("effect/latch", at);
                    return true;
                }
                if (r.Tension > Untie && !HookOps.HasHook(r, false)) { Tell(by, "under-load", (r.Tension / 9.81).ToString("0")); return false; }
                Atlas.ClearRopeGuides(id);
                Atlas.TieRope(id, false, RopeEnd.Loose()); Sound(HookOps.HasHook(r, false) ? "effect/latch" : "effect/ropestretch", at); return true;
            }
            // Whoever picks up the loose end of a rope takes all of it, also what is tied to somebody's house.
            if (!MayUse(by, endB ? r.A : r.B)) return false;
            if (InUse(r, by)) { Tell(by, "in-use"); return false; }
            if (r.Tension > Untie) { Tell(by, "under-load", (r.Tension / 9.81).ToString("0")); return false; }
            int fittedHooks = (HookOps.HasHook(r, false) ? 1 : 0) + (HookOps.HasHook(r, true) ? 1 : 0);
            bool keepSpliced = HookOps.HasSplice(r, false) && HookOps.HasSplice(r, true);
            Atlas.RemoveRope(id);
            var stack = item.Roll(r.Full, item.StrandsOf(r), keepSpliced);
            if (!by.InventoryManager.TryGiveItemstack(stack, true)) sapi.World.SpawnItemEntity(stack, by.Entity.Pos.XYZ.Add(0, .5, 0));
            HookOps.GiveHooks(sapi.World, Atlas, by, fittedHooks, at); GiveGrapnel(r, by, at);
            Sound("effect/ropestretch", at);
            return true;
        }

        /// <summary>Whether claims let somebody use the place that an end is tied to.</summary>
        bool MayUse(IServerPlayer by, RopeEnd e) => e switch
        {
            { Tie: RopeTie.World, Cell: { } cell } => sapi.World.Claims.TryAccess(by, cell, EnumBlockAccessFlags.Use),
            { Tie: RopeTie.Entity } when sapi.World.GetEntityById(e.EntityId) is { } entity => LandLets(by, entity),
            _ => true
        };

        void TooHeavy(IServerPlayer by, IRope r, long now) { if (now - (lastTold.TryGetValue(by.PlayerUID, out var t) ? t : 0) <= 900) return; lastTold[by.PlayerUID] = now; Tell(by, "too-heavy", (r.Tension / 9.81).ToString("0")); }

        /// <summary>What parts this rope: a knife, or for chain a chisel and a hammer in the other hand. Works on RopeWerks ropes and Fang &amp; Forge harpoon lines.</summary>
        public static bool Cuts(IPlayer p, IRope r)
        {
            if (p?.Entity?.World == null || r?.Spec == null || string.IsNullOrEmpty(r.Spec.Kind)) return false;
            if (!IsHarpoonRope(r) && p.Entity.World.GetItem(new AssetLocation(r.Spec.Kind)) is not ItemCoil) return false;
            EnumTool? In(ItemSlot s) => s?.Itemstack?.Collectible.GetTool(s);
            return r.Spec.Chain ? In(p.InventoryManager.ActiveHotbarSlot) == EnumTool.Chisel && In(p.InventoryManager.OffhandHotbarSlot) == EnumTool.Hammer : In(p.InventoryManager.ActiveHotbarSlot) == EnumTool.Knife;
        }

        void Cut(IServerPlayer by, IRope r, double along)
        {
            if (!double.IsFinite(along) || (ItemOf(r) == null && !IsHarpoonRope(r)) || !Cuts(by, r)) return;
            // Whose post it is tied to decides who may cut it.
            foreach (var e in new[] { r.A, r.B })
            {
                if (e.Tie == RopeTie.World && e.Cell != null && !sapi.World.Claims.TryAccess(by, e.Cell, EnumBlockAccessFlags.Use)) return;
                if (e.Tie == RopeTie.Entity && sapi.World.GetEntityById(e.EntityId) is { } cutEnt && !LandLets(by, cutEnt)) return;
            }
            if (!MayFree(by, r)) return;
            var at = r.PointAt(along); var id = r.Id;
            if (Atlas.PartRope(id, along) is not { } two) { Tell(by, "cut-end"); return; }
            // Whoever has the end in the hand has it still. It is another rope now.
            foreach (var p in sapi.World.AllOnlinePlayers.OfType<IServerPlayer>())
                foreach (var name in new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName })
                    if (p.InventoryManager.GetOwnInventory(name) is { } inv)
                        foreach (var s in inv) if (ItemCoil.RopeOf(s?.Itemstack) == id)
                        {
                            s.Itemstack.Attributes.SetString(ItemCoil.Tied, two[1].Id.ToString("N"));
                            s.Itemstack.Attributes.SetDouble(ItemCoil.Blocks, Math.Round(two[1].Full, 1));
                            if (!HookOps.HasSplice(two[1], true)) s.Itemstack.Attributes.RemoveAttribute(ItemCoil.Spliced);
                            s.MarkDirty();
                        }
            var tool = by.InventoryManager.ActiveHotbarSlot; tool.Itemstack.Collectible.DamageItem(sapi.World, by.Entity, tool); tool.MarkDirty();
            Sound(r.Spec.Chain ? "effect/anvilhit1" : "effect/roperip", at);
        }

        /// <summary>True when either end or any intermediate guide rides on an unanchored moving physics body.</summary>
        bool HasMovableBody(IRope r)
        {
            // From one place on a ship to another it can haul the ship nowhere.
            if (r.A.Tie == RopeTie.Body && r.B.Tie == RopeTie.Body && r.A.BodyId == r.B.BodyId && r.Guides.All(g => g.At.Tie == RopeTie.Body && g.At.BodyId == r.A.BodyId)) return false;
            bool Moves(RopeEnd e) => e != null && e.Tie == RopeTie.Body && Atlas.GetBody(e.BodyId) is { IsAnchored: false };
            if (Moves(r.A) || Moves(r.B)) return true;
            var guides = r.Guides;
            if (guides != null)
                for (int i = 0; i < guides.Count; i++) if (Moves(guides[i].At)) return true;
            return false;
        }

        /// <summary>How much of it is still to spare. It pulls a little even then, by its own weight, and the less it sags the harder it does.</summary>
        double Slack(IRope r)
        {
            double far = 0, dy = 0;
            var guides = r.Guides;
            if (guides is { Count: > 0 })
            {
                Vec3d prev = Where(r.A) ?? r.PointAt(0);
                for (int i = 0; i < guides.Count; i++)
                {
                    Vec3d gp = Where(guides[i].At) ?? prev;
                    far += prev.DistanceTo(gp);
                    dy += Math.Abs(prev.Y - gp.Y);
                    prev = gp;
                }
                Vec3d endB = Where(r.B) ?? r.PointAt(r.Length);
                far += prev.DistanceTo(endB);
                dy += Math.Abs(prev.Y - endB.Y);
            }
            else
            {
                Vec3d a = r.PointAt(0), b = r.PointAt(r.Length);
                far = a.DistanceTo(b);
                dy = Math.Abs(a.Y - b.Y);
            }
            double weighs = r.Spec.KgPerBlock * 9.81, flat = Math.Max(3, r.Tension - weighs * dy);
            return Math.Min(Math.Max(0, r.Length - far), weighs * weighs * far * far * far / (24 * flat * flat));
        }

        /// <summary>How high above their feet somebody on a rope holds on to it.</summary>
        const double Hold = 1.1;
        static bool Near(IRope r, Vec3d p, double by) { for (double s = 0; s <= r.Length; s += .5) if (r.PointAt(s).DistanceTo(p) < by) return true; return false; }
    }
}
