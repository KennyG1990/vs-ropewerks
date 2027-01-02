using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AtlasCore.Api;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RopeWerks
{
    /// <summary>Four flukes on a shank. In one hand, with a coil in the other, it goes onto the end of the rope that is thrown.</summary>
    public sealed class ItemGrapnel : Item
    {
        /// <summary>Whether somebody has one in the other hand.</summary>
        public static bool In(IPlayer p) => p?.InventoryManager?.OffhandHotbarSlot?.Itemstack?.Collectible is ItemGrapnel;
        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot slot) => RopeSystem.Rests(api) ? base.GetHeldInteractionHelp(slot) : new[] { new WorldInteraction { ActionLangCode = "ropewerks:grapnel-help-hold", MouseButton = EnumMouseButton.None } };
    }

    /// <summary>Where a grapnel sits on a rope, and what its flukes find to hold on to.</summary>
    public static class Fluke
    {
        public const string A = "grapnelA", B = "grapnelB";
        /// <summary>Thrown in creative mode, where none is used up. Then none comes back either, whoever hauls it in.</summary>
        public const string Free = "grapnelfree";
        /// <summary>How far below an edge the flukes still reach it, and how far the shank is from tip to eye.</summary>
        public const double Long = .55, Shank = .45, Side = .28;
        /// <summary>So far from what it holds on to it is drawn.</summary>
        const double Off = .04;
        /// <summary>How much of the pull has to press it into the edge.</summary>
        public const double Press = .15;
        public static bool Has(IRope r, bool endB) => r != null && HookOps.HasToken(r.Note, endB ? B : A);
        /// <summary>Whether a grapnel holds one of its ends, or flies there. BridgeWerks asks this: name and meaning stay as they are.</summary>
        public static bool On(IRope r) => Has(r, false) || Has(r, true);

        /// <summary>What an edge bears before a fluke breaks out of it, in newtons.</summary>
        public static double Bears(Block b) => b.BlockMaterial switch
        {
            EnumBlockMaterial.Stone or EnumBlockMaterial.Metal or EnumBlockMaterial.Ceramic or EnumBlockMaterial.Brick or EnumBlockMaterial.Ore or EnumBlockMaterial.Mantle => 10000,
            EnumBlockMaterial.Wood => 8000, EnumBlockMaterial.Ice => 3000, EnumBlockMaterial.Glass or EnumBlockMaterial.Water or EnumBlockMaterial.Lava or EnumBlockMaterial.Air or EnumBlockMaterial.Fire => 0, _ => 2000
        };

        /// <summary>
        /// Whether a fluke at a place holds when the rope pulls that way. It does when something is in the way of it: right behind an edge that it reaches over, or below a branch or a beam that the rope runs over.
        /// On the flat and at a bare face it finds nothing. The same for the world and for a ship, each in its own measure.
        /// </summary>
        public static bool Bites(System.Func<BlockPos, (Block Block, Cuboidf[] Boxes)> look, Vec3d end, Vec3d pull, out Vec3d at, out BlockPos cell, BlockPos skip = null)
        {
            at = null; cell = null; double flat = Math.Sqrt(pull.X * pull.X + pull.Z * pull.Z); if (Full(look, end, .06)) return false;          // it has sunk into something and has to come out first
            for (int way = 0; way < 2; way++)
            {
                if (way == 1 && flat < .15) break;
                foreach (double s in new[] { .12, .25, .4 })
                {
                    var p = way == 0 ? end.AddCopy(pull.X * s, pull.Y * s, pull.Z * s) : end.AddCopy(pull.X / flat * s, 0, pull.Z / flat * s); var c = new BlockPos((int)Math.Floor(p.X), (int)Math.Floor(p.Y), (int)Math.Floor(p.Z), 0); if (skip != null && c.Equals(skip)) continue; var (block, boxes) = look(c); if (boxes == null || Bears(block) <= 0) continue;
                    foreach (var q in boxes)
                    {
                        const double near = .05; double x1 = c.X + q.X1, x2 = c.X + q.X2, y1 = c.Y + q.Y1, y2 = c.Y + q.Y2, z1 = c.Z + q.Z1, z2 = c.Z + q.Z2; if (p.X < x1 - near || p.X > x2 + near || p.Y < y1 - near || p.Y > y2 + near || p.Z < z1 - near || p.Z > z2 + near) continue;
                        // Below it, and pulled up: the rope runs over it.
                        if (end.Y < y1 + near) { if (pull.Y < .3) continue; at = new Vec3d(end.X, y1 - Off, end.Z); cell = c; return true; }
                        double under = y2 - end.Y; if (under < .12 || under > Long) continue;
                        // Over the edge there has to be room for the rope.
                        double ex = Math.Clamp(end.X, x1 - Off, x2 + Off), ez = Math.Clamp(end.Z, z1 - Off, z2 + Off);
                        // Where one block of a wall ends and the next goes on there is no corner to hold on to.
                        if ((ex < x1 || ex > x2) && (ez < z1 || ez > z2)) { double ix = Math.Clamp(ex, x1 + .02, x2 - .02), iz = Math.Clamp(ez, z1 + .02, z2 - .02); if (Full(look, new Vec3d(ix, y2 - .1, ez))) ez = iz; else if (Full(look, new Vec3d(ex, y2 - .1, iz))) ex = ix; }
                        var over = new Vec3d(ex + (pull.X / Math.Max(1e-6, flat)) * .12, y2 + .12, ez + (pull.Z / Math.Max(1e-6, flat)) * .12); if (Full(look, over)) continue;
                        // And it has to be in front, not beside: what would not hold it afterwards does not catch it either.
                        var to = new Vec3d(ex, y2 + Off, ez); if (!Presses(to, c, boxes, pull)) continue; at = to; cell = c; return true;
                    }
                }
            }
            // Pulled up beside a branch or a beam that the rope runs over: the flukes reach to every side and come up below it.
            if (pull.Y > .5) foreach (var (dx, dz) in new[] { (-Side, 0d), (Side, 0d), (0d, -Side), (0d, Side) }) foreach (double s in new[] { .12, .25, .4 })
            {
                var p = new Vec3d(end.X + dx, end.Y + s, end.Z + dz); var c = new BlockPos((int)Math.Floor(p.X), (int)Math.Floor(p.Y), (int)Math.Floor(p.Z), 0); if (skip != null && c.Equals(skip)) continue; var (block, boxes) = look(c); if (boxes == null || Bears(block) <= 0) continue;
                foreach (var q in boxes) if (p.X > c.X + q.X1 && p.X < c.X + q.X2 && p.Z > c.Z + q.Z1 && p.Z < c.Z + q.Z2 && p.Y > c.Y + q.Y1 && p.Y < c.Y + q.Y2 && end.Y < c.Y + q.Y1 + .05) { at = new Vec3d(end.X, c.Y + q.Y1 - Off, end.Z); cell = c; return true; }
            }
            return false;
        }

        static bool Full(System.Func<BlockPos, (Block, Cuboidf[] Boxes)> look, Vec3d p, double deep = 0)
        {
            var c = new BlockPos((int)Math.Floor(p.X), (int)Math.Floor(p.Y), (int)Math.Floor(p.Z), 0); double x = p.X - c.X, y = p.Y - c.Y, z = p.Z - c.Z; return look(c).Boxes?.Any(q => x > q.X1 + deep && x < q.X2 - deep && y > q.Y1 + deep && y < q.Y2 - deep && z > q.Z1 + deep && z < q.Z2 - deep) == true;
        }

        /// <summary>Whether a pull presses a fluke that sits there into what it sits on. Along the edge, away from it or straight up it does not.</summary>
        public static bool Presses(Vec3d at, BlockPos cell, Cuboidf[] boxes, Vec3d pull)
        {
            if (boxes != null) foreach (var q in boxes) if (q != null && Into(at, cell, q) is { } into && pull.X * into.X + pull.Y * into.Y + pull.Z * into.Z > Press) return true; return false;
        }

        /// <summary>Which way a pull presses it into this one box: up from below, across the edge from behind, whatever the box measures and wherever in its cell it stands. Nothing when it sits on another.</summary>
        static Vec3d Into(Vec3d at, BlockPos cell, Cuboidf q)
        {
            double x1 = at.X - cell.X - q.X1, x2 = cell.X + q.X2 - at.X, z1 = at.Z - cell.Z - q.Z1, z2 = cell.Z + q.Z2 - at.Z, least = Math.Min(Math.Min(x1, x2), Math.Min(z1, z2)), y = at.Y - cell.Y;
            if (Math.Abs(y - q.Y1 + Off) < .02 && least > -Long) return new Vec3d(0, 1, 0); if (Math.Abs(y - q.Y2 - Off) >= .02 || least < -Off - .02) return null;
            // At a corner it is behind both sides.
            double x = (x1 <= 0 ? 1 : 0) - (x2 <= 0 ? 1 : 0), z = (z1 <= 0 ? 1 : 0) - (z2 <= 0 ? 1 : 0); if (x == 0 && z == 0) (x, z) = least == x1 ? (1, 0) : least == x2 ? (-1, 0) : least == z1 ? (0, 1) : (0, -1); double l = Math.Sqrt(x * x + z * z); return new Vec3d(x / l, 0, z / l);
        }

        /// <summary>What stands there, as high as one sees it. For feet the game makes a fence higher than it looks.</summary>
        public static Cuboidf[] Seen(IBlockAccessor ba, Block b, BlockPos at)
        {
            var boxes = b.Id == 0 ? null : b.GetCollisionBoxes(ba, at); if (boxes == null || !boxes.Any(q => q?.Y2 > 1) || b.GetSelectionBoxes(ba, at) is not { Length: > 0 } seen) return boxes;
            float top = seen.Max(q => q?.Y2 ?? 0); return boxes.Where(q => q != null && q.Y1 < top).Select(q => q.Y2 > top ? new Cuboidf(q.X1, q.Y1, q.Z1, q.X2, top, q.Z2) : q).ToArray();
        }
    }

    public sealed partial class RopeSystem
    {
        /// <summary>As much rope flies along with a grapnel. The rest of the coil stays in the hand.</summary>
        const double Far = 24;
        /// <summary>What is known of a grapnel out there: who threw it, how long it finds no hold, any single edge it just slipped off, and when somebody last hauled at it.</summary>
        sealed class Thrown { public string By; public double Deaf, Skip; public Guid SkipBody; public BlockPos SkipCell; public long Hauled = -9999; public Vec3d Was; }
        readonly Dictionary<Guid, Thrown> thrown = new();
        Thrown Of(Guid id) { if (!thrown.TryGetValue(id, out var t)) thrown[id] = t = new Thrown(); return t; }
        IServerPlayer Thrower(IRope r) { long hand = r.A.Tie == RopeTie.Hand ? r.A.EntityId : r.B.Tie == RopeTie.Hand ? r.B.EntityId : 0; if (hand != 0 && (sapi.World.GetEntityById(hand) as EntityPlayer)?.Player is IServerPlayer p) return p; return thrown.TryGetValue(r.Id, out var t) && t.By != null ? sapi.World.PlayerByUid(t.By) as IServerPlayer : null; }

        /// <summary>End A becomes end B. A grapnel stays on the end it is on.</summary>
        void Turn(Guid id)
        {
            if (Atlas.GetRope(id) is not { } r) return; bool a = Fluke.Has(r, false), b = Fluke.Has(r, true); Atlas.TurnRope(id);
            if (a != b && Atlas.GetRope(id) is { } now) now.Note = HookOps.AddToken(HookOps.RemoveToken(HookOps.RemoveToken(now.Note, Fluke.A), Fluke.B), a ? Fluke.B : Fluke.A);
        }

        /// <summary>The grapnel of a rope that is rolled up or gone comes into the hand, or falls where it was.</summary>
        internal void GiveGrapnel(IRope r, IServerPlayer to, Vec3d at)
        {
            if (!Fluke.On(r) || sapi.World.GetItem(new AssetLocation("ropewerks:grapnel")) is not { } kind) return; var s = new ItemStack(kind); bool free = HookOps.HasToken(r.Note, Fluke.Free); r.Note = HookOps.RemoveToken(HookOps.RemoveToken(HookOps.RemoveToken(r.Note, Fluke.A), Fluke.B), Fluke.Free); thrown.Remove(r.Id); if (free) return;
            if (to?.InventoryManager.OffhandHotbarSlot is { Empty: true } hand) { hand.Itemstack = s; hand.MarkDirty(); return; }
            to?.InventoryManager.TryGiveItemstack(s, true); if (s.StackSize > 0) sapi.World.SpawnItemEntity(s, at);
        }

        /// <summary>Whoever ties the end with the grapnel by hand makes a knot of it, and has the grapnel over. A knot holds whichever way it is pulled.</summary>
        void Knot(IRope r, IServerPlayer by, Vec3d at) { if (Fluke.Has(r, true)) GiveGrapnel(r, by, at); }

        /// <summary>The grapnel is out there now and no longer in the other hand. In creative mode it is in both places, and the rope remembers that.</summary>
        static void UseUp(IRope r, IServerPlayer by)
        {
            if (by.WorldData.CurrentGameMode == EnumGameMode.Creative) { r.Note = HookOps.AddToken(r.Note, Fluke.Free); return; }
            by.InventoryManager.OffhandHotbarSlot.TakeOut(1); by.InventoryManager.OffhandHotbarSlot.MarkDirty();
        }

        /// <summary>Throws the grapnel from the other hand with the coil behind it. The other end of the rope stays in the hand.</summary>
        internal void ThrowGrapnel(IServerPlayer by, ItemSlot slot, double how)
        {
            if (by?.Entity == null || !by.Entity.Alive || Atlas == null || slot?.Itemstack?.Collectible is not ItemCoil { Ladder: false } coil || ItemCoil.RopeOf(slot.Itemstack) != null || !ItemGrapnel.In(by)) return;
            double full = ItemCoil.LengthOf(slot.Itemstack), length = Math.Min(full, Far), v = 15 * how; bool spliced = ItemCoil.IsSpliced(slot.Itemstack); var stand = Atlas.PosInWorld(by.Entity); var look = stand.GetViewVector(); var hand = HandOf(by.Entity);
            if (Atlas.AddRope(coil.SpecOf(slot.Itemstack), RopeEnd.InHand(by.Entity.EntityId), RopeEnd.Loose(), .8, full, new[] { hand, hand.AddCopy(look.X * .8, look.Y * .8, look.Z * .8) }) is not { } r) return;
            if (spliced) r.Note = HookOps.AddToken(HookOps.AddToken(r.Note, HookOps.SpliceAToken), HookOps.SpliceBToken); r.Note = HookOps.AddToken(r.Note, Fluke.B);
            Atlas.SetRopeLength(r.Id, length, full); var with = Atlas.Aboard(by.Entity) is { } ship ? ship.VelocityAt(stand.XYZ) : new Vec3d(); Atlas.ThrowRope(r.Id, new Vec3d(look.X * v + with.X, look.Y * v + 3 + with.Y, look.Z * v + with.Z)); Turn(r.Id); var t = Of(r.Id); t.By = by.PlayerUID; t.Deaf = .3; t.Skip = 0; t.SkipCell = null;
            slot.Itemstack.Attributes.RemoveAttribute(CableLaying.Way); slot.Itemstack.Attributes.SetString(ItemCoil.Tied, r.Id.ToString("N")); slot.MarkDirty(); UseUp(r, by); Sound("effect/swoosh", stand.XYZ);
        }

        /// <summary>Hand over hand, as long as the button is held. Loose rope comes in quickly. When the grapnel itself is there, coil and grapnel are in the hands again.</summary>
        internal void HaulGrapnel(IServerPlayer by, ItemSlot slot)
        {
            if (ItemCoil.RopeOf(slot?.Itemstack) is not { } id || Atlas?.GetRope(id) is not { } r || !InHandOf(r, by) || !Fluke.Has(r, false)) return; long now = sapi.World.ElapsedMilliseconds; if (now - (lastPull.TryGetValue(by.PlayerUID, out var was) ? was : 0) < 90) return; lastPull[by.PlayerUID] = now; Of(id).Hauled = now;
            if (r.A.Tie == RopeTie.Loose && (r.Length < 1.2 || r.PointAt(0).DistanceTo(HandOf(by.Entity)) < 1.3))
            {
                if (ItemOf(r) is not { } kind) return; var coil = kind.Roll(r.Full, kind.StrandsOf(r), HookOps.HasSplice(r, false) && HookOps.HasSplice(r, true)); int hooks = (HookOps.HasHook(r, false) ? 1 : 0) + (HookOps.HasHook(r, true) ? 1 : 0); Atlas.RemoveRope(id); slot.Itemstack = coil; slot.MarkDirty(); GiveGrapnel(r, by, by.Entity.Pos.XYZ); HookOps.GiveHooks(sapi.World, Atlas, by, hooks, by.Entity.Pos.XYZ); Sound("effect/latch", by.Entity.Pos.XYZ); return;
            }
            if (r.A.Tie != RopeTie.Loose)
            {
                if (!hauls.TryGetValue(by.PlayerUID, out var haul) || haul.Rope != id || now - haul.At > 500) haul = (id, r.Length, now);
                hauls[by.PlayerUID] = (id, haul.From, now);
                if (r.Tension > Pull * 1.1 && r.Length < haul.From - .001) { Atlas.SetRopeLength(id, r.Length + Math.Min(haul.From - r.Length, (r.Tension - Pull) * r.Spec.Stretch * r.Length / r.Spec.Breaks), r.Full); return; }
            }
            if (r.Tension > Pull * .99) { TooHeavy(by, r, now); return; }
            double step = r.Tension < 150 ? .25 : .085;
            if (r.A.Tie is RopeTie.World or RopeTie.Body)
                step = Math.Min(step, Slack(r) / 4 + (Pull - r.Tension) * r.Spec.Stretch * r.Length / r.Spec.Breaks);
            LetBe(id); Atlas.SetRopeLength(id, Math.Max(.8, r.Length - step), r.Full); if (now / 100 % 5 == 0) Sound("effect/ropestretch", by.Entity.Pos.XYZ, 8);
        }

        /// <summary>A wave down a slack rope lifts the flukes out. Against a pull it does nothing.</summary>
        internal void ShakeGrapnel(IServerPlayer by, ItemSlot slot)
        {
            if (ItemCoil.RopeOf(slot?.Itemstack) is not { } id || Atlas?.GetRope(id) is not { } r || !InHandOf(r, by) || !Fluke.Has(r, false) || r.A.Tie == RopeTie.Loose) return;
            if (InUse(r)) { Tell(by, "in-use"); return; } if (r.Tension > Pull) { Tell(by, "under-load", (r.Tension / 9.81).ToString("0")); return; }
            Free(r, false, 2.5); Sound("effect/swoosh", by.Entity.Pos.XYZ, 8);
        }

        void Free(IRope r, bool endB, double deaf) { var t = Of(r.Id); t.Deaf = deaf; t.Skip = 0; t.SkipCell = null; Atlas.TieRope(r.Id, endB, RopeEnd.Loose()); }
        void Slip(IRope r, bool endB, RopeEnd from, double skip) { var t = Of(r.Id); t.Skip = skip; t.SkipBody = from.Tie == RopeTie.Body ? from.BodyId : Guid.Empty; t.SkipCell = from.Cell?.Copy(); Atlas.TieRope(r.Id, endB, RopeEnd.Loose()); }

        /// <summary>Asked twenty times a second for every rope with a grapnel on it. As long as it lies still and nothing pulls there is nothing to find out.</summary>
        void Flukes(IRope r, double dt)
        {
            bool endB = Fluke.Has(r, true); var e = endB ? r.B : r.A; var t = Of(r.Id);
            if (t.Skip > 0) { t.Skip -= dt; if (t.Skip <= 0) { t.Skip = 0; t.SkipCell = null; } }
            if (t.Deaf > 0) { t.Deaf -= dt; return; }
            if (e.Tie is not (RopeTie.Loose or RopeTie.World or RopeTie.Body)) return;
            // Where nobody is the ground is not there to be asked, and would look like air.
            if (e.Tie == RopeTie.World && e.Cell != null && sapi.World.BlockAccessor.GetChunkAtBlockPos(e.Cell) == null) return;
            var end = r.PointAt(endB ? r.Length : 0); var was = t.Was ?? end; t.Was = end; double went = end.DistanceTo(was); if (r.Tension < 20 && (e.Tie != RopeTie.Loose || went < .004)) return; var on = r.PointAt(endB ? Math.Max(0, r.Length - .6) : Math.Min(r.Length, .6)); var pull = on - end; double l = pull.Length(); if (l < .05) return; pull = pull * (1 / l);
            // A light rope that slides along hardly pulls. It is enough that the grapnel comes along behind it.
            if (r.Tension < 20 && (end.X - was.X) * pull.X + (end.Y - was.Y) * pull.Y + (end.Z - was.Z) * pull.Z < went * .3) return;
            (Block, Cuboidf[]) World(BlockPos c) { var b = sapi.World.BlockAccessor.GetBlock(c); return (b, Fluke.Seen(sapi.World.BlockAccessor, b, c)); } (Block, Cuboidf[]) Ship(Guid id, BlockPos c) => Atlas.LivePos(id, c.X, c.Y, c.Z) is { } live ? World(live) : (null, null);
            if (e.Tie == RopeTie.Loose)
            {
                var skipWorld = t.Skip > 0 && t.SkipBody == Guid.Empty ? t.SkipCell : null;
                if (Fluke.Bites(World, end, pull, out var at, out var cell, skipWorld))
                {
                    var who = Thrower(r); if (who != null ? !sapi.World.Claims.TryAccess(who, cell, EnumBlockAccessFlags.Use) : sapi.World.Claims.Get(cell) is { Length: > 0 }) { t.Deaf = 1.5; return; }
                    Hold(RopeEnd.ToWorld(at, cell)); return;
                }
                foreach (var body in Atlas.GetAllBodies()) if (body.Position.DistanceTo(end) < body.BoundingRadius + 2 && Fluke.Bites(c => Ship(body.Id, c), body.WorldToLocal(end), body.DirectionToLocal(pull), out at, out cell, t.Skip > 0 && t.SkipBody == body.Id ? t.SkipCell : null))
                {
                    // With an animal at the other end that is a team, and a team asks the same whether it is tied or thrown.
                    var to = RopeEnd.ToBody(body.Id, at, cell); if (!MayTeam(Thrower(r), r, to)) { t.Deaf = 1.5; return; }
                    Hold(to); return;
                }
                return;
            }
            if (e.Cell == null) return; var here = e.Tie == RopeTie.Body ? Ship(e.BodyId, e.Cell) : World(e.Cell); if (here.Item1 == null) return; var way = e.Tie == RopeTie.Body && Atlas.GetBody(e.BodyId) is { } ship ? ship.DirectionToLocal(pull) : pull;
            // Pressed into the edge it holds. Pulled up or away from it, or too hard for what it is made of, it comes out.
            bool presses = Fluke.Presses(e.At, e.Cell, here.Item2, way), bears = r.Tension < Fluke.Bears(here.Item1);
            if (presses && bears) return;
            // Slipping off an edge because the pull no longer presses into it only suppresses re-biting that edge, while overload breakout keeps a global deaf window.
            if (!presses && bears) Slip(r, endB, e, .7); else Free(r, endB, .7);
            Sound("effect/ropestretch", end, 24); if (Thrower(r) is { } by) Tell(by, "grapnel-slips");
            void Hold(RopeEnd to) { t.Skip = 0; t.SkipCell = null; Atlas.TieRope(r.Id, endB, to); Sound("effect/latch", end, 32); if (Thrower(r) is { } by && by.ConnectionState == EnumClientState.Playing) sapi.SendIngameDiscovery(by, "ropewerks-grapnel-holds", Lang.GetL(by.LanguageCode, "ropewerks:grapnel-holds")); }
        }
    }

    /// <summary>Draws the grapnels on ropes: the shank along the rope, the flukes around its foot.</summary>
    public sealed class GrapnelView : ModSystem, IRenderer
    {
        ICoreClientAPI capi; IAtlasPhysicsApi atlas; MultiTextureMeshRef mesh; readonly Matrixf model = new(); IRope[] near = Array.Empty<IRope>();
        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;
        public override double ExecuteOrder() => .61;
        public double RenderOrder => .5;
        public int RenderRange => 96;

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api; if (RopeSystem.Rests(api)) return; atlas = api.ObjectCache.TryGetValue("atlasphysics.api", out var raw) ? raw as IAtlasPhysicsApi : null; if (atlas == null) return;
            api.Event.RegisterGameTickListener(_ => near = atlas.Ropes.Where(Fluke.On).ToArray(), 200); api.Event.RegisterRenderer(this, EnumRenderStage.Opaque, "ropewerks-grapnel");
        }

        public void OnRenderFrame(float dt, EnumRenderStage stage)
        {
            if (near.Length == 0) return; if (mesh == null) { if (capi.World.GetItem(new AssetLocation("ropewerks:grapnel")) is not { } item) return; capi.Tesselator.TesselateItem(item, out var m); mesh = capi.Render.UploadMultiTextureMesh(m); }
            var render = capi.Render; var cam = capi.World.Player.Entity.CameraPos; render.GlDisableCullFace(); render.GlToggleBlend(true);
            foreach (var r in near)
            {
                bool endB = Fluke.Has(r, true); var at = r.PointAt(endB ? r.Length : 0); if (at.DistanceTo(cam) > 96) continue; var up = r.PointAt(endB ? Math.Max(0, r.Length - .5) : Math.Min(r.Length, .5)) - at; double l = up.Length(); up = l < 1e-4 ? new Vec3d(0, 1, 0) : up * (1 / l); if ((endB ? r.B : r.A).Tie != RopeTie.Loose) at = at.AddCopy(-up.X * .17, -up.Y * .17, -up.Z * .17);
                var side = Math.Abs(up.Y) > .95 ? new Vec3d(1, 0, 0) : new Vec3d(-up.Z, 0, up.X); side = side * (1 / side.Length()); var front = side.Cross(up); front = front * (1 / Math.Max(1e-6, front.Length())); side = up.Cross(front);
                model.Identity().Translate(at.X - cam.X, at.Y - cam.Y, at.Z - cam.Z); model.Values = Mat4f.Mul(new float[16], model.Values, new[] { (float)side.X, (float)side.Y, (float)side.Z, 0, (float)up.X, (float)up.Y, (float)up.Z, 0, (float)front.X, (float)front.Y, (float)front.Z, 0, 0, 0, 0, 1 }); model.Translate(-.5f, 0, -.5f);
                var prog = render.PreparedStandardShader((int)Math.Floor(at.X), (int)Math.Floor(at.Y + .3), (int)Math.Floor(at.Z)); prog.ModelMatrix = model.Values; prog.ViewMatrix = render.CameraMatrixOriginf; prog.ProjectionMatrix = render.CurrentProjectionMatrix; render.RenderMultiTextureMesh(mesh, "tex"); prog.Stop();
            }
            render.GlEnableCullFace();
        }

        public override void Dispose() { capi?.Event.UnregisterRenderer(this, EnumRenderStage.Opaque); mesh?.Dispose(); mesh = null; base.Dispose(); }
    }
}
