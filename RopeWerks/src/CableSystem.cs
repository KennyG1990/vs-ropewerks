using System;
using System.Collections.Generic;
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

    /// <summary>All of a cableway for those who are near, or only how far it has gone round, or only one bucket (counted from 1). With nothing in it the line is gone.</summary>
    [ProtoContract]
    public sealed class CableNews { [ProtoMember(1)] public Guid Id; [ProtoMember(2)] public Cable Line; [ProtoMember(3)] public double Gone; [ProtoMember(4)] public double Speed; [ProtoMember(5)] public bool Moves; [ProtoMember(6)] public int Which; [ProtoMember(7)] public CableBucket Bucket; }

    [ProtoContract]
    public sealed class CableStore { [ProtoMember(1)] public List<Cable> Lines = new(); [ProtoMember(3)] public List<CablePostSaved> Posts = new(); [ProtoMember(4)] public List<CableBox> Boxes = new(); }

    /// <summary>A chute or a tipping post at a line, and the box it works with.</summary>
    [ProtoContract]
    public sealed class CablePostSaved { [ProtoMember(1)] public Guid Line; [ProtoMember(2)] public int X; [ProtoMember(3)] public int Y; [ProtoMember(4)] public int Z; [ProtoMember(5)] public bool Tips; [ProtoMember(6)] public int[] Box; }

    /// <summary>
    /// Server side of the cableways. One number a line moves, how far it has gone round. What the buckets do follows from it, also where nobody is near.
    /// </summary>
    public sealed class CableSystem : ModSystem
    {
        ICoreServerAPI sapi; IServerNetworkChannel net; readonly Dictionary<Guid, Run> lines = new(); CableBoxes boxes; long tidy;
        /// <summary>How far from the rope a chute or a tipping post may stand, to the side and upwards or downwards.</summary>
        public const double Beside = 1.3, Above = 2.6;
        public const int Slots = 4, Often = 100;
        /// <summary>So near to a line one gets to hear of it, in blocks.</summary>
        const double Heard = 320;

        /// <summary>What the server knows of a line besides: its posts, where a bucket would touch something, who gets to hear of it, and which buckets were filled or emptied since they last did.</summary>
        sealed class Run
        {
            public Cable Line; public readonly List<Post> Posts = new(); public double Told; public int Check; public bool Whole; public readonly HashSet<(int X, int Z)> Came = new(); public List<(double From, double To)> Blocked = new(), Finding = new(); public bool Dirty = true; public long News, Peek; public readonly HashSet<string> Hear = new(); public readonly HashSet<int> Changed = new();
        }
        /// <summary>A chute that fills or a post that tips, its place on the loop, and its box.</summary>
        sealed class Post { public BlockPos Pos, Box; public bool Tips; public double At; }

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        public override double ExecuteOrder() => .55;
        public IEnumerable<Cable> Lines => lines.Values.Select(r => r.Line);
        public Cable LineAt(BlockPos stand) => lines.Values.FirstOrDefault(r => r.Line.Stands.Any(s => CellOf(s).Equals(stand)))?.Line;
        public static BlockPos CellOf(Vec3d stand) => new((int)Math.Floor(stand.X), (int)Math.Floor(stand.Y), (int)Math.Floor(stand.Z), 0);

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api; boxes = new CableBoxes(api); if (RopeSystem.Rests(api)) return; net = api.Network.GetChannel("ropewerks").SetMessageHandler<CableDeed>(Do);
            api.Event.SaveGameLoaded += Load; api.Event.GameWorldSave += Save; api.Event.RegisterGameTickListener(Tick, Often);
            api.Event.DidPlaceBlock += (_, _, sel, _) => Changed(sel?.Position); api.Event.DidBreakBlock += (_, _, sel) => Changed(sel?.Position);
            api.Event.ChunkColumnUnloaded += c => boxes.Leaves(c.X, c.Z); api.Event.ChunkColumnLoaded += (c, _) => { foreach (var r in lines.Values) if (r.Line.Off(new Vec3d((c.X << 5) + 16, 0, (c.Y << 5) + 16)) < 28) r.Came.Add((c.X, c.Y)); };
            api.Event.PlayerNowPlaying += p => { foreach (var r in lines.Values) r.Hear.Remove(p.PlayerUID); }; api.Event.PlayerDisconnect += p => { foreach (var r in lines.Values) r.Hear.Remove(p.PlayerUID); };
        }

        // ------------------------------------------------------------ building it and taking it down

        /// <summary>Puts a rope over these stands, wheels and saddles. Null when it hangs, otherwise why not. Those that nobody is near to are taken at their word, and looked at when somebody comes.</summary>
        public string Lay(IServerPlayer by, IReadOnlyList<(BlockPos At, bool Wheel)> cells, ItemSlot slot)
        {
            if (slot?.Itemstack?.Collectible is not ItemCoil coil || coil.Ladder) return "cable-no-coil"; if (cells.Count < 2 || !cells[0].Wheel || !cells[^1].Wheel) return "cable-second-wheel";
            if (cells.Any(p => LineAt(p.At) != null)) return "cable-taken"; if (sapi.ObjectCache.TryGetValue("atlasphysics.api", out var raw) && raw is IAtlasPhysicsApi atlas && cells.Any(p => atlas.TryFindAboard(p.At, out _, out _))) return "cable-aboard"; if (Enumerable.Range(1, cells.Count - 1).Any(i => TooSteep(cells[i - 1].At, cells[i].At))) return "cable-steep"; var stands = cells.Select(p => StandAt(p.At, p.Wheel)).ToList();
            var spec = coil.SpecOf(slot.Itemstack); int strands = ItemCoil.StrandsOf(slot.Itemstack); double takes = Cable.Takes(stands), have = 0;
            bool Same(ItemSlot s) => s?.Itemstack?.Collectible == coil && ItemCoil.StrandsOf(s.Itemstack) == strands && ItemCoil.RopeOf(s.Itemstack) == null;
            var coils = new List<ItemSlot> { slot }; foreach (var name in new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName }) if (by.InventoryManager.GetOwnInventory(name) is { } inv) foreach (var s in inv) if (s != slot && Same(s)) coils.Add(s);
            coils.RemoveAll(s => !Same(s)); foreach (var s in coils) have += ItemCoil.LengthOf(s.Itemstack) * s.Itemstack.StackSize; bool free = by.WorldData.CurrentGameMode == EnumGameMode.Creative;
            if (!free && have < takes) { by.SendIngameError("ropewerks-cable-short", Lang.GetL(by.LanguageCode, "ropewerks:cable-short", Math.Ceiling(takes).ToString("0"), Math.Floor(have).ToString("0"))); return ""; }
            double left = free ? 0 : takes; foreach (var s in coils)
            {
                while (left > .001 && s.Itemstack != null)
                {
                    double l = ItemCoil.LengthOf(s.Itemstack); s.TakeOut(1); left -= l; if (left < -.05) { var rest = coil.Roll(-left, strands); if (s.Empty) s.Itemstack = rest; else Give(rest, by, by.Entity.Pos.XYZ); }
                    s.MarkDirty();
                }
            }
            var line = new Cable { Id = Guid.NewGuid(), Kind = coil.Code.ToString(), Strands = strands, KgPerBlock = spec.KgPerBlock, Breaks = spec.Breaks, Thickness = spec.Thickness, Texture = spec.Texture, Rope = free ? 0 : takes }; line.SetStands(stands);
            var run = lines[line.Id] = new Run { Line = line }; FindPosts(run); Listeners(run); Tell(run); sapi.World.PlaySoundAt(new AssetLocation("game:sounds/effect/ropestretch"), stands[0].X, stands[0].Y, stands[0].Z); return null;
        }

        /// <summary>The middle of the rope over a wheel or a saddle.</summary>
        public static Vec3d StandAt(BlockPos p, bool wheel) => new(p.X + .5, p.Y + (wheel ? BlockCableWheel.High : BlockCableSaddle.High), p.Z + .5);
        /// <summary>Whether a wheel or a saddle stands there. Nobody can say when nobody is near.</summary>
        public static bool? Stands(IBlockAccessor ba, BlockPos p) => ba.GetChunkAtBlockPos(p) == null ? null : ba.GetBlock(p) is BlockCableWheel or BlockCableSaddle;
        /// <summary>One nearly above the other: both ropes would hang in the same place.</summary>
        public static bool TooSteep(BlockPos a, BlockPos b) => (a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z) < 4;

        /// <summary>Into the bag, and what does not fit in there onto the ground. The game says yes already when only a part of it went in.</summary>
        void Give(ItemStack s, IServerPlayer to, Vec3d at) { if (s == null || s.StackSize <= 0) return; to?.InventoryManager.TryGiveItemstack(s, true); if (s.StackSize > 0) sapi.World.SpawnItemEntity(s, at); }

        /// <summary>
        /// Takes a line down. Rope and buckets go to whoever does it. Otherwise each bucket falls where it hangs, and the rope at the wheel that stands on claimed land, for on free land anybody can break a wheel. Without such a wheel it falls where the line broke.
        /// What falls where nobody is lies there when somebody comes.
        /// </summary>
        public void TakeDown(Cable line, IServerPlayer to = null, Vec3d where = null)
        {
            if (!lines.Remove(line.Id, out var run)) return; bool Loaded(Vec3d p) => sapi.World.BlockAccessor.GetChunkAtBlockPos(p.AsBlockPos) != null; bool Owned(Vec3d p) => sapi.World.Claims.Get(CellOf(p)) is { Length: > 0 };
            where = to?.Entity.Pos.XYZ ?? new[] { line.Stands[0], line.Stands[^1] }.OrderByDescending(p => p.Equals(where)).FirstOrDefault(Owned) ?? where ?? line.Stands.FirstOrDefault(Loaded) ?? line.Stands[0];
            void Down(ItemStack s, Vec3d at) { if (Loaded(at)) Give(s, to, at); else if (to != null) Give(s, to, where); else boxes.Falls(at.AsBlockPos, s); }
            foreach (int end in new[] { 0, line.Stands.Length - 1 }) if (Shaft(line, end) is { } shaft) shaft.Pull = 0;
            foreach (var b in line.Buckets) { var at = line.Place(line.Now(b), out _).Add(0, -.8, 0); Down(BucketItem(), at); foreach (var s in Read(b.Goods)) Down(s, at); }
            if (line.Rope > .5 && sapi.World.GetItem(new AssetLocation(line.Kind)) is ItemCoil coil) for (double left = line.Rope; left > .05; left -= ItemCoil.Longest) Down(coil.Roll(Math.Min(left, ItemCoil.Longest), line.Strands), where.AddCopy(0, .2, 0));
            Send(run, new CableNews { Id = line.Id });
        }

        ItemStack BucketItem() => sapi.World.GetItem(new AssetLocation("ropewerks:cablebucket")) is { } i ? new ItemStack(i) : null;

        /// <summary>A line belongs to whoever may use both of its wheels: what goes round comes from one end and belongs at the other. Says so to anybody else.</summary>
        public bool MayRun(Cable line, IServerPlayer by) => new[] { line.Stands[0], line.Stands[^1] }.All(end => sapi.World.Claims.TryAccess(by, CellOf(end), EnumBlockAccessFlags.Use));
        /// <summary>Whether somebody may reach into a line at a place. On claimed land that is for its owner to say. Over free land it is for whoever the line belongs to.</summary>
        public bool MayTouch(Cable line, IServerPlayer by, BlockPos at) => sapi.World.Claims.TryAccess(by, at, EnumBlockAccessFlags.Use) && (sapi.World.Claims.Get(at) is { Length: > 0 } || MayRun(line, by));
        /// <summary>Somebody takes a line down by hand and gets all that hangs on it.</summary>
        public void Fetch(Cable line, IServerPlayer by) { if (MayRun(line, by)) TakeDown(line, by); }

        /// <summary>A wheel is gone, and the line comes down with it. Without a saddle the rope hangs from its neighbours.</summary>
        public void StandGone(BlockPos p)
        {
            if (LineAt(p) is not { } line) return; int at = Array.FindIndex(line.Stands, s => CellOf(s).Equals(p)); if (at <= 0 || at >= line.Stands.Length - 1) { TakeDown(line, null, line.Stands[Math.Max(0, at)]); return; }
            var run = lines[line.Id]; double was = line.Loop; line.SetStands(line.Stands.Where((_, i) => i != at).ToList()); double share = line.Loop / was; line.Gone *= share; foreach (var b in line.Buckets) b.At *= share; line.Weigh(); FindPosts(run); Tell(run);
        }

        /// <summary>A post was built or taken away: look again which lines go past it.</summary>
        public void PostsChanged(BlockPos p) { foreach (var r in lines.Values) if (r.Line.Nearest(p.ToVec3d().Add(.5, .5, .5), out double away) >= 0 && away < 5) FindPosts(r, new() { (p.X >> 5, p.Z >> 5) }); }

        /// <summary>Where a chute lets go of goods, or where a post takes hold of a bucket.</summary>
        static Vec3d Reach(BlockPos p) => p.ToVec3d().Add(.5, .5, .5);

        /// <summary>Looks for posts along the whole line, or only where land has come back.</summary>
        void FindPosts(Run r, HashSet<(int X, int Z)> only = null)
        {
            if (only == null) { r.Finding.Clear(); r.Check = 0; r.Whole = false; } var old = r.Posts.ToList(); r.Posts.Clear(); var ba = sapi.World.BlockAccessor; var line = r.Line; double w1 = line.Weight(false), w2 = line.Weight(true); var seen = new HashSet<BlockPos>();
            foreach (var p in line.Pieces)
            {
                double sag = line.Sag(p, p.Back ? w2 : w1); int n = Math.Max(2, (int)Math.Ceiling(p.Length)); for (int i = 0; i <= n; i++)
                {
                    var at = Cable.Place(p, p.Length * i / n, sag, out _); int bx = (int)Math.Floor(at.X), by = (int)Math.Floor(at.Y), bz = (int)Math.Floor(at.Z); if (only != null && !only.Contains((bx - 2 >> 5, bz - 2 >> 5)) && !only.Contains((bx + 2 >> 5, bz - 2 >> 5)) && !only.Contains((bx - 2 >> 5, bz + 2 >> 5)) && !only.Contains((bx + 2 >> 5, bz + 2 >> 5))) continue;
                    for (int x = bx - 2; x <= bx + 2; x++) for (int z = bz - 2; z <= bz + 2; z++) for (int y = by - 3; y <= by + 3; y++) { var c = new BlockPos(x, y, z, 0); if (seen.Contains(c) || ba.GetBlock(c) is not BlockCablePost post) continue; seen.Add(c); double u = line.Nearest(Reach(c), out _); var q = line.Place(u, out _); var to = Reach(c); double side = Math.Sqrt((q.X - to.X) * (q.X - to.X) + (q.Z - to.Z) * (q.Z - to.Z)); if (side > Beside || Math.Abs(q.Y - to.Y) > Above) continue; var was = old.FirstOrDefault(o => o.Pos.Equals(c)); var now = was ?? new Post { Pos = c }; (now.Tips, now.At) = (post.Tips, u); r.Posts.Add(now); }
                }
            }
            // A post in a chunk that is away has not gone, nor one where nobody looked.
            foreach (var o in old) if (!r.Posts.Contains(o) && (ba.GetChunkAtBlockPos(o.Pos) == null || only != null && ba.GetBlock(o.Pos) is BlockCablePost)) { if (only == null) o.At = line.Nearest(Reach(o.Pos), out _); r.Posts.Add(o); } FindBoxes(r);
        }

        void FindBoxes(Run r) { foreach (var p in r.Posts) if (sapi.World.BlockAccessor.GetChunkAtBlockPos(p.Pos) != null) { p.Box = CableBoxes.Find(sapi.World, p.Pos, r.Line, p.At, p.Box, out _); boxes.Know(p.Box); } }

        // ------------------------------------------------------------ who gets to hear of it

        void Listeners(Run r) { foreach (var p in sapi.World.AllOnlinePlayers.OfType<IServerPlayer>()) if (p.Entity != null && p.ConnectionState == EnumClientState.Playing) { if (r.Line.Off(p.Entity.Pos.XYZ) > Heard) { if (r.Hear.Remove(p.PlayerUID)) net.SendPacket(new CableNews { Id = r.Line.Id }, p); } else if (r.Hear.Add(p.PlayerUID)) net.SendPacket(new CableNews { Id = r.Line.Id, Line = r.Line }, p); } }
        void Send(Run r, CableNews n) { foreach (var p in sapi.World.AllOnlinePlayers.OfType<IServerPlayer>()) if (r.Hear.Contains(p.PlayerUID)) net.SendPacket(n, p); }

        // ------------------------------------------------------------ turning

        void Tick(float dt) { boxes.CameBack(); if (sapi.World.ElapsedMilliseconds >= tidy) { tidy = sapi.World.ElapsedMilliseconds + 2000; boxes.Tidy(lines.Values.SelectMany(r => r.Posts).Where(p => p.Box != null).Select(p => p.Box).ToHashSet()); } foreach (var r in lines.Values.ToList()) Step(r, Math.Min(dt, .5)); }

        /// <summary>For checks: lets time go by for one line without waiting for it.</summary>
        public void Step(Cable line, double dt) { if (lines.TryGetValue(line.Id, out var r)) Step(r, dt); }

        CablePower Shaft(Cable line, int stand) => sapi.World.BlockAccessor.GetBlockEntity(CellOf(line.Stands[stand]))?.GetBehavior<CablePower>();

        void Step(Run r, double dt)
        {
            var line = r.Line; if (line.Gear != 0) line.Weigh(); string stuck = ""; bool changed = false; long now = sapi.World.ElapsedMilliseconds;
            if (now >= r.Peek)
            {
                // Now and then: is anything of it missing, which boxes stand at its posts, who is near?
                r.Peek = now + 2000; foreach (var s in line.Stands) if (Stands(sapi.World.BlockAccessor, CellOf(s)) == false) { StandGone(CellOf(s)); return; } if (r.Came.Count > 0) { FindPosts(r, r.Came); r.Came.Clear(); } else FindBoxes(r); Listeners(r);
            }
            // Where nobody is, what falls would be lost: there it parts when somebody comes.
            if ((line.Gear != 0 || r.Dirty) && line.Most(out int weak) > line.Breaks && line.Stands.Any(s => Stands(sapi.World.BlockAccessor, CellOf(s)) != null)) { Part(line, weak); return; } if (line.Gear != 0) Look(r);
            // Of two shafts the one that turns. While it does it stays the one, or two mills would take the line from each other for ever. When its wheel slips and the other would not, the other takes over.
            // While the wheel that turns the line is in land that is not loaded, an idle shaft at the near one does not stop it.
            var a = Shaft(line, 0); var b = Shaft(line, line.Stands.Length - 1); var (mine, other) = line.DrivenAtScrew ? (b, a) : (a, b); bool turns = other is { Joined: true } && other.Runs >= .02; var shaft = mine is { Joined: true } && (!turns || mine.Runs >= .02 && !(line.Stuck == "slips" && Grips(!line.DrivenAtScrew))) ? mine : other is { Joined: true } && (turns || mine != null) ? other : null;
            bool Grips(bool atScrew) { bool was = line.DrivenAtScrew; line.DrivenAtScrew = atScrew; bool holds = line.Needs(line.Gear) <= line.Holds(line.Gear); line.DrivenAtScrew = was; return holds; }
            bool near = a != null && b != null; if (shaft != null && line.DrivenAtScrew != (shaft == b)) { line.DrivenAtScrew = shaft == b; changed = true; }
            foreach (var idle in new[] { a, b }) if (idle != null && idle != shaft) idle.Pull = 0;
            if (line.Gear == 0) { line.Speed = 0; if (shaft != null) shaft.Pull = 0; }
            else if (Touches(r) is { } at) { line.Speed = 0; stuck = $"ground {at.X:0} {at.Y:0} {at.Z:0}"; if (shaft != null) shaft.Pull = line.Holds(line.Gear) * .9; }
            else if (near || shaft != null)
            {
                double needs = line.Needs(line.Gear), holds = line.Holds(line.Gear);
                if (shaft != null)
                {
                    // The rope goes as fast as the wheel, or the wheel slips under it and rubs as hard as it can. A line that pulls harder than the wheel can hold slides round it.
                    if (needs > holds) { line.Speed = 0; stuck = "slips"; shaft.Pull = holds * .9; } else if (-needs > holds) { shaft.Pull = -holds * .9; Slide(needs); } else { shaft.Pull = needs; line.Speed = shaft.Runs * line.Gear; if (shaft.Runs < .02) stuck = "shaft"; }
                }
                else if (needs >= 0) { line.Speed = 0; stuck = "no-shaft"; }
                else Slide(needs);
            }
            // Far from everybody it goes on as it went. Nobody can say whether it would start.
            else if (line.Speed == 0) stuck = "far";
            void Slide(double needs) { double all = line.Loop * line.KgPerBlock + line.Buckets.Sum(q => Cable.Empty + q.Kg); line.Speed = line.Gear * Math.Min(Cable.Governed, Math.Abs(line.Speed) + -needs / Math.Max(50, all) * dt); }
            if (line.Speed != 0) { double before = line.Gone; line.Gone += line.Speed * dt; Pass(r, before, line.Gone); double loop = line.Loop; if (Math.Abs(line.Gone) > 64 * loop) line.Gone = Math.IEEERemainder(line.Gone, loop); }
            if (stuck != line.Stuck) { line.Stuck = stuck; changed = true; }
            if (changed || r.Dirty || r.Changed.Count > 3) Tell(r); else if (r.Changed.Count > 0 || Math.Abs(line.Speed - r.Told) > .02 || line.Speed != 0 && now - r.News > 2000)
            {
                foreach (int i in r.Changed) if (i < line.Buckets.Count) Send(r, new CableNews { Id = line.Id, Which = i + 1, Bucket = line.Buckets[i] }); r.Changed.Clear(); r.Told = line.Speed; r.News = now; Send(r, new CableNews { Id = line.Id, Moves = true, Gone = line.Gone, Speed = line.Speed });
            }
        }

        void Tell(Run r) { r.Dirty = false; r.Changed.Clear(); r.Told = r.Line.Speed; r.News = sapi.World.ElapsedMilliseconds; Send(r, new CableNews { Id = r.Line.Id, Line = r.Line }); }

        void Part(Cable line, int where)
        {
            var at = line.Stands[where]; sapi.World.PlaySoundAt(new AssetLocation("game:sounds/effect/roperip"), at.X, at.Y, at.Z, null, true, 48); TakeDown(line, null, at);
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
                if (r.Line.Off(mid) < 4) r.Peek = 0;          // it may have been a box
                var s = r.Line.Stands; if (r.Line.Gear == 0 || mid.X < s.Min(p => p.X) - 3 || mid.X > s.Max(p => p.X) + 3 || mid.Z < s.Min(p => p.Z) - 3 || mid.Z > s.Max(p => p.Z) + 3) continue; double u = r.Line.Nearest(mid.AddCopy(0, .7, 0), out double away); if (away > 3) continue;
                r.Blocked.RemoveAll(b => b.To > u - 2.5 && b.From < u + 2.5); for (double v = Math.Max(0, u - 2.5); v < Math.Min(r.Line.Loop, u + 2.5); v += Each) if (!Free(r, v)) r.Blocked.Add((v, v));
            }
        }

        Vec3d Touches(Run r)
        {
            // What is in the way begins somewhere between two places that were looked at.
            const double Near = Each + .3; if (r.Blocked.Count == 0) return null; foreach (var b in r.Line.Buckets) { double u = r.Line.Now(b); foreach (var (from, to) in r.Blocked) if (u >= from - Near && u <= to + Near) { bool leaves = r.Line.Gear > 0 ? u > to : u < from; if (!leaves) return r.Line.Place(u, out _); } } return null;
        }

        // ------------------------------------------------------------ goods

        List<ItemStack> Read(byte[] from) => CableBoxes.Read(from, sapi.World);
        /// <summary>What goods weigh, by the same rule as in a box aboard a ship.</summary>
        static double KgOf(IEnumerable<ItemStack> all) => all.Sum(AtlasCore.Physics.Weights.StackCargoKg);
        static void Fill(Cable line, CableBucket b, List<ItemStack> goods) { line.Weigh(); goods.RemoveAll(s => s.StackSize <= 0); b.Goods = CableBoxes.Write(goods); b.Kg = KgOf(goods); }

        /// <summary>The loop has moved from one place to another. Which buckets went past a post on the way?</summary>
        void Pass(Run r, double before, double after)
        {
            var line = r.Line; if (r.Posts.Count == 0 || line.Buckets.Count == 0) return; double loop = line.Loop, moved = after - before;
            foreach (var p in r.Posts) if (p.Box != null) for (int i = 0; i < line.Buckets.Count; i++)
            {
                var b = line.Buckets[i]; double from = p.At - line.Around(b.At + before); from = moved >= 0 ? (from % loop + loop) % loop : -((-from % loop + loop) % loop); if (moved >= 0 ? from <= 0 || from > moved : from >= 0 || from < moved || p.Tips && b.Goods == null) continue;
                var goods = Read(b.Goods); if (p.Tips ? goods.Count == 0 || !boxes.Put(p.Box, goods) : !boxes.Take(p.Box, goods, Slots)) continue; Fill(line, b, goods); r.Changed.Add(i);
            }
        }

        // ------------------------------------------------------------ hands

        void Do(IServerPlayer by, CableDeed m)
        {
            if (by.Entity?.Alive != true || !lines.TryGetValue(m.Line, out var r) || !double.IsFinite(m.At)) return; var line = r.Line; var at = line.Place(m.At, out _); var slot = by.InventoryManager.ActiveHotbarSlot; void Tell(string key) => by.SendIngameError("ropewerks-" + key, Lang.GetL(by.LanguageCode, "ropewerks:" + key));
            if (at.DistanceTo(by.Entity.Pos.XYZ.Add(0, by.Entity.LocalEyePos.Y, 0)) > RopeSystem.Reach + 2 || !MayTouch(line, by, CellOf(at))) return; double Far(CableBucket b) { double d = Math.Abs(line.Now(b) - line.Around(m.At)); return Math.Min(d, line.Loop - d); }
            if (m.What == CableAct.Clamp)
            {
                if (slot?.Itemstack?.Collectible.Code.Path != "cablebucket") return; if (line.Buckets.Any(b => Far(b) < Cable.Closest)) { Tell("cable-too-close"); return; }
                line.Buckets.Add(new CableBucket { At = line.Around(m.At - line.Gone) }); line.Weigh(); if (by.WorldData.CurrentGameMode != EnumGameMode.Creative) { slot.TakeOut(1); slot.MarkDirty(); } r.Dirty = true; return;
            }
            var near = line.Buckets.OrderBy(Far).FirstOrDefault(); if (near == null || Far(near) > 1.5) return; var goods = Read(near.Goods);
            switch (m.What)
            {
                case CableAct.Unclamp:
                    line.Buckets.Remove(near); line.Weigh(); foreach (var s in goods.Append(BucketItem())) Give(s, by, by.Entity.Pos.XYZ); r.Dirty = true; break;
                case CableAct.Put when slot is { Empty: false }:
                    if (ItemCoil.RopeOf(slot.Itemstack) != null) { Tell("cable-bucket-tied"); return; }
                    var give = slot.Itemstack.Clone(); if (!m.All) give.StackSize = 1; int had = give.StackSize; if (!CableBoxes.Into(sapi.World, goods, give, Slots)) { Tell("cable-bucket-full"); return; } slot.TakeOut(had - give.StackSize); slot.MarkDirty(); Fill(line, near, goods); r.Dirty = true; break;
                case CableAct.Take when goods.Count > 0:
                    var last = goods[^1]; goods.RemoveAt(goods.Count - 1); Give(last, by, by.Entity.Pos.XYZ); Fill(line, near, goods); r.Dirty = true; break;
            }
        }

        /// <summary>The lever at a wheel, and the screw.</summary>
        public void Lever(Cable line, int gear)
        {
            bool stood = line.Gear == 0; line.Gear = Math.Clamp(gear, -1, 1); if (!lines.TryGetValue(line.Id, out var r)) return; r.Dirty = true;
            // While it stood nobody looked what was built in its way.
            if (stood) { r.Finding.Clear(); (r.Check, r.Whole) = (0, false); }
        }
        public void Screw(Cable line, int notch) { line.Notch = Math.Clamp(notch, 0, Cable.Pulls.Length - 1); if (lines.TryGetValue(line.Id, out var r)) { FindPosts(r); r.Dirty = true; } }

        // ------------------------------------------------------------ saving

        const string Key = "ropewerks.cables";

        void Save()
        {
            var all = new CableStore { Boxes = boxes.Save() }; foreach (var r in lines.Values) { all.Lines.Add(r.Line); foreach (var p in r.Posts) all.Posts.Add(new CablePostSaved { Line = r.Line.Id, X = p.Pos.X, Y = p.Pos.Y, Z = p.Pos.Z, Tips = p.Tips, Box = p.Box == null ? null : new[] { p.Box.X, p.Box.Y, p.Box.Z } }); }
            sapi.WorldManager.SaveGame.StoreData(Key, SerializerUtil.Serialize(all));
        }

        void Load()
        {
            lines.Clear(); if (sapi.WorldManager.SaveGame.GetData(Key) is not { Length: > 0 } data) return; CableStore all;
            try { all = SerializerUtil.Deserialize<CableStore>(data); boxes.Load(all.Boxes); foreach (var line in all.Lines) Open(line, all); }
            catch (Exception e)
            {
                lines.Clear(); boxes.Load(Array.Empty<CableBox>()); sapi.WorldManager.SaveGame.StoreData(Key + ".unread", data); sapi.Logger.Error("[ropewerks] The cableways in this save cannot be read, and are kept as they are under " + Key + ".unread: " + e.Message);
            }
        }

        void Open(Cable line, CableStore all)
        {
            if (line.Stands.Length > 1) { var r = lines[line.Id] = new Run { Line = line }; foreach (var b in line.Buckets) Read(b.Goods); foreach (var p in all.Posts.Where(p => p.Line == line.Id)) { var pos = new BlockPos(p.X, p.Y, p.Z, 0); r.Posts.Add(new Post { Pos = pos, Tips = p.Tips, At = line.Nearest(Reach(pos), out _), Box = p.Box is { Length: 3 } b ? new BlockPos(b[0], b[1], b[2], 0) : null }); } }
        }
    }
}
