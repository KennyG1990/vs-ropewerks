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
        [ProtoMember(7)] public int Slots; [ProtoMember(8)] public bool Gives; [ProtoMember(9)] public bool OneKind; [ProtoMember(10)] public bool Shut;
    }

    /// <summary>
    /// The boxes that chutes and tipping posts work with, each of them once, however many posts stand at it. Where somebody is near, goods go in and out at once.
    /// Where nobody is, it is written down, and the real box gets it before anybody can open it.
    /// </summary>
    public sealed class CableBoxes
    {
        sealed class Box { public BlockPos Pos; public bool Away, Gives, OneKind, Shut; public int Slots; public List<ItemStack> Has = new(), Owed = new(), Due = new(); }
        readonly ICoreServerAPI sapi; readonly Dictionary<BlockPos, Box> all = new();
        public CableBoxes(ICoreServerAPI api) => sapi = api;

        IBlockAccessor Ba => sapi.World.BlockAccessor;
        bool Loaded(BlockPos p) => Ba.GetChunkAtBlockPos(p) != null;
        /// <summary>What is in there, if goods may go in and out of it by themselves: nobody opens a barrel that is sealed.</summary>
        InventoryBase Open(BlockPos p) => BoxAt(Ba, p) is IBlockEntityContainer box and not BlockEntityBarrel { Sealed: true } ? box.Inventory as InventoryBase : null;
        /// <summary>The box that a place belongs to: a trunk stands on two places and is one box. A chest that holds a share for every player is none, for nothing ever leaves it.</summary>
        public static BlockEntity BoxAt(IBlockAccessor ba, BlockPos p) => ba.GetBlock(p) is { Id: not 0 } b && b.GetBlockEntity<BlockEntity>(p) is { } be && be is IBlockEntityContainer { Inventory: not InventoryPerPlayer } ? be : null;
        Box Of(BlockPos p) { if (!all.TryGetValue(p, out var b)) { b = all[p.Copy()] = new Box { Pos = p.Copy() }; if (Loaded(p)) Look(b); else b.Away = true; } return b; }

        /// <summary>A post works with this box. It goes into the book while somebody is near enough to see it, or nobody would know later what is in it and what fits.</summary>
        public void Know(BlockPos p) { if (p != null && Loaded(p)) Of(p); }

        /// <summary>Something falls where nobody is. The game would lose it there, so it goes into the book and lies there when somebody comes.</summary>
        public void Falls(BlockPos at, ItemStack s) { if (s is { StackSize: > 0 }) Of(at).Due.Add(s); }

        // ------------------------------------------------------------ which box

        /// <summary>The box a post works with: behind a chute or on top of it, under the rope for a tipping post. What it was before, as long as nobody is near enough to see it. When there is one that it may not touch, it says why.</summary>
        public static BlockPos Find(IWorldAccessor world, BlockPos post, Cable line, double at, BlockPos before, out string why)
        {
            var ba = world.BlockAccessor; why = null; if (ba.GetBlock(post) is not BlockCablePost kind) return before; BlockPos found = null; bool Is(BlockPos c) { if (BoxAt(ba, c) is not { } box) return false; found = box.Pos.Copy(); return true; }
            // A trunk can stand with one half in land that is away. Then nobody can tell whose half the other one is.
            bool Away(BlockPos c) => ba.GetChunkAtBlockPos(c) == null || ba.GetBlock(c) is BlockMultiblock half && ba.GetChunkAtBlockPos(c.AddCopy(half.OffsetInv)) == null;
            if (!kind.Tips) foreach (var c in new[] { post.AddCopy(kind.Behind), post.UpCopy() }) { if (Away(c)) return before; if (found == null) Is(c); }
            else if (line != null)
            {
                var over = line.Place(at, out _); int x = (int)Math.Floor(over.X), z = (int)Math.Floor(over.Z);
                for (int y = (int)Math.Floor(over.Y - .5); y > over.Y - 8 && found == null; y--) { var c = new BlockPos(x, y, z, 0); if (Away(c)) return before; if (!Is(c) && ba.GetBlock(c).GetCollisionBoxes(ba, c) is { Length: > 0 }) break; }
            }
            if (found == null) return null; why = !SameLand(world, post, found) ? "foreign" : !HasKey(world, post, found) ? "locked" : null; return why == null ? found : null;
        }

        /// <summary>A locked box only works with a post that the same player or the same group has reinforced. Otherwise a chute would open every lock. A trunk has its lock where the box itself is, never on its other half.</summary>
        static bool HasKey(IWorldAccessor world, BlockPos post, BlockPos box)
        {
            var locks = world.Api.ModLoader.GetModSystem<ModSystemBlockReinforcement>(); if (locks?.GetReinforcment(box) is not { Locked: true } theirs) return true; if (locks.GetReinforcment(post) is not { } ours) return false;
            return theirs.GroupUid != 0 ? ours.GroupUid == theirs.GroupUid : !string.IsNullOrEmpty(theirs.PlayerUID) && ours.PlayerUID == theirs.PlayerUID;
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
                for (int k = 0; k <= box.Count; k++) { if (box.GetAutoPullFromSlot(BlockFacing.DOWN) is not { Empty: false } slot || !slot.CanTake()) break; int n = slot.StackSize; var one = slot.Itemstack.Clone(); if (!Into(goods, one, slots)) break; slot.TakeOut(n - one.StackSize); slot.MarkDirty(); some = true; if (one.StackSize > 0) break; } return some;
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
            // A trunk from a ruin only gives.
            if (b.Shut) return false;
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
            b.Has.Clear(); (b.Gives, b.OneKind, b.Shut, b.Slots) = (false, false, false, 0); if (Open(b.Pos) is not { } box) return; var be = Ba.GetBlockEntity(b.Pos); b.Gives = box.GetAutoPullFromSlot(BlockFacing.DOWN) is { Empty: false } first ? first.CanTake() : box.Empty && be is not BlockEntityBarrel; b.Shut = box.PutLocked; b.OneKind = be is BlockEntityCrate;
            // What a barrel holds as a liquid has a slot of its own, and no goods go in there.
            var dry = box.Where(s => s is not ItemSlotLiquidOnly).ToList(); b.Slots = box is InventoryGeneric ? dry.Count : 0; foreach (var s in dry) if (!s.Empty) b.Has.Add(s.Itemstack.Clone());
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

        public List<CableBox> Save() => all.Values.Select(b => { if (!b.Away) Look(b); return new CableBox { X = b.Pos.X, Y = b.Pos.Y, Z = b.Pos.Z, Has = Write(b.Has), Owed = Write(b.Owed), Due = Write(b.Due), Slots = b.Slots, Gives = b.Gives, OneKind = b.OneKind, Shut = b.Shut }; }).ToList();
        public void Load(IEnumerable<CableBox> saved) { all.Clear(); foreach (var s in saved) { var b = new Box { Pos = new BlockPos(s.X, s.Y, s.Z, 0), Away = true, Has = Read(s.Has, sapi.World), Owed = Read(s.Owed, sapi.World), Due = Read(s.Due, sapi.World), Slots = s.Slots, Gives = s.Gives, OneKind = s.OneKind, Shut = s.Shut }; all[b.Pos] = b; } }

        public static List<ItemStack> Read(byte[] from, IWorldAccessor world) { var all = new List<ItemStack>(); if (from == null || from.Length == 0) return all; using var r = new BinaryReader(new MemoryStream(from)); int n = r.ReadInt32(); for (int i = 0; i < n; i++) { var s = new ItemStack(r); if (s.ResolveBlockOrItem(world)) all.Add(s); } return all; }
        public static byte[] Write(List<ItemStack> all) { if (all == null || all.Count == 0) return null; using var m = new MemoryStream(); using var w = new BinaryWriter(m); w.Write(all.Count); foreach (var s in all) s.ToBytes(w); return m.ToArray(); }
    }
}
