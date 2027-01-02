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
using Vintagestory.API.Server;
using Vintagestory.GameContent.Mechanics;

namespace RopeRobot
{
    public sealed partial class Robot
    {
        // ------------------------------------------------------------ tie, untie, put away, pick up, walk round

        IEnumerable<double> Tying()
        {
            yield return .05; var who = new Guest(sapi, "sailor", Coil("flax").Roll(10)); var a = Set("rock-granite", 0, 0, 0); var b = Set("rock-granite", 6, 0, 0); var far = Set("rock-granite", 13, 0, 0);
            Stand(who, Mid(a, y: 0, z: 1.8)); ropes.Tie(who.Player, who.Slot, Top(a)); var r = InHand(who); Check("a click ties one end, and the coil stays in the hand", r?.A.Tie == RopeTie.World && r.B.Tie == RopeTie.Hand && Math.Abs(r.Full - 10) < 1e-6, $"{r?.A.Tie} and {r?.B.Tie}, {r?.Full:0.0} blocks"); if (r == null) yield break;
            Run(1); Walk(who, Mid(far, x: -3, y: 0)); Run(1); ropes.Tie(who.Player, who.Slot, Top(far)); Check("a post beyond its length is refused, and the rope is still in the hand", r.B.Tie == RopeTie.Hand && InHand(who) == r && who.Told.SequenceEqual(new[] { "ropewerks-too-short" }), $"told {string.Join(", ", who.Told)}, end {r.B.Tie}, {r.Length:0.0} out");
            // Back to the second post: what was paid out on the way is drawn in again, hand over hand.
            Walk(who, Mid(b, y: 0, z: 1.8)); double was = r.Length, most = 0, before = r.Length; ropes.Tie(who.Player, who.Slot, Top(b)); Run(5, () => { most = Math.Max(most, before - r.Length); before = r.Length; });
            double way = r.PointAt(0).DistanceTo(r.PointAt(r.Length)); Check("tied at the second post it is drawn in hand over hand until it is snug", r.A.Tie == RopeTie.World && r.B.Tie == RopeTie.World && who.Slot.Empty && most < .151 && r.Length < way * 1.01 + .05 && r.Tension < 700, $"from {was:0.00} to {r.Length:0.00} for a way of {way:0.00}, {most:0.00} at most at a time, pulls {r.Tension:0} N");
            Stand(who, Mid(b, y: 0, z: 1.8)); Do(who, r, RopeAct.CoilUp, true); Check("untied it is one coil again, as long as before", atlas.Ropes.Count == 0 && Math.Abs(who.Rope - 10) < 1e-6, $"{who.Rope:0.0} blocks in the bag, {atlas.Ropes.Count} ropes left, told {who.Told.LastOrDefault()}");
            // Somebody hangs on it: other mods can ask that, and nobody rolls it up under them. The rope beside it is free.
            var beside = new[] { Set("rock-granite", 0, 0, 2), Set("rock-granite", 6, 0, 2) }; var pair = new[] { (a, b), (beside[0], beside[1]) }.Select(x => { who.Slot.Itemstack = Coil("flax").Roll(8); Stand(who, Mid(x.Item1, y: 0, z: 1.2)); ropes.Tie(who.Player, who.Slot, Top(x.Item1)); var made = InHand(who); Stand(who, Mid(x.Item2, y: 0, z: 1.2)); ropes.Tie(who.Player, who.Slot, Top(x.Item2)); return made; }).ToArray(); Run(5);
            var mod = sapi.ModLoader.Systems.First(m => m.GetType().Name == "AtlasPhysicsModSystem"); var lines = HarmonyLib.AccessTools.Field(mod.GetType(), "ropes").GetValue(mod); var climber = new Guest(sapi, "climber"); double half = pair[0].Length / 2; Stand(climber, pair[0].PointAt(half).AddCopy(0, -1.1, 0)); string says = "", rolled = ""; int asked = who.Told.Count;
            HarmonyLib.AccessTools.Method(lines.GetType(), "Grip").Invoke(lines, new object[] { climber.Body.EntityId, new AtlasCore.Net.AtlasGripPacket { RopeId = pair[0].Id.ToString("N"), Along = (float)half } }); Guests.Online.Add(climber);
            try { says = $"{ropes.InUse(pair[0])} {ropes.InUse(pair[1])} {ropes.InUse(pair[0], climber.Player)}"; rolled = $"{ropes.CoilUp(who.Player, pair[0], true)}"; HarmonyLib.AccessTools.Method(lines.GetType(), "LetGo").Invoke(lines, new object[] { climber.Body.EntityId }); says += $" {ropes.InUse(pair[0])}"; rolled += $" {ropes.CoilUp(who.Player, pair[0], true)} {ropes.CoilUp(who.Player, pair[0], true)} {ropes.CoilUp(who.Player, pair[1], false)}"; } finally { Guests.Online.Clear(); }
            Check("other mods can ask who hangs on a rope and have it rolled up, and it stays while somebody hangs on it", says == "True False False False" && rolled == "False True False True" && who.Told.Skip(asked).SequenceEqual(new[] { "ropewerks-in-use" }) && atlas.Ropes.Count == 0 && Math.Abs(who.Rope - 16) < 1e-6, $"in use {says}, rolled up {rolled}, told {string.Join(" ", who.Told.Skip(asked))}, {who.Rope:0.0} blocks in the bag, {atlas.Ropes.Count} ropes left"); foreach (var s in who.Bar) s.Itemstack = null; who.Slot.Itemstack = Coil("flax").Roll(10); Clear();
            // Put away while one end is tied.
            Stand(who, Mid(a, y: 0, z: 1.8)); ropes.Tie(who.Player, who.Slot, Top(a)); r = InHand(who); (who.Bar[3].Itemstack, who.Bar[0].Itemstack) = (who.Bar[0].Itemstack, null); Run(2); int coils = who.Bar.Count(s => !s.Empty);
            Check("put away, the end falls, and no second coil is left in the bag", r != null && r.B.Tie == RopeTie.Loose && coils == 0 && Math.Abs(r.Length - 10) < 1e-6, $"end {r?.B.Tie}, {r?.Length:0.0} out, {coils} coils"); if (r == null) yield break;
            Stand(who, r.PointAt(r.Length).AddCopy(0, 0, .5)); Do(who, r, RopeAct.TakeEnd, true); Check("an empty hand picks the end up again", r.B.Tie == RopeTie.Hand && InHand(who)?.Id == r.Id, $"end {r.B.Tie}"); Clear(); Tidy(); yield return .1;
            // Two people and one rope. It lies loose, one has picked up an end, and somebody else comes for the other.
            bool Has(Guest g, IRope x) => x.B.Tie == RopeTie.Hand && x.B.EntityId == g.Body.EntityId && x.A.Tie != RopeTie.Hand && InHand(g)?.Id == x.Id;
            var one = new Guest(sapi, "first"); var two = new Guest(sapi, "second"); var lies = atlas.AddRope(Coil("flax").Spec, RopeEnd.Loose(), RopeEnd.Loose(), 6, 6, new[] { Mid(P(0, 0, 0), y: .1), Mid(P(6, 0, 0), y: .1) }); Run(1); Stand(one, lies.PointAt(lies.Length).AddCopy(0, 0, .6)); Do(one, lies, RopeAct.TakeEnd, true); Run(.5); Stand(two, lies.PointAt(0).AddCopy(0, 0, .6)); Do(two, lies, RopeAct.TakeEnd); Run(1);
            bool keeps = Has(one, lies), empty = two.Slot.Empty; string said = two.Told.LastOrDefault(); one.Slot.Itemstack = null; Run(.5); bool falls = lies.B.Tie == RopeTie.Loose && lies.A.Tie == RopeTie.Loose; Do(two, lies, RopeAct.TakeEnd); Run(.5); Check("while one holds an end, nobody else gets the other, and once it is put away they do", keeps && empty && said == "ropewerks-held" && falls && Has(two, lies), $"the first still has it {keeps}, the second got nothing {empty} and was told {said}, put away it falls {falls}, then the second has it {Has(two, lies)}"); Clear(); two.Slot.Itemstack = null;
            // One end is tied, and somebody has walked off with the other until nearly all of it is out. By the knot somebody hauls, and then wants to coil it up. The one who holds it hauls at the knot as well.
            var post = Set("rock-granite", 0, 0, 0); one.Slot.Itemstack = Coil("flax").Roll(3); Stand(one, Mid(post, y: 0, z: 1.8)); ropes.Tie(one.Player, one.Slot, Top(post)); var led = InHand(one); Walk(one, Mid(post, y: 0, z: 2.9)); Run(1); atlas.SetRopeLength(led.Id, led.Full, led.Full); Stand(two, Mid(post, x: 1.8, y: 0)); int before2 = two.Told.Count; Do(two, led, RopeAct.HaulIn); bool pulled = !Has(one, led); Do(two, led, RopeAct.CoilUp); bool coiled = atlas.GetRope(led.Id) == null || two.Rope > 0; Do(two, led, RopeAct.CoilUp, true); coiled |= atlas.GetRope(led.Id) == null || two.Rope > 0; atlas.SetRopeLength(led.Id, led.Full, led.Full); Do(one, led, RopeAct.HaulIn); bool own = !coiled && Has(one, led);
            Check("what somebody holds in the hand nobody turns round by hauling at the knot, and nobody else coils up", !pulled && !coiled && own && two.Told.Skip(before2).SequenceEqual(Enumerable.Repeat("ropewerks-held", 3)), $"turned {pulled}, coiled up {coiled}, still in the hand after hauling at the knot themselves {own}, told {string.Join(" ", two.Told.Skip(before2))}"); if (atlas.GetRope(led.Id) != null) { Do(one, led, RopeAct.CoilUp); Check("whoever holds it coils it up as before", atlas.Ropes.Count == 0 && Math.Abs(one.Rope - 3) < 1e-6, $"{one.Rope:0.0} blocks, told {one.Told.LastOrDefault()}"); } Clear();
            // Walked off with until it is all out, it slips. The hand is in front of the body, and what counts is the hand, or one could pull tons for the last half a block.
            one.Slot.Itemstack = Coil("flax").Roll(3); Stand(one, Mid(post, y: 0, z: 1.8)); ropes.Tie(one.Player, one.Slot, Top(post)); led = InHand(one); int heard = one.Told.Count; Walk(one, Mid(post, y: 0, z: 2.9)); Run(.5); bool still = led?.B.Tie == RopeTie.Hand; double hard = 0; Walk(one, Mid(post, y: 0, z: 3.25)); Run(1, () => hard = Math.Max(hard, led.B.Tie == RopeTie.Hand ? led.Tension : 0));
            Check("when it is all out it slips from the hand, and nobody holds tons", still && led.B.Tie == RopeTie.Loose && one.Slot.Empty && one.Told.Skip(heard).Contains("ropewerks-slipped"), $"in the hand before {still}, afterwards {led?.B.Tie}, the hand held {hard:0} N after the last step, told {string.Join(" ", one.Told.Skip(heard))}"); Clear(); one.Slot.Itemstack = null;
            // An animal in a harness that belongs to somebody. Who may tie a coil to it?
            var type = sapi.World.GetEntityType(new AssetLocation("game:goat-mountain-adult-female")); var beast = (EntityAgent)sapi.World.ClassRegistry.CreateEntity(type); beast.Pos.SetPos(Mid(P(4, 0, 4), y: .1)); beast.PositionBeforeFalling.Set(beast.Pos.XYZ); sapi.World.SpawnEntity(beast); yield return .3; beast.WatchedAttributes.SetBool("atlasHarnessed", true); beast.WatchedAttributes.GetOrAddTreeAttribute("ownedby").SetString("uid", "master"); var may = new List<string>();
            // The owner is in group 5 now, whatever the harness says. Of the one who is gone this server knows nothing, so there the groups on the harness speak, and without any nobody else may.
            ((Vintagestory.Server.PlayerDataManager)sapi.PlayerData).PlayerDataByUid["owner"] = new Vintagestory.Server.ServerPlayerData { PlayerUID = "owner", PlayerGroupMemberShips = new() { [5] = new PlayerGroupMembership { GroupUid = 5, GroupName = "crew", Level = EnumPlayerGroupMemberShip.Member }, [8] = new PlayerGroupMembership { GroupUid = 8, GroupName = "market", Level = EnumPlayerGroupMemberShip.Member } } };
            // Group 8 is one that anybody may join by a command. Whoever does that is nobody's friend.
            var groups = sapi.Groups.PlayerGroupsById; groups[5] = new PlayerGroup { Uid = 5, Name = "crew", JoinPolicy = "inviteonly" }; groups[8] = new PlayerGroup { Uid = 8, Name = "market", JoinPolicy = "everyone" };
            foreach (var (name, whose, crew, mine, mode) in new[] { ("owner", "owner", "", 0, EnumGameMode.Survival), ("stranger", "owner", "7,12", 9, EnumGameMode.Survival), ("leaver", "owner", "7,12", 12, EnumGameMode.Survival), ("newcomer", "owner", "7,12", 5, EnumGameMode.Survival), ("master", "owner", "7,12", 0, EnumGameMode.Survival), ("builder", "owner", "", 0, EnumGameMode.Creative), ("friend", "owner", null, 5, EnumGameMode.Survival), ("visitor", "owner", null, 9, EnumGameMode.Survival), ("latecomer", "owner", "", 5, EnumGameMode.Survival), ("mate", "gone", "7,12", 12, EnumGameMode.Survival), ("passer", "gone", "7,12", 5, EnumGameMode.Survival), ("guesser", "gone", null, 5, EnumGameMode.Survival), ("joiner", "owner", "", 8, EnumGameMode.Survival), ("walk-in", "gone", "7,8", 8, EnumGameMode.Survival), ("anybody", null, null, 0, EnumGameMode.Survival) })
            {
                if (whose == null) { beast.WatchedAttributes.RemoveAttribute("atlasHarnessOwner"); beast.WatchedAttributes.RemoveAttribute("atlasHarnessGroups"); } else { beast.WatchedAttributes.SetString("atlasHarnessOwner", whose); if (crew == null) beast.WatchedAttributes.RemoveAttribute("atlasHarnessGroups"); else beast.WatchedAttributes.SetString("atlasHarnessGroups", crew); }
                var g = new Guest(sapi, name, Coil("flax").Roll(10)) { Mode = mode, Groups = mine == 0 ? Array.Empty<PlayerGroupMembership>() : new[] { new PlayerGroupMembership { GroupUid = mine, GroupName = "crew", Level = EnumPlayerGroupMemberShip.Member } } }; Stand(g, beast.Pos.XYZ.AddCopy(0, 0, 1.5)); bool done = ropes.TieToEntity(g.Player, g.Slot, beast); if (done && InHand(g)?.A.Tie == RopeTie.Entity) may.Add(name); else if (g.Told.LastOrDefault() != "ropewerks-animal-not-yours") may.Add(name + "?" + g.Told.LastOrDefault()); g.Slot.Itemstack = null; Clear();
            }
            // Its lead hangs on a post. Who may not hitch it up does not get it by opening the knot over there either.
            beast.WatchedAttributes.SetString("atlasHarnessOwner", "owner"); beast.WatchedAttributes.SetString("atlasHarnessGroups", "7"); var peg = Set("rock-granite", 0, 0, -3); var lead = atlas.AddRope(Coil("flax").Spec, RopeEnd.ToEntity(beast.EntityId, new Vec3d(0, .9, 0), 0), RopeEnd.ToWorld(Mid(peg, y: 1.04), peg), beast.Pos.XYZ.DistanceTo(Mid(peg)) + 1, 10); var led2 = new List<string>();
            foreach (var name in new[] { "stranger", "owner" }) { var g = new Guest(sapi, name); Stand(g, Mid(peg, y: 0, z: -.8)); Do(g, lead, RopeAct.OpenKnot, true); led2.Add($"{name} {lead.B.Tie} {g.Told.LastOrDefault()}"); } Check("nobody else gets such an animal by opening the knot of its lead", led2.SequenceEqual(new[] { "stranger World ropewerks-animal-not-yours", "owner Hand " }) && lead.A.Tie == RopeTie.Entity, $"{string.Join("; ", led2)}");
            // Cut loose or dropped, its end lies in the grass.
            led2.Clear(); atlas.TieRope(lead.Id, true, RopeEnd.Loose()); Run(1); foreach (var name in new[] { "stranger", "owner" }) { var g = new Guest(sapi, name); Stand(g, lead.PointAt(lead.Length).AddCopy(0, 0, .5)); Do(g, lead, RopeAct.TakeEnd, true); led2.Add($"{name} {lead.B.Tie} {g.Told.LastOrDefault()}"); } Check("nor by picking up the loose end of it", led2.SequenceEqual(new[] { "stranger Loose ropewerks-animal-not-yours", "owner Hand " }) && lead.A.Tie == RopeTie.Entity, $"{string.Join("; ", led2)}");
            // Nor by way of a hook: fitted to that end, or with a rope of one's own clipped onto a hook that hangs there.
            {
                led2.Clear(); atlas.RemoveRope(lead.Id); var dangles = atlas.AddRope(Coil("flax").Spec, RopeEnd.ToEntity(beast.EntityId, new Vec3d(0, .9, 0), 0), RopeEnd.Loose(), 3, 10); Run(1); Vec3d Beside() => dangles.PointAt(dangles.Length).AddCopy(0, 0, .5);
                foreach (var name in new[] { "stranger", "owner" }) { var g = new Guest(sapi, name, HookOps.MakeHookStack(sapi.World)); Stand(g, Beside()); Do(g, dangles, RopeAct.FitHook, true); led2.Add($"{name} {HookOps.HasHook(dangles, true)} {g.Told.LastOrDefault()}"); }
                foreach (var name in new[] { "stranger", "owner" })
                {
                    var g = new Guest(sapi, name, Coil("flax").Roll(20)); Stand(g, Mid(peg, y: 0, z: -.8)); ropes.Tie(g.Player, g.Slot, Top(peg)); if (InHand(g) is not { } mine0) { led2.Add(name + " no rope"); continue; }
                    Stand(g, Beside()); deed.Invoke(ropes, new object[] { g.Player, new RopeDeed { Rope = mine0.Id.ToString("N"), What = RopeAct.ClipToHook, TargetRope = dangles.Id.ToString("N"), TargetEndB = true } }); led2.Add($"{name} {mine0.B.Tie} {g.Told.LastOrDefault()}"); g.Slot.Itemstack = null; atlas.RemoveRope(mine0.Id);
                }
                Check("nor with a hook on that end, nor with a rope clipped onto one", led2.SequenceEqual(new[] { "stranger False ropewerks-animal-not-yours", "owner True ", "stranger Hand ropewerks-animal-not-yours", "owner Hook " }), $"{string.Join("; ", led2)}");
            }
            // Nor through a hook that is there already, whichever of the two ropes it is on: not by the knot at the post, and not by an end that lies in the grass.
            {
                led2.Clear(); RopeEnd AtBeast() => RopeEnd.ToEntity(beast.EntityId, new Vec3d(0, .9, 0), 0);
                foreach (var how in new[] { "its hook", "the hook of the post", "the grass" }) foreach (var name in new[] { "stranger", "owner" })
                {
                    foreach (var x in atlas.Ropes.ToList()) atlas.RemoveRope(x.Id); bool onPost = how == "the hook of the post", grass = how == "the grass"; var flax = Coil("flax").Spec; var near = Mid(peg, y: 1.04); var hitch = beast.Pos.XYZ.AddCopy(0, .9, 0); var meet = hitch + (near - hitch) * .4;
                    var lead3 = atlas.AddRope(flax, AtBeast(), RopeEnd.Loose(), 4, 10, new[] { hitch, meet }); var second = atlas.AddRope(flax, RopeEnd.ToWorld(near, peg), RopeEnd.Loose(), 6, 10, new[] { near, meet });
                    if (onPost) { second.Note = HookOps.AddToken(second.Note, HookOps.HookBToken); atlas.TieRope(lead3.Id, true, RopeEnd.ToHook(second.Id, true)); } else { lead3.Note = HookOps.AddToken(lead3.Note, HookOps.HookBToken); atlas.TieRope(second.Id, true, RopeEnd.ToHook(lead3.Id, true)); }
                    if (grass) atlas.TieRope(second.Id, false, RopeEnd.Loose()); Run(1); var g = new Guest(sapi, name); Stand(g, grass ? second.PointAt(0).AddCopy(0, 0, .5) : Mid(peg, y: 0, z: -.8)); Do(g, second, grass ? RopeAct.TakeEnd : RopeAct.OpenKnot);
                    led2.Add($"{how} {name} {(InHand(g)?.Id == second.Id ? "led" : "no")} {g.Told.LastOrDefault()}"); g.Slot.Itemstack = null;
                }
                Check("nor by a rope that is joined to its lead with a hook", led2.SequenceEqual(new[] { "its hook", "the hook of the post", "the grass" }.SelectMany(how => new[] { how + " stranger no ropewerks-animal-not-yours", how + " owner led " })), $"{string.Join("; ", led2)}");
            }
            Clear(); ba.SetBlock(0, peg);
            // Nor does anybody else let it go. A team on open land: rolled up, and cut in the middle. A stranger may when the sled is theirs or the land where it stands is, or somebody's animal could stand in their way for good; when an animal of their own is at the other end; when nothing says whose vehicle it is; and when the line is that of a harpoon.
            {
                led2.Clear(); var cart = atlas.CreateBody("raft", Mid(P(8, 0, 4), 0, 0, 0)); for (int x = 0; x < 3; x++) cart.SetBlock(x, 0, 0, "game:planks-oak-ud"); cart.IsAnchored = true; Run(.2);
                var field = new LandClaim { OwnedByPlayerUid = "stranger", LastKnownOwnerName = "stranger" }; field.Areas.Add(new Cuboidi(P(6, -3, 0), P(12, 6, 9))); var ox = (EntityAgent)sapi.World.ClassRegistry.CreateEntity(type); ox.Pos.SetPos(Mid(P(4, 0, 7), y: .1)); ox.PositionBeforeFalling.Set(ox.Pos.XYZ); sapi.World.SpawnEntity(ox); yield return .3; ox.WatchedAttributes.SetBool("atlasHarnessed", true); ox.WatchedAttributes.SetString("atlasHarnessOwner", "stranger");
                foreach (var (name, how) in new[] { ("stranger", "no name"), ("stranger", "open"), ("owner", "open"), ("stranger", "own sled"), ("stranger", "own land"), ("stranger", "own animal"), ("stranger", "harpoon"), ("stranger", "strange cart"), ("stranger", "own cart"), ("stranger", "strange ship"), ("stranger", "own ship"), ("mate", "strange ship"), ("stranger", "open ship"), ("stranger", "once driven ship") }) foreach (var act in new[] { RopeAct.CoilUp, RopeAct.Cut })
                {
                    if (how == "harpoon" && act == RopeAct.CoilUp) continue; // such a line is not rolled up by anybody
                    if (how != "no name") cart.SetTag("sledwerks.readiedby", how.EndsWith("cart") || how.EndsWith("ship") ? "" : how == "own sled" ? "stranger" : "somebody");
                    cart.SetTag("horizonshulls.lastdriver", how is "own cart" or "once driven ship" ? "stranger" : how == "strange cart" ? "somebody" : ""); cart.SetTag("horizonshulls.owner", how switch { "own ship" => "0;;stranger", "strange ship" or "once driven ship" => "0;12,15;somebody", "open ship" => "1;;somebody", _ => "" }); if (how == "own land") sapi.World.Claims.Add(field);
                    try
                    {
                        var team = atlas.AddRope(Coil("flax").Spec, RopeEnd.ToEntity(beast.EntityId, new Vec3d(0, .9, 0), 0), how == "own animal" ? RopeEnd.ToEntity(ox.EntityId, new Vec3d(0, .9, 0), 0) : RopeEnd.ToBody(cart.Id, new Vec3d(.5, 1.05, .5), new BlockPos(0, 0, 0, 0)), 6, 10); if (how == "harpoon") team.Note = "fangforge:harpoon:1"; var g = new Guest(sapi, name); if (name == "mate") g.Groups = new[] { new PlayerGroupMembership { GroupUid = 15, Level = EnumPlayerGroupMemberShip.Member } }; if (act == RopeAct.Cut) g.Bar[0].Itemstack = Tool(EnumTool.Knife);
                        Stand(g, act == RopeAct.Cut ? team.PointAt(3).AddCopy(0, 0, .6) : beast.Pos.XYZ.AddCopy(1.5, 0, 0)); Do(g, team, act, along: 3); bool freed = act == RopeAct.CoilUp ? atlas.GetRope(team.Id) == null && g.Rope > 9.9 : atlas.Ropes.Count == 2; led2.Add($"{name} {how} {act} {(freed ? "yes" : g.Told.LastOrDefault() ?? "nothing")}");
                    }
                    finally { if (how == "own land") sapi.World.Claims.Remove(field); } foreach (var x in atlas.Ropes.ToList()) atlas.RemoveRope(x.Id);
                }
                ox.Die(EnumDespawnReason.Removed); Clear();
                Check("nobody else lets such an animal go, by rolling up its rope or by cutting it, except whoever it stands in the way of", led2.SequenceEqual(new[] { "stranger no name", "stranger open", "owner open", "stranger own sled", "stranger own land", "stranger own animal", "stranger harpoon", "stranger strange cart", "stranger own cart", "stranger strange ship", "stranger own ship", "mate strange ship", "stranger open ship", "stranger once driven ship" }.SelectMany(w => new[] { "CoilUp", "Cut" }.Where(a => w != "stranger harpoon" || a == "Cut").Select(a => $"{w} {a} {(w is "stranger open" or "stranger strange cart" or "stranger strange ship" or "stranger once driven ship" ? "ropewerks-animal-not-yours" : "yes")}"))), $"{string.Join("; ", led2)}");
            }
            Check("to an animal in harness only whoever put it on ties a rope, their group, the owner of the animal, a builder, and everybody when nobody's name is on the harness", may.SequenceEqual(new[] { "owner", "newcomer", "master", "builder", "friend", "latecomer", "mate", "anybody" }), $"tied by {string.Join(" ", may)}");
            // In a town: the land where the animal and a sled stand is somebody else's. The own animal in the own harness asks nobody there. For a friend, for a harness on somebody else's animal and for the town's own sled the land is asked, whichever end is tied first. A sled that they have readied themselves is theirs. Then only the sled stands on that land and the animal beside it, so that it shows which place is asked. Without the town all of them may.
            {
                var says0 = beast.WatchedAttributes; says0.SetString("atlasHarnessOwner", "owner"); says0.SetString("atlasHarnessGroups", "5"); var at0 = beast.Pos.AsBlockPos; var sled = atlas.CreateBody("raft", Mid(P(8, 0, 4), 0, 0, 0)); for (int x = 0; x < 3; x++) sled.SetBlock(x, 0, 0, "game:planks-oak-ud"); sled.IsAnchored = true; Run(.2);
                var town = new LandClaim { OwnedByPlayerUid = "town", LastKnownOwnerName = "town" }; town.Areas.Add(new Cuboidi(at0.X - 3, at0.Y - 3, at0.Z - 5, at0.X + 12, at0.Y + 6, at0.Z + 5)); var yard = new LandClaim { OwnedByPlayerUid = "town", LastKnownOwnerName = "town" }; yard.Areas.Add(new Cuboidi(P(6, -3, 0), P(12, 6, 9))); var seen = new List<string>(); var stake = Set("rock-granite", 8, 0, -3);
                foreach (var (where, plot) in new[] { ("town", town), ("yard", yard), ("open", null) })
                {
                    if (plot != null) sapi.World.Claims.Add(plot);
                    try
                    {
                        foreach (var (name, mine, master, readied) in new[] { ("owner", 0, "", "town"), ("owner", 0, "", "owner"), ("friend", 5, "", "town"), ("owner", 0, "master", "town") })
                        {
                            says0.GetTreeAttribute("ownedby").SetString("uid", master); sled.SetTag("sledwerks.readiedby", readied); Guest Here(ItemStack coil) { var h = new Guest(sapi, name, coil) { Groups = mine == 0 ? Array.Empty<PlayerGroupMembership>() : new[] { new PlayerGroupMembership { GroupUid = mine, GroupName = "crew", Level = EnumPlayerGroupMemberShip.Member } } }; Stand(h, beast.Pos.XYZ.AddCopy(1.5, 0, 0)); return h; }
                            string Why(Guest h) => h.Told.Contains("noprivilege-use-landclaimed") ? "land" : h.Told.LastOrDefault() ?? "nothing"; var g = Here(Coil("flax").Roll(10)); string tied = ropes.TieToEntity(g.Player, g.Slot, beast) && InHand(g)?.A.Tie == RopeTie.Entity ? "yes" : Why(g);
                            // With that rope in the hand to the sled of the town.
                            string onto = "-"; if (InHand(g) is { } held) { g.Told.Clear(); Stand(g, Mid(P(7, 0, 4), y: 0)); ropes.Tie(g.Player, g.Slot, Top(atlas.LivePos(sled.Id, 0, 0, 0))); onto = held.B.Tie == RopeTie.Body ? "yes" : Why(g); } g.Slot.Itemstack = null; Clear2();
                            // The other way round: first to the sled, then to the animal.
                            g = Here(Coil("flax").Roll(10)); Stand(g, Mid(P(7, 0, 4), y: 0)); ropes.Tie(g.Player, g.Slot, Top(atlas.LivePos(sled.Id, 0, 0, 0))); bool begun = InHand(g)?.A.Tie == RopeTie.Body; g.Told.Clear(); string back = begun && ropes.TieToEntity(g.Player, g.Slot, beast) && atlas.Ropes.Any(x => x.A.Tie == RopeTie.Body && x.B.Tie == RopeTie.Entity) ? "yes" : begun ? Why(g) : "no knot on the sled"; g.Slot.Itemstack = null; Clear2();
                            // Once round something on the sled, on its way to elsewhere.
                            g = Here(Coil("flax").Roll(10)); string round = "-"; if (ropes.TieToEntity(g.Player, g.Slot, beast)) { g.Told.Clear(); Stand(g, Mid(P(7, 0, 4), y: 0)); round = ropes.WrapPost(g.Player, g.Slot, Top(atlas.LivePos(sled.Id, 0, 0, 0))) ? "yes" : Why(g); } g.Slot.Itemstack = null; Clear2();
                            // Untied at the sled, and coiled up from the animal. A knot at an animal does not open by itself.
                            string Off(RopeAct act) { var trace = atlas.AddRope(Coil("flax").Spec, RopeEnd.ToEntity(beast.EntityId, new Vec3d(0, .9, 0), 0), RopeEnd.ToBody(sled.Id, new Vec3d(.5, 1.05, .5), new BlockPos(0, 0, 0, 0)), 6, 10); var h = Here(null); Do(h, trace, act, act == RopeAct.OpenKnot); string got = act == RopeAct.CoilUp ? h.Rope > 9.9 ? "yes" : Why(h) : InHand(h)?.Id == trace.Id ? "yes" : Why(h); h.Slot.Itemstack = null; Clear2(); return got; }
                            // The same with a hook between them. The animal has a short lead with a hook on it. First a rope that is clipped on there already goes to the sled, then one that runs round the sled already is clipped on.
                            IRope Short() { var from = beast.Pos.XYZ.AddCopy(0, .9, 0); var s = atlas.AddRope(Coil("flax").Spec, RopeEnd.ToEntity(beast.EntityId, new Vec3d(0, .9, 0), 0), RopeEnd.Loose(), 2.2, 10, new[] { from, from.AddCopy(0, -.6, -2) }); s.Note = HookOps.AddToken(s.Note, HookOps.HookBToken); return s; }
                            string Hooked(bool before)
                            {
                                var lead4 = Short(); var way = atlas.AddRope(Coil("flax").Spec, RopeEnd.ToWorld(Mid(stake, y: 1.04), stake), RopeEnd.Loose(), 12, 20); var h = Here(null); string got;
                                if (before)
                                {
                                    atlas.TieRope(way.Id, true, RopeEnd.ToHook(lead4.Id, true)); Stand(h, Mid(stake, y: 0, z: -.8)); Do(h, way, RopeAct.OpenKnot); if (InHand(h)?.Id != way.Id) got = "no rope, " + Why(h);
                                    else { h.Told.Clear(); Stand(h, Mid(P(7, 0, 4), y: 0)); ropes.Tie(h.Player, h.Slot, Top(atlas.LivePos(sled.Id, 0, 0, 0))); got = way.A.Tie == RopeTie.Body || way.B.Tie == RopeTie.Body ? "yes" : Why(h); }
                                }
                                else
                                {
                                    h.Slot.Itemstack = Coil("flax").Roll(20); h.Slot.Itemstack.Attributes.SetString(ItemCoil.Tied, way.Id.ToString("N")); atlas.TieRope(way.Id, true, RopeEnd.InHand(h.Body.EntityId)); Stand(h, Mid(P(7, 0, 4), y: 0)); if (!ropes.WrapPost(h.Player, h.Slot, Top(atlas.LivePos(sled.Id, 0, 0, 0)))) got = "no turn, " + Why(h);
                                    else { h.Told.Clear(); Stand(h, lead4.PointAt(lead4.Length).AddCopy(0, 0, -.5)); deed.Invoke(ropes, new object[] { h.Player, new RopeDeed { Rope = way.Id.ToString("N"), What = RopeAct.ClipToHook, TargetRope = lead4.Id.ToString("N"), TargetEndB = true } }); got = way.B.Tie == RopeTie.Hook ? "yes" : Why(h); }
                                }
                                h.Slot.Itemstack = null; Clear2(); return got;
                            }
                            seen.Add($"{where} {name}{(master == "" ? "" : " at the animal of a " + master)}{(readied == name ? " with a sled of their own" : "")}: tie {tied}, onto the sled {onto}, from the sled {back}, round it {round}, untie {Off(RopeAct.OpenKnot)}, coil up {Off(RopeAct.CoilUp)}, by a hook {Hooked(true)}, round it and onto a hook {Hooked(false)}");
                        }
                    }
                    finally { if (plot != null) sapi.World.Claims.Remove(plot); }
                }
                void Clear2() { foreach (var x in atlas.Ropes.ToList()) atlas.RemoveRope(x.Id); }
                const string All = "tie yes, onto the sled yes, from the sled yes, round it yes, untie yes, coil up yes, by a hook yes, round it and onto a hook yes", Half = "tie yes, onto the sled land, from the sled land, round it land, untie yes, coil up yes, by a hook land, round it and onto a hook land", None = "tie land, onto the sled -, from the sled land, round it -, untie land, coil up land, by a hook land, round it and onto a hook land"; const string Own = "owner with a sled of their own: ", Other = "owner at the animal of a master: ";
                Check("in somebody else's town the own animal in the own harness is tied and untied, and everything else asks the land it stands on", seen.SequenceEqual(new[] { "town owner: " + Half, "town " + Own + All, "town friend: " + None, "town " + Other + None, "yard owner: " + Half, "yard " + Own + All, "yard friend: " + Half, "yard " + Other + Half, "open owner: " + All, "open " + Own + All, "open friend: " + All, "open " + Other + All }), $"{string.Join("; ", seen)}"); Clear(); ba.SetBlock(0, stake);
            }
            beast.Die(EnumDespawnReason.Removed);
            // The same round a corner: from the knot to the hand it is not far, only the rope goes all the way round a wall.
            for (int y = 0; y < 4; y++) for (int z = -3; z < 3; z++) Set("rock-granite", 1, y, z); one.Slot.Itemstack = Coil("flax").Roll(4); Stand(one, Mid(post, y: 0, z: 1.8)); ropes.Tie(one.Player, one.Slot, Top(post)); led = InHand(one); heard = one.Told.Count; Walk(one, Mid(post, y: 0, z: 3.4)); bool free = led?.B.Tie == RopeTie.Hand;
            Walk(one, Mid(post, x: 2.6, y: 0, z: 3.4)); for (double z = 3.4; z > 1 && led.B.Tie == RopeTie.Hand; z -= .2) Walk(one, Mid(post, x: 2.6, y: 0, z: z)); Run(.5); double straight = one.Body.Pos.XYZ.DistanceTo(Mid(post, y: 1)); Check("round a corner it slips from the hand as well once all of it is out", free && led.B.Tie == RopeTie.Loose && straight < 3.4 && one.Told.Skip(heard).Contains("ropewerks-slipped"), $"in the hand before the corner {free}, afterwards {led.B.Tie}, {straight:0.0} away from the knot with 4 blocks of rope"); Clear(); one.Slot.Itemstack = null; for (int y = 0; y < 4; y++) for (int z = -3; z < 3; z++) ba.SetBlock(0, P(1, y, z));
            // Laid once round a second post on the way, that post holds for the hand. Without the turn less pull takes the rope out of it.
            {
                var bitt = Set("rock-granite", 0, 0, 4); one.Slot.Itemstack = Coil("flax").Roll(6); Stand(one, Mid(post, y: 0, z: 1.8)); ropes.Tie(one.Player, one.Slot, Top(post)); led = InHand(one); Walk(one, Mid(bitt, x: 1.4, y: 0, z: .5)); Walk(one, Mid(bitt, y: 0, z: 1.6)); bool laid = ropes.WrapPost(one.Player, one.Slot, Top(bitt)); Run(.5); double z = 1.6, hardest = 0;
                bool Held() => led.B.Tie == RopeTie.Hand; void Pull(double until) { for (; z < 4 && Held() && led.Tension < until; z += .003) { Stand(one, Mid(bitt, y: 0, z: z)); Run(.15, () => { if (Held()) hardest = Math.Max(hardest, led.Tension); }); } }
                Pull(RopeSystem.Pull * 1.6 * 1.5); double pulls = led.Tension; Run(1); bool bears = Held(); double bore = hardest; hardest = 0; atlas.ClearRopeGuides(led.Id); Run(.5); Pull(1e9); Check("one turn round a post on the way holds a pull that takes the rope out of the hand without it", laid && bears && pulls > RopeSystem.Pull * 1.6 * 1.4 && !Held() && hardest < bore, $"laid {laid}, {pulls:0} N with the turn, in the hand {bears}, {bore:0} N at most; without it {led.B.Tie} after {hardest:0} N, told {one.Told.LastOrDefault()}"); Clear(); one.Slot.Itemstack = null; ba.SetBlock(0, bitt);
            }
            // A ship sails off with the knot, slowly and fast, and somebody stands there facing her. The rope goes out of the hand before it tears.
            ba.SetBlock(0, post); foreach (var (of, fast) in new[] { ("flax", 1.0), ("flax", 4.0), ("iron", 1.0) })
            {
                var raft = Raft(0, 2); raft.IsAnchored = false; Run(1); one.Slot.Itemstack = Coil(of).Roll(4); one.Body.Pos.Yaw = GameMath.PI; Stand(one, Mid(P(0, 0, 0), y: 0, z: 4.2)); ropes.Tie(one.Player, one.Slot, Top(atlas.LivePos(raft.Id, 0, 0, 2))); led = InHand(one); bool aboard = led?.A.Tie == RopeTie.Body; heard = one.Told.Count; double tight = -1, slips = -1, strong = 0, begin = raft.Position.Z, start = clock;
                if (led != null) Run(6, () => { if (slips >= 0) return; strong = Math.Max(strong, led.Tension); if (tight < 0 && (led.Length > led.Full - .05 && led.Tension > RopeSystem.Pull * 1.6 || led.B.Tie != RopeTie.Hand)) tight = clock; if (led.B.Tie != RopeTie.Hand) slips = clock; else { raft.LinearVelocity = new Vec3d(0, 0, -fast); raft.Wake(); } });
                Check($"a ship that sails off at {fast:0} blocks a second takes a rope of {of} out of the hand, and it is whole", aboard && tight > 0 && slips >= tight && slips - tight < .5 && strong < led.EffectiveBreaks && atlas.Ropes.Count == 1 && Math.Abs(led.Full - 4) < 1e-6 && one.Told.Skip(heard).Contains("ropewerks-slipped"), $"tied aboard {aboard}, she went {begin - raft.Position.Z:0.0} blocks, tight after {tight - start:0.0} s, out of the hand {slips - tight:0.00} s later, {strong:0} N at most, {atlas.Ropes.Count} ropes, {led?.Full:0.0} blocks, told {one.Told.LastOrDefault()}"); Clear(); one.Slot.Itemstack = null; one.Body.Pos.Yaw = 0;
            }
            // A bridge between an open bank and a claimed one. Whoever pulls at one knot makes all of it shorter.
            var banks = new[] { Set("rock-granite", 0, 3, -5), Set("rock-granite", 0, 3, -4), Set("rock-granite", 8, 3, -5), Set("rock-granite", 8, 3, -4) }; var land = new LandClaim { OwnedByPlayerUid = "owner", LastKnownOwnerName = "owner" }; land.Areas.Add(new Cuboidi(P(8, 2, -6), P(10, 6, -2))); sapi.World.Claims.Add(land);
            var ends = banks.Select(c => RopeEnd.ToWorld(Mid(c, y: 1), c)).ToArray(); var bridge = atlas.AddSpan(new SpanSpec { Kind = "roperobot:bridge", Width = 1, Cable = Coil("flax").Spec }, ends[0], ends[1], ends[2], ends[3], 8.8, new bool[8]); Run(1); IRope Cable() => atlas.GetRope(bridge.LeftRopeId);
            bool Lies() => banks[0].Equals(Cable().A.Cell) && banks[2].Equals(Cable().B.Cell); bool lay = Lies(); double wide = bridge.Length; var stranger = new Guest(sapi, "stranger"); var holder = new Guest(sapi, "owner"); foreach (var g in new[] { stranger, holder }) Stand(g, Mid(banks[1], y: 1, z: 1.5));
            for (int k = 0; k < 6; k++) { Do(stranger, Cable(), RopeAct.HaulIn); yield return .1; } double kept = bridge.Length; for (int k = 0; k < 6; k++) { Do(holder, Cable(), RopeAct.HaulIn); yield return .1; }
            int gone = holder.Told.Count; foreach (bool endB in new[] { false, true }) { Stand(holder, Mid(banks[endB ? 3 : 1], y: 1, z: 1.5)); Do(holder, Cable(), RopeAct.CoilUp, endB); } Check("nobody coils up a cable of a bridge", Cable() != null && holder.Rope == 0 && holder.Told.Skip(gone).SequenceEqual(new[] { "ropewerks-bridge-cable", "ropewerks-bridge-cable" }), $"still there {Cable() != null}, {holder.Rope:0.0} blocks in the bag, told {string.Join(" ", holder.Told.Skip(gone))}");
            Check("a bridge with one bank on claimed land is drawn in only by whoever has the right on both, and its ends stay where they are", lay && Math.Abs(kept - wide) < 1e-6 && bridge.Length < wide - .2 && Lies(), $"{wide:0.00} long, after the stranger {kept:0.00}, after the owner {bridge.Length:0.00}, ends as before {lay} {Lies()}"); atlas.RemoveSpan(bridge.Id); sapi.World.Claims.Remove(land); Clear();
            // Tied to a post on claimed land, with its loose end outside: a stranger cannot coil it up from either end, and its owner can.
            {
                var claimPost = Set("rock-granite", -6, 0, -5); var claim = new LandClaim { OwnedByPlayerUid = "owner", LastKnownOwnerName = "owner", ProtectionLevel = 1 };
                claim.Areas.Add(new Cuboidi(claimPost.X - 1, claimPost.Y - 2, claimPost.Z - 1, claimPost.X + 1, claimPost.Y + 2, claimPost.Z + 1)); sapi.World.Claims.Add(claim);
                try
                {
                    var knot = Mid(claimPost, y: .5, z: 1.04); var made = atlas.AddRope(Coil("flax").Spec, RopeEnd.ToWorld(knot, claimPost), RopeEnd.Loose(), 8, 8, new[] { knot, knot.AddCopy(0, 0, 7.9) }); Run(.5);
                    var outsider = new Guest(sapi, "stranger"); var claimant = new Guest(sapi, "owner");
                    Stand(outsider, made.PointAt(0).AddCopy(0, -1, 1)); Do(outsider, made, RopeAct.CoilUp, false); bool keptNear = atlas.GetRope(made.Id) != null;
                    if (atlas.GetRope(made.Id) != null) { Stand(outsider, made.PointAt(made.Length).AddCopy(0, -1, 1)); Do(outsider, made, RopeAct.CoilUp, true); }
                    Check("a stranger cannot coil up a rope that is tied on somebody's land, not even by its loose end", keptNear && atlas.GetRope(made.Id) != null && outsider.Rope == 0 && outsider.Told.SequenceEqual(new[] { "noprivilege-use-landclaimed", "noprivilege-use-landclaimed" }), $"rope {(atlas.GetRope(made.Id) != null ? "still there" : "gone")}, stranger has {outsider.Rope:0.0} blocks of it and was told {string.Join(", ", outsider.Told)}");
                    if (atlas.GetRope(made.Id) != null) { Stand(claimant, made.PointAt(made.Length).AddCopy(0, -1, 1)); Do(claimant, made, RopeAct.CoilUp, true); }
                    Check("its owner can", atlas.GetRope(made.Id) == null && Math.Abs(claimant.Rope - 8) < 1e-6, $"{atlas.Ropes.Count} ropes left, owner has {claimant.Rope:0.0} blocks, told {string.Join(", ", claimant.Told)}");
                }
                finally { sapi.World.Claims.Remove(claim); Clear(); ba.SetBlock(0, claimPost); }
            }
            // Another mod asks for more rope than there is.
            var top = Set("rock-granite", 0, 8, 6); var hangs = atlas.AddRope(Coil("flax").Spec, RopeEnd.Loose(), RopeEnd.ToWorld(Mid(top, y: -.04), top), 3, 5); ropes.DrawIn(hangs.Id, 9); Check("nobody lets out more rope than there is", Math.Abs(hangs.Length - 5) < 1e-6 && Math.Abs(hangs.Full - 5) < 1e-6, $"{hangs.Length:0.0} of {hangs.Full:0.0}");
        }

