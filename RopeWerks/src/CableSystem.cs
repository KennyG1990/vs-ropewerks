using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AtlasCore.Api;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace RopeWerks
{
    public enum CableAct { Clamp, Unclamp, Put, Take }

    /// <summary>What somebody does to a cableway: which one, where on the loop.</summary>
    [ProtoContract]
    public sealed class CableDeed { [ProtoMember(1)] public Guid Line; [ProtoMember(2)] public CableAct What; [ProtoMember(3)] public double At; [ProtoMember(4)] public bool All; }

    /// <summary>All of a cableway for those who can see it, or only how far it has gone round. Without a line it is gone.</summary>
    [ProtoContract]
    public sealed class CableNews { [ProtoMember(1)] public Guid Id; [ProtoMember(2)] public Cable Line; [ProtoMember(3)] public double Gone; [ProtoMember(4)] public double Speed; [ProtoMember(5)] public bool Moves; }

    [ProtoContract]
    public sealed class CableStore { [ProtoMember(1)] public List<Cable> Lines = new(); [ProtoMember(2)] public List<CableWaits> Waits = new(); }

    /// <summary>What was done for a post that nobody was near: goods that arrived there, or goods that were taken from the box beside it.</summary>
    [ProtoContract]
    public sealed class CableWaits { [ProtoMember(1)] public Guid Line; [ProtoMember(2)] public int X; [ProtoMember(3)] public int Y; [ProtoMember(4)] public int Z; [ProtoMember(5)] public bool Tips; [ProtoMember(6)] public byte[] Arrived; [ProtoMember(7)] public byte[] Box; [ProtoMember(8)] public byte[] Taken; }

    /// <summary>
    /// Server side of the cableways. One number a line moves, how far it has gone round. What the buckets do follows from it, also where nobody is near.
    /// </summary>
    public sealed class CableSystem : ModSystem
    {
        ICoreServerAPI sapi; IServerNetworkChannel net; readonly Dictionary<Guid, Run> lines = new();
        /// <summary>How far from the rope a chute or a tipping post may stand, to the side and upwards or downwards.</summary>
        public const double Beside = 1.3, Above = 2.6;
        public const int Slots = 4, Often = 100;

        /// <summary>What the server knows of a line besides: its posts, and where a bucket would touch something.</summary>
        sealed class Run
        {
            public Cable Line; public readonly List<Post> Posts = new(); public double Told; public int Check; public bool Whole; public List<(double From, double To)> Blocked = new(), Finding = new(); public bool Dirty = true; public long News, Peek;
        }
        /// <summary>A chute that fills or a post that tips, and its place on the loop. While its chunk is away, what is in its box is known from the last look, and what was taken is owed.</summary>
        sealed class Post { public BlockPos Pos; public bool Tips; public double At; public List<ItemStack> Arrived = new(), Box = new(), Taken = new(); public bool Away; }

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        public override double ExecuteOrder() => .55;
        public IEnumerable<Cable> Lines => lines.Values.Select(r => r.Line);
        public Cable LineAt(BlockPos stand) => lines.Values.FirstOrDefault(r => r.Line.Stands.Any(s => CellOf(s).Equals(stand)))?.Line;
        public static BlockPos CellOf(Vec3d stand) => new((int)Math.Floor(stand.X), (int)Math.Floor(stand.Y), (int)Math.Floor(stand.Z), 0);

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api; if (RopeSystem.Rests(api)) return; net = api.Network.GetChannel("ropewerks").SetMessageHandler<CableDeed>(Do);
            api.Event.SaveGameLoaded += Load; api.Event.GameWorldSave += Save; api.Event.RegisterGameTickListener(Tick, Often);
            api.Event.DidPlaceBlock += (_, _, sel, _) => Changed(sel?.Position); api.Event.DidBreakBlock += (_, _, sel) => Changed(sel?.Position);
            api.Event.PlayerNowPlaying += p => { foreach (var r in lines.Values) net.SendPacket(new CableNews { Id = r.Line.Id, Line = r.Line }, p); };
        }

        // ------------------------------------------------------------ building it and taking it down

        /// <summary>Puts a rope over these stands. Null when it hangs, otherwise why not.</summary>
        public string Lay(IServerPlayer by, IReadOnlyList<BlockPos> cells, ItemSlot slot)
        {
            if (slot?.Itemstack?.Collectible is not ItemCoil coil || coil.Ladder) return "cable-no-coil"; if (cells.Count < 2) return "cable-second-wheel";
            if (cells.Any(p => LineAt(p) != null)) return "cable-taken"; if (sapi.ObjectCache.TryGetValue("atlasphysics.api", out var raw) && raw is IAtlasPhysicsApi atlas && cells.Any(p => atlas.TryFindAboard(p, out _, out _))) return "cable-aboard"; var stands = cells.Select(p => StandAt(sapi.World.BlockAccessor, p)).ToList(); if (stands.Any(s => s == null)) return "cable-second-wheel";
            var spec = coil.SpecOf(slot.Itemstack); int strands = ItemCoil.StrandsOf(slot.Itemstack); double takes = Cable.Takes(stands), have = 0;
            bool Same(ItemSlot s) => s?.Itemstack?.Collectible == coil && ItemCoil.StrandsOf(s.Itemstack) == strands && ItemCoil.RopeOf(s.Itemstack) == null;
            var coils = new List<ItemSlot> { slot }; foreach (var name in new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName }) if (by.InventoryManager.GetOwnInventory(name) is { } inv) foreach (var s in inv) if (s != slot && Same(s)) coils.Add(s);
            coils.RemoveAll(s => !Same(s)); foreach (var s in coils) have += ItemCoil.LengthOf(s.Itemstack) * s.Itemstack.StackSize; bool free = by.WorldData.CurrentGameMode == EnumGameMode.Creative;
            if (!free && have < takes) { by.SendIngameError("ropewerks-cable-short", Lang.GetL(by.LanguageCode, "ropewerks:cable-short", takes.ToString("0"), have.ToString("0"))); return ""; }
            double left = free ? 0 : takes; foreach (var s in coils)
            {
                while (left > .001 && s.Itemstack != null)
                {
                    double l = ItemCoil.LengthOf(s.Itemstack); s.TakeOut(1); left -= l; if (left < -.05) { var rest = coil.Roll(-left, strands); if (s.Empty) s.Itemstack = rest; else if (!by.InventoryManager.TryGiveItemstack(rest)) sapi.World.SpawnItemEntity(rest, by.Entity.Pos.XYZ); }
                    s.MarkDirty();
                }
            }
            var line = new Cable { Id = Guid.NewGuid(), Kind = coil.Code.ToString(), Strands = strands, KgPerBlock = spec.KgPerBlock, Breaks = spec.Breaks, Thickness = spec.Thickness, Texture = spec.Texture, Rope = free ? 0 : takes }; line.SetStands(stands);
            var run = lines[line.Id] = new Run { Line = line }; FindPosts(run); Tell(run); sapi.World.PlaySoundAt(new AssetLocation("game:sounds/effect/ropestretch"), stands[0].X, stands[0].Y, stands[0].Z); return null;
        }

        /// <summary>The middle of the rope over a wheel or a saddle.</summary>
        public static Vec3d StandAt(IBlockAccessor ba, BlockPos p) => ba.GetBlock(p) switch { BlockCableWheel => new Vec3d(p.X + .5, p.Y + BlockCableWheel.High, p.Z + .5), BlockCableSaddle => new Vec3d(p.X + .5, p.Y + BlockCableSaddle.High, p.Z + .5), _ => null };

        /// <summary>Takes a line down. Rope and buckets go to whoever does it, or fall where they are.</summary>
        public void TakeDown(Cable line, IServerPlayer to = null)
        {
            if (!lines.Remove(line.Id, out var run)) return; void Give(ItemStack s, Vec3d at) { if (s == null) return; if (to == null || !to.InventoryManager.TryGiveItemstack(s, true)) sapi.World.SpawnItemEntity(s, at); }
            foreach (var b in line.Buckets) { var at = line.Place(line.Now(b), out _).Add(0, -.8, 0); Give(BucketItem(), at); foreach (var s in Read(b.Goods)) Give(s, at); }
            foreach (var p in run.Posts) foreach (var s in p.Arrived) Give(s, p.Pos.ToVec3d().Add(.5, .5, .5));
            if (line.Rope > .5 && sapi.World.GetItem(new AssetLocation(line.Kind)) is ItemCoil coil) for (double left = line.Rope; left > .05; left -= ItemCoil.Longest) Give(coil.Roll(Math.Min(left, ItemCoil.Longest), line.Strands), line.Stands[0].AddCopy(0, .2, 0));
            net.BroadcastPacket(new CableNews { Id = line.Id });
        }

        ItemStack BucketItem() => sapi.World.GetItem(new AssetLocation("ropewerks:cablebucket")) is { } i ? new ItemStack(i) : null;

        /// <summary>A wheel is gone, and the line comes down with it. Without a saddle the rope hangs from its neighbours.</summary>
        public void StandGone(BlockPos p)
        {
            if (LineAt(p) is not { } line) return; int at = Array.FindIndex(line.Stands, s => CellOf(s).Equals(p)); if (at <= 0 || at >= line.Stands.Length - 1) { TakeDown(line); return; }
            var run = lines[line.Id]; double was = line.Loop; line.SetStands(line.Stands.Where((_, i) => i != at).ToList()); double share = line.Loop / was; line.Gone *= share; foreach (var b in line.Buckets) b.At *= share; line.Weigh(); FindPosts(run); Tell(run);
        }

        /// <summary>A post was built or taken away: look again which lines go past it.</summary>
        public void PostsChanged(BlockPos p) { foreach (var r in lines.Values) if (r.Line.Nearest(p.ToVec3d().Add(.5, .5, .5), out double away) >= 0 && away < 5) FindPosts(r); }

        /// <summary>Where a chute lets go of goods, or where a post takes hold of a bucket.</summary>
        static Vec3d Reach(BlockPos p) => p.ToVec3d().Add(.5, .5, .5);

        void FindPosts(Run r)
        {
            r.Finding.Clear(); r.Check = 0; r.Whole = false; var old = r.Posts.ToList(); r.Posts.Clear(); var ba = sapi.World.BlockAccessor; var line = r.Line; double w1 = line.Weight(false), w2 = line.Weight(true); var seen = new HashSet<BlockPos>();
            foreach (var p in line.Pieces)
            {
                double sag = line.Sag(p, p.Back ? w2 : w1); int n = Math.Max(2, (int)Math.Ceiling(p.Length)); for (int i = 0; i <= n; i++)
                {
                    var at = Cable.Place(p, p.Length * i / n, sag, out _); int bx = (int)Math.Floor(at.X), by = (int)Math.Floor(at.Y), bz = (int)Math.Floor(at.Z);
                    for (int x = bx - 2; x <= bx + 2; x++) for (int z = bz - 2; z <= bz + 2; z++) for (int y = by - 3; y <= by + 3; y++) { var c = new BlockPos(x, y, z, 0); if (seen.Contains(c) || ba.GetBlock(c) is not BlockCablePost post) continue; seen.Add(c); double u = line.Nearest(Reach(c), out _); var q = line.Place(u, out _); var to = Reach(c); double side = Math.Sqrt((q.X - to.X) * (q.X - to.X) + (q.Z - to.Z) * (q.Z - to.Z)); if (side > Beside || Math.Abs(q.Y - to.Y) > Above) continue; var was = old.FirstOrDefault(o => o.Pos.Equals(c)); var now = was ?? new Post { Pos = c, Tips = post.Tips }; now.At = u; r.Posts.Add(now); }
                }
            }
            // A post in a chunk that is away has not gone.
            foreach (var o in old) if (!r.Posts.Contains(o) && ba.GetChunkAtBlockPos(o.Pos) == null) r.Posts.Add(o); else if (!r.Posts.Contains(o)) foreach (var s in o.Arrived) sapi.World.SpawnItemEntity(s, Reach(o.Pos));
        }

        // ------------------------------------------------------------ turning

        void Tick(float dt) { foreach (var r in lines.Values.ToList()) Step(r, Math.Min(dt, .5)); }

        /// <summary>For checks: lets time go by for one line without waiting for it.</summary>
        public void Step(Cable line, double dt) { if (lines.TryGetValue(line.Id, out var r)) Step(r, dt); }

        CablePower Shaft(Cable line, int stand) => sapi.World.BlockAccessor.GetBlockEntity(CellOf(line.Stands[stand]))?.GetBehavior<CablePower>();

        void Step(Run r, double dt)
        {
            var line = r.Line; if (line.Gear != 0) line.Weigh(); string stuck = ""; bool changed = false; long now = sapi.World.ElapsedMilliseconds;
            // What is in the boxes is looked at now and then, so that it is known when their chunks go.
            if (now >= r.Peek) { r.Peek = now + 2000; foreach (var p in r.Posts) CameBack(r, p); } if (line.Gear != 0) Look(r);
            var a = Shaft(line, 0); var b = Shaft(line, line.Stands.Length - 1); var shaft = a is { Joined: true } ? a : b is { Joined: true } ? b : null; bool near = a != null && b != null; if (shaft != null && line.DrivenAtScrew != (shaft == b)) { line.DrivenAtScrew = shaft == b; changed = true; }
            foreach (var idle in new[] { a, b }) if (idle != null && idle != shaft) idle.Pull = 0;
            if (line.Gear == 0) { line.Speed = 0; if (shaft != null) shaft.Pull = 0; }
            else if (Touches(r) is { } at) { line.Speed = 0; stuck = $"ground {at.X:0} {at.Y:0} {at.Z:0}"; if (shaft != null) shaft.Pull = line.Holds(line.Gear) * .9; }
            else if (near || shaft != null)
            {
                double needs = line.Needs(line.Gear), holds = line.Holds(line.Gear);
                if (shaft != null)
                {
                    // The rope goes as fast as the wheel, or the wheel slips under it and rubs as hard as it can.
                    if (Math.Abs(needs) > holds) { line.Speed = 0; stuck = "slips"; shaft.Pull = holds * .9; } else { shaft.Pull = needs; line.Speed = shaft.Runs * line.Gear; if (shaft.Runs < .02) stuck = "shaft"; }
                }
                else if (needs >= 0) { line.Speed = 0; stuck = "no-shaft"; }
                else { double all = line.Loop * line.KgPerBlock + line.Buckets.Sum(q => Cable.Empty + q.Kg); line.Speed = line.Gear * Math.Min(Cable.Governed, Math.Abs(line.Speed) + -needs / Math.Max(50, all) * dt); }
                if (line.Most(out int where) > line.Breaks) { Part(line, where); return; }
            }
            // Far from everybody it goes on as it went.
            if (line.Speed != 0) { double before = line.Gone; line.Gone += line.Speed * dt; changed |= Pass(r, before, line.Gone); double loop = line.Loop; if (Math.Abs(line.Gone) > 64 * loop) line.Gone = Math.IEEERemainder(line.Gone, loop); }
            if (stuck != line.Stuck) { line.Stuck = stuck; changed = true; }
            if (changed || r.Dirty) Tell(r); else if (Math.Abs(line.Speed - r.Told) > .02 || line.Speed != 0 && sapi.World.ElapsedMilliseconds - r.News > 2000) { r.Told = line.Speed; r.News = sapi.World.ElapsedMilliseconds; net.BroadcastPacket(new CableNews { Id = line.Id, Moves = true, Gone = line.Gone, Speed = line.Speed }); }
        }

        void Tell(Run r) { r.Dirty = false; r.Told = r.Line.Speed; r.News = sapi.World.ElapsedMilliseconds; net.BroadcastPacket(new CableNews { Id = r.Line.Id, Line = r.Line }); }

        void Part(Cable line, int where)
        {
            var at = line.Stands[where]; sapi.World.PlaySoundAt(new AssetLocation("game:sounds/effect/roperip"), at.X, at.Y, at.Z, null, true, 48); TakeDown(line);
        }

        // ------------------------------------------------------------ what a bucket would touch

        const double Each = .5;

        /// <summary>Looks along the line where a bucket would not get through: all of it before it starts, then a little at a time. What people build or break is looked at when they do it.</summary>
        void Look(Run r)
        {
            var line = r.Line; if (line.Buckets.Count == 0) return; double loop = line.Loop;
            for (int i = r.Whole ? 5 : int.MaxValue; i > 0; i--)
            {
                double u = r.Check++ * Each; if (u >= loop) { (r.Blocked, r.Finding, r.Check, r.Whole) = (r.Finding, new(), 0, true); return; }
                if (Free(r, u)) continue; if (r.Finding.Count > 0 && r.Finding[^1].To >= u - Each * 1.01) r.Finding[^1] = (r.Finding[^1].From, u); else r.Finding.Add((u, u));
            }
        }

        /// <summary>Whether a bucket gets through here.</summary>
        bool Free(Run r, double u)
        {
            var line = r.Line; var ba = sapi.World.BlockAccessor; var p = line.On(u); var q = Cable.Place(p, u - p.Start, line.Sag(p, line.Weight(p.Back)), out _); int x = (int)Math.Floor(q.X), z = (int)Math.Floor(q.Z); spot.Set(x, (int)Math.Floor(q.Y), z);
            if (ba.GetChunkAtBlockPos(spot) == null) return !r.Blocked.Any(b => u >= b.From && u <= b.To);
            for (int y = (int)Math.Floor(q.Y - Cable.Deep); y < q.Y - .15; y++)
            {
                spot.Set(x, y, z); var b = ba.GetBlock(spot); if (b.Id == 0 || b is BlockCableWheel or BlockCableSaddle or BlockCablePost) continue;
                foreach (var box in b.GetCollisionBoxes(ba, spot) ?? Array.Empty<Cuboidf>()) if (box != null && q.X > x + box.X1 && q.X < x + box.X2 && q.Z > z + box.Z1 && q.Z < z + box.Z2 && y + box.Y2 > q.Y - Cable.Deep && y + box.Y1 < q.Y) return false;
            }
            return true;
        }
        readonly BlockPos spot = new(0);

        /// <summary>Somebody has built or broken something. If it was in the way of a line, that place is looked at now.</summary>
        void Changed(BlockPos at)
        {
            if (at == null) return; var mid = at.ToVec3d().Add(.5, .5, .5); foreach (var r in lines.Values)
            {
                var s = r.Line.Stands; if (r.Line.Gear == 0 || mid.X < s.Min(p => p.X) - 3 || mid.X > s.Max(p => p.X) + 3 || mid.Z < s.Min(p => p.Z) - 3 || mid.Z > s.Max(p => p.Z) + 3) continue; double u = r.Line.Nearest(mid.AddCopy(0, .7, 0), out double away); if (away > 3) continue;
                r.Blocked.RemoveAll(b => b.To > u - 2.5 && b.From < u + 2.5); for (double v = Math.Max(0, u - 2.5); v < Math.Min(r.Line.Loop, u + 2.5); v += Each) if (!Free(r, v)) r.Blocked.Add((v, v));
            }
        }

        Vec3d Touches(Run r)
        {
            if (r.Blocked.Count == 0) return null; foreach (var b in r.Line.Buckets) { double u = r.Line.Now(b); foreach (var (from, to) in r.Blocked) if (u >= from - .3 && u <= to + .3) { bool leaves = r.Line.Gear > 0 ? u > to : u < from; if (!leaves) return r.Line.Place(u, out _); } } return null;
        }

        // ------------------------------------------------------------ goods

        public static List<ItemStack> Read(byte[] from, IWorldAccessor world) { var all = new List<ItemStack>(); if (from == null || from.Length == 0) return all; using var r = new BinaryReader(new MemoryStream(from)); int n = r.ReadInt32(); for (int i = 0; i < n; i++) { var s = new ItemStack(r); if (s.ResolveBlockOrItem(world)) all.Add(s); } return all; }
        List<ItemStack> Read(byte[] from) => Read(from, sapi.World);
        public static byte[] Write(List<ItemStack> all) { if (all == null || all.Count == 0) return null; using var m = new MemoryStream(); using var w = new BinaryWriter(m); w.Write(all.Count); foreach (var s in all) s.ToBytes(w); return m.ToArray(); }
        /// <summary>What goods weigh, by the same rule as in a box aboard a ship.</summary>
        static double KgOf(IEnumerable<ItemStack> all) => all.Sum(AtlasCore.Physics.Weights.StackCargoKg);

        /// <summary>Puts a stack to the others, as much of it as goes in. What does not stays in the stack.</summary>
        bool Into(List<ItemStack> all, ItemStack s, int slots)
        {
            bool some = false; foreach (var o in all) { if (s.StackSize <= 0) return some; int room = o.Collectible.MaxStackSize - o.StackSize; if (room <= 0 || !o.Equals(sapi.World, s, GlobalConstants.IgnoredStackAttributes)) continue; int n = Math.Min(room, s.StackSize); o.StackSize += n; s.StackSize -= n; some = true; }
            while (s.StackSize > 0 && all.Count < slots) { var part = s.Clone(); part.StackSize = Math.Min(s.StackSize, s.Collectible.MaxStackSize); s.StackSize -= part.StackSize; all.Add(part); some = true; } return some;
        }

        void Fill(Cable line, CableBucket b, List<ItemStack> goods) { line.Weigh(); goods.RemoveAll(s => s.StackSize <= 0); b.Goods = Write(goods); b.Kg = KgOf(goods); }

        /// <summary>The box that a post works with: behind a chute, below a tipping post.</summary>
        IInventory BoxOf(Post p)
        {
            var ba = sapi.World.BlockAccessor; IInventory In(BlockPos c) => ba.GetBlockEntity(c) is IBlockEntityContainer box ? box.Inventory : null; if (ba.GetBlock(p.Pos) is not BlockCablePost post) return null;
            if (!p.Tips) return In(p.Pos.AddCopy(post.Behind)) ?? In(p.Pos.UpCopy()); var at = lines.Values.FirstOrDefault(r => r.Posts.Contains(p))?.Line is { } line ? line.Place(p.At, out _) : Reach(p.Pos); int x = (int)Math.Floor(at.X), z = (int)Math.Floor(at.Z);
            for (int y = (int)Math.Floor(at.Y - .5); y > at.Y - 8; y--) { var c = new BlockPos(x, y, z, 0); if (In(c) is { } inv) return inv; if (ba.GetBlock(c).GetCollisionBoxes(ba, c) is { Length: > 0 }) return null; } return null;
        }

        bool IsAway(Post p) => sapi.World.BlockAccessor.GetChunkAtBlockPos(p.Pos) == null;

        /// <summary>The loop has moved from one place to another. Which buckets went past a post on the way?</summary>
        bool Pass(Run r, double before, double after)
        {
            var line = r.Line; if (r.Posts.Count == 0 || line.Buckets.Count == 0) return false; double loop = line.Loop, moved = after - before; bool some = false;
            foreach (var p in r.Posts)
            {
                foreach (var b in line.Buckets)
                {
                    double from = p.At - line.Around(b.At + before); from = moved >= 0 ? (from % loop + loop) % loop : -((-from % loop + loop) % loop); if (moved >= 0 ? from <= 0 || from > moved : from >= 0 || from < moved) continue;
                    if (p.Tips ? Tip(line, p, b) : Load(line, p, b)) some = true;
                }
            }
            return some;
        }

        bool Tip(Cable line, Post p, CableBucket b)
        {
            var goods = Read(b.Goods); if (goods.Count == 0) return false; if (p.Away) { p.Arrived.AddRange(goods); Fill(line, b, new()); return true; }
            var box = BoxOf(p); if (box == null) return false; bool some = false; foreach (var s in goods) some |= Drop(box, s); if (some) Fill(line, b, goods); return some;
        }

        bool Drop(IInventory box, ItemStack s)
        {
            bool some = false; var from = new DummySlot(s); for (int k = 0; k < box.Count && from.StackSize > 0; k++) { var best = box.GetBestSuitedSlot(from, null, new List<ItemSlot>()); if (best?.slot == null) break; int n = from.TryPutInto(sapi.World, best.slot, from.StackSize); if (n <= 0) break; best.slot.MarkDirty(); some = true; } if (from.Empty) s.StackSize = 0; return some;
        }

        bool Load(Cable line, Post p, CableBucket b)
        {
            var goods = Read(b.Goods); bool some = false;
            if (p.Away) { foreach (var s in p.Box) { int n = s.StackSize; var one = s.Clone(); if (!Into(goods, one, Slots)) continue; int took = n - one.StackSize; s.StackSize -= took; var note = s.Clone(); note.StackSize = took; Into(p.Taken, note, 999); some = true; } p.Box.RemoveAll(s => s.StackSize <= 0); }
            else if (BoxOf(p) is { } box) foreach (var slot in box) { if (slot.Empty) continue; int n = slot.StackSize; var one = slot.Itemstack.Clone(); if (!Into(goods, one, Slots)) continue; slot.TakeOut(n - one.StackSize); slot.MarkDirty(); some = true; }
            if (some) Fill(line, b, goods); return some;
        }

        /// <summary>Its chunk has gone, or is there again. Then what happened meanwhile happens to the real box.</summary>
        void CameBack(Run r, Post p)
        {
            bool away = IsAway(p); if (away == p.Away) { if (!away) Remember(p); return; } p.Away = away; if (away) return; var box = BoxOf(p);
            foreach (var t in p.Taken) { if (box == null) break; foreach (var slot in box) { if (t.StackSize <= 0) break; if (slot.Empty || !slot.Itemstack.Equals(sapi.World, t, GlobalConstants.IgnoredStackAttributes)) continue; int n = Math.Min(t.StackSize, slot.StackSize); slot.TakeOut(n); slot.MarkDirty(); t.StackSize -= n; } } p.Taken.Clear();
            foreach (var s in p.Arrived) if (box != null) Drop(box, s); p.Arrived.RemoveAll(s => s.StackSize <= 0);
        }

        void Remember(Post p)
        {
            if (p.Arrived.Count > 0 && BoxOf(p) is { } to) { foreach (var s in p.Arrived) Drop(to, s); p.Arrived.RemoveAll(s => s.StackSize <= 0); }
            if (!p.Tips) p.Box = BoxOf(p) is { } box ? box.Where(s => !s.Empty).Select(s => s.Itemstack.Clone()).ToList() : new();
        }

        // ------------------------------------------------------------ hands

        void Do(IServerPlayer by, CableDeed m)
        {
            if (by.Entity?.Alive != true || !lines.TryGetValue(m.Line, out var r) || !double.IsFinite(m.At)) return; var line = r.Line; var at = line.Place(m.At, out _); var slot = by.InventoryManager.ActiveHotbarSlot; void Tell(string key) => by.SendIngameError("ropewerks-" + key, Lang.GetL(by.LanguageCode, "ropewerks:" + key));
            if (at.DistanceTo(by.Entity.Pos.XYZ.Add(0, by.Entity.LocalEyePos.Y, 0)) > RopeSystem.Reach + 2 || !sapi.World.Claims.TryAccess(by, CellOf(at), EnumBlockAccessFlags.Use)) return; double Far(CableBucket b) { double d = Math.Abs(line.Now(b) - line.Around(m.At)); return Math.Min(d, line.Loop - d); }
            if (m.What == CableAct.Clamp)
            {
                if (slot?.Itemstack?.Collectible.Code.Path != "cablebucket") return; if (line.Buckets.Any(b => Far(b) < Cable.Closest)) { Tell("cable-too-close"); return; }
                line.Buckets.Add(new CableBucket { At = line.Around(m.At - line.Gone) }); line.Weigh(); if (by.WorldData.CurrentGameMode != EnumGameMode.Creative) { slot.TakeOut(1); slot.MarkDirty(); } r.Dirty = true; return;
            }
            var near = line.Buckets.OrderBy(Far).FirstOrDefault(); if (near == null || Far(near) > 1.5) return; var goods = Read(near.Goods);
            switch (m.What)
            {
                case CableAct.Unclamp:
                    line.Buckets.Remove(near); line.Weigh(); foreach (var s in goods.Append(BucketItem())) if (s != null && !by.InventoryManager.TryGiveItemstack(s, true)) sapi.World.SpawnItemEntity(s, by.Entity.Pos.XYZ); r.Dirty = true; break;
                case CableAct.Put when slot is { Empty: false }:
                    var give = slot.Itemstack.Clone(); if (!m.All) give.StackSize = 1; int had = give.StackSize; if (!Into(goods, give, Slots)) { Tell("cable-bucket-full"); return; } slot.TakeOut(had - give.StackSize); slot.MarkDirty(); Fill(line, near, goods); r.Dirty = true; break;
                case CableAct.Take when goods.Count > 0:
                    var last = goods[^1]; goods.RemoveAt(goods.Count - 1); if (!by.InventoryManager.TryGiveItemstack(last, true)) sapi.World.SpawnItemEntity(last, by.Entity.Pos.XYZ); Fill(line, near, goods); r.Dirty = true; break;
            }
        }

        /// <summary>The lever at a wheel, and the screw.</summary>
        public void Lever(Cable line, int gear) { line.Gear = Math.Clamp(gear, -1, 1); if (lines.TryGetValue(line.Id, out var r)) r.Dirty = true; }
        public void Screw(Cable line, int notch) { line.Notch = Math.Clamp(notch, 0, Cable.Pulls.Length - 1); if (lines.TryGetValue(line.Id, out var r)) { FindPosts(r); r.Dirty = true; } }

        // ------------------------------------------------------------ saving

        void Save()
        {
            var all = new CableStore(); foreach (var r in lines.Values) { all.Lines.Add(r.Line); foreach (var p in r.Posts) if (p.Away || p.Arrived.Count > 0) all.Waits.Add(new CableWaits { Line = r.Line.Id, X = p.Pos.X, Y = p.Pos.Y, Z = p.Pos.Z, Tips = p.Tips, Arrived = Write(p.Arrived), Box = Write(p.Box), Taken = Write(p.Taken) }); else all.Waits.Add(new CableWaits { Line = r.Line.Id, X = p.Pos.X, Y = p.Pos.Y, Z = p.Pos.Z, Tips = p.Tips, Box = Write(p.Box) }); }
            sapi.WorldManager.SaveGame.StoreData("ropewerks.cables", SerializerUtil.Serialize(all));
        }

        void Load()
        {
            lines.Clear(); if (sapi.WorldManager.SaveGame.GetData("ropewerks.cables") is not { Length: > 0 } data) return; CableStore all; try { all = SerializerUtil.Deserialize<CableStore>(data); } catch (Exception e) { sapi.Logger.Error("[ropewerks] The cableways in this save cannot be read: " + e.Message); return; }
            foreach (var line in all.Lines) if (line.Stands.Length > 1) { var r = lines[line.Id] = new Run { Line = line }; foreach (var w in all.Waits.Where(w => w.Line == line.Id)) { var p = new Post { Pos = new BlockPos(w.X, w.Y, w.Z, 0), Tips = w.Tips, Away = true, Arrived = Read(w.Arrived), Box = Read(w.Box), Taken = Read(w.Taken) }; p.At = line.Nearest(Reach(p.Pos), out _); r.Posts.Add(p); } }
        }
    }
}
