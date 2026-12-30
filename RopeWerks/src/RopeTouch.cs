using System;
using System.Linq;
using AtlasCore.Api;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace RopeWerks
{
    /// <summary>Client side: which rope the player looks at, what a click on it does, and a line of text that says so.</summary>
    public sealed class RopeTouch : ModSystem
    {
        ICoreClientAPI capi;
        IAtlasPhysicsApi atlas;
        IClientNetworkChannel net;
        RopeHint hint;
        float pullIn, held; bool pressed, opens;
        Guid cutting; double cutAt; float cutFor;
        /// <summary>How long a knife needs for one strand, and a chisel for a chain.</summary>
        const float Knife = .7f, Chisel = 2.2f;
        /// <summary>A click shorter than this on a knot takes hold of the rope. Held longer, it hauls it in.</summary>
        const float Tap = .3f;

        /// <summary>What is in the crosshair right now.</summary>
        public IRope Aimed { get; private set; }
        public double Along { get; private set; }
        /// <summary>0: somewhere along it. 1 and 2: at end A or B.</summary>
        public int End { get; private set; }
        ICloth aimedCloth; int aimedClothCorner;
        IRope aimedHookRope; bool aimedHookEndB;
        bool aimedPulley, aimedWrapPost;
        public string Hint => hint?.Shown ?? "";
        /// <summary>For other mods: says whether the player has their hands on something else, a helm or the bar of a sled. As long as anybody says so, no rope takes their clicks.</summary>
        public event Func<bool> HandsFull;
        bool Busy { get { if (HandsFull != null) foreach (Func<bool> full in HandsFull.GetInvocationList()) if (full()) return true; return false; } }

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;
        public override double ExecuteOrder() => .6;

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api; RiggingArt.Register(api);
            if (RopeSystem.Rests(api)) return;
            atlas = api.ObjectCache.TryGetValue("atlasphysics.api", out var raw) ? raw as IAtlasPhysicsApi : null;
            if (atlas == null) return;
            net = api.Network.GetChannel("ropewerks");
            api.Event.MouseDown += Down;
            api.Event.MouseUp += e => { if (e.Button == EnumMouseButton.Right && Busy) { (pressed, cutting) = (false, default); return; } if (e.Button == EnumMouseButton.Right && cutting != default) { var was = cutting; cutting = default; if (cutFor < Tap && Aimed?.Id == was) { Act(false); if (pressed) { pressed = false; Hang(); } } return; } if (e.Button != EnumMouseButton.Right || !pressed) return; pressed = false; if (held < Tap && Aimed?.Id == pulled && End != 0) { if (opens) { End = tapped; Send(RopeAct.OpenKnot); } else Hang(); } };
            api.Event.RegisterGameTickListener(Tick, 20);
            api.Event.LevelFinalize += () => hint = new RopeHint(capi);
        }

        Guid? HeldRopeId => ItemCoil.RopeOf(capi.World.Player.InventoryManager.ActiveHotbarSlot?.Itemstack) is { } id && atlas?.GetRope(id) != null ? id : null;
        bool HoldsTiedCoil => ItemCoil.RopeOf(capi.World.Player.InventoryManager.ActiveHotbarSlot?.Itemstack) is { } id && atlas?.GetRope(id) is { } hr && !RopeSystem.OnWinch(hr) && hr.A.Tie != RopeTie.Cloth;
        bool AltDown => capi.Input.KeyboardKeyStateRaw[(int)GlKeys.AltLeft] || capi.Input.KeyboardKeyStateRaw[(int)GlKeys.AltRight];
        bool HoldsHook => HookOps.IsHookItem(capi.World.Player.InventoryManager.ActiveHotbarSlot?.Itemstack);
        ItemTrolley HeldTrolley => capi.World.Player.InventoryManager.ActiveHotbarSlot?.Itemstack?.Collectible as ItemTrolley;

        static bool IsForeignLadder(ICoreClientAPI capi, IRope r) => r?.Spec != null && r.Spec.Grip == RopeGrip.Ladder && capi.World.GetItem(new AssetLocation(r.Spec.Kind)) is not ItemCoil;

        bool AimingBoardingLadderCleat(EntityPlayer me)
        {
            if (me?.BlockSelection?.Position is not { } pos) return false;
            if (atlas != null && atlas.TryFindAboard(pos, out var ship, out var cell))
                return ship.GetBlockCode(cell.X, cell.Y, cell.Z)?.StartsWith("horizonshulls:boardingladder-") == true;
            return capi.World.BlockAccessor.GetBlock(pos)?.Code?.Path?.StartsWith("boardingladder-") == true;
        }

        bool AimingLooseWeightCastOff(EntityPlayer me) => me?.Controls is { ShiftKey: true } or { Sneak: true } && CastsOff(me);

        (BlockPos At, long Till, bool Is) cast;
        /// <summary>Whether Shift and a click with an empty hand casts off what is in the crosshair. The hint asks at every tick, and it can mean looking through a whole load, so the answer holds for half a second.</summary>
        bool CastsOff(EntityPlayer me)
        {
            if (capi.World.Player.InventoryManager.ActiveHotbarSlot?.Empty == false || me?.BlockSelection?.Position is not { } pos) return false;
            long now = capi.World.ElapsedMilliseconds; if (cast.At == null || !cast.At.Equals(pos) || now >= cast.Till) cast = (pos.Copy(), now + 500, HoldsLoad(pos)); return cast.Is;
        }

        bool HoldsLoad(BlockPos pos)
        {
            if (atlas != null && atlas.TryFindAboard(pos, out var ship, out var cell))
            {
                if (ship.Tags.ContainsKey("atlasLoose")) return false;
                string code = ship.GetBlockCode(cell.X, cell.Y, cell.Z);
                if (string.IsNullOrEmpty(code)) return false;
                if (code.StartsWith("ropewerks:anchor-")) return ship.BlockCount > 1;
                if (code.StartsWith("ropewerks:ring-") && capi.World.GetBlock(new AssetLocation(code)) is BlockRing br)
                    return WeightOps.CollectRingLoadAboard(capi.World, atlas, ship, cell, br.Side) != null;
                return false;
            }
            var blk = capi.World.BlockAccessor.GetBlock(pos);
            if (blk is BlockAnchor) return true;
            if (blk is BlockRing ring) return WeightOps.CollectRingLoadAshore(capi.World, atlas, pos, ring.Side) != null;
            return false;
        }

        void Look()
        {
            (Aimed, End, aimedCloth, aimedClothCorner, aimedHookRope, aimedHookEndB, aimedPulley, aimedWrapPost) = (null, 0, null, 0, null, false, false, false);
            var me = capi.World.Player.Entity; if (me == null || !me.Alive) return;
            if (Busy) return;
            var climbing = atlas.Climbing;
            var eye = me.Pos.XYZ.Add(me.LocalEyePos.X, me.LocalEyePos.Y, me.LocalEyePos.Z); var view = me.Pos.GetViewVector(); var look = new Vec3d(view.X, view.Y, view.Z);
            double reach = Math.Min(RopeSystem.Reach, capi.World.Player.WorldData.PickingRange), best = 1, wall = reach;
            if (me.BlockSelection is { } b) wall = (b.HitPosition is { } h ? WorldOf(b, h) : b.Position.ToVec3d().Add(.5, .5, .5)).DistanceTo(eye);
            if (HeldRopeId is { } heldForTarget && wall < reach && me.BlockSelection?.Position != null)
            {
                var targetBlk = capi.World.BlockAccessor.GetBlock(me.BlockSelection.Position);
                if (targetBlk is BlockPulley)
                {
                    aimedPulley = true;
                    return;
                }
                if (targetBlk != null && targetBlk.Id != 0 && targetBlk.GetCollisionBoxes(capi.World.BlockAccessor, me.BlockSelection.Position) is { Length: > 0 } && atlas.GetRope(heldForTarget) is { Spec.Grip: not RopeGrip.Ladder })
                    aimedWrapPost = true;
            }
            // With a coil in the hand an animal in harness is there to be tied to. It hides what hangs behind it, as a wall does, and one that is out of reach hides nothing.
            bool holdsCoil = capi.World.Player.InventoryManager.ActiveHotbarSlot?.Itemstack?.Collectible is ItemCoil;
            if (holdsCoil && capi.World.Player.CurrentEntitySelection?.Entity is { SelectionBox: { } box } beast && beast.WatchedAttributes.GetBool("atlasHarnessed"))
                wall = Math.Min(wall, box.ToDouble().Translate(beast.Pos.X, beast.Pos.Y, beast.Pos.Z).ShortestDistanceFrom(eye));
            if (HoldsTiedCoil)
            {
                var heldId = ItemCoil.RopeOf(capi.World.Player.InventoryManager.ActiveHotbarSlot?.Itemstack);
                var heldRope = heldId.HasValue ? atlas.GetRope(heldId.Value) : null;
                double nearH = Math.Min(reach, wall + .35);
                if (heldRope != null && heldRope.A.Tie != RopeTie.Hook)
                {
                    foreach (var r in atlas.Ropes)
                    {
                        if (r.Id == heldRope.Id) continue;
                        foreach (bool isB in new[] { false, true })
                        {
                            if (!HookOps.HasHook(r, isB)) continue;
                            if ((isB ? r.B : r.A).Tie != RopeTie.Loose) continue;
                            var pt = r.PointAt(isB ? r.Length : 0);
                            var to = pt - eye;
                            double away = to.X * look.X + to.Y * look.Y + to.Z * look.Z;
                            if (away < 0.1 || away > nearH) continue;
                            double beside = (to - look * away).Length();
                            if (beside > 0.32 + away * 0.03) continue;
                            nearH = away; aimedHookRope = r; aimedHookEndB = isB;
                        }
                    }
                }
                if (aimedHookRope != null) return;
                if (climbing != null) return;
                double nearC = Math.Min(reach, wall + .15);
                foreach (var c in atlas.Cloths)
                {
                    if (!c.Nearest(eye, look, nearC, out double away)) continue;
                    nearC = away; aimedCloth = c;
                    var hit = eye.AddCopy(look.X * away, look.Y * away, look.Z * away);
                    int bestK = 0; double bestD = double.MaxValue;
                    for (int k = 0; k < 4; k++) { double d = c.CornerAt(k).DistanceTo(hit); if (d < bestD) (bestK, bestD) = (k, d); }
                    aimedClothCorner = bestK;
                }
                return;
            }
            // With a coil in the hand a block or an animal is there to be tied to, also right beside another knot or behind another rope.
            if (wall < reach && holdsCoil) return;
            // Shift + right-click empty-handed on a cast-off-able iron ring or anchor yields to BlockRing/BlockAnchor CastOff.
            if (wall < reach && climbing == null && AimingLooseWeightCastOff(me)) return;
            bool atCleat = AimingBoardingLadderCleat(me);
            bool holdsHook = HoldsHook;
            foreach (var r in atlas.Ropes)
            {
                if (climbing != null && r.Id == climbing.Id) continue;
                if (!r.Nearest(eye, look, reach, out double s, out double away, out double beside)) continue;
                if (RopeSystem.OnWinch(r) && s > r.Length - .5) continue;          // there one clicks the winch
                if (IsForeignLadder(capi, r) && (atCleat || s < .55)) continue;    // there one clicks the ship's boarding-ladder cleat
                double wide = (r.Spec.Grip == RopeGrip.Ladder ? .28 : r.Spec.Thickness / 2 + .05) + away * .025;
                // A knot or hook is easier to catch than the rope: pressing Shift lowers the eyes, and the crosshair with them.
                if (s < .35 || s > r.Length - .35) wide = Math.Max(wide, .25);
                if (beside > wide || away > wall + .35 || beside / wide >= best) continue;
                double nearEnd = r.Length < 2 ? r.Length * .3 : .55;
                int candEnd = s < nearEnd ? 1 : s > r.Length - nearEnd ? 2 : 0;
                if (climbing != null)
                {
                    if (candEnd == 0) continue;
                    bool endB = candEnd == 2;
                    bool canFit = holdsHook && !RopeSystem.IsHarpoonRope(r) && (endB ? r.B : r.A).Tie == RopeTie.Loose && r.Spec.Grip != RopeGrip.Ladder && !HookOps.HasHook(r, endB);
                    bool canUnclip = !holdsHook && capi.World.Player.InventoryManager.ActiveHotbarSlot?.Empty == true && HookOps.CanOneClickUnclip(atlas, r, endB);
                    bool canTakeHook = !holdsHook && capi.World.Player.InventoryManager.ActiveHotbarSlot?.Empty == true && (endB ? r.B : r.A).Tie == RopeTie.Loose && HookOps.HasHook(r, endB) && HookOps.CountHookedToRope(atlas, r.Id, endB) == 0;
                    if (!canFit && !canUnclip && !canTakeHook) continue;
                }
                else if (holdsHook)
                {
                    if (candEnd == 0) continue;
                    bool endB = candEnd == 2;
                    if (RopeSystem.IsHarpoonRope(r) || (endB ? r.B : r.A).Tie != RopeTie.Loose || r.Spec.Grip == RopeGrip.Ladder || HookOps.HasHook(r, endB)) continue;
                }
                (best, Aimed, Along, End) = (beside / wide, r, s, candEnd);
            }
        }

        (IRope, int)? Knot()
        {
            var me = capi.World.Player.Entity; var r = atlas.GetRope(pulled); if (r == null || !me.Alive || HoldsTiedCoil) return null;
            var eye = me.Pos.XYZ.Add(me.LocalEyePos.X, me.LocalEyePos.Y, me.LocalEyePos.Z); var v = me.Pos.GetViewVector();
            // The rope may have been turned round meanwhile, so it is the nearer knot in front.
            (IRope, int)? best = null; double least = RopeSystem.Reach + .5;
            for (int end = 1; end <= 2; end++)
            {
                if ((end == 1 ? r.A : r.B).Tie is not (RopeTie.World or RopeTie.Body)) continue;
                var to = r.PointAt(end == 1 ? 0 : r.Length) - eye; double far = to.Length();
                if (far < least && (far < .8 || (to.X * v.X + to.Y * v.Y + to.Z * v.Z) / far > .86)) (best, least) = ((r, end), far);
            }
            return best;
        }

        Vec3d WorldOf(BlockSelection b, Vec3d h) => atlas.TryFindAboard(b.Position, out var ship, out var c) ? ship.LocalToWorld(new Vec3d(c.X + h.X, c.Y + h.Y, c.Z + h.Z)) : new Vec3d(b.Position.X + h.X, b.Position.InternalY + h.Y, b.Position.Z + h.Z);

        RopeEnd At => End == 1 ? Aimed.A : Aimed.B;

        void Down(MouseEvent e)
        {
            if (e.Handled || e.Button != EnumMouseButton.Right || !capi.Input.MouseGrabbed && !Forced || capi.World.Player?.Entity == null) return;
            Look(); if (Busy) return;
            bool alt = AltDown;
            if (alt && HeldRopeId is { } heldForWrap && capi.World.Player.Entity.BlockSelection is { Position: not null, Face: not null } bSel)
            {
                var h = bSel.HitPosition ?? new Vec3d(.5, .5, .5);
                e.Handled = true;
                net.SendPacket(new RopeDeed { Rope = heldForWrap.ToString("N"), What = RopeAct.WrapPost, BlockX = bSel.Position.X, BlockY = bSel.Position.Y, BlockZ = bSel.Position.Z, BlockDim = bSel.Position.dimension, FaceIndex = bSel.Face.Index, HitX = (float)h.X, HitY = (float)h.Y, HitZ = (float)h.Z });
                return;
            }
            if (aimedHookRope != null && ItemCoil.RopeOf(capi.World.Player.InventoryManager.ActiveHotbarSlot?.Itemstack) is { } heldForHook)
            {
                e.Handled = true;
                net.SendPacket(new RopeDeed { Rope = heldForHook.ToString("N"), What = RopeAct.ClipToHook, TargetRope = aimedHookRope.Id.ToString("N"), TargetEndB = aimedHookEndB });
                return;
            }
            if (aimedCloth != null && ItemCoil.RopeOf(capi.World.Player.InventoryManager.ActiveHotbarSlot?.Itemstack) is { } heldRope)
            {
                e.Handled = true;
                net.SendPacket(new RopeDeed { Rope = heldRope.ToString("N"), What = RopeAct.TieCloth, Cloth = aimedCloth.Id.ToString("N"), Corner = aimedClothCorner });
                return;
            }
            if (Aimed == null) return;
            var c = capi.World.Player.Entity.Controls; bool ctrl = capi.Input.KeyboardKeyStateRaw[(int)GlKeys.ControlLeft] || c.CtrlKey;
            e.Handled = true;
            if (alt && End != 0 && !RopeSystem.IsHarpoonRope(Aimed) && !RopeSystem.OnWinch(Aimed) && !Aimed.Spec.Straight && Aimed.Spec.Grip != RopeGrip.Ladder && At.Tie is RopeTie.World or RopeTie.Body)
            {
                Send(c.ShiftKey || c.Sneak ? RopeAct.UnwrapTurn : RopeAct.WrapTurn);
                return;
            }
            if (End != 0 && HoldsHook && !RopeSystem.IsHarpoonRope(Aimed) && At.Tie == RopeTie.Loose && !HookOps.HasHook(Aimed, End == 2) && Aimed.Spec.Grip != RopeGrip.Ladder)
            {
                Send(RopeAct.FitHook);
                return;
            }
            // With a blade in the hand a click does what it always does. Held longer, it cuts.
            if (!ctrl && atlas.Climbing == null && RopeSystem.Cuts(capi.World.Player, Aimed)) { (cutting, cutAt, cutFor) = (Aimed.Id, Along, 0); return; }
            if (!Act(ctrl, true)) e.Handled = false;
        }

        bool Shift => capi.World.Player.Entity.Controls is { ShiftKey: true } or { Sneak: true };
        bool HandEmpty => capi.World.Player.InventoryManager.ActiveHotbarSlot?.Empty != false;

        /// <summary>Whether something behind the rope has a use for this click: an animal, any block for what is in the hand, and for an empty hand a block that one can right-click, a chest or a door.</summary>
        bool Behind()
        {
            var by = capi.World.Player; if (by.CurrentEntitySelection != null) return true;
            if (by.CurrentBlockSelection is not { Position: { } pos } sel) return false; if (!HandEmpty) return true;
            return capi.World.BlockAccessor.GetBlock(pos)?.GetPlacedBlockInteractionHelp(capi.World, sel, by)?.Any(h => h?.MouseButton == EnumMouseButton.Right) == true;
        }

        /// <summary>
        /// What a click on the rope in the crosshair does. False when the rope can do nothing with it: then the click goes on to what is behind, or nobody could build or open a chest where a rope lies.
        /// It can only go on when the button has just gone down. A rope that can be climbed or hauled keeps it, whatever is in the hand: one climbs with a torch as well.
        /// </summary>
        bool Act(bool ctrl, bool goesOn = false)
        {
            if (End != 0 && ctrl)
            {
                if (atlas.Climbing != null || IsForeignLadder(capi, Aimed) || RopeSystem.IsHarpoonRope(Aimed)) return false;
                Send(RopeAct.CoilUp); return true;
            }
            if (atlas.Climbing == null && HeldTrolley is { } trolley && !Aimed.Spec.Straight && Aimed.Spec.Grip != RopeGrip.None)
            {
                Hang(trolley.TraverseMode);
                return true;
            }
            if (End != 0 && HookOps.CanOneClickUnclip(atlas, Aimed, End == 2)) { Send(RopeAct.UnclipHook); return true; }
            if (End != 0 && At.Tie == RopeTie.Loose && Aimed.Spec.Grip != RopeGrip.Ladder && !RopeSystem.IsHarpoonRope(Aimed)) { if (goesOn && !HandEmpty && Behind()) return false; Send(RopeAct.TakeEnd); return true; }
            if (atlas.Climbing != null) return true;
            // Everywhere else Shift and a click opens one knot. Going on to the animal, the same click could take its harness off.
            if (End != 0 && At.Tie == RopeTie.Entity && Shift && HandEmpty && !RopeSystem.IsHarpoonRope(Aimed)) { capi.TriggerIngameError(this, "knot-animal", Lang.Get("ropewerks:knot-animal")); return true; }
            if (End != 0 && At.Tie is RopeTie.World or RopeTie.Body && Aimed.Spec.Grip != RopeGrip.Ladder && !RopeSystem.IsHarpoonRope(Aimed)) { (pulled, pressed, held, pullIn, opens, tapped) = (Aimed.Id, true, 0, 0, Opens, End); return true; }
            return Hang(RopeTraverse.Climb, goesOn);
        }

        /// <summary>Whether a short click opens the knot in the crosshair: with Shift and an empty hand. A stay and the rope of a winch have none that opens by itself.</summary>
        bool Opens => capi.World.Player.Entity.Controls is { ShiftKey: true } or { Sneak: true } && capi.World.Player.InventoryManager.ActiveHotbarSlot?.Empty == true && !Aimed.Spec.Straight && !RopeSystem.OnWinch(Aimed);

        bool Hang(RopeTraverse mode = RopeTraverse.Climb, bool goesOn = false)
        {
            if (Aimed.Spec.Straight || Aimed.Spec.Grip == RopeGrip.None) return false;
            if (atlas.GrabRope(Aimed.Id, Along, mode)) return true;
            if (goesOn && Behind()) return false;
            // Nobody hangs on a piece that lies in the grass. A few steps on, where it comes down, they can.
            bool flat = System.Math.Abs(Aimed.PointAt(System.Math.Min(Aimed.Length, Along + 1)).Y - Aimed.PointAt(System.Math.Max(0, Along - 1)).Y) < .5; string why = flat ? "lies-flat" : "no-room";
            capi.TriggerIngameError(this, why, Lang.Get("ropewerks:" + why)); return true;
        }

        /// <summary>The test robot has no real mouse to grab.</summary>
        public bool Forced;
        Guid pulled;
        /// <summary>The knot in the crosshair when the button went down. While it is held the nearer one counts, and behind a post that is another one.</summary>
        int tapped;

        void Send(RopeAct what) => net.SendPacket(new RopeDeed { Rope = Aimed.Id.ToString("N"), What = what, EndB = End == 2 });

        void Tick(float dt)
        {
            if (capi.World?.Player?.Entity == null || hint == null) return;
            // Whoever takes the helm meanwhile lets go of the rope, and puts the knife away.
            if ((pressed || cutting != default) && Busy) (pressed, cutting) = (false, default);
            if (cutting != default)
            {
                Look();
                if (Aimed?.Id != cutting || Math.Abs(Along - cutAt) > .6 || !RopeSystem.Cuts(capi.World.Player, Aimed)) cutting = default;
                else if ((cutFor += dt) >= Needs(Aimed)) { net.SendPacket(new RopeDeed { Rope = cutting.ToString("N"), What = RopeAct.Cut, Along = cutAt }); cutting = default; }
                hint.Say(cutting == default ? Text() : Lang.Get("ropewerks:cutting", Math.Round(100 * cutFor / Needs(Aimed)).ToString("0")));
                return;
            }
            if (pressed)
            {
                // Whoever has a rope in their hands keeps it, though the ship it is tied to rocks and the eye wanders.
                if (Knot() is not { } keep) pressed = false;
                else (Aimed, End) = keep;
                if (!pressed) Look();
                else if ((held += dt) >= Tap && (pullIn -= dt) <= 0) { pullIn = .1f; Send(capi.World.Player.Entity.Controls is { ShiftKey: true } or { Sneak: true } ? RopeAct.LetOut : RopeAct.HaulIn); }
            }
            else Look();
            hint.Say(Text());
        }

        float Needs(IRope r) => r.Spec.Chain ? Chisel : Knife * (capi.World.GetItem(new AssetLocation(r.Spec.Kind)) is ItemCoil c ? c.StrandsOf(r) : 1);

        string Text()
        {
            string L(string k, params object[] a) => Lang.Get("ropewerks:" + k, a);
            if (aimedPulley) return L("hint-pulley-reeve");
            if (aimedHookRope != null)
            {
                int hooked = HookOps.CountHookedToRope(atlas, aimedHookRope.Id, aimedHookEndB);
                return hooked >= HookOps.MaxRopes ? L("hook-full") : L("hint-clip-hook", hooked, HookOps.MaxRopes);
            }
            if (aimedCloth != null) return L("hint-tie-cloth");
            if (aimedWrapPost) return L("hint-wrap-post");
            if (Aimed == null) return atlas.Climbing != null ? L(HeldTrolley != null ? "hint-ziplining" : "hint-climbing") : "";
            var name = L("hint-rope", Name(Aimed), Aimed.Length.ToString("0.#"), (Aimed.Tension / 9.81).ToString("0"), Math.Round(Aimed.Strain * 100).ToString("0"));
            if (!Aimed.Spec.Chain && Aimed.Spec.Grip != RopeGrip.Ladder && Aimed.EffectiveBreaks < Aimed.Spec.Breaks - 1.0)
            {
                double effRatio = Aimed.EffectiveBreaks / Aimed.Spec.Breaks;
                name += " " + L(effRatio >= 0.9 ? "hint-spliced-tag" : "hint-knotted-tag", Math.Round(effRatio * 100).ToString("0"));
            }
            int capTurns = RopeSystem.TotalCapstanTurns(Aimed, End != 1);
            if (capTurns > 0)
            {
                double capHoldKg = Math.Max(RopeSystem.Untie, RopeSystem.Pull * RopeEnd.CapstanMultiplier(capTurns, Aimed.Spec.Chain)) / 9.81;
                name += " — " + L("hint-capstan-turns", capTurns, capHoldKg.ToString("0"));
            }
            bool ladder = Aimed.Spec.Grip == RopeGrip.Ladder;
            bool foreignLadder = IsForeignLadder(capi, Aimed);
            bool harpoon = RopeSystem.IsHarpoonRope(Aimed);
            string does;
            if (atlas.Climbing == null && HeldTrolley != null && !Aimed.Spec.Straight && Aimed.Spec.Grip != RopeGrip.None)
                does = L("hint-zipline");
            else if (End != 0 && HoldsHook && !harpoon && At.Tie == RopeTie.Loose && !HookOps.HasHook(Aimed, End == 2) && !ladder)
                does = L("hint-fit-hook");
            else if (End != 0 && HookOps.CanOneClickUnclip(atlas, Aimed, End == 2))
                does = L("hint-unclip-hook");
            else if (End != 0 && At.Tie == RopeTie.Loose && HookOps.HasHook(Aimed, End == 2) && RopeSystem.OnWinch(Aimed))
                does = L("hint-hook-loose");
            else if (harpoon)
                does = Aimed.Spec.Straight || Aimed.Spec.Grip == RopeGrip.None ? "" : L("hint-climb");
            else
                does = End == 0 ? (Aimed.Spec.Straight || Aimed.Spec.Grip == RopeGrip.None ? "" : L("hint-climb")) : foreignLadder ? L("hint-climb") : ladder ? L("hint-ladder-end") : At.Tie == RopeTie.Loose ? L(HandEmpty ? "hint-loose" : "hint-loose-full") : At.Tie == RopeTie.Hand ? "" : At.Tie == RopeTie.Entity ? L("hint-knot-animal") : L(Aimed.Spec.Straight || Aimed.Spec.Grip == RopeGrip.None ? "hint-stay" : RopeSystem.OnWinch(Aimed) ? "hint-knot-winch" : CastsOff(capi.World.Player.Entity) ? "hint-knot-ring" : "hint-knot");
            if (atlas.Climbing == null && RopeSystem.Cuts(capi.World.Player, Aimed)) does += (does == "" ? "" : "   ") + L("hint-cut");
            return name + "\n" + does;
        }

        string Name(IRope r)
        {
            if (capi.World.GetItem(new AssetLocation(r.Spec.Kind)) is { } i)
                return Lang.GetMatching(i.Code.Domain + ":item-" + i.Code.Path);
            if ((capi.World.GetBlock(new AssetLocation(r.Spec.Kind)) ?? capi.World.GetBlock(new AssetLocation(r.Spec.Kind + "-north"))) is { } b)
                return b.GetHeldItemName(new ItemStack(b));
            if (r.Spec.Kind == "horizonshulls:shroud") return Lang.Get("horizonshulls:shroud-rope");
            return r.Spec.Kind;
        }
    }

    /// <summary>One line of advice above the hotbar, like the game's own.</summary>
    public sealed class RopeHint : HudElement
    {
        public string Shown { get; private set; } = "";
        public RopeHint(ICoreClientAPI capi) : this(capi, "ropewerks-hint") { }
        public RopeHint(ICoreClientAPI capi, string name) : base(capi)
        {
            var text = ElementBounds.Fixed(0, 0, 800, 60);
            SingleComposer = capi.Gui.CreateCompo(name, ElementBounds.Fixed(EnumDialogArea.CenterBottom, 0, -190, 800, 60))
                .AddDynamicText("", CairoFont.WhiteSmallText().WithOrientation(EnumTextOrientation.Center).WithStroke(new double[] { 0, 0, 0, .8 }, 2), text, "line").Compose();
        }
        public override bool Focusable => false;
        public override bool ShouldReceiveKeyboardEvents() => false;
        public override bool ShouldReceiveMouseEvents() => false;
        public void Say(string s)
        {
            if (s == Shown) return;
            Shown = s; SingleComposer.GetDynamicText("line").SetNewText(s);
            if (s == "") TryClose(); else if (!IsOpened()) TryOpen(false);
        }
    }
}