        // ------------------------------------------------------------ cut

        IEnumerable<double> Cutting()
        {
            yield return .05; var who = new Guest(sapi, "cutter"); foreach (var (of, tool, wrong) in new[] { ("flax", EnumTool.Knife, EnumTool.Chisel), ("iron", EnumTool.Chisel, EnumTool.Knife) })
            {
                var a = Set("rock-granite", 0, 0, 0); var b = Set("rock-granite", 8, 0, 0); var r = atlas.AddRope(Coil(of).Spec, RopeEnd.ToWorld(Mid(a, y: 1.05), a), RopeEnd.ToWorld(Mid(b, y: 1.05), b), 8.1, 8.1); Run(1); Stand(who, r.PointAt(4).AddCopy(0, -1, .6));
                who.Bar[0].Itemstack = null; who.Bar[1].Itemstack = null; Do(who, r, RopeAct.Cut, along: 4); int bare = atlas.Ropes.Count; who.Bar[0].Itemstack = Tool(wrong); Do(who, r, RopeAct.Cut, along: 4); int dull = atlas.Ropes.Count;
                who.Bar[0].Itemstack = Tool(tool); if (of == "iron") who.Bar[1].Itemstack = Tool(EnumTool.Hammer); Do(who, r, RopeAct.Cut, along: 4); var all = atlas.Ropes.ToList();
                Check($"{of}: only the right tool cuts it, into two that are as long as the one", bare == 1 && dull == 1 && all.Count == 2 && Math.Abs(all.Sum(x => x.Full) - 8.1) < 1e-6 && all.All(x => (x.A.Tie == RopeTie.World) != (x.B.Tie == RopeTie.World)), $"bare hands {bare}, wrong tool {dull}, then {string.Join(" and ", all.Select(x => x.Full.ToString("0.0")))}"); Clear();
            }
            // Two people hang on a rope, and somebody cuts it between them.
            {
                var beam = Set("rock-granite", 0, 12, 0); var r = atlas.AddRope(Coil("flax").Spec, RopeEnd.ToWorld(Mid(beam, y: -.04), beam), RopeEnd.Loose(), 10, 10, new[] { Mid(beam, y: -.04), Mid(beam, y: -10) }); Run(2); var yard = HarmonyLib.AccessTools.Field(sapi.ModLoader.Systems.First(m => m.GetType().Name == "AtlasPhysicsModSystem").GetType(), "ropes").GetValue(sapi.ModLoader.Systems.First(m => m.GetType().Name == "AtlasPhysicsModSystem")); var hold = HarmonyLib.AccessTools.Method(yard.GetType(), "Grip"); var letGo = HarmonyLib.AccessTools.Method(yard.GetType(), "LetGo");
                var high = new Guest(sapi, "high"); var low = new Guest(sapi, "low"); foreach (var (one, at) in new[] { (high, 3f), (low, 6f) }) { Stand(one, r.PointAt(at).AddCopy(0, -1.1, 0)); hold.Invoke(yard, new object[] { one.Player.Entity.EntityId, new AtlasCore.Net.AtlasGripPacket { RopeId = r.Id.ToString("N"), Along = at } }); } Run(1); double h0 = high.Player.Entity.Pos.Y, l0 = low.Player.Entity.Pos.Y;
                Stand(who, r.PointAt(4.5).AddCopy(0, -1, .8)); who.Bar[0].Itemstack = Tool(EnumTool.Knife); Do(who, r, RopeAct.Cut, along: 4.5); Run(.8); double h1 = high.Player.Entity.Pos.Y, l1 = low.Player.Entity.Pos.Y;
                Check("whoever hangs above the cut stays up there, and whoever hangs below it falls with the rope", atlas.Ropes.Count == 2 && Math.Abs(h1 - h0) < .5 && l0 - l1 > 1.5, $"{atlas.Ropes.Count} ropes, the upper one {h0 - h1:0.00} lower after .8 s, the other one {l0 - l1:0.00}"); foreach (var one in new[] { high, low }) letGo.Invoke(yard, new object[] { one.Player.Entity.EntityId }); Clear();
            }
            // In the middle of being drawn in: whoever pulled at it has nothing in the hand any more, and there is not more rope than before.
            foreach (bool hauled in new[] { false, true })
            {
                var a = Set("rock-granite", 0, 0, 0); var b = Set("rock-granite", 8, 0, 0); var r = atlas.AddRope(Coil("flax").Spec, RopeEnd.ToWorld(Mid(a, y: 1.05), a), RopeEnd.ToWorld(Mid(b, y: 1.05), b), 10, 10); Run(1); Stand(who, r.PointAt(9).AddCopy(0, 0, .6)); who.Bar[0].Itemstack = null;
                if (hauled) for (int i = 0; i < 4; i++) { Do(who, r, RopeAct.HaulIn, true); Run(.1); } else { ropes.DrawIn(r.Id, 8.04); Run(.4); }
                double drawn = r.Length, most = 0; Stand(who, r.PointAt(1).AddCopy(0, 0, .6)); who.Bar[0].Itemstack = Tool(EnumTool.Knife); Do(who, r, RopeAct.Cut, along: 1); var all = atlas.Ropes.ToList(); var was = all.Select(x => x.Length).ToList(); Run(8, () => most = Math.Max(most, all.Max(x => Math.Abs(x.Running))));
                Check($"cut while {(hauled ? "hands haul at it" : "it is drawn in")}, neither half goes on winding itself in, and there is no more rope than before", drawn < 9.99 && all.Count == 2 && all.Sum(x => Math.Max(x.Full, x.Length)) < 10.001 && all.Select((x, i) => Math.Abs(x.Length - was[i])).Max() < .01 && most < .001, $"{drawn:0.00} of 10 out when cut, then {string.Join(" and ", all.Select((x, i) => $"{was[i]:0.00} ({x.Full:0.00} in all), 8 s later {x.Length:0.00}"))}, running {most:0.00}"); Clear();
            }
        }

