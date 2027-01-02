using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using AtlasCore.Api;
using RopeWerks;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace RopeRobot
{
    public sealed partial class Robot
    {
        // ------------------------------------------------------------ a drawbridge that another mod opens and shuts

        const string Wall = "stonebricks-granite";
        /// <summary>A drawbridge high up: hinge row, seven blocks of deck, two rows of counterweight over a pit, a winch above.</summary>
        (BlockPos Hinge, BlockPos Winch) Bridge(int y, params int[] rows)
        {
            for (int k = -1; k <= 4; k++) { Set(Wall, -5, -3, y - 1, y, k, k); if (k is -1 or 4) { Set(Wall, -2, y, k); Set(Wall, -1, y, k); Set(Wall, 0, y, k); } for (int j = 5; j <= 8; j++) Set(Wall, -1, y + j, k); if (k is -1 or 4) for (int j = 1; j <= 4; j++) Set(Wall, -1, y + j, k); }
            for (int k = 0; k < 4; k++) { Set("ropewerks:hinge-east", 0, y, k); for (int i = 1; i <= 7; i++) Set("plankslab-walnut-down-free", i, y, k); Set(Wall, -1, y, k); Set(Wall, -2, y, k); }
            BlockPos first = null; foreach (int row in rows.Length > 0 ? rows : new[] { 1 }) { var at = Hoist(y, row); first ??= at; } return (P(0, y, 1), first);
        }

        BlockPos Hoist(int y, int row)
        {
            var at = Set("ropewerks:winch-east", -1, y + 9, row); var who = new Guest(sapi, "keeper" + Guests.All.Count, Coil("iron").Roll(20)); Click(who, at); var w = Is<WinchEntity>(at); var r = w.Rope; var end = r.B; var drum = r.PointAt(r.Length); atlas.RemoveRope(r.Id); var cell = P(7, y, row); var knot = Mid(cell, y: .54);
            r = atlas.AddRope(r.Spec, RopeEnd.ToWorld(knot, cell), end, knot.DistanceTo(drum) + .2, r.Full, new[] { knot, drum }); r.Note = WinchEntity.Mark; w.Brake(true); return at;
        }

        IEnumerable<double> Bridges()
        {
            yield return .05; var shut = (System.Func<BlockPos, string>)sapi.ObjectCache["ropewerks.bridge.shut"]; var open = (System.Func<BlockPos, string>)sapi.ObjectCache["ropewerks.bridge.open"]; var state = (System.Func<BlockPos, string[]>)sapi.ObjectCache["ropewerks.bridge.state"]; var stop = (System.Func<BlockPos, bool, string>)sapi.ObjectCache["ropewerks.bridge.stop"];
            var (hinge, winch) = Bridge(12); yield return .3; stop(hinge, true); double Up() => atlas.GetAllBodies().FirstOrDefault(b => b.Name == "bridge") is { } d && d.DirectionToWorld(new Vec3d(1, 0, 0)) is var e ? Math.Atan2(e.Y, e.X) * GameMath.RAD2DEG : 0;
            IEnumerable<double> Until(System.Func<bool> done, double seconds) { double t0 = clock; while (!done() && clock - t0 < seconds) { Run(.5); yield return .02; } }
            string err = shut(hinge); foreach (var w in Until(() => Up() > 20, 20)) yield return w; double alone = Up(); var said = state(hinge); Check("shut from afar with no shaft and nobody at the crank, it does not move, and it says why", alone < 2 && (err != null || said[0] == "stuck"), $"{alone:0} degrees after 20 s, answer '{err}', state {said[0]}, {said[1]}");
            // By hand it goes up, and the jerk with which tons begin to move is no reason to say that they are too heavy.
            var hand = new Guest(sapi, "bridgeman"); Stand(hand, Mid(winch, x: -1.2, y: 0)); for (int i = 0; i < 40 && Up() < 72; i++) { Crank(hand, winch, 2); yield return .02; } double top = Up(); Run(4); Check("one pair of hands raises it, is not told that it is too heavy, and it stays up", top > 70 && Up() > 65 && !hand.Told.Contains("ropewerks-winch-too-heavy"), $"{top:0} degrees, {Up():0} four seconds later, told {string.Join(" ", hand.Told)}"); open(hinge); foreach (var w in Until(() => state(hinge)[0] is "down" or "stuck", 60)) yield return w; for (int i = 0; i < 200 && atlas.GetAllBodies().Count > 0; i++) { Run(.2); yield return .05; }
            // Somebody who can turn a crank comes and stands beside it.
            EntityAgent Villager(double x, double y, double z) { var type = sapi.World.EntityTypes.First(t => t.Code.Path.StartsWith("villager")); var e = (EntityAgent)sapi.World.ClassRegistry.CreateEntity(type); e.Pos.SetPos(x, y, z); e.PositionBeforeFalling.Set(e.Pos.XYZ); sapi.World.SpawnEntity(e); return e; }
            var man = Villager(winch.X + .5, winch.Y, winch.Z + 1.5); yield return .5;
            shut(hinge); foreach (var w in Until(() => state(hinge)[0] is "up" or "none", 200)) yield return w; said = state(hinge); Check("with a villager at the crank it goes up", said[0] == "up" && Up() > 70, $"{Up():0} degrees after {clock:0} s, {said[0]} {said[1]}, the chain pulls {Is<WinchEntity>(winch).Rope.Tension:0} N, the villager stands {man.Pos.DistanceTo(Mid(winch)):0.0} away"); man.Die(EnumDespawnReason.Removed); yield return .3; { var d = atlas.GetAllBodies().First(b => b.Name == "bridge"); var c = d.WorldToLocal(d.Position); Log(FormattableString.Invariant($"the bridge weighs {d.Mass:0} kg, its middle lies {c.X - .5:0.00} in front of the hinge and {c.Y - .5:0.00} above it")); }
            err = open(hinge); var way = new StringBuilder(); foreach (var w in Until(() => { var c = Is<WinchEntity>(winch).Rope; var d = atlas.GetAllBodies().FirstOrDefault(b => b.Name == "bridge"); way.Append(FormattableString.Invariant($" {Up():0.0}/{c.Length:0.00}/{c.Tension:0}/{(d?.IsSleeping == true ? "asleep" : "")}")); return state(hinge)[0] is "down" or "stuck"; }, 60)) yield return w; if (Environment.GetEnvironmentVariable("ROPE_TRACE") == "1") Log("trace" + way); for (int i = 0; i < 200 && atlas.GetAllBodies().Count > 0; i++) { Run(.2); yield return .05; } said = state(hinge); Check("opened from afar it comes down by its own weight, with nobody there, and is blocks again", err == null && said[0] == "down" && atlas.GetAllBodies().Count == 0 && Code(P(7, 12, 2)).StartsWith("game:plankslab"), $"{said[0]} {said[1]}, {atlas.GetAllBodies().Count} bodies, {Code(P(7, 12, 2))}");
            Shaft(winch, 10); for (int i = 0; i < 80 && Is<WinchEntity>(winch).Power.Turns < 5; i++) yield return .1; err = shut(winch); for (int i = 0; i < 400 && state(winch)[0] != "up"; i++) { Run(.2); yield return .03; } said = state(winch); Check("with a shaft on the winch nobody has to be there", err == null && said[0] == "up", $"{Up():0} degrees, {said[0]} {said[1]}, {Is<WinchEntity>(winch).Power.Turns:0} turns a minute"); Clear(); Tidy();
            // A mill that starts from rest. It has taken in the slack, takes hold of the chain, and gets hardly anywhere at first. That is no reason to give up.
            (hinge, winch) = Bridge(12); yield return .3; stop(hinge, true); Shaft(winch, 10); for (int i = 0; i < 80 && Is<WinchEntity>(winch).Power.Turns < 5; i++) yield return .1; var mill = Is<WinchEntity>(winch).Power.Network; void Crawl(double seconds, float speed, System.Func<bool> until) { for (double t = 0; t < seconds && !until(); t += .05) { mill.Speed = Math.Sign(mill.Speed) < 0 ? -speed : speed; Run(.05); } }
            shut(winch); Crawl(20, .05f, () => Is<WinchEntity>(winch).Rope.Tension > 500 || Up() > .5); double taut = Is<WinchEntity>(winch).Rope.Tension, low = Up(); shut(winch); Crawl(3, .01f, () => state(winch)[0] == "stuck"); var slow = state(winch); double pulls = Is<WinchEntity>(winch).Rope?.Tension ?? 0; for (int i = 0; i < 400 && state(winch)[0] is not ("up" or "stuck"); i++) { Run(.2); yield return .03; } said = state(winch);
            Check("a mill that comes up to speed slowly is not told that the bridge is too heavy, and raises it", taut > 500 && low < 1 && slow[0] != "stuck" && said[0] == "up", $"the chain pulls {taut:0} N at {low:0.0} degrees, three seconds later {pulls:0} N and it says {slow[0]} {slow[1]}, in the end {said[0]} {said[1]} at {Up():0} degrees"); Clear(); Tidy();
            // Two winches, and a crank hand at one of them only: when the bridge is up, it is up for both.
            (hinge, winch) = Bridge(12, 0, 3); yield return .3; stop(hinge, true); man = Villager(winch.X + .3, winch.Y, winch.Z - .5); yield return .5; double far = man.Pos.DistanceTo(Mid(P(-1, 21, 3))); shut(hinge); foreach (var w in Until(() => Up() > 74 && state(hinge)[0] is "up" or "none", 120)) yield return w; said = state(hinge); Check("with two winches and somebody at one of them it is up when it is up", far > 2.5 && Up() > 70 && said[0] == "up", $"{Up():0} degrees, {said[0]} {said[1]}, the other winch is {far:0.0} away from the villager"); man.Die(EnumDespawnReason.Removed);
        }

        // ------------------------------------------------------------ what rings cost while nothing happens

        IEnumerable<double> Costs()
        {
            yield return .05; // The best of many short rounds: what other programs take of the processor meanwhile is not what a look costs. And a second to warm up, as a server has long behind it.
            double cost = 0; IEnumerable<double> Look(IEnumerable<BlockPos> rings, string what = "Watch") { var all = rings.Select(p => Tick(ba.GetBlockEntity(p), what)).ToList(); double Round(int looks) { var w = Stopwatch.StartNew(); for (int n = 0; n < looks; n++) foreach (var a in all) a(.2f); return w.Elapsed.TotalMilliseconds * 1000 / (looks * all.Count); } for (int i = 0; i < 10; i++) { Round(100); yield return .1; } cost = 1e9; for (int i = 0; i < 40; i++) cost = Math.Min(cost, Round(20)); }
            Set("planks-oak-ud", 0, 0, 0, 7, -8, 8); var wall = new List<BlockPos>(); for (int z = -8; z <= 8; z += 2) for (int y = 1; y <= 7; y += 2) wall.Add(Set("ropewerks:ring-east", 1, y, z)); yield return .3; foreach (var w in Look(wall)) yield return w; double fixedTo = cost; Tidy();
            Set("planks-oak-ud", 0, 3, 0, 3, 0, 3); var basket = new List<BlockPos> { Set("ropewerks:ring-up", 0, 4, 0), Set("ropewerks:ring-up", 3, 4, 3) }; yield return .3; foreach (var w in Look(basket)) yield return w; double lies = cost; for (int i = 0; i < 30; i++) atlas.AddRope(Coil("flax").Spec, RopeEnd.ToWorld(Mid(P(10, 0, i - 15)), P(10, 0, i - 15)), RopeEnd.Loose(), 3, 3); Run(.1); foreach (var w in Look(basket)) yield return w; double among = cost;
            Check("a ring that has nothing to do costs next to nothing", fixedTo < 3 && lies < 3 && among < 6, $"{fixedTo:0.0} microseconds a look in a wall, {lies:0.0} on a basket of 64 blocks, {among:0.0} with thirty ropes about");
            var idle = Enumerable.Range(0, 10).Select(i => Set("ropewerks:winch-south", 5, 0, i - 5)).ToList(); for (int i = 0; i < 170; i++) atlas.AddRope(Coil("flax").Spec, RopeEnd.ToWorld(Mid(P(12 + i / 30, 0, i % 30 - 15)), P(12 + i / 30, 0, i % 30 - 15)), RopeEnd.Loose(), 3, 3); Run(.2); foreach (var w in Look(idle, "Turn")) yield return w; double none = cost;
            // And it still finds a rope that somebody else has put on it.
            var late = Is<WinchEntity>(idle[0]); bool before = late.Rope == null; var on = atlas.AddRope(Coil("flax").Spec, RopeEnd.Loose(), RopeEnd.ToWorld(Mid(idle[0]), idle[0]), 1, 9); on.Note = WinchEntity.Mark; Run(.3); bool found = (Guid)HarmonyLib.AccessTools.Field(typeof(WinchEntity), "id").GetValue(late) == on.Id && late.Rope?.Id == on.Id;
            Check("an empty winch costs next to nothing among two hundred ropes, and finds one that is put on it", none < 6 && before && found, $"{none:0.0} microseconds a look, empty before {before}, found {found}");
            var hinges = Enumerable.Range(0, 10).Select(i => Set("ropewerks:hinge-east", 7, 0, i - 5)).ToList(); yield return .3; foreach (var w in Look(hinges)) yield return w; double hinge = cost;
            Check("a resting hinge costs next to nothing among two hundred ropes", hinge < 3, $"{hinge:0.0} microseconds a look");
            for (int i = 0; i < 100; i++) atlas.AddRope(Coil("flax").Spec, RopeEnd.ToWorld(Mid(P(-10, 0, i % 20 - 10)), P(-10, 0, i % 20 - 10)), RopeEnd.ToWorld(Mid(P(-7, 0, i % 20 - 10)), P(-7, 0, i % 20 - 10)), 3.2, 3.2); Run(3);
            double HandsRound(int looks) { var w = Stopwatch.StartNew(); for (int n = 0; n < looks; n++) hands(.05f); return w.Elapsed.TotalMilliseconds * 1000 / looks; }
            double PhysRound(int looks) { var w = Stopwatch.StartNew(); for (int n = 0; n < looks; n++) physics(.05f); return w.Elapsed.TotalMilliseconds * 1000 / looks; }
            for (int i = 0; i < 10; i++) { HandsRound(20); PhysRound(10); yield return .05; }
            double tickUs = 1e9, physUs = 1e9; for (int i = 0; i < 40; i++) { tickUs = Math.Min(tickUs, HandsRound(10)); physUs = Math.Min(physUs, PhysRound(5)); }
            Check("RopeSystem.Hands and sleeping rope physics stay fast among three hundred ropes", tickUs < 100 && physUs < 1000, $"Hands {tickUs:0.0} us/tick, Atlas physics {physUs:0.0} us/tick ({atlas.Ropes.Count} ropes)");
        }

        // ------------------------------------------------------------ through a restart

        IEnumerable<double> Before()
        {
            yield return .05; Set("rock-granite", -6, -6, 0, 10, 0, 0); var at = Set("ropewerks:winch-south", -6, 11, 0); yield return .3; var who = new Guest(sapi, "saver", Coil("iron").Roll(25)); Click(who, at); var w = Is<WinchEntity>(at); var chain = w.Rope; w.Set(3); var stone = Load(chain.PointAt(0), "rock-granite"); atlas.TieRope(chain.Id, false, TopOf(stone)); atlas.SetRopeLength(chain.Id, 6, 25); Run(10);
            var raft = Raft(0, 3, (0, 1, 0, "game:rock-granite")); Place(raft, raft.Position.AddCopy(4, 0, 0)); Run(3); who.Bar[0].Itemstack = Coil("flax").Roll(12); Stand(who, raft.LocalToWorld(new Vec3d(.5, 1, -2.5))); foreach (int z in new[] { -2, 2 }) { ropes.Tie(who.Player, who.Slot, Top(atlas.LivePos(raft.Id, 0, 0, z))); if (z < 0) foreach (var (x, y) in new[] { (2.5, -1.5), (2.5, 2), (.5, 3.5) }) Walk(who, raft.LocalToWorld(new Vec3d(x, 1, y))); } var lash = atlas.Ropes.First(r => r.Id != chain.Id); Run(2);
            var ring = Set("rock-granite", -2, 0, 6); Set("ropewerks:ring-up", -2, 1, 6); Is<RingEntity>(P(-2, 1, 6)).OwnerUid = "saver"; Is<RingEntity>(P(-2, 1, 6)).MarkDirty();
            Check("before the restart a stone hangs on a winch, and a box is tied down", chain.B.Tie == RopeTie.World && lash.Guides.Count == 2, $"{chain.Length:0.00} out, {lash.Guides.Count} bends");
            var wheel = Pylon("cablewheel", 12, 6, -8); var other = Pylon("cablewheel", 12, 6, 8); yield return .1; var miller = new Guest(sapi, "cabler", Coil("flax").Roll(50)); Click(miller, wheel); Click(miller, other); var line = Cableways.LineAt(wheel); if (line == null) { Check("a cableway hangs before the restart", false, $"told {string.Join(" ", miller.Told)}"); yield break; }
            Hang(miller, line, 5); miller.Slot.Itemstack = new ItemStack(sapi.World.GetItem(new AssetLocation("game:flint")), 40); At(miller, line.Place(5, out _)); Deed(miller, line, CableAct.Put, 5); miller.Slot.Itemstack = null; Click(miller, wheel, box: BlockCableWheel.Screw); line.Gone = 3.5;
            sapi.WorldManager.SaveGame.StoreData("ropetest", Encoding.UTF8.GetBytes(string.Join(" ", new object[] { o.X, o.Y, o.Z, chain.Id, chain.Length, stone.Id, stone.Position.Y, lash.Id, lash.Length, raft.Id, line.Id, line.Notch }.Select(v => string.Format(CultureInfo.InvariantCulture, "{0:R}", v is double ? v : v.ToString()))))); yield return .3;
        }

        /// <summary>A world that a version players have already has built and saved. See tests/RopeOld.</summary>
        static string CoilText(ItemStack x) => FormattableString.Invariant($"{x.Collectible.Code.Path}:{ItemCoil.LengthOf(x):0.00}:{((ItemCoil)x.Collectible).SpecOf(x).Breaks / 9810:0.00}{(ItemCoil.IsSpliced(x) ? ":spliced" : "")}");
        IEnumerable<double> Upgraded()
        {
            yield return 1; var s = Encoding.UTF8.GetString(sapi.WorldManager.SaveGame.GetData("ropeold")).Split(' '); double N(int i) => double.Parse(s[i], CultureInfo.InvariantCulture); o = new BlockPos(int.Parse(s[0]), int.Parse(s[1]), int.Parse(s[2]), 0); var at = P(-6, 11, 0); var loose = Is<WinchEntity>(P(-10, 4, 0)); int freed = loose?.Gear ?? 0; built.Add(at); built.Add(P(-10, 4, 0)); built.Add(P(-2, 1, 6)); Run(5);
            var chain = atlas.GetRope(Guid.Parse(s[3])); var stone = atlas.GetBody(Guid.Parse(s[5])); var w = Is<WinchEntity>(at); Check("in a world of the version before, the stone still hangs on its winch, with the same lever and screw", chain != null && stone != null && w?.Rope?.Id == chain.Id && w.Gear == 0 && w.Notch == 3 && Math.Abs(chain.Length - N(4)) < .05 && Math.Abs(stone.Position.Y - N(6)) < .15 && Math.Abs(chain.Full - 25) < 1e-6, $"{chain?.Length:0.00} out, was {N(4):0.00}, gear {w?.Gear}, screw {w?.Notch}, {stone?.Position.Y - N(6):0.00} higher");
            Check("a winch that was released is still released, with its own rope and its screw", freed == -1 && loose.Gear == -1 && loose.Notch == 1 && loose.Rope?.Id == Guid.Parse(s[13]) && Math.Abs(loose.Rope.Full - 15) < 1e-6 && Math.Abs(loose.Rope.Length - N(14)) < .05, $"gear {freed} then {loose?.Gear}, screw {loose?.Notch}, {loose?.Rope?.Length:0.00} out, was {N(14):0.00}");
            var thick = atlas.GetRope(Guid.Parse(s[7])); var hang = atlas.GetRope(Guid.Parse(s[9])); bool hooks = bool.Parse(s[15]); Check(hooks ? "three strands are still three, with their splice, and the hook is still on its rope" : "three strands are still three, and the rope that hangs down is there", thick != null && Math.Abs(thick.Spec.Breaks - N(8)) < 1 && Math.Abs(thick.Full - 9) < 1e-6 && HookOps.HasSplice(thick, false) == hooks && hang != null && HookOps.HasHook(hang, false) == hooks && atlas.Ropes.Count == 4 && atlas.GetAllBodies().Count == 1, $"bears {thick?.Spec.Breaks / 9810:0.0} t, {thick?.Full:0.0} long, note {thick?.Note}, the other {hang?.Note}, {atlas.Ropes.Count} ropes, {atlas.GetAllBodies().Count} bodies");
            var codes = s[10].Split(',').ToList(); var now = codes.Select((c, i) => Code(P(-10 + 2 * i, 1, 10))).ToList(); Check("every block stands where it stood, and the ring still knows whose it is", now.SequenceEqual(codes) && Is<RingEntity>(P(-2, 1, 6))?.OwnerUid == "saver", $"{string.Join(" ", now.Select((c, i) => c == codes[i] ? c : c + " INSTEAD OF " + codes[i]))}, ring of {Is<RingEntity>(P(-2, 1, 6))?.OwnerUid}");
            var chest = ba.GetBlockEntity(P(8, 0, 0)) as BlockEntityContainer; var things = chest == null ? new List<ItemStack>() : Enumerable.Range(0, chest.Inventory.Count).Select(i => chest.Inventory[i].Itemstack).Where(x => x != null).ToList(); var coils = things.Where(x => x.Collectible is ItemCoil).Select(CoilText).ToList(); var were = s[12].Split(',');
            Check("everything in the chest is still there, and every coil and ladder is as long and as strong as before", were.Length == 7 && things.Select(x => x.Collectible.Code.ToString()).SequenceEqual(s[11].Split(',')) && coils.SequenceEqual(were), $"{things.Count} things of {s[11].Split(',').Length}, {string.Join(" ", coils.Select((c, i) => i < were.Length && c == were[i] ? c : c + " INSTEAD OF " + were.ElementAtOrDefault(i)))}");
            var who = new Guest(sapi, "newcomer"); if (w != null && chain != null) { double was = chain.Length; Stand(who, Mid(at, x: 1.6, y: 0)); Click(who, at); Run(1); Click(who, at); Run(5); double held = chain.Length, low = stone.Position.Y; Run(5); Check("and the winch lets out and then holds", chain.Length > was + .5 && w.Gear == 0 && Math.Abs(chain.Length - held) < .05 && stone.Position.Y > low - .1, $"let out {chain.Length - was:0.0}, then {chain.Length - held:0.00} in 5 s, the stone {stone.Position.Y - low:0.00}, gear {w.Gear}"); }
            if (thick != null) { Stand(who, thick.PointAt(1).AddCopy(0, 0, .8)); Do(who, thick, RopeAct.CoilUp); var got = who.Bar.Select(q => q.Itemstack).FirstOrDefault(q => q?.Collectible is ItemCoil); Check("and the rope coils up with all its strands", got != null && atlas.GetRope(thick.Id) == null && Math.Abs(ItemCoil.LengthOf(got) - 9) < 1e-6 && Math.Abs(((ItemCoil)got.Collectible).SpecOf(got).Breaks - N(8)) < 1, $"{ItemCoil.LengthOf(got):0.0} blocks, told {who.Told.LastOrDefault()}"); }
        }

        int Recipes() => sapi.World.GridRecipes.Count(r => r.Output?.Code?.Domain == "ropewerks" && r.Enabled);

        /// <summary>The same world while the mod is switched off. What is built stays as it is, and nothing of it answers.</summary>
        IEnumerable<double> Resting()
        {
            yield return 1; var s = Encoding.UTF8.GetString(sapi.WorldManager.SaveGame.GetData("ropetest")).Split(' '); double N(int i) => double.Parse(s[i], CultureInfo.InvariantCulture); o = new BlockPos(int.Parse(s[0]), int.Parse(s[1]), int.Parse(s[2]), 0); var at = P(-6, 11, 0); var wheel = P(12, 6, -8);
            Check("switched off, nothing of this mod can be crafted", Recipes() == 0 && sapi.World.GridRecipes.Any(r => r.Enabled), $"{Recipes()} recipes"); for (int i = 0; i < 60; i++) physics(.05f); yield return .5;
            var chain = atlas.GetRope(Guid.Parse(s[3])); var stone = atlas.GetBody(Guid.Parse(s[5])); string Code(BlockPos p) => ba.GetBlock(p).Code.ToShortString(); string stand = string.Join(" ", new[] { at, P(-2, 1, 6), wheel }.Select(Code));
            Check("what is built stands there, and the stone still hangs", stand == "ropewerks:winch-south ropewerks:ring-up ropewerks:cablewheel" && atlas.Ropes.Count == 2 && chain != null && Math.Abs(chain.Length - N(4)) < .05 && stone != null && Math.Abs(stone.Position.Y - N(6)) < .1, $"{stand}, {atlas.Ropes.Count} ropes, {chain?.Length:0.00} out, was {N(4):0.00}, {stone?.Position.Y - N(6):0.00} higher");
            var who = new Guest(sapi, "idler"); Click(who, at); Click(who, wheel); bool lever = Is<WinchEntity>(at)?.Gear == 0; who.Slot.Itemstack = Coil("flax").Roll(10); Click(who, at); Click(who, wheel); var post = Set("rock-granite", 0, 0, -6); Stand(who, Mid(post, y: 0, z: 1.8)); var hands = EnumHandHandling.NotHandled; who.Slot.Itemstack.Collectible.OnHeldInteractStart(who.Slot, who.Body, Top(post), null, true, ref hands);
            Check("no click does anything, and the coil stays a coil", lever && Is<WinchEntity>(at)?.Gear == 0 && Math.Abs(who.Rope - 10) < 1e-6 && atlas.Ropes.Count == 2 && who.Told.Count == 0, $"lever left alone {lever}, {who.Rope:0.0} blocks in the hand, {atlas.Ropes.Count} ropes, told {string.Join(" ", who.Told)}"); ba.SetBlock(0, post);
        }

        IEnumerable<double> After()
        {
            yield return 1; var s = Encoding.UTF8.GetString(sapi.WorldManager.SaveGame.GetData("ropetest")).Split(' '); double N(int i) => double.Parse(s[i], CultureInfo.InvariantCulture); o = new BlockPos(int.Parse(s[0]), int.Parse(s[1]), int.Parse(s[2]), 0); var at = P(-6, 11, 0); built.Add(at); built.Add(P(-2, 1, 6)); Run(5);
            var chain = atlas.GetRope(Guid.Parse(s[3])); var stone = atlas.GetBody(Guid.Parse(s[5])); var w = Is<WinchEntity>(at); Check("after a restart the stone hangs where it hung, on the same winch with the same lever and screw", chain != null && stone != null && w?.Rope?.Id == chain.Id && w.Gear == 0 && w.Notch == 3 && Math.Abs(chain.Length - N(4)) < .05 && Math.Abs(stone.Position.Y - N(6)) < .1 && Math.Abs(chain.Full - 25) < 1e-6, $"{chain?.Length:0.00} out, was {N(4):0.00}, gear {w?.Gear}, screw {w?.Notch}, {stone?.Position.Y - N(6):0.00} higher");
            var lash = atlas.GetRope(Guid.Parse(s[7])); var raft = atlas.GetBody(Guid.Parse(s[9])); Check("the box is still tied down, with the same bends and nothing pulled tighter", lash != null && raft != null && lash.Guides.Count == 2 && Math.Abs(lash.Length - N(8)) < .05 && HookOps.HasToken(lash.Note, "lash:1") && lash.Tension < 200, $"{lash?.Guides.Count} bends, {lash?.Length:0.00} long, was {N(8):0.00}, pulls {lash?.Tension:0} N, note {lash?.Note}");
            Check("nothing is there twice, and the ring still knows whose it is", atlas.Ropes.Count == 2 && atlas.GetAllBodies().Count == 2 && Is<RingEntity>(P(-2, 1, 6))?.OwnerUid == "saver", $"{atlas.Ropes.Count} ropes, {atlas.GetAllBodies().Count} bodies, ring of {Is<RingEntity>(P(-2, 1, 6))?.OwnerUid}");
            var line = Cableways.LineAt(P(12, 6, -8)); foreach (int z in new[] { -8, 8 }) built.Add(P(12, 6, z)); var goods = line?.Buckets.Count == 1 ? CableBoxes.Read(line.Buckets[0].Goods, sapi.World) : null;
            Check("the cableway hangs as before, with its bucket in the same place and the same goods in it", line != null && line.Id == Guid.Parse(s[10]) && line.Notch == (int)N(11) && Math.Abs(line.Now(line.Buckets[0]) - 8.5) < .05 && goods is { Count: 1 } && goods[0].StackSize == 40 && goods[0].Collectible.Code.Path == "flint", $"{Cableways.Lines.Count()} lines, screw {line?.Notch}, {goods?.Count} stacks of {goods?.FirstOrDefault()?.StackSize}"); if (line != null) Cableways.TakeDown(line);
            var who = new Guest(sapi, "later"); if (w != null) { double was = chain.Length; Click(who, at); Run(1); Click(who, at); Check("and the winch still works", chain.Length > was + .5 && w.Gear == 0, $"let out {chain.Length - was:0.0}"); }
        }
    }
}
