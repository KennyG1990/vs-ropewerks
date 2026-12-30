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
    /// <summary>A coil of rope or chain, or a rolled-up rope ladder. While one end is tied, what is left of the coil stays in the hand and pays out by itself.</summary>
    public sealed class ItemCoil : Item
    {
        public const string Blocks = "blocks", Tied = "rope", Strands = "strands", Spliced = "spliced";
        /// <summary>Laid together, strands bear a tenth less than each by itself would.</summary>
        public const int MostStrands = 3; const double Twist = .9;
        public const double Longest = 100;
        public const float ThrowAfter = .35f;

        public RopeSpec Spec { get; private set; }
        public bool Ladder => Spec.Grip == RopeGrip.Ladder;

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            var a = Attributes?["rope"]; if (a?.Exists != true) { Spec = new RopeSpec(); return; }
            Spec = new RopeSpec
            {
                Kind = Code.ToString(), Texture = a["texture"].AsString("game:block/cloth/reedrope"), Thickness = a["thickness"].AsDouble(.07), KgPerBlock = a["kg"].AsDouble(.3), Breaks = a["tons"].AsDouble(1) * 9810,
                Stretch = a["stretch"].AsDouble(.08), Grip = a["ladder"].AsBool() ? RopeGrip.Ladder : RopeGrip.Rope, Chain = a["chain"].AsBool()
            };
        }

        public static double LengthOf(ItemStack s) => s == null ? 0 : s.Attributes.GetDouble(Blocks, 10);
        public static Guid? RopeOf(ItemStack s) => s?.Collectible is ItemCoil && Guid.TryParse(s.Attributes.GetString(Tied), out var id) ? id : null;
        public static bool IsSpliced(ItemStack s) => s?.Collectible is ItemCoil c && !c.Ladder && !c.Spec.Chain && s.Attributes.GetBool(Spliced);
        /// <summary>The same without the third choice. Mods built before 0.1.0-rc.9 look for exactly this one: without it a bridge of BridgeWerks 0.1.0-rc.3 gives neither rope nor deck back.</summary>
        public ItemStack Roll(double blocks, int strands) => Roll(blocks, strands, false);
        public ItemStack Roll(double blocks, int strands = 1, bool spliced = false)
        {
            var s = new ItemStack(this);
            s.Attributes.SetDouble(Blocks, Math.Round(blocks, 1));
            if (strands > 1) s.Attributes.SetInt(Strands, strands);
            if (spliced && !Ladder && !Spec.Chain) s.Attributes.SetBool(Spliced, true);
            return s;
        }

        public static int StrandsOf(ItemStack s) => Math.Clamp(s?.Attributes.GetInt(Strands, 1) ?? 1, 1, MostStrands);
        /// <summary>Of how many strands a rope in the world is. It weighs as much as they do.</summary>
        public int StrandsOf(IRope r) => Math.Clamp((int)Math.Round(r.Spec.KgPerBlock / Spec.KgPerBlock), 1, MostStrands);
        /// <summary>What a coil in the hand can do. Two or three strands are still one rope, only with bigger numbers.</summary>
        public RopeSpec SpecOf(ItemStack s) => StrandsOf(s) is > 1 and var n ? new RopeSpec
        {
            Kind = Spec.Kind, Texture = Spec.Texture, Thickness = Spec.Thickness * Math.Sqrt(n), KgPerBlock = Spec.KgPerBlock * n, Breaks = Spec.Breaks * n * Twist, Stretch = Spec.Stretch, Grip = Spec.Grip, Chain = Spec.Chain
        } : Spec;

        // ------------------------------------------------------------ in the hand

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            if (RopeSystem.Rests(api)) return;
            // Up on a stand people sneak so that they do not fall off. With Shift the game asks the coil first, and the block only when that does nothing: with a line that has begun the click is for the saddle or the wheel.
            if (blockSel != null && RopeOf(slot.Itemstack) == null && api.World.BlockAccessor.GetBlock(blockSel.Position) is BlockCableWheel or BlockCableSaddle && CableLaying.Of(slot.Itemstack).Count > 0) return;
            handling = EnumHandHandling.PreventDefault;
            if (!firstEvent || (byEntity as EntityPlayer)?.Player is not { } player) return;
            bool held = RopeOf(slot.Itemstack) != null;
            // Behind a grapnel that is out, the button hauls. With one in the other hand, it throws when held.
            if (Behind(slot) is { } out1)
            {
                var controls = byEntity.Controls; if (controls.CtrlKey || controls.Sprint && !controls.TriesToMove) { if (api is ICoreServerAPI) api.ModLoader.GetModSystem<RopeSystem>().ShakeGrapnel((IServerPlayer)player, slot); return; }
                if (blockSel == null || out1.A.Tie == RopeTie.Loose || !InReach(byEntity, blockSel)) { byEntity.Attributes.SetInt("ropeaim", 4); return; }
            }
            // The rope of a cableway is on its way to the other wheel. A click just beside a saddle does not tie it to the post below. With Shift it is tied all the same, and once it is tied the way is forgotten.
            if (!held && (blockSel != null || entitySel != null) && !byEntity.Controls.ShiftKey && !byEntity.Controls.Sneak && CableLaying.Of(slot.Itemstack).Count > 0)
            {
                byEntity.Attributes.SetInt("ropeaim", 0); (api as ICoreClientAPI)?.TriggerIngameError(this, "cable-beside", Lang.Get("ropewerks:cable-beside")); return;
            }
            if (!held && !Ladder && ItemGrapnel.In(player)) { byEntity.Attributes.SetInt("ropeaim", blockSel != null && InReach(byEntity, blockSel) ? 3 : 1); byEntity.StartAnimation("aim"); return; }
            if (!Ladder && entitySel?.Entity is { Alive: true } target && !(target is EntityPlayer) && !(held && byEntity.Controls.Sneak)
                && (target.WatchedAttributes.GetBool("atlasHarnessed") || blockSel == null))
            {
                var atlas = api.ObjectCache.TryGetValue("atlasphysics.api", out var raw) ? raw as IAtlasPhysicsApi : null;
                var eye = (atlas?.PosInWorld(byEntity) ?? byEntity.Pos).XYZ.Add(byEntity.LocalEyePos.X, byEntity.LocalEyePos.Y, byEntity.LocalEyePos.Z);
                double hy = target.WatchedAttributes.GetDouble("atlasHitchY", 0.9);
                if (target.Pos.XYZ.AddCopy(0, hy, 0).DistanceTo(eye) < RopeSystem.Reach)
                {
                    if (api is ICoreServerAPI) api.ModLoader.GetModSystem<RopeSystem>().TieToEntity((IServerPlayer)player, slot, target);
                    byEntity.Attributes.SetInt("ropeaim", 0);
                    return;
                }
            }
            bool far = held && blockSel != null && !InReach(byEntity, blockSel);
            bool onPulley = blockSel != null && api.World.BlockAccessor.GetBlock(blockSel.Position) is BlockPulley;
            if (blockSel != null && !far && (!(held && byEntity.Controls.Sneak) || onPulley))
            {
                if (api is ICoreServerAPI) api.ModLoader.GetModSystem<RopeSystem>().Tie((IServerPlayer)player, slot, blockSel, onPulley && (byEntity.Controls.Sneak || byEntity.Controls.ShiftKey));
                byEntity.Attributes.SetInt("ropeaim", 0);
                return;
            }
            if (!held) { (api as ICoreClientAPI)?.TriggerIngameError(this, "tie-first", Lang.Get("ropewerks:tie-first")); return; }
            // In creative mode a block a hundred steps away is in the crosshair too: a click ties to it, holding throws towards it.
            byEntity.Attributes.SetInt("ropeaim", far && !byEntity.Controls.Sneak ? 2 : 1);
            byEntity.StartAnimation("aim");
        }

        public override bool OnHeldInteractStep(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
        {
            if (RopeSystem.Rests(api)) return false; int aim = byEntity.Attributes.GetInt("ropeaim"); if (aim == 4 && (byEntity as EntityPlayer)?.Player is IServerPlayer by) api.ModLoader.GetModSystem<RopeSystem>().HaulGrapnel(by, slot); return aim > 0;
        }

        /// <summary>The rope behind a grapnel that is out there, if this is the coil it came from.</summary>
        IRope Behind(ItemSlot slot) => RopeOf(slot?.Itemstack) is { } id && api.ObjectCache.TryGetValue("atlasphysics.api", out var raw) && (raw as IAtlasPhysicsApi)?.GetRope(id) is { } r && Fluke.Has(r, false) ? r : null;

        bool InReach(EntityAgent by, BlockSelection sel)
        {
            var h = sel.HitPosition ?? new Vec3d(.5, .5, .5);
            var atlas = api.ObjectCache.TryGetValue("atlasphysics.api", out var raw) ? raw as IAtlasPhysicsApi : null;
            var at = atlas != null && atlas.TryFindAboard(sel.Position, out var ship, out var c)
                ? ship.LocalToWorld(new Vec3d(c.X + h.X, c.Y + h.Y, c.Z + h.Z)) : new Vec3d(sel.Position.X + h.X, sel.Position.InternalY + h.Y, sel.Position.Z + h.Z);
            return at.DistanceTo((atlas?.PosInWorld(by) ?? by.Pos).XYZ.Add(by.LocalEyePos.X, by.LocalEyePos.Y, by.LocalEyePos.Z)) < RopeSystem.Reach;
        }

        public override bool OnHeldInteractCancel(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, EnumItemUseCancelReason cancelReason)
        {
            byEntity.Attributes.SetInt("ropeaim", 0); byEntity.StopAnimation("aim");
            return true;
        }

        public override void OnHeldInteractStop(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
        {
            if (RopeSystem.Rests(api)) return;
            int aim = byEntity.Attributes.GetInt("ropeaim"); if (aim == 0) return;
            byEntity.Attributes.SetInt("ropeaim", 0); byEntity.StopAnimation("aim");
            if ((byEntity as EntityPlayer)?.Player is not IServerPlayer player || aim == 4) return;
            if (secondsUsed < ThrowAfter) { if (aim is 2 or 3 && blockSel != null) api.ModLoader.GetModSystem<RopeSystem>().Tie(player, slot, blockSel); return; }
            byEntity.StartAnimation("throw");
            double how = Math.Min(1, .35 + secondsUsed * .5); if (RopeOf(slot.Itemstack) == null) api.ModLoader.GetModSystem<RopeSystem>().ThrowGrapnel(player, slot, how); else api.ModLoader.GetModSystem<RopeSystem>().Throw(player, slot, how);
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot)
        {
            if (RopeSystem.Rests(api)) return base.GetHeldInteractionHelp(inSlot);
            var list = new List<WorldInteraction> { new() { ActionLangCode = Ladder ? "ropewerks:help-hang" : RopeOf(inSlot.Itemstack) == null ? "ropewerks:help-tie" : "ropewerks:help-tie-other", MouseButton = EnumMouseButton.Right } };
            if (Behind(inSlot) is { } b) { list.Clear(); list.Add(new() { ActionLangCode = "ropewerks:grapnel-help-haul", MouseButton = EnumMouseButton.Right }); if (b.A.Tie != RopeTie.Loose) list.Add(new() { ActionLangCode = "ropewerks:grapnel-help-shake", MouseButton = EnumMouseButton.Right, HotKeyCode = "ctrl" }); }
            else if (RopeOf(inSlot.Itemstack) == null && !Ladder && ItemGrapnel.In((api as ICoreClientAPI)?.World.Player)) list.Add(new() { ActionLangCode = "ropewerks:grapnel-help-throw", MouseButton = EnumMouseButton.Right });
            else if (RopeOf(inSlot.Itemstack) != null) list.Add(new() { ActionLangCode = "ropewerks:help-throw", MouseButton = EnumMouseButton.Right });
            list.AddRange(base.GetHeldInteractionHelp(inSlot) ?? Array.Empty<WorldInteraction>());
            return list.ToArray();
        }

        // ------------------------------------------------------------ what it says about itself

        public override string GetHeldItemName(ItemStack s)
        {
            bool spliced = IsSpliced(s);
            string key = StrandsOf(s) > 1
                ? (spliced ? "ropewerks:coil-name-strands-spliced" : "ropewerks:coil-name-strands")
                : (spliced ? "ropewerks:coil-name-spliced" : "ropewerks:coil-name");
            return Lang.Get(key, base.GetHeldItemName(s), LengthOf(s).ToString("0.#"), StrandsOf(s));
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            double len = LengthOf(inSlot.Itemstack); var spec = SpecOf(inSlot.Itemstack);
            dsc.AppendLine(Lang.Get("ropewerks:info-length", len.ToString("0.#")));
            double tons = spec.Breaks / 9810;
            if (!Ladder && !Spec.Chain)
            {
                bool spliced = IsSpliced(inSlot.Itemstack);
                double eff = tons * (spliced ? RopeSystem.SplicedEfficiency : RopeSystem.KnottedEfficiency);
                dsc.AppendLine(Lang.Get(spliced ? "ropewerks:info-strength-spliced" : "ropewerks:info-strength-knotted", eff.ToString("0.##"), tons.ToString("0.#")));
            }
            else dsc.AppendLine(Lang.Get("ropewerks:info-strength", tons.ToString("0.#")));
            dsc.AppendLine(Lang.Get("ropewerks:info-weight", (len * spec.KgPerBlock).ToString("0.#")));
            if (!Ladder && !Spec.Chain && StrandsOf(inSlot.Itemstack) < MostStrands) dsc.AppendLine(Lang.Get("ropewerks:info-strands"));
        }

        // ------------------------------------------------------------ longer and shorter

        public override bool MatchesForCrafting(ItemStack inputStack, IRecipeBase recipe, IRecipeIngredient ingredient)
        {
            if (RopeOf(inputStack) != null) return false;
            if (recipe?.Name?.Path is { } rpath && rpath.StartsWith("splice") && (Ladder || Spec.Chain || IsSpliced(inputStack))) return false;
            return base.MatchesForCrafting(inputStack, recipe, ingredient);
        }

        public override void OnCreatedByCrafting(ItemSlot[] all, ItemSlot outputSlot, IRecipeBase byRecipe)
        {
            base.OnCreatedByCrafting(all, outputSlot, byRecipe);
            if (outputSlot.Itemstack == null) return;
            string how = byRecipe?.Name?.Path ?? "";
            // A short piece from little material. The name of the recipe says how long, in tenths of a block.
            if (how.StartsWith("short-") && int.TryParse(how.Substring(6), out int tenths)) { outputSlot.Itemstack.Attributes.SetDouble(Blocks, tenths / 10.0); return; }
            var coils = all.Where(s => s.Itemstack?.Collectible is ItemCoil).Select(s => s.Itemstack).ToList(); var from = coils.Select(LengthOf).ToList();
            if (from.Count == 0) return;
            if (how.StartsWith("splice"))
            {
                if (coils.Count != 1 || Ladder || Spec.Chain || IsSpliced(coils[0])) { outputSlot.Itemstack = null; return; }
                outputSlot.Itemstack.Attributes.SetDouble(Blocks, Math.Round(from[0], 1));
                int spStrands = StrandsOf(coils[0]);
                if (spStrands > 1) outputSlot.Itemstack.Attributes.SetInt(Strands, spStrands);
                outputSlot.Itemstack.Attributes.SetBool(Spliced, true);
                return;
            }
            if (how.StartsWith("lay"))
            {
                // Side by side they have to be equally long, or some of it would be lost.
                int sum = coils.Sum(StrandsOf); if (sum > MostStrands || from.Max() - from.Min() > .05) outputSlot.Itemstack = null;
                else { outputSlot.Itemstack.Attributes.SetDouble(Blocks, from.Min()); outputSlot.Itemstack.Attributes.SetInt(Strands, sum); }
                return;
            }
            int strands = StrandsOf(coils[0]); if (coils.Any(c => StrandsOf(c) != strands) || strands > 1 && Ladder) { outputSlot.Itemstack = null; return; }
            // Rounded down, so cutting never makes rope. Too long or too short gives nothing, so none is lost either.
            double each = Math.Floor(from.Sum() / Math.Max(1, outputSlot.Itemstack.StackSize) * 10 + 1e-6) / 10;
            if (each > Longest || each < .5) { outputSlot.Itemstack = null; return; }
            outputSlot.Itemstack.Attributes.SetDouble(Blocks, each); if (strands > 1) outputSlot.Itemstack.Attributes.SetInt(Strands, strands);
            // Joining two eye-spliced coils keeps eye-splices on the outer ends; cutting a coil in half leaves raw cut ends.
            if (how.StartsWith("join") && coils.All(IsSpliced)) outputSlot.Itemstack.Attributes.SetBool(Spliced, true);
        }
    }
}