        // ------------------------------------------------------------ haul by hand

        IEnumerable<double> Dropped()
        {
            yield return .05; foreach (bool cut in new[] { true, false })
            {
                Set("rock-granite", 0, 0, 0); var at = Set("ropewerks:winch-south", 0, 1, 0); yield return .1; var walks = new Guest(sapi, "walks" + cut, Coil("flax").Roll(20)); Stand(walks, Mid(at, x: 1.6, y: 0)); Click(walks, at); Click(walks, at); var r = Is<WinchEntity>(at).Rope; Run(.3); Do(walks, r, RopeAct.TakeEnd); bool had = InHand(walks) != null; r = Is<WinchEntity>(at).Rope; Walk(walks, P(0, 0, 7).ToVec3d().Add(.5, 0, .5)); Run(1); double off = r.Length;
                if (cut) { var cutter = new Guest(sapi, "cuts") { }; cutter.Bar[0].Itemstack = Tool(EnumTool.Knife); Stand(cutter, r.PointAt(3).AddCopy(1, 0, 0)); Do(cutter, r, RopeAct.Cut, along: 3); } else { ba.BreakBlock(at, null); built.Add(at); } for (int i = 0; i < 10; i++) { Run(.1); yield return .05; }
                Check($"when {(cut ? "somebody cuts the rope" : "the winch is broken")}, the end does not go on hanging from the hand of whoever walked off with it", had && off > 4 && walks.Slot.Empty && atlas.Ropes.All(x => x.A.Tie != RopeTie.Hand && x.B.Tie != RopeTie.Hand), $"{off:0.0} out, hand {(walks.Slot.Empty ? "empty" : "full")}, then {string.Join(" and ", atlas.Ropes.Select(x => $"{x.Full:0.0} from {x.A.Tie} to {x.B.Tie}"))}"); Clear(); Tidy(); yield return .1;
            }
        }

