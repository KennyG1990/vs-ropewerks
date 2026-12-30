using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace RopeWerks
{
    /// <summary>A box as it is written into the save: what was in it when somebody was last near, what was taken since, and what has arrived.</summary>
    [ProtoContract]
    public sealed class CableBox
    {
        [ProtoMember(1)] public int X; [ProtoMember(2)] public int Y; [ProtoMember(3)] public int Z;
        [ProtoMember(4)] public byte[] Has; [ProtoMember(5)] public byte[] Owed; [ProtoMember(6)] public byte[] Due;
        [ProtoMember(7)] public int Slots; [ProtoMember(8)] public bool Gives; [ProtoMember(9)] public bool OneKind;
    }

    /// <summary>
    /// The boxes that chutes and tipping posts work with, each of them once, however many posts stand at it. Where somebody is near, goods go in and out at once.
    /// Where nobody is, it is written down, and the real box gets it before anybody can open it.
    /// </summary>
    public sealed class CableBoxes
    {
        sealed class Box { public BlockPos Pos; public bool Away, Gives, OneKind; public int Slots; public List<ItemStack> Has = new(), Owed = new(), Due = new(); }
        readonly ICoreServerAPI sapi; readonly Dictionary<BlockPos, Box> all = new();
        public CableBoxes(ICoreServerAPI api) => sapi = api;

        IBlockAccessor Ba => sapi.World.BlockAccessor;
        bool Loaded(BlockPos p) => Ba.GetChunkAtBlockPos(p) != null;
        /// <summary>What is in there, if goods may go in and out of it by themselves: nobody opens a barrel that is sealed.</summary>
        InventoryBase Open(BlockPos p) => Ba.GetBlockEntity(p) is IBlockEntityContainer box and not BlockEntityBarrel { Sealed: true } ? box.Inventory as InventoryBase : null;
        Box Of(BlockPos p) { if (!all.TryGetValue(p, out var b)) { b = all[p.Copy()] = new Box { Pos = p.Copy() }; if (Loaded(p)) Look(b); else b.Away = true; } return b; }

        /// <summary>A post works with this box. It goes into the book while somebody is near enough to see it, or nobody would know later what is in it and what fits.</summary>
        public void Know(BlockPos p) { if (p != null && Loaded(p)) Of(p); }

        // ------------------------------------------------------------ which box

        /// <summary>The box a post works with: behind a chute or on top of it, under the rope for a tipping post. What it was before, as long as nobody is near enough to see it.</summary>
        public static BlockPos Find(IWorldAccessor world, BlockPos post, Cable line, double at, BlockPos before, out bool foreign)
        {
            var ba = world.BlockAccessor; foreign = false; if (ba.GetBlock(post) is not BlockCablePost kind) return before; bool Away(BlockPos c) => ba.GetChunkAtBlockPos(c) == null; bool Is(BlockPos c) => ba.GetBlockEntity(c) is IBlockEntityContainer; BlockPos found = null;
            if (!kind.Tips) foreach (var c in new[] { post.AddCopy(kind.Behind), post.UpCopy() }) { if (Away(c)) return before; if (found == null && Is(c)) found = c; }
            else if (line != null)
            {
                var over = line.Place(at, out _); int x = (int)Math.Floor(over.X), z = (int)Math.Floor(over.Z);
                for (int y = (int)Math.Floor(over.Y - .5); y > over.Y - 8 && found == null; y--) { var c = new BlockPos(x, y, z, 0); if (Away(c)) return before; if (Is(c)) found = c; else if (ba.GetBlock(c).GetCollisionBoxes(ba, c) is { Length: > 0 }) break; }
            }
            if (found != null && !SameLand(world, post, found)) { foreign = true; return null; } return found;
        }

        /// <summary>A box on somebody's land only works with posts on the same land: whoever built those was allowed to be there.</summary>
        static bool SameLand(IWorldAccessor world, BlockPos post, BlockPos box)
        {
            if (world.Claims?.Get(box) is not { Length: > 0 } theirs) return true; var here = world.Claims.Get(post) ?? Array.Empty<LandClaim>();
            return theirs.All(c => c.AllowUseEveryone || here.Any(h => ReferenceEquals(h, c) || !string.IsNullOrEmpty(c.OwnedByPlayerUid) && h.OwnedByPlayerUid == c.OwnedByPlayerUid || c.OwnedByPlayerGroupUid != 0 && h.OwnedByPlayerGroupUid == c.OwnedByPlayerGroupUid));
        }

        // ------------------------------------------------------------ goods in and out

        /// <summary>Puts a stack to the others, as much of it as goes in. What does not stays in the stack. The game itself mixes them, so that old berries do not become fresh among new ones.</summary>
        public static bool Into(IWorldAccessor world, List<ItemStack> all, ItemStack s, int slots)
        {
            bool some = false; foreach (var o in all) { if (s.StackSize <= 0) return some; int room = o.Collectible.MaxStackSize - o.StackSize; if (room <= 0 || !o.Equals(world, s, GlobalConstants.IgnoredStackAttributes)) continue; var from = new DummySlot(s); if (from.TryPutInto(world, new DummySlot(o), Math.Min(room, s.StackSize)) > 0) some = true; if (from.Empty) s.StackSize = 0; }
            while (s.StackSize > 0 && all.Count < slots) { var part = s.Clone(); part.StackSize = Math.Min(s.StackSize, s.Collectible.MaxStackSize); s.StackSize -= part.StackSize; all.Add(part); some = true; } return some;
        }
        bool Into(List<ItemStack> list, ItemStack s, int slots) => Into(sapi.World, list, s, slots);
        static ItemStack Some(ItemStack of, int n) { var s = of.Clone(); s.StackSize = n; return s; }

        /// <summary>Fills goods up from a box, one stack after the other as an ordinary chute takes them, until no more goes in.</summary>
        public bool Take(BlockPos from, List<ItemStack> goods, int slots)
        {
            var b = Of(from); bool some = false;
            if (!b.Away)
            {
                if (Open(from) is not { } box) return false;
                for (int k = 0; k <= box.Count; k++) { if (box.GetAutoPullFromSlot(BlockFacing.DOWN) is not { Empty: false } slot) break; int n = slot.StackSize; var one = slot.Itemstack.Clone(); if (!Into(goods, one, slots)) break; slot.TakeOut(n - one.StackSize); slot.MarkDirty(); some = true; if (one.StackSize > 0) break; } return some;
            }
            if (b.Gives) while (b.Has.Count > 0)
            {
                var s = b.Has[0]; int n = s.StackSize; var one = s.Clone(); if (!Into(goods, one, slots)) break; int took = n - one.StackSize; some = true;
                // What has only arrived meanwhile was never in the real box: that much less is to come. The rest is owed.
                int owed = took; foreach (var d in b.Due) if (owed > 0 && d.Equals(sapi.World, s, GlobalConstants.IgnoredStackAttributes)) { int less = Math.Min(owed, d.StackSize); d.StackSize -= less; owed -= less; } b.Due.RemoveAll(d => d.StackSize <= 0);
                if (owed > 0) Into(b.Owed, Some(s, owed), 9999); s.StackSize -= took; if (s.StackSize > 0) break; b.Has.RemoveAt(0);
            }
            return some;
        }

        /// <summary>Empties goods into a box, as much as goes in.</summary>
        public bool Put(BlockPos into, List<ItemStack> goods)
        {
            var b = Of(into); bool some = false;
            if (!b.Away) return Open(into) is { } box && Fill(box, goods);
            foreach (var s in goods)
            {
                if (b.OneKind && b.Has.Count > 0 && !b.Has[0].Equals(sapi.World, s, GlobalConstants.IgnoredStackAttributes)) continue; int n = s.StackSize; if (!Into(b.Has, s, b.Slots)) continue; some = true;
                // What was taken from it before can simply stay there.
                int more = n - s.StackSize; foreach (var o in b.Owed) if (more > 0 && o.Equals(sapi.World, s, GlobalConstants.IgnoredStackAttributes)) { int less = Math.Min(more, o.StackSize); o.StackSize -= less; more -= less; } b.Owed.RemoveAll(o => o.StackSize <= 0);
                if (more > 0) Into(b.Due, Some(s, more), 9999);
            }
            return some;
        }

        bool Fill(InventoryBase box, List<ItemStack> goods)
        {
            bool some = false; foreach (var s in goods) { var from = new DummySlot(s); for (int k = 0; k <= box.Count && !from.Empty; k++) { if (box.GetAutoPushIntoSlot(BlockFacing.UP, from) is not { } slot || from.TryPutInto(sapi.World, slot, from.StackSize) <= 0) break; slot.MarkDirty(); some = true; } if (from.Empty) s.StackSize = 0; }
            goods.RemoveAll(s => s.StackSize <= 0); return some;
        }

        // ------------------------------------------------------------ near and away

        /// <summary>What is in the real box now.</summary>
        void Look(Box b)
        {
            b.Has.Clear(); (b.Gives, b.OneKind, b.Slots) = (false, false, 0); if (Open(b.Pos) is not { } box) return; b.Gives = box.GetAutoPullFromSlot(BlockFacing.DOWN) != null || box.Empty; b.OneKind = Ba.GetBlockEntity(b.Pos) is BlockEntityCrate; b.Slots = box is InventoryGeneric ? box.Count : 0;
            foreach (var s in box) if (!s.Empty) b.Has.Add(s.Itemstack.Clone());
        }

        /// <summary>A column of chunks is about to go. This is the last look into its boxes.</summary>
        public void Leaves(int cx, int cz) { foreach (var b in all.Values) if (!b.Away && b.Pos.X >> 5 == cx && b.Pos.Z >> 5 == cz) { Look(b); b.Away = true; } }

        /// <summary>Boxes that somebody has come near to get what they are due, and give what they owe.</summary>
        public void CameBack()
        {
            foreach (var b in all.Values)
            {
                if (!b.Away || !Loaded(b.Pos)) continue; b.Away = false; var box = Open(b.Pos);
                if (box != null) foreach (var o in b.Owed) foreach (var slot in box) { if (o.StackSize <= 0) break; if (slot.Empty || !slot.Itemstack.Equals(sapi.World, o, GlobalConstants.IgnoredStackAttributes)) continue; int n = Math.Min(o.StackSize, slot.StackSize); slot.TakeOut(n); slot.MarkDirty(); o.StackSize -= n; }
                b.Owed.Clear(); Arrive(b);
            }
        }

        /// <summary>What does not go in waits for room. Without the box it lies where that stood.</summary>
        void Arrive(Box b) { if (b.Due.Count == 0) return; if (Open(b.Pos) is { } box) { Fill(box, b.Due); return; } foreach (var s in b.Due) sapi.World.SpawnItemEntity(s, b.Pos.ToVec3d().Add(.5, .5, .5)); b.Due.Clear(); }

        /// <summary>Now and then: what waits for room, and boxes that no post works with any more.</summary>
        public void Tidy(HashSet<BlockPos> used) { foreach (var b in all.Values.ToList()) { if (!b.Away) Arrive(b); if (b.Due.Count == 0 && b.Owed.Count == 0 && !used.Contains(b.Pos)) all.Remove(b.Pos); } }

        // ------------------------------------------------------------ saving

        public List<CableBox> Save() => all.Values.Select(b => { if (!b.Away) Look(b); return new CableBox { X = b.Pos.X, Y = b.Pos.Y, Z = b.Pos.Z, Has = Write(b.Has), Owed = Write(b.Owed), Due = Write(b.Due), Slots = b.Slots, Gives = b.Gives, OneKind = b.OneKind }; }).ToList();
        public void Load(IEnumerable<CableBox> saved) { all.Clear(); foreach (var s in saved) { var b = new Box { Pos = new BlockPos(s.X, s.Y, s.Z, 0), Away = true, Has = Read(s.Has, sapi.World), Owed = Read(s.Owed, sapi.World), Due = Read(s.Due, sapi.World), Slots = s.Slots, Gives = s.Gives, OneKind = s.OneKind }; all[b.Pos] = b; } }

        public static List<ItemStack> Read(byte[] from, IWorldAccessor world) { var all = new List<ItemStack>(); if (from == null || from.Length == 0) return all; using var r = new BinaryReader(new MemoryStream(from)); int n = r.ReadInt32(); for (int i = 0; i < n; i++) { var s = new ItemStack(r); if (s.ResolveBlockOrItem(world)) all.Add(s); } return all; }
        public static byte[] Write(List<ItemStack> all) { if (all == null || all.Count == 0) return null; using var m = new MemoryStream(); using var w = new BinaryWriter(m); w.Write(all.Count); foreach (var s in all) s.ToBytes(w); return m.ToArray(); }
    }
}
