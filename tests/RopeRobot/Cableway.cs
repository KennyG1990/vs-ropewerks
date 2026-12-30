using System;
using System.Collections.Generic;
using System.Linq;
using RopeWerks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RopeRobot
{
    public sealed partial class Robot
    {
        CableSystem Cableways => sapi.ModLoader.GetModSystem<CableSystem>();
        /// <summary>A wheel or a saddle on a pillar.</summary>
        BlockPos Pylon(string what, int x, int y, int z) { Set("rock-granite", x, x, 0, y - 1, z, z); return Set("ropewerks:" + what, x, y, z); }
        int In(BlockPos box, string code) => ((IBlockEntityContainer)ba.GetBlockEntity(box)).Inventory.Where(s => !s.Empty && s.Itemstack.Collectible.Code.Path == code).Sum(s => s.StackSize);
        void Fill(BlockPos box, string code, int stacks) { var inv = ((IBlockEntityContainer)ba.GetBlockEntity(box)).Inventory; var it = sapi.World.GetItem(new AssetLocation("game:" + code)); for (int i = 0; i < stacks; i++) { inv[i].Itemstack = new ItemStack(it, it.MaxStackSize); inv[i].MarkDirty(); } }
        void At(Guest who, Vec3d rope) => Stand(who, rope.AddCopy(1.5, -1.6, 0));
        void Deed(Guest who, Cable l, CableAct what, double at, bool all = true) => HarmonyLib.AccessTools.Method(typeof(CableSystem), "Do").Invoke(Cableways, new object[] { who.Player, new CableDeed { Line = l.Id, What = what, At = at, All = all } });
        void Hang(Guest who, Cable l, double at) { var held = who.Slot.Itemstack; who.Slot.Itemstack = new ItemStack(sapi.World.GetItem(new AssetLocation("ropewerks:cablebucket"))); At(who, l.Place(at, out _)); Deed(who, l, CableAct.Clamp, at); who.Slot.Itemstack = held; }
        void Pass(Cable l, double seconds) { for (double t = 0; t < seconds - 1e-9; t += .1) Cableways.Step(l, .1); }

        /// <summary>A rotor beside the pillar, gears, and a standing axle up to the wheel.</summary>
        void Mill(BlockPos wheel, int power)
        {
            var who = new Guest(sapi, "miller" + Guests.All.Count); var axle = wheel.DownCopy(); var gears = wheel.DownCopy(2); var motor = gears.AddCopy(BlockFacing.NORTH); foreach (var p in new[] { axle, gears, motor }) { ba.SetBlock(0, p); built.Add(p); }
            void Put(string code, BlockPos at, BlockFacing on) { string why = ""; var b = B(code); if (!b.TryPlaceBlock(sapi.World, who.Player, new ItemStack(b), Sel(at, on, .5, .5, .5), ref why)) throw new Exception($"{code} cannot stand there: {why}"); }
            ba.SetBlock(B("creativerotor-north").Id, motor); Put("angledgears-s", gears, BlockFacing.SOUTH); Put("woodenaxle-ud", axle, BlockFacing.UP); ((BlockCableWheel)ba.GetBlock(wheel)).tryConnect(sapi.World, who.Player, wheel, BlockFacing.DOWN);
            var m = ba.GetBlockEntity(motor).Behaviors.First(q => q.GetType().Name == "BEBehaviorMPCreativeRotor"); HarmonyLib.AccessTools.Field(m.GetType(), "powerSetting").SetValue(m, power);
        }

        /// <summary>Six lines down a slope, twenty buckets on each. As long as there is flint at the top they run, and nothing drives them. What does that cost?</summary>
        IEnumerable<double> Ropeways()
        {
            yield return .05; foreach (var c in Cableways.Lines.ToList()) Cableways.TakeDown(c); var all = new List<Cable>(); var tops = new List<BlockPos>(); var lows = new List<BlockPos>(); int had = 0;
            for (int i = 0; i < 6; i++)
            {
                int z = -14 + 5 * i; var a = Pylon("cablewheel", -14, 14, z); var b = Pylon("cablewheel", 14, 6, z); var box = Set("chest-east", -10, 13, z + 3); Set("ropewerks:cablepost-fill-south", -10, 13, z + 2); Set("ropewerks:cablepost-tip-north", 11, 7, z + 2); tops.Add(box); lows.Add(Set("chest-east", 11, 3, z + 1)); yield return .1; Fill(box, "flint", 12); had += In(box, "flint");
                var who = new Guest(sapi, "keeper" + i, Coil("iron").Roll(80)); Click(who, a); Click(who, b); var l = Cableways.LineAt(a); if (l == null) { Check("six lines hang", false, $"told {string.Join(" ", who.Told)}"); yield break; } all.Add(l); for (int k = 0; k < 20; k++) l.Buckets.Add(new CableBucket { At = k * l.Loop / 20 }); who.Slot.Itemstack = null; for (int k = 0; k < 2; k++) Click(who, a, box: BlockCableWheel.Screw);
                // Somebody has to fill the first ones by hand.
                foreach (var b1 in l.Buckets.Where(q => !l.On(l.Now(q)).Back).Take(3)) { b1.Goods = CableSystem.Write(new List<ItemStack> { new(sapi.World.GetItem(new AssetLocation("game:flint")), 64) }); b1.Kg = 50; had += 64; } Click(who, a);
            }
            // The computer has other work as well: the middle of many short measurements says what a step costs.
            double Cost(int rounds, Action between = null) { var took = new List<double>(); for (int i = 0; i < rounds; i++) { between?.Invoke(); long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); for (int k = 0; k < 5; k++) foreach (var l in all) Cableways.Step(l, .1); took.Add((System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1e6 / System.Diagnostics.Stopwatch.Frequency / 5 / all.Count); } took.Sort(); return took[took.Count / 2]; }
            // A miner fills up what goes, and somebody takes away what comes.
            int cleared = 0; void Work() { for (int i = 0; i < 6; i++) { int lacks = 12 * 64 - In(tops[i], "flint"); if (lacks > 400) { Fill(tops[i], "flint", 12); had += lacks; } if (In(lows[i], "flint") > 500) { cleared += In(lows[i], "flint"); foreach (var q in ((IBlockEntityContainer)ba.GetBlockEntity(lows[i])).Inventory) q.Itemstack = null; } } }
            var went = all.Select(l => l.Gone).ToList(); double micro = Cost(240, Work); int there = cleared + lows.Sum(b => In(b, "flint")), left = tops.Sum(b => In(b, "flint")), hang = all.Sum(l => l.Buckets.Sum(b => CableSystem.Read(b.Goods, sapi.World).Sum(q => q.StackSize)));
            Check("a line that carries down keeps itself going, and nothing is lost", all.Select((l, i) => l.Gone - went[i]).All(g => g > 150) && there > 0 && there + left + hang == had, $"in two minutes they went {string.Join(" ", all.Select((l, i) => (l.Gone - went[i]).ToString("0")))} blocks, {had} before, {left} above, {hang} on the way, {there} below, {all[0].Stuck}");
            Check("ten lines with twenty buckets each stay under 0.05 ms a tick", micro * 10 / 3 < 50, $"{micro:0.0} microseconds for one step of one line, ten times a second; ten lines {micro * 10 / 3:0.0} microseconds a tick"); foreach (var l in all) Cableways.Lever(l, 0); double rest = Cost(200); Check("at rest a line costs next to nothing", rest < 5, $"{rest:0.00} microseconds a step");
            foreach (var c in Cableways.Lines.ToList()) Cableways.TakeDown(c); foreach (var e in sapi.World.GetEntitiesAround(Mid(P(0, 8, 0)), 60, 30, e => e is EntityItem)) e.Die();
        }

        IEnumerable<double> Cables()
        {
            yield return .05; foreach (var c in Cableways.Lines.ToList()) Cableways.TakeDown(c);
            // Level, over one saddle, a box and a chute at one end, a tipping post and a box at the other.
            var w1 = Pylon("cablewheel", -14, 7, 0); var s = Pylon("cablesaddle", 0, 7, 0); var w2 = Pylon("cablewheel", 14, 7, 0); var from = Set("chest-east", -9, 7, 3); var fill = Set("ropewerks:cablepost-fill-south", -9, 7, 2); var tip = Set("ropewerks:cablepost-tip-north", 9, 7, 2); Set("rock-granite", 9, 9, 0, 3, 1, 1); var to = Set("chest-east", 9, 4, 1); yield return .3;
            var who = new Guest(sapi, "ropeway", Coil("iron").Roll(40)); Click(who, s); bool first = who.Told.LastOrDefault() == "ropewerks-cable-first-wheel"; Click(who, w1); Click(who, s); Click(who, w2); Check("one coil is too short, and stays whole", first && who.Told.LastOrDefault() == "ropewerks-cable-short" && Math.Abs(who.Rope - 40) < 1e-6 && Cableways.LineAt(w1) == null, $"told {string.Join(" ", who.Told)}, {who.Rope} blocks");
            who.Bar[2].Itemstack = Coil("iron").Roll(40); Click(who, w2); var l = Cableways.LineAt(w1); Check("with a second coil a click on the last wheel hangs the line, and what is over stays in the bag", l != null && l.Stands.Length == 3 && Math.Abs(who.Rope + l.Rope - 80) < .11, $"{l?.Rope:0.0} blocks up, {who.Rope:0.0} left, all round {l?.Loop:0.0}"); if (l == null) yield break;
            double sag = l.Sag(l.Pieces[0], l.Weight(false)), sum = l.KgPerBlock * G * 14 * 14 / (8 * l.Pull); Check("it hangs as deep as its weight and the screw say", Math.Abs(sag - sum) < .01, $"{sag:0.000} deep, the sum says {sum:0.000}");
            for (int i = 0; i < 3; i++) Hang(who, l, 2 + 4 * i); int hung = l.Buckets.Count; Hang(who, l, 3); Check("buckets are clamped on by hand, but not one into the other", hung == 3 && l.Buckets.Count == 3 && who.Told.LastOrDefault() == "ropewerks-cable-too-close", $"{l.Buckets.Count} buckets, told {who.Told.LastOrDefault()}");
            Fill(from, "flint", 8); int had = In(from, "flint");
            who.Slot.Itemstack = null; Click(who, w1); Pass(l, 2); Check("without a shaft a level line stands still and says why", l.Gear == 1 && l.Speed == 0 && l.Stuck == "no-shaft", $"gear {l.Gear}, {l.Speed:0.00}, {l.Stuck}");
            Mill(w1, 5); var p = ba.GetBlockEntity(w1).GetBehavior<CablePower>(); for (int i = 0; i < 100 && p.Turns < 3; i++) yield return .1; double t0 = l.Gone; for (int i = 0; i < 30; i++) yield return .1; Check("the shaft turns the wheel, and the rope runs as fast as the wheel's rim", p.Joined && p.Turns >= 3 && Math.Abs(l.Speed - p.Runs) < .15 && l.Gone > t0 + .5, $"{p.Turns:0.0} turns a minute, rope {l.Speed:0.00}, rim {p.Runs:0.00}, went {l.Gone - t0:0.0}, {l.Stuck}");
            double round = l.Loop / Math.Max(.05, l.Speed); Pass(l, round * 2.2); int there = In(to, "flint"), left = In(from, "flint"), hang = l.Buckets.Sum(b => CableSystem.Read(b.Goods, sapi.World).Sum(q => q.StackSize)); Check("the buckets carry it all across, and nothing is lost", there > 0 && there + left + hang == had && l.Buckets.Any(b => b.Kg == 0), $"{had} before, {left} left, {hang} in the buckets, {there} across");
            // Everybody leaves: the game saves the chunks and lets them go as it always does (UnloadChunkColumn would throw away what is not saved), the line does not stop, and what it brought is there when somebody comes back.
            int cy = o.Y / 32; var land = Enumerable.Range((o.X - 16) >> 5, ((o.X + 16) >> 5) - ((o.X - 16) >> 5) + 1).SelectMany(x => Enumerable.Range((o.Z - 4) >> 5, ((o.Z + 4) >> 5) - ((o.Z - 4) >> 5) + 1).Select(z => (x, z))).ToList(); bool Gone() => land.All(c => ba.GetChunk(c.x, cy, c.z) == null); bool Back() => land.All(c => ba.GetChunk(c.x, cy, c.z) != null);
            Fill(from, "flint", 4); int more = In(from, "flint") + In(to, "flint") + l.Buckets.Sum(b => CableSystem.Read(b.Goods, sapi.World).Sum(q => q.StackSize)), before = In(to, "flint"); for (int i = 0; i < 25; i++) yield return .1; var main = (Vintagestory.Server.ServerMain)sapi.World; foreach (var c in land) main.RemoveChunkColumnFromForceLoadedList(main.WorldMap.MapChunkIndex2D(c.x, c.z)); for (int i = 0; i < 400 && !Gone(); i++) yield return .1; yield return 1; bool gone = Gone(); double g0 = l.Gone; Pass(l, round * 1.5); double alone = l.Gone - g0;
            foreach (var c in land) sapi.WorldManager.LoadChunkColumnPriority(c.x, c.z, new ChunkLoadOptions { KeepLoaded = true }); for (int i = 0; i < 200 && !Back(); i++) yield return .1; for (int i = 0; i < 100 && (ba.GetBlockEntity(to) == null || ba.GetBlockEntity(from) == null); i++) yield return .1; for (int i = 0; i < 30; i++) yield return .1; if (ba.GetBlockEntity(to) == null || ba.GetBlockEntity(from) == null) { Check("the chunks come back as they went", false, $"{Code(from)} {ba.GetBlockEntity(from)}, {Code(to)} {ba.GetBlockEntity(to)}, {Code(w1)}, away {gone}"); yield break; } int now = In(to, "flint"), sumNow = In(from, "flint") + now + l.Buckets.Sum(b => CableSystem.Read(b.Goods, sapi.World).Sum(q => q.StackSize)); Check("with nobody near it goes on, and all of it is there when somebody comes back", gone && alone > l.Loop && now > before && sumNow == more, $"away {gone}, went {alone:0}, {before} then {now} across, {more} before and {sumNow} after");
            // A block in the way, right under the rope.
            Click(who, w1); Pass(l, .3); double stood = l.Gone; Pass(l, 3); bool held = l.Speed == 0 && l.Gone == stood; var wall = Set("rock-granite", -5, 6, 1); Click(who, w1); Pass(l, round); var stuck = l.Stuck; Check("the lever holds it, and a bucket stops before a wall instead of going through", held && stuck.StartsWith("ground"), $"held {held}, {stuck}"); ba.SetBlock(0, wall); Pass(l, 6); Check("with the wall gone it runs on", l.Speed != 0 && l.Stuck == "", $"{l.Speed:0.00} {l.Stuck}");
            // The screw all the way loose and a heavy load: the wheel turns under the rope.
            for (int i = 0; i < 5; i++) Click(who, w1, shift: true, box: BlockCableWheel.Screw); int loose = l.Notch; for (int i = 0; i < 9; i++) Click(who, w1, box: BlockCableWheel.Screw); Check("the screw has five notches and stops at either end", loose == 0 && l.Notch == 4, $"{loose} to {l.Notch}");
            double full = who.Rope + l.Rope; int buckets = l.Buckets.Count; ba.SetBlock(0, s); Pass(l, .2); Check("without its saddle the rope hangs from wheel to wheel", l.Stands.Length == 2 && Cableways.LineAt(w1) == l && l.Buckets.Count == buckets, $"{l.Stands.Length} stands, {l.Buckets.Count} buckets");
            Click(who, w1, ctrl: true); int back = who.Bar.Where(q => q.Itemstack?.Collectible.Code.Path == "cablebucket").Sum(q => q.StackSize); double onGround = sapi.World.GetEntitiesAround(Mid(w1), 40, 20, e => e is EntityItem).Cast<EntityItem>().Where(e => e.Itemstack?.Collectible is ItemCoil).Sum(e => ItemCoil.LengthOf(e.Itemstack)); int fell = sapi.World.GetEntitiesAround(Mid(w1), 40, 20, e => e is EntityItem).Cast<EntityItem>().Where(e => e.Itemstack?.Collectible.Code.Path == "cablebucket").Sum(e => e.Itemstack.StackSize);
            Check("Ctrl and a click takes it all down: every block of rope and every bucket", !Cableways.Lines.Any() && Math.Abs(who.Rope + onGround - full) < .15 && back + fell == buckets, $"{who.Rope + onGround:0.0} of {full:0.0} blocks, {back + fell} of {buckets} buckets"); foreach (var e in sapi.World.GetEntitiesAround(Mid(w1), 40, 20, e => e is EntityItem)) e.Die();
            Tidy(); yield return .3;

            // Downhill: full buckets go down, empty ones come up, and nothing drives it.
            var top = Pylon("cablewheel", -14, 20, 0); var low = Pylon("cablewheel", 14, 6, 0); yield return .3; who = new Guest(sapi, "hill", Coil("iron").Roll(40)); who.Bar[2].Itemstack = Coil("iron").Roll(40); Click(who, top); Click(who, low); l = Cableways.LineAt(top); who.Slot.Itemstack = null; if (l == null) { Check("a line down a slope", false, $"told {string.Join(" ", who.Told)}"); yield break; }
            Hang(who, l, 6); who.Slot.Itemstack = new ItemStack(sapi.World.GetItem(new AssetLocation("game:flint")), 64); for (int i = 0; i < 4; i++) { At(who, l.Place(6, out _)); who.Slot.Itemstack = new ItemStack(sapi.World.GetItem(new AssetLocation("game:flint")), 64); Deed(who, l, CableAct.Put, 6); } double kg = l.Buckets[0].Kg, needs = l.Needs(1); who.Slot.Itemstack = null; for (int i = 0; i < 2; i++) Click(who, top, box: BlockCableWheel.Screw);
            double y0 = l.Place(l.Now(l.Buckets[0]), out _).Y; Click(who, top); Pass(l, 5); double y1 = l.Place(l.Now(l.Buckets[0]), out _).Y; Check("a full bucket goes down by itself, no faster than the brake lets it", kg > 100 && needs < 0 && y1 < y0 - 2 && l.Speed <= Cable.Governed + 1e-6 && l.Speed > .5, $"{kg:0} kg, needs {needs:0} N, {y0 - y1:0.0} down in 5 s, {l.Speed:0.00} blocks a second"); Pass(l, 60); double y2 = l.Place(l.Now(l.Buckets[0]), out _).Y; Click(who, top); Click(who, top, shift: true); Pass(l, 3); Check("uphill it does not, and at the bottom it stays", l.Gear == -1 && l.Speed == 0, $"stood {y0 - y2:0.0} below, then {l.Speed:0.00}, {l.Stuck}");
            ba.SetBlock(0, low); Pass(l, .1); Check("without a wheel the whole line comes down", !Cableways.Lines.Any(), $"{Cableways.Lines.Count()} lines"); foreach (var e in sapi.World.GetEntitiesAround(Mid(top), 60, 30, e => e is EntityItem)) e.Die();
        }
    }
}