        IEnumerable<double> Hauling()
        {
            foreach (double w in Dropped()) yield return w; var beam = Set("rock-granite", 0, 9, 0); var knot = Mid(beam, y: -.04); var who = new Guest(sapi, "hauler");
            foreach (var (codes, comes) in new[] { (new[] { "ropewerks:pulley-down", "ropewerks:pulley-down" }, true), (new[] { "rock-granite" }, false) })
            {
                var b = Load(knot.AddCopy(0, -5, 0), codes); var r = atlas.AddRope(Coil("iron").Spec, RopeEnd.ToWorld(knot, beam), TopOf(b), 5, 5); Run(4); double y0 = b.Position.Y; who.Told.Clear(); Stand(who, Mid(beam, y: 1, z: .5));
                for (int i = 0; i < 30; i++) { Do(who, r, RopeAct.HaulIn, r.B.Tie == RopeTie.World); Run(.1); } yield return .05; double up = b.Position.Y - y0; Check($"{b.Mass:0} kg {(comes ? "come up by hand" : "do not come up by hand, and it says so")}", comes ? up > 1 : Math.Abs(up) < .15 && who.Told.Contains("ropewerks-too-heavy"), $"{up:0.00} blocks up, told {who.Told.LastOrDefault()}");
                if (comes) { double y1 = b.Position.Y; for (int i = 0; i < 10; i++) { Do(who, r, RopeAct.LetOut, r.B.Tie == RopeTie.World); Run(.1); } Check("and go down again with Shift", y1 - b.Position.Y > .4, $"{y1 - b.Position.Y:0.00} blocks down, told {who.Told.LastOrDefault()}"); } Clear();
            }
            // Between two places on one ship there is nothing that hauling could bring nearer.
            { var b = Raft(0, 3); b.IsAnchored = false; Run(3); var r = atlas.AddRope(Coil("flax").Spec, Rail(b, -2, 0), Rail(b, 2, 0), 5, 5); Run(2); Stand(who, b.LocalToWorld(new Vec3d(2.5, 1, .5))); var p0 = b.Position.Clone(); double most = 0; for (int i = 0; i < 80; i++) { Do(who, r, RopeAct.HaulIn, true); Run(.1, () => most = Math.Max(most, r.Tension)); }
              Check("between two places of one ship hauling ends where hands end", most < 1200 && atlas.GetRope(r.Id) != null && b.Position.DistanceTo(p0) < .1, $"pulls {most:0} N at most, the ship moved {b.Position.DistanceTo(p0):0.00}"); }
        }

        /// <summary>A flat ship of planks, seven by five, on the ground or in the air.</summary>
        ISubGridBody Raft(int y, int half = 3, params (int X, int Y, int Z, string Code)[] on)
        {
            var b = atlas.CreateBody("raft", Mid(P(0, y, 0), 0, 0, 0)); for (int x = -half; x <= half; x++) for (int z = -2; z <= 2; z++) b.SetBlock(x, 0, z, "game:planks-oak-ud"); foreach (var q in on) b.SetBlock(q.X, q.Y, q.Z, q.Code); Place(b, b.Position + (Mid(P(0, y, 0)) - b.LocalToWorld(new Vec3d(.5, .5, .5)))); return b;
        }
        static RopeEnd Rail(ISubGridBody b, int x, int z) => RopeEnd.ToBody(b.Id, new Vec3d(x + .5, 1.05, z + .5), new BlockPos(x, 0, z, 0));

        // ------------------------------------------------------------ cargo tied down

