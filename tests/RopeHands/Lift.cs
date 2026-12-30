using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using RopeWerks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RopeHands
{
    public sealed partial class Hands
    {
        // ------------------------------------------------------------ a deck on four ropes under a hook

        IEnumerable<double> Lift()
        {
            foreach (var w in Site(-90, new Vec3d(-2.5, 7, 1.5))) yield return w; const int H = 7; var at = P(2, H, 0); WinchEntity W() => Is<WinchEntity>(at); Vec3d Drum() => At(2.5, H + .55, .5);
            foreach (var w in Server(() =>
            {
                Set("stonebricks-granite", -5, -5, 0, H - 1, -3, 3); Set("stonebricks-granite", -5, 2, H - 1, H - 1, -3, 3); Set("ropewerks:winch-east", 2, H, 0); Set("plankslab-oak-up-free", 2, 4, 0, 0, -1, 1); foreach (int x in new[] { 2, 4 }) foreach (int z in new[] { -1, 1 }) Set("ropewerks:ring-up", x, 1, z);
                // The mill stands there already: a rotor and an axle at the side of the winch without a crank.
                var ba = Yard.Sapi.World.BlockAccessor; var end = WinchPower.End((BlockWinch)ba.GetBlock(at)); var axle = at.AddCopy(end); ba.SetBlock(Yard.Id("creativerotor-" + end.Code), axle.AddCopy(end)); string why = ""; var rod = ba.GetBlock(new AssetLocation("game:woodenaxle-" + (end.Axis == EnumAxis.X ? "we" : "ns")));
                if (!rod.TryPlaceBlock(Yard.Sapi.World, Yard.Player, new ItemStack(rod), new BlockSelection { Position = axle, Face = BlockFacing.UP, HitPosition = new Vec3d(.5, 0, .5) }, ref why)) throw new Exception("the axle cannot stand there: " + why); ((BlockWinch)ba.GetBlock(at)).tryConnect(Yard.Sapi.World, Yard.Player, at, end); Strong(axle.AddCopy(end));
                Give("ropewerks:coil-iron 20", "ropewerks:hook-down", "ropewerks:coil-flax 5", "ropewerks:coil-flax 5", "ropewerks:coil-flax 5", "ropewerks:coil-flax 5"); Yard.Player.Entity.TeleportToDouble(x0 - 2.5, y0 + H + .1, z0 + 1.5);
            })) yield return w; yield return 2;
            foreach (var w in Walk(At(.4, H, 1.3))) yield return w; foreach (var w in Take(0)) yield return w; foreach (var w in Use(Drum, () => W().Rope != null, "to put the chain on")) yield return w; var r = W().Rope; if (r == null) { Check("the chain goes on", false, $"no rope"); yield break; }
            foreach (var w in Walk(At(2.6, H, 1.9), .15)) yield return w; foreach (var w in Take(1)) yield return w; foreach (var w in Use(() => r.PointAt(.05), () => HookOps.HasHook(r, false), "to fit the hook")) yield return w; Check("a click with a hook fits it to the end of the chain", HookOps.HasHook(r, false), $"looking at {Aim()}"); foreach (var w in Shot("h1-the-hook", true)) yield return w; if (!HookOps.HasHook(r, false)) yield break;
            foreach (var w in Walk(At(.4, H, 1.3))) yield return w; foreach (var w in Take(7)) yield return w; Key("sneak", true); yield return .3; foreach (var w in Use(Drum, () => W().Gear < 0, "to let it down")) yield return w; Key("sneak", false); for (int i = 0; i < 200 && r.PointAt(0).Y > y0 + 3.4; i++) yield return .1; foreach (var w in Use(Drum, () => W().Gear == 0, "to stop it")) yield return w; Check("Shift and a click lets the hook down, with the shaft turning", r.PointAt(0).Y < y0 + 3.6 && W().Gear == 0, $"hangs {r.PointAt(0).Y - y0:0.0} above the grass, {r.Length:0.0} out");
            int slot = 2; int On() => HookOps.CountHookedToRope(Known, r.Id, false); foreach (var (z, side) in new[] { (1, 3.4), (-1, -2.4) })
            {
                foreach (var w in Server(() => Yard.Player.Entity.TeleportToDouble(x0 + 6.5, y0 + .1, z0 + side))) yield return w; yield return 1; foreach (var w in Walk(At(3.5, 0, side), .2)) yield return w;
                foreach (int x in new[] { 2, 4 })
                {
                    int had = On(); foreach (var w in Take(slot++)) yield return w; foreach (var w in Use(() => At(x + .5, 1.25, z + .5), () => RopeInHand, "to tie a rope to a ring")) yield return w; foreach (var w in Use(() => r.PointAt(0), () => On() > had, "to hang it into the hook")) yield return w;
                }
            }
            Check("a click ties a rope to a ring, the next one hangs it into the hook, four times", On() == 4, $"{On()} on the hook"); foreach (var w in Walk(At(7.5, 0, -4))) yield return w; Look(At(3.3, 2.2, .5)); foreach (var w in Shot("h2-four-legs")) yield return w; if (On() < 4) yield break;
            foreach (var w in Server(() => Yard.Player.Entity.TeleportToDouble(x0 + .4, y0 + H + .1, z0 + 1.3))) yield return w; yield return 1; foreach (var w in Take(7)) yield return w; foreach (var w in Use(Drum, () => W().Gear > 0, "to reel in")) yield return w; bool Here(Vec3d p) => p.DistanceTo(At(3.5, 4, .5)) < 14; int Ropes() => Known.Ropes.Count(q => Here(q.PointAt(0))); ISubGridBody Deck() => Known.GetAllBodies().FirstOrDefault(b => Here(b.Position)); for (int i = 0; i < 600 && !(Deck() is { } d && d.LocalToWorld(new Vec3d()).Y > y0 + 1.6); i++) yield return .1; foreach (var w in Use(Drum, () => W().Gear == 0, "to stop it")) yield return w; yield return 5; var deck = Deck(); double level = deck?.DirectionToWorld(new Vec3d(0, 1, 0)).Y ?? 0;
            Check("the shaft lifts the deck, and it hangs level on its four ropes", deck != null && level > .985 && deck.LocalToWorld(new Vec3d()).Y > y0 + 1 && Ropes() == 5, $"{deck?.Mass:0} kg, {(deck?.LocalToWorld(new Vec3d()).Y ?? 0) - y0:0.0} up, {Math.Acos(Math.Min(1, level)) * GameMath.RAD2DEG:0} degrees off level, {Ropes()} ropes, gear {W().Gear}");
            foreach (var w in Server(() => Yard.Player.Entity.TeleportToDouble(x0 + 8.5, y0 + .1, z0 + 5.5))) yield return w; yield return 1.5; Look(At(3.2, 3.2, .5)); foreach (var w in Shot("h3-it-hangs")) yield return w; foreach (var w in Walk(At(6.6, 0, -2.5))) yield return w; Look(r.PointAt(0)); foreach (var w in Shot("h4-the-hook-loaded", true)) yield return w; if (deck == null) yield break;
            foreach (var w in Server(() => Yard.Player.Entity.TeleportToDouble(x0 + .4, y0 + H + .1, z0 + 1.3))) yield return w; yield return 1; Key("sneak", true); yield return .3; foreach (var w in Use(Drum, () => W().Gear < 0, "to let it down")) yield return w; Key("sneak", false); for (int i = 0; i < 400 && (Deck() != null && r.Tension > 1500 || r.PointAt(0).Y > y0 + 3.2); i++) yield return .1; foreach (var w in Use(Drum, () => W().Gear == 0, "to stop it")) yield return w;
            foreach (var w in Server(() => Yard.Player.Entity.TeleportToDouble(x0 + 6.5, y0 + .1, z0 + 3.4))) yield return w; yield return 1; foreach (var w in Walk(At(3.5, 0, 3.4), .2)) yield return w; foreach (var w in Take(7)) yield return w; foreach (var w in Use(() => r.PointAt(0), () => On() == 0, "to let go of all four")) yield return w; yield return 2; Check("down again, one click with an empty hand lets all four go, and the deck lies there", On() == 0 && Ropes() == 5, $"{On()} on the hook, {Ropes()} ropes, {Known.GetAllBodies().Count} bodies"); foreach (var w in Shot("h5-let-go")) yield return w;
        }
    }
}
