using System;
using System.Text;
using AtlasCore.Api;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace RopeWerks
{
    /// <summary>
    /// Hand-held pulley trolley (iron or high-speed steel bearing) for fast gravity ziplining along any inclined or taut rope,
    /// ship-to-ship boarding line, or harpoon tether. Works 100% standalone without ships.
    /// </summary>
    public class ItemTrolley : Item
    {
        public RopeTraverse TraverseMode => Variant?["material"] == "steel" ? RopeTraverse.FastZipline : RopeTraverse.Zipline;

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            if (RopeSystem.Rests(api)) return;
            string key = TraverseMode == RopeTraverse.FastZipline ? "ropewerks:trolley-info-steel" : "ropewerks:trolley-info-iron";
            dsc.AppendLine(Lang.Get(key));
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot)
        {
            if (RopeSystem.Rests(api)) return base.GetHeldInteractionHelp(inSlot);
            return new[]
            {
                new WorldInteraction
                {
                    ActionLangCode = "ropewerks:help-zipline",
                    MouseButton = EnumMouseButton.Right
                }
            };
        }
    }
}