        IEnumerable<double> Lashings()
        {
            yield return .05; const string Box = "game:rock-granite"; IRope r;
            // By a player, with a coil: one knot on each rail, a box in between.
            IRope Lash(ISubGridBody b, string name, double coil, out Guest who) { who = new Guest(sapi, name, Coil("flax").Roll(coil)); var g = who; void Tie(int z) { ropes.Tie(g.Player, g.Slot, Top(atlas.LivePos(b.Id, 0, 0, z))); } Vec3d Beside(double x, double z) => b.LocalToWorld(new Vec3d(x, 1, z)); Stand(g, Beside(.5, -2.5)); Tie(-2); var x = InHand(g); Walk(g, Beside(2.5, -1.5)); Walk(g, Beside(2.5, 2)); Walk(g, Beside(.5, 3.5)); Tie(2); return x; }
            double Above(ISubGridBody b, IRope x) { double most = -9; for (double s = 0; s <= x.Length; s += .1) most = Math.Max(most, b.WorldToLocal(x.PointAt(s)).Y); return most; }
            // How deep it goes into a block, at the worst. A corner cut by a hand's width is how the rope is drawn between its points, not where it runs.
            double Deep(ISubGridBody b, IRope x) { double most = 0; bool Solid(double X, double Y, double Z) => b.GetBlockCode((int)Math.Floor(X), (int)Math.Floor(Y), (int)Math.Floor(Z)) != null; for (double s = 0; s <= x.Length; s += .05) { var q = b.WorldToLocal(x.PointAt(s)); for (double d = 0; d < 1 && Solid(q.X, q.Y, q.Z) && Solid(q.X, q.Y + d, q.Z) && Solid(q.X, q.Y - d, q.Z) && Solid(q.X, q.Y, q.Z + d) && Solid(q.X, q.Y, q.Z - d); d += .02) most = Math.Max(most, d); } return most; }
            {
                var b = Raft(0, 3, (0, 1, 0, Box), (0, 2, 0, Box)); Run(3); r = Lash(b, "stower", 12, out var who); var p0 = b.Position.Clone(); Run(3); Check("over two boxes on a raft the rope goes up and over, not through them, and the raft lies still", r?.Guides.Count == 2 && r.B.Tie == RopeTie.Body && who.Slot.Empty && Deep(b, r) < .3 && Above(b, r) is > 2.8 and < 3.2 && b.Position.DistanceTo(p0) < .02, $"{r?.Guides.Count} bends, {(r == null ? 0 : Above(b, r)):0.00} high, {(r == null ? 0 : Deep(b, r)):0.00} deep in a block, the raft moved {b.Position.DistanceTo(p0):0.000}, note {r?.Note}");
                Do(who, r, RopeAct.CoilUp, true); Check("untied it is a whole coil again", atlas.Ropes.Count == 0 && Math.Abs(who.Rope - 12) < 1e-6, $"{who.Rope:0.0} blocks, {atlas.Ropes.Count} ropes, told {who.Told.LastOrDefault()}"); Clear(); yield return .05;
            }
            { var b = Raft(0, 3, (0, 1, 0, Box), (0, 2, 0, Box)); Run(2); r = Lash(b, "opener", 12, out var who); Run(3); int over = r?.Guides.Count ?? 0; if (r != null) Do(who, r, RopeAct.OpenKnot, true); Run(1); Check("one knot of a lashing opened, it is an ordinary rope in the hand, and the other knot holds", over == 2 && InHand(who) == r && r.Guides.Count == 0 && !HookOps.HasToken(r.Note, "lash:1") && r.A.Tie == RopeTie.Body && r.B.Tie == RopeTie.Hand && Math.Abs(r.Full - 12) < 1e-6, $"{over} bends before, {r?.Guides.Count} after, {r?.A.Tie} and {r?.B.Tie}, note '{r?.Note}', told {who.Told.LastOrDefault()}"); Clear(); who.Slot.Itemstack = null; }
            { var b = Raft(0, 3, (0, 1, 0, Box), (0, 2, 0, Box)); Run(2); r = Lash(b, "short", 5.6, out var who); Check("a rope that is too short for the way over it is refused", who.Told.Contains("ropewerks-too-short") && r?.B.Tie == RopeTie.Hand && r.Guides.Count == 0, $"told {who.Told.LastOrDefault()}, end {r?.B.Tie}, {r?.Guides.Count} bends"); Clear(); }
            { var b = Raft(0, 3, (0, 4, 0, "game:planks-oak-ud"), (1, 1, 0, "game:planks-oak-ud"), (1, 2, 0, "game:planks-oak-ud"), (1, 3, 0, "game:planks-oak-ud"), (1, 4, 0, "game:planks-oak-ud")); Run(2); r = Lash(b, "roofer", 12, out _); Check("under a roof with nothing in between it stays straight", r?.Guides.Count == 0 && r.B.Tie == RopeTie.Body, $"{r?.Guides.Count} bends"); Clear(); yield return .05; }
            { var b = Raft(0, 3, Enumerable.Range(1, 9).Select(y => (0, y, 0, "game:planks-oak-ud")).ToArray()); Run(2); r = Lash(b, "topman", 30, out _); Check("over a mast nine blocks high nobody throws a rope", r?.Guides.Count == 0, $"{r?.Guides.Count} bends"); Clear(); }
            foreach (var (name, high) in new[] { ("ropewerks:hook-down", "a hook"), ("ropewerks:pulley-down", "a pulley's eye") })
            { var b = Raft(0, 3, (0, 1, 2, "game:planks-oak-ud"), (0, 2, 2, "game:planks-oak-ud"), (0, 3, 2, "game:planks-oak-ud"), (0, 4, 2, "game:planks-oak-ud"), (0, 4, 1, "game:planks-oak-ud"), (0, 3, 1, name)); Run(2); var who = new Guest(sapi, "yard" + name, Coil("flax").Roll(20)); Stand(who, b.LocalToWorld(new Vec3d(.5, 1, -2.5))); ropes.Tie(who.Player, who.Slot, Top(atlas.LivePos(b.Id, 0, 0, -2))); r = InHand(who); Walk(who, b.LocalToWorld(new Vec3d(1.5, 1, .5))); Run(.2); ropes.Tie(who.Player, who.Slot, Sel(atlas.LivePos(b.Id, 0, 3, 1), BlockFacing.DOWN, .5, .3, .5), true);
              Check($"from the deck to {high} under a yard, with nothing in between, it goes straight", r?.B.Tie == RopeTie.Body && r.Guides.Count == 0, $"{r?.Guides.Count} bends, end {r?.B.Tie}, told {who.Told.LastOrDefault()}"); Clear(); yield return .05; }
            { var full = new List<(int, int, int, string)> { (0, 1, 0, Box) }; for (int x = -3; x <= 3; x++) for (int z = -2; z <= 2; z++) full.Add((x, 2, z, "game:planks-oak-ud")); var b = Raft(0, 3, full.ToArray()); Run(2); r = Lash(b, "stevedore", 20, out _); Check("in a hold that is full to the deck above it does not go through that deck", r?.Guides.Count == 0, $"{r?.Guides.Count} bends, {(r == null ? 0 : Above(b, r)):0.0} high"); Clear(); yield return .05; }
            // While the ship is still blocks, and then through every change from blocks to ship and back.
            {
                Set("planks-oak-ud", -3, 3, 3, 3, -2, 2); Set(Box, 0, 4, 0); var parts = new List<BlockPos>(); for (int x = -3; x <= 3; x++) for (int z = -2; z <= 2; z++) parts.Add(P(x, 3, z)); parts.Add(P(0, 4, 0)); var who = new Guest(sapi, "early", Coil("flax").Roll(12));
                Stand(who, Mid(P(0, 4, -3))); ropes.Tie(who.Player, who.Slot, Top(P(0, 3, -2))); foreach (var (x, z) in new[] { (2, -2), (2, 2), (0, 3) }) Walk(who, Mid(P(x, 5, z))); ropes.Tie(who.Player, who.Slot, Top(P(0, 3, 2))); Run(.1); r = atlas.Ropes.First(); int first = r.Guides.Count; var b = atlas.Assemble("raft", parts); b.IsAnchored = true; Run(1); int second = r.Guides.Count; bool through = Deep(b, r) > .3; double high = Above(b, r); Run(5); double tight = r.Tension; string told; { who.Told.Clear(); Stand(who, b.LocalToWorld(new Vec3d(.5, 1, 3.5))); double l0 = r.Length; Do(who, r, RopeAct.LetOut, true); told = who.Told.LastOrDefault(); if (r.Length > l0) atlas.SetRopeLength(r.Id, l0, r.Full); }
                Check("readied a moment after the knot was made, it is snug and can still be let out by hand", tight < 300 && told == null, $"pulls {tight:0} N, told {told}");
                Check("tied while the ship was still blocks, it lies over the box once she is a ship", first == 0 && second == 2 && !through, $"{first} bends before, {second} after, {high - 0:0.00} high, inside a block {through}"); bool down = atlas.SetDown(b.Id); Run(1); int third = r.Guides.Count; var again = down ? atlas.Assemble("raft", parts) : b; again.IsAnchored = true; Run(1);
                Check("set down and readied again, it still lies there with the same bends", down && third == 2 && r.Guides.Count == 2 && Deep(again, r) < .3 && r.Tension < 200, $"set down {down}, {third} bends on land, {r.Guides.Count} aboard, pulls {r.Tension:0} N");
                Clear(); yield return .05;
            }
            // Led under a hull, from one rail to the other: wraps under the keel instead of flipping over deck cargo.
            double Below(ISubGridBody b, IRope x) { double least = 9; for (double s = 0; s <= x.Length; s += .1) least = Math.Min(least, b.WorldToLocal(x.PointAt(s)).Y); return least; }
            IRope UnderHull(ISubGridBody b, string name, double coil, out Guest who, double side = .5)
            {
                who = new Guest(sapi, name, Coil("flax").Roll(coil)); var g = who;
                void Tie(int z) { ropes.Tie(g.Player, g.Slot, Top(atlas.LivePos(b.Id, 0, 0, z))); }
                Vec3d At(double x, double y, double z) => b.LocalToWorld(new Vec3d(x, y, z));
                Stand(g, At(.5, 1, -2.5)); Tie(-2); var x = InHand(g);
                Walk(g, At(side, -.5, -2.6)); Walk(g, At(side, -1.3, -2.3)); Walk(g, At(side, -1.3, .5)); Walk(g, At(side, -1.3, 3.1)); Walk(g, At(side, -.1, 3.2)); Walk(g, At(.5, .2, 3.2));
                Tie(2); return x;
            }
            {
                var b = Raft(6, 3, (0, 1, 0, Box), (0, 2, 0, Box)); b.IsAnchored = true; Run(1); r = UnderHull(b, "keelhauler", 16, out var who); Run(2);
                Check("a rope led under a hull wraps under the keel instead of over the top", r?.Guides.Count == 4 && r.B.Tie == RopeTie.Body && who.Slot.Empty && Below(b, r) < -.01 && Above(b, r) < 1.3 && Deep(b, r) < .3, $"{r?.Guides.Count} bends, lowest {(r == null ? 0 : Below(b, r)):0.00}, highest {(r == null ? 0 : Above(b, r)):0.00}, deep {(r == null ? 0 : Deep(b, r)):0.00}, told {who.Told.LastOrDefault()}");
                if (r != null) Do(who, r, RopeAct.CoilUp, true); Check("and coiled up from under the hull, all of it comes back", atlas.Ropes.Count == 0 && Math.Abs(who.Rope - 16) < 1e-6, $"{who.Rope:0.0} blocks, {atlas.Ropes.Count} ropes"); Clear(); yield return .05;
            }
            {
                var b = Raft(6, 3, (0, 1, 0, Box), (0, -1, 0, Box), (0, -2, 0, Box)); b.IsAnchored = true; Run(1); r = UnderHull(b, "shortkeel", 9.0, out var who, side: 1.5);
                Check("too short for the way under the hull is refused without flipping over the top", who.Told.Contains("ropewerks-too-short") && r?.B.Tie == RopeTie.Hand && r.Guides.Count == 0, $"told {who.Told.LastOrDefault()}, end {r?.B.Tie}, {r?.Guides.Count} bends"); Clear();
            }
        }

        /// <summary>Two posts and a wall between them, all of it land: nothing gives way when the rope is drawn in.</summary>
        IEnumerable<double> Snugs()
        {
            yield return .05; foreach (string of in new[] { "reed", "flax", "iron", "steel" })
            {
                var a = Set("rock-granite", 0, 0, 0); var b = Set("rock-granite", 3, 0, 0); Set("rock-granite", 1, 2, 0, 1, -2, 2); int snapped = 0; void Snap(IRope x, IRope y) => snapped++; atlas.RopeBroke += Snap; var who = new Guest(sapi, "fast" + of, Coil(of).Roll(10));
                Stand(who, Mid(a, y: 1)); ropes.Tie(who.Player, who.Slot, Top(a)); var r = InHand(who); foreach (var (x, y) in new[] { (0, 2), (1, 3), (3, 3), (3, 1) }) Walk(who, Mid(P(x, y, 0), y: 0)); ropes.Tie(who.Player, who.Slot, Top(b)); double most = 0; Run(8, () => most = Math.Max(most, r.Tension));
                double end = r.Tension, was = r.Length; for (int i = 0; i < 6; i++) { Do(who, r, RopeAct.LetOut, true); Run(.1); } double let = r.Length - was; double hard = 0; var trace = new StringBuilder(); void See() { hard = Math.Max(hard, r.Tension); trace.Append(FormattableString.Invariant($" {r.Length:0.000}/{r.Tension:0}/{r.Running:0.00}")); } for (int i = 0; i < 70; i++) { Do(who, r, RopeAct.HaulIn, true); Run(.1, See); } Run(1, See); if (Environment.GetEnvironmentVariable("ROPE_TRACE") == "1") Log("trace" + trace); double held = r.Tension; atlas.RopeBroke -= Snap;
                Check($"{of}, tied over a wall, is drawn in no harder than two hands do it, and can be let out at once and hauled tight again", snapped == 0 && end < 400 && let > .3 && held < RopeSystem.Untie, $"{most:0} N at most, {end:0} N at the end, {let:0.00} let out, then hauled tight: {hard:0} N at most and {held:0} N afterwards, {snapped} snapped, told {who.Told.LastOrDefault()}"); Clear(); Tidy(); yield return .05;
            }
            foreach (double w in Tall()) yield return w; foreach (double w in Short()) yield return w;
        }

        /// <summary>A chain gives hardly at all: a hand's width taken in on three blocks is more than it bears. Between two places on one raft nothing comes nearer, so it stops at what hands can do.</summary>
        IEnumerable<double> Short()
        {
            // Hands feel it when a chain comes tight, for a sixtieth of a second and with more than they pull: that jolt may be a tenth of what it bears. What stands in it afterwards is what they can undo again. What is more than they hold slips back through them, but never further than they have taken in: it ends up within 6 cm of the span, and the knot takes over cleanly.
            var drawn = (System.Collections.IDictionary)HarmonyLib.AccessTools.Field(typeof(RopeSystem), "drawn").GetValue(ropes);
            int snapped = 0; void Snap(IRope x, IRope y) => snapped++; atlas.RopeBroke += Snap;
            foreach (var (label, cases) in new[]
            {
                ("a short iron chain between two places on a raft is hauled as tight as hands can, let out again and coiled up", new[] { ("iron", 1, false), ("iron", 2, false), ("iron", 3, false), ("iron", 4, false) }),
                ("a short steel chain on a raft, free or anchored, is hauled within 6 cm without a heavy jolt, let out and coiled up", new[] { ("steel", 1, false), ("steel", 2, false), ("steel", 2, true), ("steel", 3, false) })
            })
            {
                var said = new List<string>(); bool good = true; int before = snapped;
                foreach (var (of, far, anchored) in cases)
                {
                    var raft = Raft(0, 3, (0, 1, -2, "game:rock-granite"), (0, 1, -2 + far, "game:rock-granite")); raft.IsAnchored = anchored; Run(2); var who = new Guest(sapi, "sailor" + of + far + anchored); RopeEnd On(int z) => RopeEnd.ToBody(raft.Id, new Vec3d(.5, 2, z + .5), new BlockPos(0, 1, z, 0));
                    var chain = atlas.AddRope(Coil(of).Spec, On(-2), On(-2 + far), far + .15, far + 3); Run(1); Stand(who, raft.LocalToWorld(new Vec3d(1.5, 1, -1.5 + far))); double hard = 0; int pulls = of == "steel" && far == 1 ? 60 : 30;
                    for (int i = 0; i < pulls; i++) { Do(who, chain, RopeAct.HaulIn, true); Run(.1, () => hard = Math.Max(hard, chain.Tension)); }
                    Run(.2, () => hard = Math.Max(hard, chain.Tension)); double tight = chain.Length, stands = 0; Run(.8, () => stands = chain.Tension); double slips = chain.Length - tight; int heldLeft = drawn.Count;
                    for (int i = 0; i < 4; i++) { Do(who, chain, RopeAct.LetOut, true); Run(.1); } double let = chain.Length - tight - slips; Do(who, chain, RopeAct.CoilUp, true); bool coiled = atlas.GetRope(chain.Id) == null && Math.Abs(who.Rope - far - 3) < 1e-6;
                    good &= tight < far + .15 && tight + slips <= far + .06 && heldLeft == 0 && stands < RopeSystem.Untie && hard < chain.Spec.Breaks * .1 && let > .1 && coiled;
                    said.Add(FormattableString.Invariant($"{far}{(anchored ? "a" : "")}: {tight:0.00} ({slips:+0.00;-0.00;0.00}), {stands:0}/{hard:0} N, let {let:0.00}, hands {heldLeft}, coil {coiled}")); Clear(); yield return .05;
                }
                Check(label, good && snapped == before, $"{string.Join("; ", said)}, {snapped - before} snapped");
            }
            atlas.RopeBroke -= Snap;
        }

        /// <summary>The top of a tall chain carries the chain as well as the hands. They let go of it all the same.</summary>
        IEnumerable<double> Tall()
        {
            var top = Set("rock-granite", 0, 12, 0); var foot = Set("rock-granite", 2, 0, 0); var who = new Guest(sapi, "mast"); var r = atlas.AddRope(Coil("iron").Spec, RopeEnd.ToWorld(Mid(top, y: -.04), top), RopeEnd.ToWorld(Mid(foot, y: 1.05), foot), 14, 14); Run(2); Stand(who, Mid(foot, x: 1.6, y: 0)); double hard = 0; for (int i = 0; i < 160; i++) { Do(who, r, RopeAct.HaulIn, true); Run(.1, () => hard = Math.Max(hard, r.Tension)); } double tight = r.Length; Run(6); var drawn = (System.Collections.IDictionary)HarmonyLib.AccessTools.Field(typeof(RopeSystem), "drawn").GetValue(ropes); double was = r.Length; Run(3);
            Check("a tall chain hauled tight from below is held by its knot in the end, and not by hands for ever", drawn.Count == 0 && hard > 875 && r.Tension < RopeSystem.Untie && Math.Abs(r.Length - was) < .005, $"hauled in from 14 to {tight:0.00}, {hard:0} N at the top at most, {r.Tension:0} N afterwards at {r.Length:0.00}, {drawn.Count} still in somebody's hands, ran {r.Length - was:0.000}"); Clear(); Tidy(); yield return .05;
        }

        // ------------------------------------------------------------ winch, by hand

