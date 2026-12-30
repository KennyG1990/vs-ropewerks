using System;
using System.Collections.Generic;
using System.Linq;
using AtlasCore.Api;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RopeWerks
{
    /// <summary>
    /// Reference-free inter-mod API for drawbridges, exposed via <c>api.ObjectCache</c> (mirroring <c>horizonshulls.ready</c>):
    /// - <c>ropewerks.bridge.open</c> (<c>Func&lt;BlockPos, string&gt;</c>): lower the bridge to level; returns null on success or an error string.
    /// - <c>ropewerks.bridge.shut</c> (<c>Func&lt;BlockPos, string&gt;</c>): raise the bridge up; returns null on success or an error string.
    ///   It takes a shaft on the winch, or somebody within two and a half blocks of its crank. Without either the order stands and waits, and the state is "stuck" with "nobody at the crank".
    /// - <c>ropewerks.bridge.state</c> (<c>Func&lt;BlockPos, string[]&gt;</c>): returns <c>{ state, why }</c> where state is <c>"up"</c>, <c>"down"</c>, <c>"moving"</c>, <c>"stuck"</c>, or <c>"none"</c>.
    /// - <c>ropewerks.bridge.stop</c> (<c>Func&lt;BlockPos, bool, string&gt;</c>): sets level-stop on a hinge row; returns null on success or an error string.
    /// Accepts either a winch position or any hinge position of the bridge (even while raised and the world hinge cell is air).
    /// </summary>
    internal sealed class BridgeApi
    {
        public const string OpenKey = "ropewerks.bridge.open";
        public const string ShutKey = "ropewerks.bridge.shut";
        public const string StateKey = "ropewerks.bridge.state";
        public const string StopKey = "ropewerks.bridge.stop";

        readonly ICoreServerAPI sapi;
        readonly IAtlasPhysicsApi atlas;

        public BridgeApi(ICoreServerAPI sapi, IAtlasPhysicsApi atlas)
        {
            this.sapi = sapi;
            this.atlas = atlas;
        }

        public void Register()
        {
            sapi.ObjectCache[OpenKey] = (System.Func<BlockPos, string>)Open;
            sapi.ObjectCache[ShutKey] = (System.Func<BlockPos, string>)Shut;
            sapi.ObjectCache[StateKey] = (System.Func<BlockPos, string[]>)State;
            sapi.ObjectCache[StopKey] = (System.Func<BlockPos, bool, string>)SetStop;
        }

        public void Unregister()
        {
            sapi.ObjectCache?.Remove(OpenKey);
            sapi.ObjectCache?.Remove(ShutKey);
            sapi.ObjectCache?.Remove(StateKey);
            sapi.ObjectCache?.Remove(StopKey);
        }

        sealed class Found
        {
            public ISubGridBody Body;
            public JointHandle Axle;
            public HingeEntity WorldHinge;
            public HashSet<BlockPos> WorldParts;
            public readonly List<WinchEntity> Winches = new();
        }

        Found Resolve(BlockPos at)
        {
            if (at == null || sapi?.World?.BlockAccessor is not { } ba || atlas == null) return null;
            var found = new Found();

            // 1. Is `at` a winch block?
            if (ba.GetBlockEntity(at) is WinchEntity w0)
            {
                found.Winches.Add(w0);
                if (w0.Rope is { } r)
                {
                    if (r.A.Tie == RopeTie.Body && atlas.GetBody(r.A.BodyId) is { } b)
                    {
                        found.Body = b;
                        found.Axle = AxleOf(b);
                    }
                    else if (r.A.Tie == RopeTie.World && r.A.Cell != null)
                    {
                        found.WorldHinge = FindWorldHingeFor(r.A.Cell, out found.WorldParts);
                    }
                }
            }
            // 2. Is `at` a world hinge block?
            else if (ba.GetBlockEntity(at) is HingeEntity h0 && at.dimension == 0)
            {
                found.WorldHinge = h0;
                var row = h0.RowBlocks();
                if (row.Count > 0) found.WorldParts = new HashSet<BlockPos>(h0.SwingBlocks(row));
            }
            // 3. Is `at` a berth cell aboard a live bridge body?
            else if (atlas.TryFindAboard(at, out var ab, out _) && AxleOf(ab) is { } aj)
            {
                found.Body = ab;
                found.Axle = aj;
            }
            // 4. Otherwise `at` may be the world position of a hinge whose bridge is currently raised (world block is air).
            else
            {
                foreach (var j in atlas.GetAllJoints())
                {
                    if (j.Type != JointType.Axle || atlas.GetBody(j.BodyAId) is not { } b) continue;
                    if (HingeAtWorldPos(b, at))
                    {
                        found.Body = b;
                        found.Axle = j;
                        break;
                    }
                }
            }

            // Reject standalone/non-bridge winches (no bridge body and no world hinge).
            if (found.Body == null && found.WorldHinge == null) return null;

            // Collect every winch whose rope pulls this bridge (handles single- and twin-winch bridges).
            foreach (var r in atlas.Ropes)
            {
                if (r.Note != WinchEntity.Mark) continue;
                bool matches = false;
                if (found.Body != null && r.A.Tie == RopeTie.Body && r.A.BodyId == found.Body.Id) matches = true;
                else if (found.WorldParts != null && r.A.Tie == RopeTie.World && r.A.Cell != null && found.WorldParts.Contains(r.A.Cell)) matches = true;
                if (!matches) continue;
                if (WinchEntity.Of(sapi, atlas, r) is { } w && !found.Winches.Contains(w)) found.Winches.Add(w);
            }

            return found;
        }

        JointHandle AxleOf(ISubGridBody b) =>
            b == null ? null : atlas.GetAllJoints().FirstOrDefault(j => j.BodyAId == b.Id && j.Type == JointType.Axle);

        static bool HingeAtWorldPos(ISubGridBody b, BlockPos at)
        {
            foreach (var p in b.GetBlockPositions())
            {
                var code = b.GetBlockCode(p.X, p.Y, p.Z);
                if (code == null || !code.StartsWith("ropewerks:hinge-", StringComparison.Ordinal)) continue;
                var wp = b.LocalToWorld(new Vec3d(p.X + .5, p.Y + .5, p.Z + .5)).AsBlockPos;
                if (wp.X == at.X && wp.Y == at.Y && wp.Z == at.Z) return true;
            }
            return false;
        }

        HingeEntity FindWorldHingeFor(BlockPos partCell, out HashSet<BlockPos> parts)
        {
            parts = null;
            var ba = sapi.World.BlockAccessor;
            int r = HingeEntity.Longest + HingeEntity.Widest;
            int y0 = Math.Max(0, partCell.Y - HingeEntity.High), y1 = Math.Min(ba.MapSizeY - 1, partCell.Y + HingeEntity.High);
            var seenRows = new HashSet<BlockPos>();
            var probe = new BlockPos(0);
            for (int y = y0; y <= y1; y++)
                for (int x = partCell.X - r; x <= partCell.X + r; x++)
                    for (int z = partCell.Z - r; z <= partCell.Z + r; z++)
                    {
                        probe.Set(x, y, z);
                        if (ba.GetBlock(probe) is not BlockHinge) continue;
                        if (ba.GetBlockEntity(probe) is not HingeEntity he) continue;
                        var row = he.RowBlocks();
                        if (row.Count == 0 || !seenRows.Add(row[0])) continue;
                        var sw = new HashSet<BlockPos>(he.SwingBlocks(row));
                        if (sw.Contains(partCell)) { parts = sw; return he; }
                    }
            return null;
        }

        public string SetStop(BlockPos at, bool on)
        {
            if (at == null || sapi?.World?.BlockAccessor is not { } ba) return "no bridge found";
            if (at.dimension == 0 && ba.GetBlockEntity(at) is HingeEntity h) { h.SetLevelStop(on); return null; }
            var f = Resolve(at);
            if (f?.WorldHinge != null) { f.WorldHinge.SetLevelStop(on); return null; }
            if (f?.Body != null) return "lower the bridge before changing its stop";
            return "no hinge found at position";
        }

        public string Open(BlockPos at)
        {
            var f = Resolve(at);
            if (f == null) return "no bridge found at position";
            if (f.Winches.Count == 0) return "no winch attached to bridge";
            if (f.Winches.All(w => w.Rope == null)) return "winch has no rope or chain";
            if (f.Body == null && f.WorldHinge != null)
            {
                foreach (var w in f.Winches) if (w.Rope != null && (!w.Braked || w.AutoOrder != 0 || !string.IsNullOrEmpty(w.AutoStuck))) w.Order(0);
                return null;
            }
            if (f.Axle == null && f.Body != null) return "bridge is detached from its hinge";
            foreach (var w in f.Winches) if (w.Rope != null) w.Order(-1);
            return null;
        }

        public string Shut(BlockPos at)
        {
            var f = Resolve(at);
            if (f == null) return "no bridge found at position";
            if (f.Winches.Count == 0) return "no winch attached to bridge";
            if (f.Winches.All(w => w.Rope == null)) return "winch has no rope or chain";
            if (f.WorldHinge != null)
            {
                var row = f.WorldHinge.RowBlocks();
                if (row.Count == 0 || !HingeEntity.IsHeld(sapi.World.BlockAccessor, row[0], row[^1], f.WorldHinge.FacingDir))
                    return "hinge ends are not held by solid blocks";
                if (f.WorldParts == null || f.WorldParts.Count <= row.Count)
                    return "nothing is built onto the hinge";
            }
            if (f.Body != null && f.Axle == null) return "bridge is detached from its hinge";
            if (f.Axle != null && f.Axle.CurrentAngleRad >= 70 * GameMath.DEG2RAD && f.Winches.All(w => w.AutoOrder == 0 && !w.Winding))
            {
                foreach (var w in f.Winches) if (w.Rope != null && !string.IsNullOrEmpty(w.AutoStuck)) w.Order(0);
                return null;
            }
            foreach (var w in f.Winches) if (w.Rope != null) w.Order(1);
            return null;
        }

        public string[] State(BlockPos at)
        {
            var f = Resolve(at);
            if (f == null) return new[] { "none", "no bridge found at position" };
            if (f.Winches.Count == 0) return new[] { "stuck", "no winch" };
            if (f.Winches.All(w => w.Rope == null)) return new[] { "stuck", "no chain" };

            var stuck = f.Winches.FirstOrDefault(w => !string.IsNullOrEmpty(w.AutoStuck));
            if (stuck != null) return new[] { "stuck", stuck.AutoStuck };

            var moving = f.Winches.FirstOrDefault(w => w.AutoOrder != 0 || w.Winding);
            if (moving != null) return new[] { "moving", moving.AutoOrder > 0 || moving.Winding ? "raising" : "lowering" };

            if (f.Body == null && f.WorldHinge != null) return new[] { "down", "" };
            if (f.Body != null && f.Axle == null) return new[] { "stuck", "hinge broken" };

            if (f.Axle != null)
            {
                double deg = f.Axle.CurrentAngleRad * GameMath.RAD2DEG;
                if (!f.Body.IsSleeping && f.Body.AngularVelocity.Length() > .02)
                    return new[] { "moving", "" };
                if (Math.Abs(deg) < 2.0) return new[] { "down", "" };
                if (deg >= 70.0) return new[] { "up", "" };
                return new[] { "stuck", "stopped halfway" };
            }
            return new[] { "none", "no bridge found at position" };
        }
    }
}