        IEnumerable<double> Winching()
        {
            // Only one block below it: what hangs in front of a whole pillar rubs against it.
            yield return .05; Set("rock-granite", 0, 13, 0); var at = Set("ropewerks:winch-south", 0, 14, 0); yield return .3; WinchEntity W() => Is<WinchEntity>(at); var who = new Guest(sapi, "winchman", Coil("iron").Roll(30)); Stand(who, Mid(at, x: 1.6, y: 0)); Click(who, at); var r = W().Rope;
            Check("a coil goes onto the winch, and the lever stands on locked", r != null && who.Slot.Empty && W().Gear == 0 && Math.Abs(r.Full - 30) < 1e-6 && r.Length < .8, $"{r?.Length:0.0} of {r?.Full:0.0} out, gear {W().Gear}"); if (r == null) yield break;
            atlas.SetRopeLength(r.Id, 1.6, r.Full); Run(1); var stone = Load(r.PointAt(0).AddCopy(0, -.2, 0), "rock-granite"); atlas.TieRope(r.Id, false, TopOf(stone)); Run(4); double hung = r.Length;
            foreach (int notch in new[] { 0, 2, 4 })
            {
                while (W().Notch != notch) Click(who, at, shift: W().Notch > notch, box: BlockWinch.Screw); double y0 = stone.Position.Y, t0 = clock, fast = 0; Click(who, at); for (int i = 0; i < 300 && y0 - stone.Position.Y < 5; i++) Run(.1, () => fast = Math.Max(fast, r.Running)); double took = clock - t0, fell = y0 - stone.Position.Y; Click(who, at); Run(5); double held = r.Length; Run(5);
                double lets = WinchEntity.Lets[notch]; Check($"screw at {notch + 1}: {stone.Mass / 1000:0.0} t come down at {(double.IsFinite(lets) ? lets.ToString("0.0", CultureInfo.InvariantCulture) + " blocks a second" : "full speed")}, and the brake catches them", atlas.GetRope(r.Id) != null && fell > 4.9 && (double.IsFinite(lets) ? fast < lets * 1.1 && took > 4.8 / lets : fast > 5) && Math.Abs(r.Length - held) < .05 && W().Gear == 0, $"{fell:0.0} blocks in {took:0.0} s from {y0 - o.Y:0.0} up, {fast:0.0} at most, slipped {Math.Abs(r.Length - held):0.00} afterwards");
                for (double l = r.Length; l > hung; l -= .1) { atlas.SetRopeLength(r.Id, Math.Max(hung, l - .1), r.Full); Run(.05); } Run(2); yield return .05;
            }
            double was = r.Length; atlas.SetRopeLength(r.Id, was + 3, r.Full); Run(3); was = r.Length; Crank(who, at, 4); double heavy = was - r.Length; atlas.RemoveBody(stone.Id); Run(.5); var light = Load(r.PointAt(0), "ropewerks:anchor-north"); atlas.TieRope(r.Id, false, TopOf(light)); Run(3); was = r.Length; Crank(who, at, 8);
            Check($"one crank lifts {light.Mass:0} kg and not the stone, and it is braked afterwards", Math.Abs(heavy) < .1 && was - r.Length > .5 && who.Told.Contains("ropewerks-winch-too-heavy") && W().Gear == 0, $"the stone {heavy:0.00} up, the other {was - r.Length:0.00} up in 8 s"); atlas.RemoveBody(light.Id); Run(1);
            Click(who, at, ctrl: true); Check("Ctrl and a click takes the whole coil off", W().Rope == null && Math.Abs(who.Rope - 30) < 1e-6, $"{who.Rope:0.0} blocks, told {who.Told.LastOrDefault()}");
            // An empty hook comes down from a loose drum as far as the ground and no further. A bare chain stays where it is.
            Click(who, at); r = W().Rope; double bare = r.Length; Click(who, at); Run(3); bare = r.Length - bare; if (W().Gear != 0) Click(who, at); r.Note = HookOps.AddToken(r.Note, HookOps.HookAToken); double above = r.PointAt(0).Y - o.Y, quick = 0, began = r.Length; Click(who, at); int loose = W().Gear; Run(18, () => quick = Math.Max(quick, r.Running)); double low = r.PointAt(0).Y - o.Y, lay = r.Length; Run(6);
            Check("an empty hook comes down from a loose winch, lies on the ground and takes no more chain, and without a hook the chain stays up", Math.Abs(bare) < .1 && loose == -1 && above > 11 && low < .5 && quick < Math.Min(WinchEntity.Lets[W().Notch], 2.4) * 1.1 && Math.Abs(r.Length - lay) < .1 && lay - began - (above - low) < 1, $"bare {bare:0.00} in 3 s; with the hook from {above:0.0} to {low:0.0} up at {quick:0.00} blocks a second at most, screw at {W().Notch + 1}, lever {loose}, {lay:0.0} out, {lay - began - (above - low):0.00} of it slack, and {r.Length - lay:0.00} more in 6 s");
            if (W().Gear != 0) Click(who, at);
            Click(who, at, ctrl: true);
            // Another winch, with a block of stone in front of it before its chain goes on. The end is led out and over the edge by hand.
            Set("rock-granite", -6, -6, 13, 13, 0, 1); var near = Set("ropewerks:winch-south", -6, 14, 0); yield return .3; var idle = new Guest(sapi, "idle hands");
            IRope Over(BlockPos winch, int blocks, double length)
            {
                var by = new Guest(sapi, "railman" + blocks, Coil("iron").Roll(30)); Stand(by, Mid(winch, x: 1.6, y: 0)); Click(by, winch); while (Is<WinchEntity>(winch).Notch != 4) Click(by, winch, box: BlockWinch.Screw); var q = Is<WinchEntity>(winch).Rope; q.Note = HookOps.AddToken(q.Note, HookOps.HookAToken);
                // The chain grows as the end is led out, first over the stone and then down in front of it, so that it lies nowhere in a heap.
                var drum = q.PointAt(q.Length); void Lead(Vec3d to, System.Func<double, Vec3d, double> grown) { var start = q.PointAt(0); int n = (int)Math.Ceiling(start.DistanceTo(to) / .1); for (int i = 1; i <= n; i++) { var p = start + (to - start) * ((double)i / n); atlas.SetRopeLength(q.Id, Math.Max(.7, grown((double)i / n, p)), q.Full); atlas.TieRope(q.Id, false, RopeEnd.ToWorld(p, winch.DownCopy())); Run(.05); } }
                Lead(Mid(winch, y: .6, z: blocks + 2.1), (_, p) => p.DistanceTo(drum) + .1); double above = q.Length; Lead(Mid(winch, y: -1, z: blocks + 2.1), (part, _) => above + (length - above) * part);
                Run(.5); atlas.TieRope(q.Id, false, RopeEnd.Loose()); Run(3); return q;
            }
            double Bent(IRope q) => q.Length - q.PointAt(0).DistanceTo(q.PointAt(q.Length)); double High(IRope q) => q.PointAt(0).Y - o.Y;
            // Over the edge the rope is bent and never as long as it is far. Then a stone hangs on that hook, and a loose drum runs as fast as the stone falls.
            r = Over(near, 1, 2.9); double bend = Bent(r), high = High(r); quick = 0; Click(idle, near); Run(18, () => quick = Math.Max(quick, r.Running)); low = High(r); lay = r.Length; Run(6);
            Check("over an edge the empty hook comes down as well, and stops on the ground", atlas.GetRope(r.Id) != null && bend > .25 && high > 11 && high < 13.5 && low < .5 && quick < 2.7 && Math.Abs(r.Length - lay) < .1, $"the rope is {bend:0.00} longer than it is far, from {high:0.0} to {low:0.0} up at {quick:0.00} blocks a second at most, {lay:0.0} out and {r.Length - lay:0.00} more in 6 s"); if (Is<WinchEntity>(near).Gear != 0) Click(idle, near);
            for (double l = r.Length; l > 2.9; l -= .1) { atlas.SetRopeLength(r.Id, Math.Max(2.9, l - .1), r.Full); Run(.05); } Run(1);
            var hung2 = Load(r.PointAt(0).AddCopy(0, -.7, 0), "rock-granite"); var sling = atlas.AddRope(Coil("iron").Spec, RopeEnd.ToHook(r.Id), TopOf(hung2), .7, .7); Run(2); int onIt = HookOps.CountHookedToRope(atlas, r.Id, false); bend = Bent(r); high = hung2.Position.Y - o.Y; quick = 0; Click(idle, near); for (int i = 0; i < 30 && quick < 5.5; i++) Run(.1, () => quick = Math.Max(quick, r.Running)); Click(idle, near); Run(2);
            Check("and a stone on that hook falls as fast as the open screw lets it", onIt == 1 && bend > .25 && high > 9 && quick > 5 && atlas.GetRope(r.Id) != null && Is<WinchEntity>(near).Gear == 0, $"{onIt} rope on the hook, {hung2.Mass:0} kg {high:0.0} up, bent {bend:0.00}, {quick:0.0} blocks a second"); if (sling != null) atlas.RemoveRope(sling.Id); atlas.RemoveBody(hung2.Id); Run(1);
            // The brake thrown in while something falls. The drum slips at six tons, which a chain bears and reed does not.
            // A reed rope bears half a ton, and with its knot 325 kg. What hangs on it here is less than half of that, or it parts while it is hung up.
            string slight = new[] { "hay-normal-ud", "hay-aged-ud", "plankslab-oak-down-free" }.FirstOrDefault(c => { if (sapi.World.GetBlock(new AssetLocation("game:" + c)) == null) return false; var b = Load(Mid(P(12, 14, 6)), c); double kg = b.Mass; atlas.RemoveBody(b.Id); return kg > 80 && kg < 160; }); Clear(); if (slight == null) { Check("there is a block between 80 and 160 kg to drop", false, $"not found"); yield break; } foreach (string of in new[] { "iron", "reed" })
            {
                var dropper = new Guest(sapi, "dropper" + of, Coil(of).Roll(30)); Stand(dropper, Mid(at, x: 1.6, y: 0)); Click(dropper, at); var line = W().Rope; while (W().Notch != 4) Click(dropper, at, box: BlockWinch.Screw); atlas.SetRopeLength(line.Id, 1.6, line.Full); Run(1); int parts = 0; void Parts(IRope x, IRope y) => parts++; atlas.RopeBroke += Parts; var crate = Load(line.PointAt(0), slight); atlas.TieRope(line.Id, false, TopOf(crate)); Run(4);
                bool hangs = crate.Position.Y > o.Y + 9 && atlas.GetRope(line.Id) != null; double top = crate.Position.Y, jerk = 0; Click(dropper, at); for (int i = 0; i < 100 && top - crate.Position.Y < 5; i++) Run(.05); double pace = -crate.LinearVelocity.Y, fell = top - crate.Position.Y; int early = parts; Click(dropper, at); Run(3, () => jerk = Math.Max(jerk, atlas.GetRope(line.Id)?.Tension ?? 0)); atlas.RopeBroke -= Parts;
                Check(of == "iron" ? "the brake thrown in after a fall of 5 blocks: a chain holds what fell" : "and a reed rope that carried it well before does not", hangs && early == 0 && fell >= 5 && pace > 6 && (of == "iron" ? parts == 0 && crate.Position.Y > o.Y + 1.2 : parts > 0), $"{slight}, {crate.Mass:0} kg, hung well before {hangs}, fell {fell:0.0} blocks to {pace:0.0} blocks a second, then {jerk:0} N at most, parted {early} before the brake and {parts} in all"); Clear(); yield return .05;
            }
            // Somebody well below it takes the end while the drum lets go slowly.
            Set("rock-granite", 8, 5, 0); var gate = P(8, 6, 0); foreach (string of in new[] { "iron", "flax", "steel" })
            {
                WinchEntity gateWinch; Guest below; IRope chain; var lines = new List<string>(); int stays = 0, spots = 0; foreach (var (sx, sy, sz) in new[] { (.5, 0, 3.0), (2.5, 0, 2.0), (.5, 1, 1.6), (-1.5, 2, 3.5), (.5, 4, 2.0) })
                {
                    Set("ropewerks:winch-south", 8, 6, 0); yield return .1; gateWinch = Is<WinchEntity>(gate); below = new Guest(sapi, $"gatekeeper{of}{spots++}", Coil(of).Roll(20)); Stand(below, Mid(gate, x: 1.6, y: 0)); Click(below, gate); chain = gateWinch.Rope; Click(below, gate); Run(.2); Stand(below, P(8, 1, 0).ToVec3d().Add(sx, sy, sz)); double shortly = chain.Length, top = 0, when = 0, t1 = 0, lost = 0; int snaps = 0; void Snap(IRope x, IRope y) => snaps++; atlas.RopeBroke += Snap;
                    Do(below, chain, RopeAct.TakeEnd); bool took1 = InHand(below) != null; chain = gateWinch.Rope; Run(3, () => { t1 += .05; if (chain.Tension > top) (top, when) = (chain.Tension, t1); if (lost == 0 && chain.A.Tie != RopeTie.Hand) lost = t1; }); atlas.RopeBroke -= Snap; bool ok = took1 && snaps == 0 && InHand(below)?.Id == chain.Id; if (ok) stays++;
                    lines.Add(FormattableString.Invariant($"[{(ok ? "stays" : "LOST")} took {took1}, {shortly:0.0} to {chain.Length:0.0} out, {top:0} N after {when:0.00}, lost after {lost:0.00}, snapped {snaps}, {below.Told.LastOrDefault()}]")); Clear(); ba.SetBlock(0, gate); yield return .1;
                }
                Check($"{of}: an end that is let out can be taken from below, wherever one stands, and stays in the hand", stays == spots, $"{stays} of {spots}: {string.Join(" ", lines)}");
                // Whoever walks on with it is not held back by the brake: all of it comes out, and only then does it slip away. In the air the brake holds, and it slips away sooner. Nothing breaks either way.
                foreach (var (pace, ground) in new[] { (1.0, true), (4.0, true), (4.0, false) })
                {
                    Set("ropewerks:winch-south", 8, 6, 0); yield return .1; below = new Guest(sapi, "walker" + of + pace + ground, Coil(of).Roll(12)); Stand(below, Mid(gate, x: 1.6, y: 0)); Click(below, gate); Click(below, gate); chain = Is<WinchEntity>(gate).Rope; Run(.3); Stand(below, chain.PointAt(0).AddCopy(0, -2, 1)); Do(below, chain, RopeAct.TakeEnd); double far0 = 0, went0 = 0, hard = 0; int parted = 0; void Parted(IRope x, IRope y) => parted++; atlas.RopeBroke += Parted;
                    var go = below.Body.Pos.XYZ; for (; went0 < 20 && InHand(below) != null; went0 += pace * .05) { Stand(below, go.AddCopy(0, 0, went0)); below.Body.OnGround = ground; Run(.05, () => { if (chain.A.Tie == RopeTie.Hand) (hard, far0) = (chain.Tension, chain.Length); }); } atlas.RopeBroke -= Parted; string why = below.Told.LastOrDefault(); bool all0 = far0 > 11.75;
                    Check(ground ? $"{of}: walking off with the end at {pace:0} blocks a second takes out all of it, and then it slips and says why" : $"{of}: carried off through the air faster than the drum lets out, the end slips from the hand and says why, and nothing breaks", InHand(below) == null && parted == 0 && went0 > 1 && atlas.GetRope(chain.Id) != null && why == (all0 ? "ropewerks-slipped" : "ropewerks-winch-slow") && (all0 || !ground), $"{far0:0.0} of 12 out after {went0:0.0} blocks at {hard:0} N, parted {parted}, lever {Is<WinchEntity>(gate).Gear}, told {why}"); Clear(); ba.SetBlock(0, gate); yield return .1;
                }
                // The same with the lever on locked: nothing comes out, so the end slips from the hand again, and nothing breaks.
                Set("ropewerks:winch-south", 8, 6, 0); yield return .1; below = new Guest(sapi, "gatekeeper2" + of, Coil(of).Roll(20)); Stand(below, Mid(gate, x: 1.6, y: 0)); Click(below, gate); chain = Is<WinchEntity>(gate).Rope; Run(.5); double shut = chain.Length; Stand(below, chain.PointAt(0).AddCopy(0, -1.6, 2)); double hardest = 0; int broke = 0; void Broke(IRope x, IRope y) => broke++; atlas.RopeBroke += Broke; for (int i = 0; i < 4; i++) { Do(below, chain, RopeAct.TakeEnd); Run(1, () => hardest = Math.Max(hardest, chain.Tension)); } atlas.RopeBroke -= Broke;
                Check($"{of}: from a locked winch nothing comes, it says why, and nothing jerks", broke == 0 && hardest < 1000 && atlas.GetRope(chain.Id) is { } all && Math.Abs(all.Full - 20) < 1e-6 && Math.Abs(all.Length - shut) < .001 && all.A.Tie == RopeTie.Loose && below.Told.Contains("ropewerks-winch-slipped"), $"broken {broke}, {shut:0.00} then {chain.Length:0.00} out of {atlas.GetRope(chain.Id)?.Full:0.0}, end {chain.A.Tie}, {hardest:0} N at most, told {below.Told.LastOrDefault()}"); Clear(); ba.SetBlock(0, gate); yield return .1;
            }
            // Two players at one winch: clicking the screw does not abort a crank hold, and releasing the lever takes effect cleanly.
            {
                var p1 = new Guest(sapi, "cranker", Coil("iron").Roll(20)); var p2 = new Guest(sapi, "brakeman"); Stand(p1, Mid(at, x: 1.5, y: 0)); Stand(p2, Mid(at, x: -1.5, y: 0));
                W().Set(2); Click(p1, at); var line = W().Rope; atlas.SetRopeLength(line.Id, 6, 20); var weight = Load(line.PointAt(0), "ropewerks:anchor-north"); atlas.TieRope(line.Id, false, TopOf(weight)); Run(2);
                var wb = ba.GetBlock(at); var selW = Sel(at, BlockFacing.UP, .5, .5, .5); wb.OnBlockInteractStart(sapi.World, p1.Player, selW);
                Run(1, () => wb.OnBlockInteractStep(1, sapi.World, p1.Player, selW));
                int notch0 = W().Notch; Click(p2, at, box: BlockWinch.Screw); int notch1 = W().Notch;
                double lenMid = line.Length; Run(3, () => wb.OnBlockInteractStep(2, sapi.World, p1.Player, selW)); double wound = lenMid - line.Length; bool keptWinding = wound > .1;
                Click(p2, at); int gearAfterLever = W().Gear;
                Run(.5, () => wb.OnBlockInteractStep(3, sapi.World, p1.Player, selW));
                wb.OnBlockInteractStop(3.5f, sapi.World, p1.Player, selW); int gearAfterRelease = W().Gear;
                double lenBeforeDrop = line.Length; Run(2); double dropped = line.Length - lenBeforeDrop;
                Check("two people at one winch: screw does not abort cranking, and the lever release stays open", notch1 == notch0 + 1 && keptWinding && gearAfterLever == -1 && gearAfterRelease == -1 && dropped > .5, $"notch {notch0}->{notch1}, wound {wound:0.00} ({keptWinding}), gear {gearAfterLever}->{gearAfterRelease}, dropped {dropped:0.00}");
                Clear(); yield return .05;
            }
            foreach (double w in ShipWinching()) yield return w;
        }

        /// <summary>The winch aboard a ship: screw 1 to 5, crank direction, a cut chain, the coil taken off, and a broken winch.</summary>
        IEnumerable<double> ShipWinching()
        {
            Clear(); yield return .05;
            var raft = Raft(18, 3, (0, 1, 2, "ropewerks:winch-south")); raft.IsAnchored = true; yield return .3;
            var pos = atlas.LivePos(raft.Id, 0, 1, 2); WinchEntity W() => Is<WinchEntity>(pos);
            var who = new Guest(sapi, "bosun", Coil("iron").Roll(40)); Stand(who, raft.LocalToWorld(new Vec3d(1.5, 1, 1.5)));
            if (W() == null) { Check("a winch stands aboard", false, $"no entity at {pos}"); yield break; }
            Click(who, pos); var r = W().Rope;
            Check("aboard, a coil goes onto the winch, and the lever stands on locked", r != null && who.Slot.Empty && W().Gear == 0 && Math.Abs(r.Full - 40) < 1e-6 && r.Length < .8 && RopeSystem.OnWinch(r) && r.B.Tie == RopeTie.Body && r.B.BodyId == raft.Id, $"{r?.Length:0.0} of {r?.Full:0.0} out, gear {W().Gear}, end {r?.B.Tie}"); if (r == null) yield break;
            atlas.SetRopeLength(r.Id, 1.6, r.Full); Run(1);
            var stone = Load(r.PointAt(0).AddCopy(0, -.2, .6), "rock-granite"); atlas.TieRope(r.Id, false, TopOf(stone)); Run(4); double hung = r.Length;
            int began = W().Notch; for (int i = 0; i < 6; i++) Click(who, pos, shift: true, box: BlockWinch.Screw); int least = W().Notch;
            Check("aboard, the brake screw goes notch by notch and stops at its end", began == 2 && least == 0 && W().Gear == 0, $"began at {began}, tight {least}, gear {W().Gear}");
            foreach (var (notch, drop) in new[] { (0, 2.0), (1, 3.0), (2, 5.0), (3, 7.0), (4, 7.0) })
            {
                for (int i = 0; i < 6 && W().Notch < notch; i++) Click(who, pos, box: BlockWinch.Screw);
                if (notch == 4) Click(who, pos, box: BlockWinch.Screw);
                double lets = WinchEntity.Lets[notch], y0 = stone.Position.Y, t0 = clock, fast = 0;
                Click(who, pos); bool goes = W().Gear == -1;
                for (int i = 0; i < 400 && y0 - stone.Position.Y < drop; i++) Run(.05, () => fast = Math.Max(fast, r.Running));
                double took = clock - t0, fell = y0 - stone.Position.Y; Click(who, pos); Run(5); double held = r.Length; Run(5);
                bool pace = double.IsFinite(lets) ? fast > lets * .8 && fast < lets * 1.1 && took > (drop - .2) / lets : fast > 5;
                Check($"aboard, screw at {notch + 1} of 5: {(double.IsFinite(lets) ? $"{stone.Mass / 1000:0.0} t come down at {lets:0.0} blocks a second" : "nothing holds the stone back")}, and the brake catches it", atlas.GetRope(r.Id) != null && W().Notch == notch && goes && fell >= drop - .1 && pace && Math.Abs(r.Length - held) < .05 && W().Gear == 0, $"{fell:0.0} blocks in {took:0.0} s, notch {W().Notch}, {fast:0.0} at most, slipped {Math.Abs(r.Length - held):0.00} afterwards, gear {W().Gear}");
                if (notch < 4) for (double l = r.Length; l > hung; l -= .1) { atlas.SetRopeLength(r.Id, Math.Max(hung, l - .1), r.Full); Run(.05); } Run(2); yield return .05;
            }
            // Crank direction only: cannot lift the stone, reels in a lighter anchor, and stays braked afterwards.
            double was = r.Length; Crank(who, pos, 4); double heavy = was - r.Length; atlas.RemoveBody(stone.Id); Run(.5);
            var light = Load(r.PointAt(0), "ropewerks:anchor-north"); atlas.TieRope(r.Id, false, TopOf(light)); Run(3); was = r.Length; Crank(who, pos, 6);
            Check($"aboard, one crank lifts {light.Mass:0} kg and not the stone, and it is braked afterwards", Math.Abs(heavy) < .1 && was - r.Length > .1 && who.Told.Contains("ropewerks-winch-too-heavy") && W().Gear == 0, $"the stone {heavy:0.00} up, the other {was - r.Length:0.00} up, gear {W().Gear}");
            // Cut below the winch: the upper piece stays on the drum.
            double full = r.Full; var two = atlas.PartRope(r.Id, 2); var on = W().Rope;
            Check("aboard, a cut chain stays on the drum", two != null && on != null && on.Id == two[1].Id && !RopeSystem.OnWinch(two[0]) && on.B.Tie == RopeTie.Body && on.B.BodyId == raft.Id && Math.Abs(on.Full - (full - 2)) < 1e-6, $"{on?.Length:0.0} of {on?.Full:0.0} on the winch, the piece below is {two?[0].Length:0.0}");
            if (two != null) atlas.RemoveRope(two[0].Id); atlas.RemoveBody(light.Id); Run(.5);
            // Ctrl and a click takes the remaining coil off the drum.
            Click(who, pos, ctrl: true);
            Check("aboard, Ctrl and a click takes the coil off", W().Rope == null && Math.Abs(who.Rope - (full - 2)) < .06, $"{who.Rope:0.0} blocks in the hand, told {who.Told.LastOrDefault()}");
            // Broken with something hanging on it: all of the chain goes free and none is lost.
            Click(who, pos); r = W().Rope; if (r == null) { Check("aboard, the coil goes on again", false, $"{who.Told.LastOrDefault()}"); yield break; }
            double had = r.Full; atlas.SetRopeLength(r.Id, 1.6, had); Run(1);
            var hanging = Load(r.PointAt(0).AddCopy(0, -.2, .6), "ropewerks:anchor-north"); atlas.TieRope(r.Id, false, TopOf(hanging)); Run(4);
            W().OnBlockBroken(null); ba.SetBlock(0, pos); Run(1);
            Check("aboard, a broken winch lets all of its chain go, and loses none", atlas.GetRope(r.Id) is { } fell2 && fell2.B.Tie == RopeTie.Loose && Math.Abs(fell2.Length - had) < 1e-6 && Math.Abs(fell2.Full - had) < 1e-6 && !RopeSystem.OnWinch(fell2), $"{atlas.GetRope(r.Id)?.Length:0.0} of {had:0.0} blocks, end {atlas.GetRope(r.Id)?.B.Tie}");
            Clear(); yield return .05;
        }

        // ------------------------------------------------------------ winch, by a shaft

        /// <summary>A shaft that always turns, from the side of the winch that has no crank.</summary>
        void Shaft(BlockPos winch, int power)
        {
            var w = (BlockWinch)ba.GetBlock(winch); var end = WinchPower.End(w); string along = end.Axis == EnumAxis.X ? "we" : "ns"; var axle = winch.AddCopy(end); var motor = axle.AddCopy(end); ba.SetBlock(B("creativerotor-" + end.Code).Id, motor); built.Add(motor); built.Add(axle);
            var who = new Guest(sapi, "smith" + Guests.All.Count); string why = ""; var rod = B("woodenaxle-" + along); if (!rod.TryPlaceBlock(sapi.World, who.Player, new ItemStack(rod), Sel(axle, BlockFacing.UP, .5, 0, .5), ref why)) throw new Exception("the axle cannot stand there: " + why); w.tryConnect(sapi.World, who.Player, winch, end);
            var b = ba.GetBlockEntity(motor).Behaviors.First(q => q.GetType().Name == "BEBehaviorMPCreativeRotor"); HarmonyLib.AccessTools.Field(b.GetType(), "powerSetting").SetValue(b, power);
        }

        IEnumerable<double> Shafts()
        {
            yield return .05; Set("rock-granite", 0, 13, 0); var at = Set("ropewerks:winch-south", 0, 14, 0); yield return .3; WinchEntity W() => Is<WinchEntity>(at); var who = new Guest(sapi, "miller", Coil("iron").Roll(30)); Click(who, at); var r = W().Rope; var load = Load(r.PointAt(0), "ropewerks:anchor-north"); atlas.TieRope(r.Id, false, TopOf(load)); atlas.SetRopeLength(r.Id, 9, 30); Run(6);
            Shaft(at, 10); for (int i = 0; i < 80 && W().Power.Turns < 5; i++) yield return .1; double turns = W().Power.Turns, was = r.Length; Click(who, at); int gear = W().Gear; for (int i = 0; i < 40; i++) { Run(.05); yield return .05; } double inn = was - r.Length;
            Check("with a turning shaft a click reels in", turns >= 5 && gear == 1 && inn > .3, $"{turns:0} turns a minute, gear {gear}, {inn:0.00} blocks in");
            // Tied to something that cannot come it heaves for a while, and then the lever goes back.
            if (W().Gear != 0) Click(who, at); var post = Set("rock-granite", 0, 6, 4); atlas.TieRope(r.Id, false, RopeEnd.ToWorld(Mid(post, y: 1.05), post)); atlas.SetRopeLength(r.Id, Mid(post, y: 1.05).DistanceTo(r.PointAt(r.Length)) + .2, 30); Run(1); yield return .3; Click(who, at); double heaved = 0; for (; heaved < 40 && W().Gear == 1; heaved += .25) { Run(.25); yield return .02; }
            Check("a mill heaves for twenty seconds at what does not move, and then the lever goes back and the brake holds", heaved > 15 && heaved < 32 && W().Gear == 0 && r.A.Tie == RopeTie.World, $"after {heaved:0.0} s, gear {W().Gear}, pulls {r.Tension:0} N"); if (W().Gear != 0) Click(who, at); atlas.TieRope(r.Id, false, RopeEnd.Loose()); ba.SetBlock(0, post);
            // Three times the weight on the same shaft: it comes up as well, but more slowly. The shaft goes by the clock of the game, so that has to run along.
            var speeds = new List<double>(); foreach (string of in new[] { "ropewerks:anchor-north", "rock-granite" })
            {
                if (W().Gear != 0) Click(who, at); atlas.RemoveBody(load.Id); atlas.SetRopeLength(r.Id, 9, 30); Run(2); load = Load(r.PointAt(0), of); atlas.TieRope(r.Id, false, TopOf(load)); Run(5); yield return .5; Click(who, at); for (int i = 0; i < 40; i++) { Run(.05); yield return .05; } double from = r.Length; for (int i = 0; i < 60; i++) { Run(.05); yield return .05; } speeds.Add((from - r.Length) / 3);
            }
            Check("the shaft lifts a ton and nearly three, and the heavy one more slowly", speeds[0] > .05 && speeds[1] > .02 && speeds[1] < speeds[0] * .9, $"{speeds[0]:0.00} blocks a second with 900 kg, {speeds[1]:0.00} with {load.Mass:0} kg, {W().Power.Turns:0.0} turns a minute at the end, gear {W().Gear}"); if (W().Gear == 0) Click(who, at); ba.BreakBlock(at.AddCopy(WinchPower.End(ba.GetBlock(at))), null); for (int i = 0; i < 20; i++) { Run(.05); yield return .05; } double left = r.Length; Run(5);
            Check("the shaft breaks, and the winch locks itself", W().Gear == 0 && Math.Abs(r.Length - left) < .05, $"gear {W().Gear}, slipped {r.Length - left:0.00}");
            foreach (var w in Mills()) yield return w;
        }

        /// <summary>What the winch says in the handbook about several mills and the large gear. That is the game's doing, so this tells when it no longer holds.</summary>
        IEnumerable<double> Mills()
        {
            var kind = typeof(BEBehaviorWindmillRotor); void Put(BEBehaviorWindmillRotor m, string field, object to) => HarmonyLib.AccessTools.Field(kind, field).SetValue(m, to);
            BEBehaviorWindmillRotor Mill(string of, int sails, string side, int x, int y) { var m = ba.GetBlockEntity(Set($"windmillrotor-{of}-{side}", x, y, 0)).GetBehavior<BEBehaviorWindmillRotor>(); Put(m, "sailLength", sails); return m; }
            // What all of them together put on the shaft of this one while it stands, in the same wind for each.
            double Pull(BEBehaviorWindmillRotor of) { if (of.Network == null) return double.NaN; foreach (var m in of.Network.nodes.Values.OfType<BEBehaviorWindmillRotor>()) { Put(m, "windSpeed", .3); Put(m, "capableSpeed", .3); Put(m, "turbulenceExposed", false); } return Math.Abs(of.Network.nodes.Values.Sum(n => (double)n.GearedRatio * n.GetTorque(0, 0, out _))) / Math.Abs(of.GearedRatio); }
            Set("angledgears-ww", -1, 14, 0); Set("angledgears-ee", 1, 14, 0); var hub = Set("largegear3", 0, 14, 0); foreach (int x in new[] { -3, -2, 2, 3 }) Set("woodenaxle-we", x, 14, 0); yield return .2;
            var east = Mill("wood", 5, "east", 4, 14); yield return .2; double one = Pull(east), gear = ba.GetBlockEntity(hub).GetBehavior<BEBehaviorMPBase>() is { Network: { } net } big && net == east.Network ? Math.Abs(east.GearedRatio / big.GearedRatio) : double.NaN; var west = Mill("wood", 5, "west", -4, 14); yield return .2; double both = Pull(east);
            Check("two windmills on the rim of a large gear add up, and its axle is five and a half times as strong", one > .1 && west.Network == east.Network && Math.Abs(both - 2 * one) < .01 * one && Math.Abs(gear - 5.5) < .01, $"one {one:0.000}, both {both:0.000}, gear {gear:0.00}, one network {west.Network == east.Network}");
            for (int x = -2; x <= 2; x++) Set("woodenaxle-we", x, 24, 0); yield return .2; east = Mill("wood", 5, "east", 3, 24); yield return .2; one = Pull(east); west = Mill("wood", 5, "west", -3, 24); yield return .2; both = Pull(east);
            Check("two windmills at the ends of one axle hold each other back", one > .1 && west.Network == east.Network && both < .01 * one, $"one {one:0.000}, both {both:0.000}, one network {west.Network == east.Network}");
        }

        // ------------------------------------------------------------ rings and loose weights

        int Loose => atlas.GetAllBodies().Count(b => b.Tags.ContainsKey("atlasLoose"));
        /// <summary>Whether what stands on the plot comes loose within four seconds.</summary>
        IEnumerable<double> Looks(Action<bool> said) { bool fell = false; for (int i = 0; i < 20 && !fell; i++) { Run(.2); fell = Loose > 0; } said(fell); yield return .05; }

        IEnumerable<double> Rings()
        {
            yield return .05; bool fell = false; void Said(bool b) => fell = b;
            // Stands on something, then on nothing.
            { var foot = Set("planks-oak-ud", 0, 4, 0); Set("rock-granite", 0, 5, 0); Set("ropewerks:ring-up", 0, 6, 0); foreach (var w in Looks(Said)) yield return w; bool stood = !fell; ba.SetBlock(0, foot); double left = clock; foreach (var w in Looks(Said)) yield return w; bool came = fell && clock - left < .7; for (int i = 0; i < 60 && Loose > 0; i++) { Run(.1); yield return .02; }
              Check("a stone with a ring stands on its post, falls without it, and is blocks again on the ground", stood && came && Loose == 0 && Code(P(0, 0, 0)) == "game:rock-granite" && Code(P(0, 1, 0)).StartsWith("ropewerks:ring"), $"stood {stood}, fell {clock - left < 99 && fell} at once {came}, now {Code(P(0, 0, 0))} and {Code(P(0, 1, 0))}"); Clear(); Tidy(); }
            // Fixed at its side, or from above, over nothing.
            foreach (var (name, host, x, y, z, side) in new[] { ("a chest at a wall", "chest-east", 1, 5, 0, "up"), ("planks at a stone wall", "planks-oak-ud", 1, 5, 0, "up"), ("a stone at a wooden wall", "rock-granite", 1, 5, 0, "east"), ("a chest under a ceiling", "chest-east", 0, 4, 0, "down") })
            {
                string wall = host == "rock-granite" ? "planks-oak-ud" : Wall; if (side == "down") Set(wall, -2, 2, 5, 5, -2, 2); else Set(wall, 0, 0, 0, 7, -5, 5); if (host.StartsWith("planks")) Set("rock-granite", 0, 0, 0, 7, -5, 5); Set(host, x, y, z); var f = BlockFacing.FromCode(side).Normali; Set("ropewerks:ring-" + side, x + f.X, y + f.Y, z + f.Z);
                foreach (var w in Looks(Said)) yield return w; Check($"{name}, with nothing below it, stays where it is", !fell && Code(P(x, y, z)).EndsWith(host), $"came loose {fell}, there is {Code(P(x, y, z))}"); Clear(); Tidy();
            }
            // Pulled up by a chain.
            { Set("rock-granite", 0, 0, 0); var ring = Set("ropewerks:ring-up", 0, 1, 0); var beam = Set("rock-granite", 0, 9, 0); var r = atlas.AddRope(Coil("iron").Spec, RopeEnd.ToWorld(Mid(beam, y: -.04), beam), RopeEnd.ToWorld(Mid(ring, y: .58), ring), 7.5, 7.5); foreach (var w in Looks(Said)) yield return w; bool early = fell;
              for (int i = 0; i < 160 && Loose == 0; i++) { atlas.SetRopeLength(r.Id, r.Length - .01, 7.5); Run(.1); } double pull = r.Tension; int bodies = Loose; for (int i = 0; i < 40; i++) { atlas.SetRopeLength(r.Id, r.Length - .03, 7.5); Run(.1); } var b = atlas.GetAllBodies().FirstOrDefault();
              Check("a slack chain leaves it alone, one that carries its weight lifts it", !early && bodies == 1 && b != null && b.Position.Y - o.Y > 1 && r.B.Tie == RopeTie.Body, $"early {early}, loose at {pull:0} N, {b?.Mass * G:0} N heavy, now {b?.Position.Y - o.Y:0.0} up"); Clear(); Tidy(); }
            // Aboard: who may let it go?
            { var b = Raft(4, 3, (3, 1, 0, "game:chest-east"), (3, 2, 0, "ropewerks:ring-up")); b.IsAnchored = true; yield return .3; var ring = atlas.LivePos(b.Id, 3, 2, 0); var owner = new Guest(sapi, "owner"); var other = new Guest(sapi, "stranger"); Is<RingEntity>(ring).OwnerUid = "owner"; Stand(owner, b.LocalToWorld(new Vec3d(2.5, 1, .5))); Stand(other, b.LocalToWorld(new Vec3d(2.5, 1, .5)));
              int blocks = b.BlockCount; Click(other, ring, shift: true); bool taken = b.BlockCount != blocks; string told = other.Told.LastOrDefault(); if (!taken) Click(owner, ring, shift: true); Check("aboard, a stranger does not cast off somebody's load, and its owner does", !taken && told != null && b.BlockCount == blocks - 2, $"the stranger took it {taken} and was told {told}, then {blocks - b.BlockCount} blocks went"); Clear();
              // A ring of one's own on it does not help either.
              { b = Raft(4, 3, (3, 1, 0, "game:chest-east"), (3, 2, 0, "ropewerks:ring-up")); b.IsAnchored = true; yield return .3; Is<RingEntity>(atlas.LivePos(b.Id, 3, 2, 0)).OwnerUid = "owner"; Stand(other, b.LocalToWorld(new Vec3d(2.5, 1, .5))); var beside = atlas.LivePos(b.Id, 3, 1, 0).AddCopy(BlockFacing.WEST); string why = ""; var kind = B("ring-up".Insert(0, "ropewerks:")); bool on = kind.TryPlaceBlock(sapi.World, other.Player, new ItemStack(kind), Sel(beside, BlockFacing.WEST, .5, .5, .5), ref why); yield return .3; string whose = Is<RingEntity>(beside)?.OwnerUid; int n = b.BlockCount; Click(other, beside, shift: true); bool gone = b.BlockCount < n; Check("whoever bolts a ring of their own onto somebody's cargo aboard does not own it", on && string.IsNullOrEmpty(whose) && !gone, $"stands {on} {why}, belongs to {whose ?? "nobody"}, cast off {gone}, told {other.Told.LastOrDefault()}"); Clear(); }
              // An anchor beside it is a thing of its own: its owner takes the anchor away again, and not the cargo.
              { b = Raft(4, 3, (3, 1, 0, "game:chest-east"), (3, 2, 0, "ropewerks:ring-up")); b.IsAnchored = true; yield return .3; ring = atlas.LivePos(b.Id, 3, 2, 0); Is<RingEntity>(ring).OwnerUid = "owner"; Stand(other, b.LocalToWorld(new Vec3d(1.5, 1, 1.5))); var beside = atlas.LivePos(b.Id, 3, 1, 0).AddCopy(BlockFacing.WEST); string why = ""; var kind = B("ropewerks:anchor-north"); bool on = kind.TryPlaceBlock(sapi.World, other.Player, new ItemStack(kind), Sel(beside, BlockFacing.UP, .5, 0, .5), ref why); yield return .3; string whose = Is<AnchorEntity>(beside)?.OwnerUid; int n = b.BlockCount; Click(other, ring, shift: true); bool gone = b.BlockCount < n; bool mine = false, theirs = false; if (!gone) { Click(owner, beside, shift: true); theirs = b.BlockCount < n; Click(other, beside, shift: true); mine = b.BlockCount == n - 1 && b.GetBlockCode(3, 1, 0) != null; }
                Check("an anchor set beside somebody's cargo aboard does not make a stranger its owner, and stays theirs", on && whose == "stranger" && !gone && !theirs && mine, $"stands {on} {why}, belongs to {whose ?? "nobody"}, cargo cast off {gone}, anchor taken by the other {theirs}, by whom it belongs to {mine}, told {other.Told.LastOrDefault()}"); Clear(); }
              { b = Raft(4, 3, (3, 1, 0, "game:chest-east"), (3, 2, 0, "ropewerks:ring-up"), (2, 1, 0, "ropewerks:anchor-north")); b.IsAnchored = true; yield return .3; ring = atlas.LivePos(b.Id, 3, 2, 0); Is<RingEntity>(ring).OwnerUid = "owner"; Is<AnchorEntity>(atlas.LivePos(b.Id, 2, 1, 0)).OwnerUid = "stranger"; Stand(owner, b.LocalToWorld(new Vec3d(1.5, 1, 1.5))); int n = b.BlockCount; Click(owner, ring, shift: true); Check("cast off, the cargo goes and somebody's anchor beside it stays aboard", b.BlockCount == n - 2 && b.GetBlockCode(3, 1, 0) == null && b.GetBlockCode(2, 1, 0) != null, $"{n - b.BlockCount} blocks went, where the anchor stood is {b.GetBlockCode(2, 1, 0) ?? "nothing"}"); Clear(); }
              // The owner is not here. Who is in their group may, and so may whoever runs the server. Another group is no help.
              PlayerGroupMembership In(int group) => new() { GroupUid = group, GroupName = "crew " + group, Level = EnumPlayerGroupMemberShip.Member }; ((Vintagestory.Server.PlayerDataManager)sapi.PlayerData).PlayerDataByUid["owner"] = new Vintagestory.Server.ServerPlayerData { PlayerUID = "owner", PlayerGroupMemberShips = new() { [7] = In(7) } };
              var went = new List<bool>(); foreach (var (group, runs) in new[] { (8, false), (7, false), (0, true) }) { b = Raft(4, 3, (3, 1, 0, "game:chest-east"), (3, 2, 0, "ropewerks:ring-up")); b.IsAnchored = true; yield return .3; ring = atlas.LivePos(b.Id, 3, 2, 0); Is<RingEntity>(ring).OwnerUid = "owner"; var one = new Guest(sapi, "crew" + group) { Runs = runs, Groups = group > 0 ? new[] { In(group) } : Array.Empty<PlayerGroupMembership>() }; Stand(one, b.LocalToWorld(new Vec3d(2.5, 1, .5))); blocks = b.BlockCount; Click(one, ring, shift: true); went.Add(b.BlockCount == blocks - 2); Clear(); }
              Check("while the owner is away their group casts it off, and whoever runs the server, but not another group", went.SequenceEqual(new[] { false, true, true }), $"another group {went[0]}, their group {went[1]}, who runs the server {went[2]}");
              // Two of the crew without a group have each bolted a ring onto the same chest.
              went.Clear(); foreach (string name in new[] { "owner", "mate", "stranger" }) { b = Raft(4, 3, (3, 1, 0, "game:chest-east"), (3, 2, 0, "ropewerks:ring-up"), (2, 1, 0, "ropewerks:ring-west")); b.IsAnchored = true; yield return .3; ring = atlas.LivePos(b.Id, 3, 2, 0); Is<RingEntity>(ring).OwnerUid = "owner"; Is<RingEntity>(atlas.LivePos(b.Id, 2, 1, 0)).OwnerUid = "mate"; var one = new Guest(sapi, name); Stand(one, b.LocalToWorld(new Vec3d(1.5, 1, 1.5))); blocks = b.BlockCount; Click(one, ring, shift: true); went.Add(b.BlockCount < blocks); Clear(); }
              Check("with rings of two people on it either of them may cast it off, and a stranger may not", went.SequenceEqual(new[] { true, true, false }), $"the one {went[0]}, the other {went[1]}, a stranger {went[2]}");
              // Breaking a ring or anchor aboard: stranger and other group refused, owner's group, owner, and server admin allowed.
              { b = Raft(4, 3, (3, 1, 0, "game:chest-east"), (3, 2, 0, "ropewerks:ring-up"), (2, 1, 0, "ropewerks:anchor-north")); b.IsAnchored = true; yield return .3;
                var rPos = atlas.LivePos(b.Id, 3, 2, 0); var aPos = atlas.LivePos(b.Id, 2, 1, 0); Is<RingEntity>(rPos).OwnerUid = "owner"; Is<AnchorEntity>(aPos).OwnerUid = "owner";
                var badGroup = new Guest(sapi, "crew8") { Groups = new[] { In(8) } }; var goodGroup = new Guest(sapi, "crew7") { Groups = new[] { In(7) } }; var admin = new Guest(sapi, "boss") { Runs = true };
                ba.BreakBlock(rPos, other.Player); bool strRing = ba.GetBlock(rPos) is BlockRing && other.Told.LastOrDefault() == "ropewerks-ring-break-not-yours";
                ba.BreakBlock(aPos, other.Player); bool strAnc = ba.GetBlock(aPos) is BlockAnchor && other.Told.LastOrDefault() == "ropewerks-ring-break-not-yours";
                ba.BreakBlock(rPos, badGroup.Player); bool grpBad = ba.GetBlock(rPos) is BlockRing;
                ba.BreakBlock(rPos, goodGroup.Player); bool grpOk = ba.GetBlock(rPos).Id == 0;
                ba.BreakBlock(aPos, owner.Player); bool ownOk = ba.GetBlock(aPos).Id == 0;
                Clear();
                b = Raft(4, 3, (3, 1, 0, "game:chest-east"), (3, 2, 0, "ropewerks:ring-up")); b.IsAnchored = true; yield return .3;
                rPos = atlas.LivePos(b.Id, 3, 2, 0); Is<RingEntity>(rPos).OwnerUid = "owner";
                ba.BreakBlock(rPos, admin.Player); bool admOk = ba.GetBlock(rPos).Id == 0;
                Check("aboard, a stranger cannot break somebody's ring or anchor, while their group, owner and admin can", strRing && strAnc && grpBad && grpOk && ownOk && admOk, $"stranger ring kept {strRing}, anchor kept {strAnc}, other group kept {grpBad}, owner group broke {grpOk}, owner broke anchor {ownOk}, admin broke {admOk}"); Clear(); } }
        }

        // ------------------------------------------------------------ the hook under a crane

        IEnumerable<double> Hooks()
        {
            yield return .05; Set("rock-granite", 0, 8, 0); var hook = Set("ropewerks:hook-down", 0, 7, 0); var posts = new[] { (4, 0), (-4, 0), (0, 4), (0, -4), (4, 4) }.Select(q => Set("rock-granite", q.Item1, 5, q.Item2)).ToList(); var told = new List<string>();
            foreach (var p in posts) { var who = new Guest(sapi, "rigger" + Guests.All.Count, Coil("flax").Roll(10)); Stand(who, Mid(p, y: 1)); ropes.Tie(who.Player, who.Slot, Top(p)); Walk(who, Mid(hook, y: -1.5, z: 1.5)); Run(.2); ropes.Tie(who.Player, who.Slot, Sel(hook, BlockFacing.DOWN, .5, .3, .5)); told.Add(who.Told.LastOrDefault()); Run(.3); }
            int on = atlas.Ropes.Count(r => r.B.Tie == RopeTie.World && r.B.Cell.Equals(hook)); Check("four ropes go onto a hook, and no fifth", on == 4 && told[4] == "ropewerks-hook-full", $"{on} on it, told {told[4]}"); var free = new Guest(sapi, "slinger"); Stand(free, Mid(hook, y: -1.5, z: 1.5)); Click(free, hook); Run(1);
            int left = atlas.Ropes.Count(r => r.B.Tie == RopeTie.World && r.B.Cell.Equals(hook)); Check("one click with an empty hand lets all of them go, and no rope is lost", left == 0 && atlas.Ropes.Count == 5, $"{left} still on it, {atlas.Ropes.Count} ropes");
        }
    }
}
