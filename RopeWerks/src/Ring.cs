using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AtlasCore.Api;
using AtlasCore.Physics;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace RopeWerks
{
    /// <summary>
    /// Shared physics helpers for loose weights (iron ring + up to 8 payload blocks) and the forged iron anchor.
    /// Everything stays ordinary world/ship blocks at 0 CPU until unsupported, pulled past its static grip, or cast off.
    /// </summary>
    internal static class WeightOps
    {
        /// <summary>Maximum payload blocks (excluding rings/anchors) in a ring-marked loose weight or cargo basket (ROPE-3).</summary>
        public const int MaxPayloadBlocks = 64;
        /// <summary>Maximum total cells including up to 8 rings/anchors on a 64-block cargo basket.</summary>
        public const int MaxTotalBlocks = 72;
        /// <summary>Legacy alias retained for callers: 1 ring + 64 payload blocks.</summary>
        public const int MaxBlocks = MaxPayloadBlocks + 1;
        /// <summary>Baseline rock/wood-on-ground friction coefficient matching AtlasCore GroundContacts.</summary>
        public const double BaseGrip = 0.5;
        /// <summary>Default forged iron anchor fluke grip coefficient (matches blocktypes/anchor.json atlasGrip).</summary>
        public const double AnchorGrip = 4.0;
        /// <summary>Minimum horizontal tug (N) so tiny rope jitter never wakes a resting light block.</summary>
        public const double MinBreakawayN = 150.0;

        public static bool IsFree(Block b) => b == null || b.Id == 0 || b.IsLiquid() || b.CollisionBoxes is not { Length: > 0 };

        /// <summary>Ground and foliage that are never part of a loose weight (except an explicit stone block host).</summary>
        public static bool IsEarthOrFoliage(Block b) => b == null || b.Id == 0 || b.BlockMaterial is
            EnumBlockMaterial.Air or EnumBlockMaterial.Water or EnumBlockMaterial.Lava or EnumBlockMaterial.Fire or
            EnumBlockMaterial.Soil or EnumBlockMaterial.Gravel or EnumBlockMaterial.Sand or EnumBlockMaterial.Mantle or
            EnumBlockMaterial.Plant or EnumBlockMaterial.Leaves or EnumBlockMaterial.Snow or EnumBlockMaterial.Ice;

        public static bool IsRock(Block b)
        {
            if (b?.Code == null) return false;
            string p = b.Code.Path;
            return p.StartsWith("rock-") || p.StartsWith("cobblestone") || p.StartsWith("stonebricks") || p.StartsWith("polishedrock") || p.StartsWith("ore-");
        }

        public static bool IsContainer(Block b, BlockEntity be) => b is BlockContainer || be is IBlockEntityContainer;

        /// <summary>Structural ship parts and mounted machinery that a ring must never tear out of a ship or quay.</summary>
        public static bool IsShipStructure(Block b)
        {
            if (b?.Code == null) return false;
            if (b.Code.Domain == "horizonshulls") return true;
            if (b.Code.Domain == "ropewerks")
            {
                string p = b.Code.Path;
                return p.StartsWith("winch-") || p.StartsWith("hinge-") || p.StartsWith("hook-");
            }
            return false;
        }

        public static bool IsRingOrAnchor(Block b) => b is BlockRing or BlockAnchor;
        public static bool IsLoadHardware(Block b) => b is BlockRing or BlockAnchor or BlockPulley;
        /// <summary>Whether there is more to a load aboard than rings, anchors and pulleys.</summary>
        static bool IsCargo(IWorldAccessor world, ISubGridBody ship, List<BlockPos> cells) => cells.Any(c => ship.GetBlockCode(c.X, c.Y, c.Z) is { Length: > 0 } code && !IsLoadHardware(world.GetBlock(new AssetLocation(code))));

        /// <summary>
        /// Server/client mass &amp; displacement matching AtlasCore Weights.Of + Matter.Density directly (zero drift).
        /// </summary>
        public static (double MassKg, double WetM3, double Grip) EstimateBlock(IWorldAccessor world, IBlockAccessor ba, BlockPos pos, Block b)
        {
            if (b == null || b.Id == 0) return (0, 0, 0);
            double grip = b.Attributes?["atlasGrip"].AsDouble(0) ?? 0;
            var boxes = b.CollisionBoxes ?? Array.Empty<Cuboidf>();
            var be = ba != null && pos != null ? ba.GetBlockEntity(pos) : null;
            double mass = Weights.Of(be) ?? Weights.Of(b, boxes);
            double fill = Weights.Volume(boxes);
            bool leaky = b.Attributes?["atlasLeaky"].AsBool(false) == true;
            double wet = leaky ? Math.Min(fill, mass / Math.Max(100.0, Matter.Density(b))) : fill;
            return (mass, wet, grip);
        }

        /// <summary>True when both blocks have the same land-claim protection (prevents pulling blocks across claim borders).</summary>
        public static bool SameClaimBorder(IWorldAccessor world, BlockPos origin, BlockPos target)
        {
            if (world?.Claims == null) return true;
            var targetClaims = world.Claims.Get(target);
            if (targetClaims == null || targetClaims.Length == 0) return true;
            var originClaims = world.Claims.Get(origin);
            if (originClaims == null || originClaims.Length == 0) return false;
            foreach (var tc in targetClaims)
            {
                bool matched = false;
                foreach (var oc in originClaims)
                    if (oc.OwnedByPlayerUid == tc.OwnedByPlayerUid && oc.OwnedByEntityId == tc.OwnedByEntityId) { matched = true; break; }
                if (!matched) return false;
            }
            return true;
        }

        /// <summary>
        /// True when tying a rope to <paramref name="pos"/> ashore could pull a loose anchor or ringed load,
        /// so land-claim checks must require <see cref="EnumBlockAccessFlags.BuildOrBreak"/> rather than mere <see cref="EnumBlockAccessFlags.Use"/>.
        /// </summary>
        public static bool RequiresBuildAccessToTie(IWorldAccessor world, IAtlasPhysicsApi atlas, BlockPos pos)
        {
            if (world?.Claims == null || pos == null || pos.dimension != 0) return false;
            if (!(world.Claims.Get(pos) is { Length: > 0 })) return false;
            var ba = world.BlockAccessor;
            if (ba.GetChunkAtBlockPos(pos) == null) return true;
            var b = ba.GetBlock(pos, BlockLayersAccess.Solid);
            if (b is BlockAnchor) return true;
            if (b is BlockRing br) return CollectRingLoadAshore(world, atlas, pos, br.Side) != null;
            if (b is BlockPulley bp)
            {
                var hostPos = pos.AddCopy(bp.Side.Opposite);
                if (ba.GetChunkAtBlockPos(hostPos) == null) return true;
                pos = hostPos;
                b = ba.GetBlock(pos, BlockLayersAccess.Solid);
                if (b is BlockAnchor) return true;
                if (b is BlockRing hbr) return CollectRingLoadAshore(world, atlas, pos, hbr.Side) != null;
            }
            if (IsFree(b) || IsEarthOrFoliage(b) || IsShipStructure(b)) return false;

            // Mirror CollectRingLoadAshore's grouping predicate so adjacent wooden walls/floors never crowd out
            // multi-block container or stone loads, then fall back to general non-landscape mode for mixed pallets.
            bool rockMode = IsRock(b);
            bool containerMode = IsContainer(b, ba.GetBlockEntity(pos));
            bool Search(bool typed)
            {
                var visited = new HashSet<BlockPos> { pos.Copy() };
                var queue = new Queue<BlockPos>();
                queue.Enqueue(pos.Copy());
                while (queue.Count > 0 && visited.Count <= MaxTotalBlocks + 2)
                {
                    var p = queue.Dequeue();
                    foreach (var face in BlockFacing.ALLFACES)
                    {
                        var np = p.AddCopy(face);
                        if (visited.Contains(np) || ba.GetChunkAtBlockPos(np) == null) continue;
                        var nb = ba.GetBlock(np, BlockLayersAccess.Solid);
                        if (nb is BlockRing nbr && np.AddCopy(nbr.Side.Opposite).Equals(p))
                        {
                            var load = CollectRingLoadAshore(world, atlas, np, nbr.Side);
                            if (load != null && load.Contains(pos)) return true;
                            continue;
                        }
                        if (IsFree(nb) || IsEarthOrFoliage(nb) || IsShipStructure(nb)) continue;
                        bool include = !typed
                            ? !(atlas?.IsLandscape(nb) == true)
                            : containerMode ? IsContainer(nb, ba.GetBlockEntity(np))
                            : rockMode ? IsRock(nb)
                            : !(atlas?.IsLandscape(nb) == true);
                        if (!include) continue;
                        visited.Add(np);
                        if (visited.Count <= MaxTotalBlocks + 2) queue.Enqueue(np);
                    }
                }
                return false;
            }
            if (Search(typed: true)) return true;
            return (containerMode || rockMode) && Search(typed: false);
        }

        /// <summary>
        /// Prevents griefing a claimed loose weight by mining an unclaimed block directly beneath a claim floor boundary:
        /// if the load is claimed, every empty slot immediately below it must be covered by the same claim owner(s).
        /// </summary>
        public static bool CanAutoDropAcrossClaim(IWorldAccessor world, List<BlockPos> load)
        {
            if (world?.Claims == null || load == null || load.Count == 0) return true;
            BlockPos claimedCell = null;
            foreach (var p in load)
                if (world.Claims.Get(p) is { Length: > 0 }) { claimedCell = p; break; }
            if (claimedCell == null) return true;

            var set = new HashSet<BlockPos>(load);
            var ba = world.BlockAccessor;
            foreach (var p in load)
            {
                var below = p.DownCopy();
                if (set.Contains(below)) continue;
                if (ba.GetChunkAtBlockPos(below) == null) return false;
                if (!IsFree(ba.GetBlock(below, BlockLayersAccess.MostSolid))) continue;
                // An empty space directly under the claimed load must belong to the same claim owner(s) (not unclaimed space outside the claim).
                if (!SameClaimBorder(world, below, claimedCell)) return false;
            }
            return true;
        }

        /// <summary>Collects authorized owner UIDs for claim-safe auto-settle provenance.</summary>
        public static HashSet<string> CollectClaimOwners(IWorldAccessor world, IAtlasPhysicsApi atlas, List<BlockPos> load, ISubGridBody aboardShip, string actorUid)
        {
            var owners = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(actorUid)) owners.Add(actorUid.Trim());
            var ba = world.BlockAccessor; bool cargo = aboardShip != null && IsCargo(world, aboardShip, load);
            foreach (var p in load)
            {
                BlockPos bePos = aboardShip != null ? atlas?.LivePos(aboardShip.Id, p.X, p.Y, p.Z) : p;
                if (bePos != null && ba.GetChunkAtBlockPos(bePos) != null)
                {
                    var be = ba.GetBlockEntity(bePos);
                    if (be is RingEntity re && !string.IsNullOrWhiteSpace(re.OwnerUid)) owners.Add(re.OwnerUid);
                    else if (!cargo && be is AnchorEntity ae && !string.IsNullOrWhiteSpace(ae.OwnerUid)) owners.Add(ae.OwnerUid);
                }
                if (aboardShip == null && world.Claims?.Get(p) is { Length: > 0 } claims)
                {
                    foreach (var cl in claims)
                        if (!string.IsNullOrWhiteSpace(cl.OwnedByPlayerUid)) owners.Add(cl.OwnedByPlayerUid);
                }
            }
            return owners;
        }

        /// <summary>
        /// Collects the loose load attached to an iron ring ashore. Returns null if bolted to a large structure (&gt; MaxBlocks),
        /// landscape cliff, ship structure, unloaded chunk border, or foreign land claim.
        /// </summary>
        public static List<BlockPos> CollectRingLoadAshore(IWorldAccessor world, IAtlasPhysicsApi atlas, BlockPos ringPos, BlockFacing ringSide)
        {
            var ba = world.BlockAccessor;
            var hostPos = ringPos.AddCopy(ringSide.Opposite);
            if (ba.GetChunkAtBlockPos(ringPos) == null || ba.GetChunkAtBlockPos(hostPos) == null) return null;
            var host = ba.GetBlock(hostPos, BlockLayersAccess.Solid);
            if (IsFree(host)) return new List<BlockPos> { ringPos.Copy() };
            if (IsEarthOrFoliage(host) || IsShipStructure(host)) return null;
            if (!SameClaimBorder(world, ringPos, hostPos)) return null;

            bool rockMode = IsRock(host);
            bool containerMode = IsContainer(host, ba.GetBlockEntity(hostPos));

            var result = new List<BlockPos> { ringPos.Copy(), hostPos.Copy() };
            int payloadCount = IsRingOrAnchor(host) ? 0 : 1;
            var visited = new HashSet<BlockPos> { ringPos.Copy(), hostPos.Copy() };
            var queue = new Queue<BlockPos>();
            queue.Enqueue(hostPos.Copy());

            while (queue.Count > 0)
            {
                var p = queue.Dequeue();
                foreach (var face in BlockFacing.ALLFACES)
                {
                    var np = p.AddCopy(face);
                    if (visited.Contains(np)) continue;
                    if (ba.GetChunkAtBlockPos(np) == null) return null; // abort safely at unloaded chunk seams
                    var nb = ba.GetBlock(np, BlockLayersAccess.Solid);
                    if (IsFree(nb) || IsEarthOrFoliage(nb)) continue;
                    if (IsShipStructure(nb)) continue;

                    bool include;
                    if (IsLoadHardware(nb))
                    {
                        // Include companion rings and pulleys bolted to this same load, or anchors attached directly.
                        include = nb is BlockRing br ? np.AddCopy(br.Side.Opposite).Equals(p)
                            : nb is BlockPulley bp ? np.AddCopy(bp.Side.Opposite).Equals(p)
                            : true;
                    }
                    else if (rockMode)
                    {
                        // Stone anchor mode: only group connected stone blocks (stops cleanly at wood docks/decks).
                        include = IsRock(nb);
                    }
                    else if (containerMode)
                    {
                        // Chest/crate mode: only group adjacent containers (never rips up a plank floor underneath).
                        include = IsContainer(nb, ba.GetBlockEntity(np));
                    }
                    else
                    {
                        // General built load (baskets of planks, fences, chests, logs, crates, metal): stop at landscape rock/earth.
                        include = !(atlas?.IsLandscape(nb) == true);
                    }
                    if (!include) continue;
                    if (!SameClaimBorder(world, ringPos, np)) return null;

                    visited.Add(np);
                    result.Add(np);
                    if (!IsLoadHardware(nb)) payloadCount++;
                    if (payloadCount > MaxPayloadBlocks || result.Count > MaxTotalBlocks)
                    {
                        // If a freestanding single stone block (no horizontal rock neighbors) is simply resting on top
                        // of a stone quay or rocky seabed with a ring bolted to its top, lift just that stone + ring
                        // (plus any pulleys bolted onto that stone) rather than fusing it permanently into the seabed.
                        if (rockMode && ringSide == BlockFacing.UP)
                        {
                            bool hasHorizRock = false;
                            foreach (var hf in BlockFacing.HORIZONTALS)
                            {
                                var hPos = hostPos.AddCopy(hf);
                                if (ba.GetChunkAtBlockPos(hPos) == null) return null;
                                var hb = ba.GetBlock(hPos, BlockLayersAccess.Solid);
                                if (IsRock(hb)) { hasHorizRock = true; break; }
                            }
                            if (!hasHorizRock)
                            {
                                var solo = new List<BlockPos> { ringPos.Copy(), hostPos.Copy() };
                                foreach (var f in BlockFacing.ALLFACES)
                                {
                                    var hp = hostPos.AddCopy(f);
                                    if (hp.Equals(ringPos) || ba.GetChunkAtBlockPos(hp) == null) continue;
                                    var hb = ba.GetBlock(hp, BlockLayersAccess.Solid);
                                    if (hb is BlockPulley hbp && hp.AddCopy(hbp.Side.Opposite).Equals(hostPos) && SameClaimBorder(world, ringPos, hp))
                                        solo.Add(hp);
                                    else if (hb is BlockRing hbr && hp.AddCopy(hbr.Side.Opposite).Equals(hostPos) && SameClaimBorder(world, ringPos, hp))
                                        solo.Add(hp);
                                }
                                return solo;
                            }
                        }
                        return null;
                    }
                    queue.Enqueue(np);
                }
            }
            return result;
        }

        /// <summary>
        /// Collects the loose load attached to an iron ring stowed aboard a ship.
        /// Never includes ship hull blocks (horizonshulls:*, winch, hinge) and never empties the parent ship.
        /// </summary>
        public static List<BlockPos> CollectRingLoadAboard(IWorldAccessor world, IAtlasPhysicsApi atlas, ISubGridBody ship, BlockPos ringCell, BlockFacing ringSide)
        {
            if (ship == null || ship.Tags.ContainsKey("atlasLoose")) return null;
            var hostCell = ringCell.AddCopy(ringSide.Opposite);
            Block BlockAt(BlockPos c)
            {
                string code = ship.GetBlockCode(c.X, c.Y, c.Z);
                return string.IsNullOrEmpty(code) ? null : world.GetBlock(new AssetLocation(code));
            }

            var host = BlockAt(hostCell);
            if (IsFree(host))
                return ship.BlockCount > 1 ? new List<BlockPos> { ringCell.Copy() } : null;
            if (IsEarthOrFoliage(host) || IsShipStructure(host)) return null;

            bool rockMode = IsRock(host);
            var hostLive = atlas.LivePos(ship.Id, hostCell.X, hostCell.Y, hostCell.Z);
            bool containerMode = IsContainer(host, hostLive != null ? world.BlockAccessor.GetBlockEntity(hostLive) : null);

            var result = new List<BlockPos> { ringCell.Copy(), hostCell.Copy() };
            int payloadCount = IsRingOrAnchor(host) ? 0 : 1;
            var visited = new HashSet<(int, int, int)> { (ringCell.X, ringCell.Y, ringCell.Z), (hostCell.X, hostCell.Y, hostCell.Z) };
            var queue = new Queue<BlockPos>();
            queue.Enqueue(hostCell.Copy());

            while (queue.Count > 0)
            {
                var p = queue.Dequeue();
                foreach (var face in BlockFacing.ALLFACES)
                {
                    var np = p.AddCopy(face);
                    if (visited.Contains((np.X, np.Y, np.Z))) continue;
                    var nb = BlockAt(np);
                    // An anchor beside the cargo is a thing of its own, and stays aboard. It goes along only when the ring is on an anchor.
                    if (IsFree(nb) || IsEarthOrFoliage(nb) || IsShipStructure(nb) || nb is BlockAnchor && host is not BlockAnchor) continue;

                    bool include;
                    if (IsLoadHardware(nb))
                        include = nb is BlockRing br ? np.AddCopy(br.Side.Opposite).Equals(p)
                            : nb is BlockPulley bp ? np.AddCopy(bp.Side.Opposite).Equals(p)
                            : true;
                    else if (rockMode)
                        include = IsRock(nb);
                    else if (containerMode)
                    {
                        var live = atlas.LivePos(ship.Id, np.X, np.Y, np.Z);
                        include = IsContainer(nb, live != null ? world.BlockAccessor.GetBlockEntity(live) : null);
                    }
                    else
                        include = !(atlas?.IsLandscape(nb) == true);

                    if (!include) continue;
                    visited.Add((np.X, np.Y, np.Z));
                    result.Add(np);
                    if (!IsLoadHardware(nb)) payloadCount++;
                    if (payloadCount > MaxPayloadBlocks || result.Count > MaxTotalBlocks || result.Count >= ship.BlockCount) return null;
                    queue.Enqueue(np);
                }
            }
            return result.Count < ship.BlockCount ? result : null;
        }

        /// <summary>
        /// Whether something bears a load ashore, and which block: one that it stands on, or one that it is fixed to at its side or from above, as on a ship.
        /// Rings, anchors and pulleys belong to the load. That they stand beside something holds nothing.
        /// </summary>
        public static bool IsSupportedAshore(IBlockAccessor ba, List<BlockPos> load, out BlockPos by)
        {
            by = null; var set = new HashSet<BlockPos>(load);
            foreach (var face in Bearing)
                foreach (var p in load)
                {
                    var next = p.AddCopy(face); if (set.Contains(next) || face != BlockFacing.DOWN && IsLoadHardware(ba.GetBlock(p, BlockLayersAccess.Solid))) continue;
                    if (ba.GetChunkAtBlockPos(next) == null) return true; // never drop at an unloaded chunk seam
                    if (!IsFree(ba.GetBlock(next, BlockLayersAccess.MostSolid))) { by = next; return true; }
                }
            return false;
        }
        static readonly BlockFacing[] Bearing = { BlockFacing.DOWN, BlockFacing.NORTH, BlockFacing.EAST, BlockFacing.SOUTH, BlockFacing.WEST, BlockFacing.UP };

        public static bool IsSupportedAboard(ISubGridBody ship, List<BlockPos> cells)
        {
            var set = new HashSet<(int, int, int)>();
            foreach (var c in cells) set.Add((c.X, c.Y, c.Z));
            foreach (var c in cells)
            {
                var below = (X: c.X, Y: c.Y - 1, Z: c.Z);
                if (set.Contains(below)) continue;
                if (!string.IsNullOrEmpty(ship.GetBlockCode(below.X, below.Y, below.Z))) return true;
            }
            return false;
        }

        public static bool IsConnectedToShip(ISubGridBody ship, List<BlockPos> cells, out BlockPos by)
        {
            by = null; var set = new HashSet<(int, int, int)>();
            foreach (var c in cells) set.Add((c.X, c.Y, c.Z));
            foreach (var c in cells)
            {
                foreach (var f in BlockFacing.ALLFACES)
                {
                    var n = (X: c.X + f.Normali.X, Y: c.Y + f.Normali.Y, Z: c.Z + f.Normali.Z);
                    if (set.Contains(n)) continue;
                    if (!string.IsNullOrEmpty(ship.GetBlockCode(n.X, n.Y, n.Z))) { by = c.AddCopy(f); return true; }
                }
            }
            return false;
        }

        /// <summary>Whether somebody is in a group that this player is in now, on the server or away. A group that anybody may join makes no friends.</summary>
        public static bool SameGroup(ICoreAPI api, IServerPlayer by, string uid) => (api as ICoreServerAPI)?.PlayerData?.GetPlayerDataByUid(uid)?.PlayerGroupMemberships is { } theirs && by?.Groups != null && by.Groups.Any(g => theirs.ContainsKey(g.GroupUid) && !OpenToAll(api, g.GroupUid));

        /// <summary>Whether everybody gets into this group by a command, without being asked in. The game calls that its join policy.</summary>
        public static bool OpenToAll(ICoreAPI api, int group) => (api as ICoreServerAPI)?.Groups?.PlayerGroupsById is { } all && all.TryGetValue(group, out var g) && g?.JoinPolicy == "everyone";

        /// <summary>
        /// Aboard no land claim says whose a load is. The rings on it do: whoever bolted one of them on may let it go, and so may their group. What nobody owns is everybody's.
        /// An anchor says whose the anchor is, and nothing about the cargo it stands beside.
        /// </summary>
        public static bool MayCastOff(ICoreAPI api, IAtlasPhysicsApi atlas, ISubGridBody ship, List<BlockPos> cells, IServerPlayer by)
        {
            if (by == null || by.HasPrivilege(Privilege.controlserver)) return true; bool owned = false, cargo = IsCargo(api.World, ship, cells);
            foreach (var c in cells)
            {
                if (atlas.LivePos(ship.Id, c.X, c.Y, c.Z) is not { } at) continue;
                string owner = api.World.BlockAccessor.GetBlockEntity(at) switch { RingEntity r => r.OwnerUid, AnchorEntity a when !cargo => a.OwnerUid, _ => null };
                if (string.IsNullOrEmpty(owner)) continue; if (owner == by.PlayerUID) return true; owned = true;
                if (SameGroup(api, by, owner)) return true;
            }
            return !owned;
        }

        /// <summary>Pure ownership decision for breaking an owned ring or anchor aboard a ship.</summary>
        internal static bool MayBreakOwned(string ownerUid, string actorUid, bool isAdmin, System.Func<string, bool> sameGroup)
        {
            if (isAdmin || string.IsNullOrEmpty(ownerUid)) return true;
            if (string.IsNullOrEmpty(actorUid)) return false;
            return ownerUid == actorUid || sameGroup?.Invoke(ownerUid) == true;
        }

        /// <summary>Aboard a ship only the owner of a bolted ring or stowed anchor, their non-public group, or a server admin may break it.</summary>
        public static bool MayBreakAboard(ICoreAPI api, IWorldAccessor world, BlockPos pos, IPlayer by, bool tell = false)
        {
            if (api == null || world?.Side != EnumAppSide.Server || pos == null || by is not IServerPlayer sp) return true;
            if (!api.ObjectCache.TryGetValue("atlasphysics.api", out var raw) || raw is not IAtlasPhysicsApi atlas) return true;
            if (!atlas.TryFindAboard(pos, out _, out _)) return true;
            string owner = world.BlockAccessor.GetBlockEntity(pos) switch
            {
                RingEntity r => r.OwnerUid,
                AnchorEntity a => a.OwnerUid,
                _ => null
            };
            if (MayBreakOwned(owner, sp.PlayerUID, sp.HasPrivilege(Privilege.controlserver), uid => SameGroup(api, sp, uid))) return true;
            if (tell) sp.SendIngameError("ropewerks-ring-break-not-yours", Lang.GetL(sp.LanguageCode ?? "en", "ropewerks:ring-break-not-yours"));
            return false;
        }

        /// <summary>
        /// Computes static mass, effective submerged weight (N), and peak ground grip of a load ashore or aboard.
        /// </summary>
        public static (double MassKg, double EffectiveWeightN, double Grip) WeighLoad(IWorldAccessor world, IAtlasPhysicsApi atlas, List<BlockPos> load, ISubGridBody aboardShip)
        {
            var ba = world.BlockAccessor;
            double totalMass = 0, totalSubmerged = 0, grip = BaseGrip;
            foreach (var p in load)
            {
                Block b;
                BlockPos worldCheckPos;
                if (aboardShip != null)
                {
                    string code = aboardShip.GetBlockCode(p.X, p.Y, p.Z);
                    b = string.IsNullOrEmpty(code) ? null : world.GetBlock(new AssetLocation(code));
                    worldCheckPos = atlas.LivePos(aboardShip.Id, p.X, p.Y, p.Z);
                }
                else
                {
                    b = ba.GetBlock(p, BlockLayersAccess.Solid);
                    worldCheckPos = p;
                }
                var (m, wet, g) = EstimateBlock(world, ba, worldCheckPos, b);
                totalMass += m;
                if (g > grip) grip = g;
                if (aboardShip == null)
                {
                    var fluid = ba.GetBlock(p, BlockLayersAccess.Fluid);
                    if (fluid != null && fluid.Id != 0 && fluid.IsLiquid() && fluid.BlockMaterial == EnumBlockMaterial.Water)
                        totalSubmerged += wet * 1000.0;
                }
            }
            totalMass = Math.Max(totalMass, 5.0);
            double effWeight = Math.Max(0.0, totalMass - totalSubmerged) * 9.81;
            return (totalMass, effWeight, grip);
        }

        /// <summary>
        /// Evaluates all external ropes tied to <paramref name="load"/> and returns whether the net pull exceeds
        /// static vertical lift or horizontal fluke/friction holding capacity (and whether any releasing winch is tied).
        /// </summary>
        public static (bool PulledLoose, bool AnyTiedRope, bool ReleasingWinch) EvaluateRopes(
            ICoreAPI api, IAtlasPhysicsApi atlas, List<BlockPos> load, ISubGridBody aboardShip,
            double effectiveWeightN, double grip)
        {
            var set = new HashSet<(int, int, int)>();
            foreach (var p in load) set.Add((p.X, p.Y, p.Z));
            bool MatchEnd(RopeEnd e)
            {
                if (e?.Cell == null) return false;
                if (aboardShip != null) return e.Tie == RopeTie.Body && e.BodyId == aboardShip.Id && set.Contains((e.Cell.X, e.Cell.Y, e.Cell.Z));
                return e.Tie == RopeTie.World && set.Contains((e.Cell.X, e.Cell.Y, e.Cell.Z));
            }

            Vec3d WorldOfEnd(IRope r, RopeEnd e, bool fallbackEndB)
            {
                if (e != null)
                {
                    if (e.Tie == RopeTie.World) return e.At;
                    if (e.Tie == RopeTie.Body && atlas.GetBody(e.BodyId) is { } b) return b.LocalToWorld(e.At);
                    if (e.Tie == RopeTie.Cloth && atlas.GetCloth(e.ClothId) is { } c) return c.CornerAt(e.Corner);
                    if (e.Tie == RopeTie.Hook && atlas.GetRope(e.HookRopeId) is { } pr) return pr.PointAt(e.HookEndB ? pr.Length : 0);
                }
                return r.PointAt(fallbackEndB ? r.Length : 0);
            }

            double px = 0, py = 0, pz = 0;
            bool anyTied = false, releasingWinch = false;
            var allRopes = api.ModLoader.GetModSystem<RopeSystem>()?.Now ?? atlas.Ropes;
            foreach (var r in allRopes)
            {
                var guides = r.Guides;
                if (guides is { Count: > 0 })
                {
                    int spans = guides.Count + 1;
                    bool ropeTouchesLoad = false;
                    for (int j = 0; j < spans; j++)
                    {
                        var e0 = j == 0 ? r.A : guides[j - 1].At;
                        var e1 = j == spans - 1 ? r.B : guides[j].At;
                        bool in0 = MatchEnd(e0), in1 = MatchEnd(e1);
                        if (in0 == in1) continue;
                        ropeTouchesLoad = true;
                        if (r.Tension <= 1.0) continue;
                        Vec3d p0 = WorldOfEnd(r, e0, false), p1 = WorldOfEnd(r, e1, true);
                        Vec3d gDir = in0 ? (p1 - p0) : (p0 - p1);
                        double gLen = gDir.Length();
                        if (gLen < 1e-4) continue;
                        double gScale = r.Tension / gLen;
                        px += gDir.X * gScale;
                        py += gDir.Y * gScale;
                        pz += gDir.Z * gScale;
                    }
                    if (!ropeTouchesLoad) continue;
                    anyTied = true;
                    if (RopeSystem.OnWinch(r) && WinchEntity.Of(api, atlas, r) is { Gear: < 0 })
                        releasingWinch = true;
                    continue;
                }

                bool aIn = MatchEnd(r.A), bIn = MatchEnd(r.B);
                if (aIn == bIn) continue; // neither end or both ends on this same load
                anyTied = true;
                if (RopeSystem.OnWinch(r) && WinchEntity.Of(api, atlas, r) is { Gear: < 0 })
                    releasingWinch = true;
                else
                {
                    var farEnd = aIn ? r.B : r.A;
                    if (farEnd.Tie == RopeTie.Hook && atlas.GetRope(farEnd.HookRopeId) is { } parent && RopeSystem.OnWinch(parent) && WinchEntity.Of(api, atlas, parent) is { Gear: < 0 })
                        releasingWinch = true;
                }

                if (r.Tension <= 1.0) continue;
                Vec3d knot = aIn ? r.PointAt(0) : r.PointAt(r.Length);
                double probeS = aIn ? Math.Min(r.Length, 0.75) : Math.Max(0, r.Length - 0.75);
                Vec3d next = r.PointAt(probeS);
                Vec3d dir = next - knot;
                double len = dir.Length();
                if (len < 1e-4)
                {
                    Vec3d far = aIn ? r.PointAt(r.Length) : r.PointAt(0);
                    dir = far - knot;
                    len = dir.Length();
                }
                if (len < 1e-4) continue;
                double scale = r.Tension / len;
                px += dir.X * scale;
                py += dir.Y * scale;
                pz += dir.Z * scale;
            }

            if (aboardShip != null)
            {
                // Project into ship-up vs ship-deck-plane when aboard a pitched/rolled ship.
                var up = aboardShip.DirectionToWorld(new Vec3d(0, 1, 0));
                double uLen = up.Length();
                if (uLen > 1e-4) up *= 1.0 / uLen;
                double pullUp = px * up.X + py * up.Y + pz * up.Z;
                double fUp = Math.Max(0.0, pullUp);
                double rx = px - pullUp * up.X, ry = py - pullUp * up.Y, rz = pz - pullUp * up.Z;
                double fHoriz = Math.Sqrt(rx * rx + ry * ry + rz * rz);
                double nForce = Math.Max(0.0, effectiveWeightN - fUp);
                double fHold = grip * nForce;
                bool pulled = fUp > effectiveWeightN * 0.92 || fHoriz > Math.Max(MinBreakawayN, fHold * 0.95);
                return (pulled, anyTied, releasingWinch);
            }
            else
            {
                double fUp = Math.Max(0.0, py);
                double fHoriz = Math.Sqrt(px * px + pz * pz);
                double nForce = Math.Max(0.0, effectiveWeightN - fUp);
                double fHold = grip * nForce;
                bool pulled = fUp > effectiveWeightN * 0.92 || fHoriz > Math.Max(MinBreakawayN, fHold * 0.95);
                return (pulled, anyTied, releasingWinch);
            }
        }

        /// <summary>Assembles an ashore load into a loose Atlas Core body, preserving claim-owner provenance for safe auto-settle.</summary>
        public static ISubGridBody LoosenAshore(ICoreAPI api, IAtlasPhysicsApi atlas, List<BlockPos> load, bool isAnchor, string actorUid = null)
        {
            if (load == null || load.Count == 0) return null;
            var tags = new Dictionary<string, string> { ["atlasLoose"] = "1", ["atlasSimple"] = "1" };
            var owners = CollectClaimOwners(api.World, atlas, load, null, actorUid);
            // Other mods read this tag: everybody with a ring or a claim on the load when it came free, in no order.
            if (owners.Count > 0) tags["atlasClaimOwners"] = string.Join(",", owners);
            var at = load[0].ToVec3d().Add(0.5, 0.5, 0.5);
            var body = atlas.Assemble(isAnchor ? "anchor" : "weight", load, tags);
            if (body == null) return null;
            body.Wake();
            api.World.PlaySoundAt(new AssetLocation(isAnchor ? "game:sounds/block/anvil" : "game:sounds/effect/latch"), at.X, at.Y, at.Z, null, true, 16, 0.65f);
            return body;
        }

        /// <summary>Parts a stowed weight or anchor off a ship into its own independent loose body.</summary>
        public static ISubGridBody PartFromShip(ICoreAPI api, IAtlasPhysicsApi atlas, ISubGridBody ship, List<BlockPos> cells, bool isAnchor, string actorUid = null)
        {
            if (ship == null || cells == null || cells.Count == 0 || cells.Count >= ship.BlockCount) return null;
            var owners = CollectClaimOwners(api.World, atlas, cells, ship, actorUid);
            var at = ship.LocalToWorld(new Vec3d(cells[0].X + 0.5, cells[0].Y + 0.5, cells[0].Z + 0.5));
            var made = atlas.Part(ship.Id, cells);
            if (made == null) return null;
            // Clear ship-specific tags inherited from parent ship (e.g. bow/anchor markers) before marking as loose weight.
            foreach (var key in made.Tags.Keys.ToList()) made.SetTag(key, null);
            made.Name = isAnchor ? "anchor" : "weight";
            made.SetTag("atlasLoose", "1");
            made.SetTag("atlasSimple", "1");
            if (owners.Count > 0) made.SetTag("atlasClaimOwners", string.Join(",", owners));
            made.Wake();
            api.World.PlaySoundAt(new AssetLocation(isAnchor ? "game:sounds/block/anvil" : "game:sounds/effect/latch"), at.X, at.Y, at.Z, null, true, 20, 0.7f);
            return made;
        }
    }

    /// <summary>
    /// What a ring or an anchor found when it last looked closely. While its load and the block that bears it are still there, and no rope pulls harder than it did, nothing can have come loose, and a glance is enough.
    /// Looking closely means going from block to block through the whole load, and a wall full of rings does that all day long.
    /// </summary>
    sealed class AtRest
    {
        /// <summary>For so many milliseconds at most: something may have been built onto the load, or a rope pulls from another side.</summary>
        const int Quiet = 3000, Pulled = 1000;
        /// <summary>So many blocks of a large load at a time.</summary>
        const int AtOnce = 8;
        BlockPos[] load = Array.Empty<BlockPos>(); object[] was = Array.Empty<object>(); BlockPos by, low, high; Guid on; double pull; long until; int turn; RopeSystem system;

        static object At(IBlockAccessor ba, ISubGridBody ship, BlockPos p) => ship != null ? ship.GetBlockCode(p.X, p.Y, p.Z) : ba.GetBlock(p, BlockLayersAccess.Solid);

        /// <summary>Nothing came loose. Without a load the ring sits in something far too large to move, and without a block that bears it nobody can say which one it was.</summary>
        public void Found(ICoreAPI api, ISubGridBody ship, List<BlockPos> cells, BlockPos bears)
        {
            var ba = api.World.BlockAccessor; load = cells?.ToArray() ?? Array.Empty<BlockPos>(); was = load.Select(p => At(ba, ship, p)).ToArray(); (by, on) = (bears, ship?.Id ?? default);
            if (load.Length > 0) (low, high) = (new BlockPos(load.Min(p => p.X), load.Min(p => p.Y), load.Min(p => p.Z), 0), new BlockPos(load.Max(p => p.X), load.Max(p => p.Y), load.Max(p => p.Z), 0));
            Pull(api, ship, out pull); until = api.World.ElapsedMilliseconds + (pull > 1 ? Pulled : Quiet);
        }

        public bool Still(ICoreAPI api, ISubGridBody ship)
        {
            if (api.World.ElapsedMilliseconds >= until || on != (ship?.Id ?? default)) return false; var ba = api.World.BlockAccessor;
            for (int k = Math.Min(AtOnce, load.Length); k > 0; k--) { turn = (turn + 1) % load.Length; if (!Equals(At(ba, ship, load[turn]), was[turn])) return false; }
            if (by != null && (ship != null ? string.IsNullOrEmpty(ship.GetBlockCode(by.X, by.Y, by.Z)) : WeightOps.IsFree(ba.GetBlock(by, BlockLayersAccess.MostSolid)))) return false;
            return load.Length == 0 || Pull(api, ship, out double now) && now <= pull * 1.02 + 1;
        }

        /// <summary>What all ropes on it pull together. No answer when it hangs from a ship's winch: that may let go at any moment without pulling at all.</summary>
        bool Pull(ICoreAPI api, ISubGridBody ship, out double all)
        {
            all = 0; if (load.Length == 0) return true;
            bool Mine(RopeEnd e)
            {
                if (e?.Cell is not { } c || (ship != null ? e.Tie != RopeTie.Body || e.BodyId != ship.Id : e.Tie != RopeTie.World) || c.X < low.X || c.X > high.X || c.Y < low.Y || c.Y > high.Y || c.Z < low.Z || c.Z > high.Z) return false;
                foreach (var p in load) if (p.X == c.X && p.Y == c.Y && p.Z == c.Z) return true;
                return false;
            }
            foreach (var r in (system ??= api.ModLoader.GetModSystem<RopeSystem>()).Now)
            {
                bool mine = Mine(r.A) || Mine(r.B); var guides = r.Guides; for (int i = 0; !mine && i < guides.Count; i++) mine = Mine(guides[i].At); if (!mine) continue;
                if (ship != null && (RopeSystem.OnWinch(r) || r.A.Tie == RopeTie.Hook || r.B.Tie == RopeTie.Hook)) return false;
                all += r.Tension;
            }
            return true;
        }
    }

    /// <summary>
    /// Forged iron lifting ring bolted onto any face of a block. Marks a small cluster (up to 8 blocks) as a loose weight
    /// that falls when unsupported or lifts/drags when pulled past its static grip, and settles back to blocks at rest.
    /// Bolted to a house wall, cliff, or ship hull (&gt; 8 blocks or ship structure), it stays fixed as a tie-down ring.
    /// </summary>
    public sealed class BlockRing : Block
    {
        public BlockFacing Side => BlockFacing.FromCode(Variant?["side"]) ?? BlockFacing.UP;

        /// <summary>Knot attachment point right at the iron ring loop, clear of the collision box.</summary>
        public Vec3d KnotOffset()
        {
            var n = Side.Normalf;
            return new Vec3d(0.5 + n.X * 0.08, 0.5 + n.Y * 0.08, 0.5 + n.Z * 0.08);
        }

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            if (blockSel?.Position == null) return false;
            var face = blockSel.Face ?? BlockFacing.UP;
            var hostPos = blockSel.Position.AddCopy(face.Opposite);
            var host = world.BlockAccessor.GetBlock(hostPos, BlockLayersAccess.MostSolid);
            if (WeightOps.IsFree(host))
            {
                failureCode = "ropewerks-ring-needs-solid";
                return false;
            }
            if (byPlayer != null && blockSel.Position.dimension == 0 && !world.Claims.TryAccess(byPlayer, hostPos, EnumBlockAccessFlags.BuildOrBreak))
            {
                failureCode = "claimed";
                return false;
            }
            var oriented = world.GetBlock(CodeWithVariant("side", face.Code)) ?? this;
            if (!oriented.CanPlaceBlock(world, byPlayer, blockSel, ref failureCode)) return false;
            if (!oriented.DoPlaceBlock(world, byPlayer, blockSel, itemstack)) return false;
            if (byPlayer?.PlayerUID is { Length: > 0 } uid && world.BlockAccessor.GetBlockEntity(blockSel.Position) is RingEntity re && !Theirs(world, byPlayer as IServerPlayer, hostPos, face))
            {
                re.OwnerUid = uid;
                re.MarkDirty(false);
            }
            return true;
        }

        /// <summary>Whether this is cargo aboard that somebody else has a ring on. One more ring does not make it the property of whoever bolts it on.</summary>
        bool Theirs(IWorldAccessor world, IServerPlayer by, BlockPos host, BlockFacing side)
            => by != null && api.ObjectCache.TryGetValue("atlasphysics.api", out var raw) && raw is IAtlasPhysicsApi atlas && atlas.TryFindAboard(host, out var ship, out var cell)
            && WeightOps.CollectRingLoadAboard(world, atlas, ship, cell.AddCopy(side), side) is { } cells && !WeightOps.MayCastOff(api, atlas, ship, cells, by);

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos)
        {
            var baseBlock = world.GetBlock(CodeWithVariant("side", "up")) ?? this;
            return new ItemStack(baseBlock);
        }

        public override void OnBlockBroken(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1f)
        {
            if (!WeightOps.MayBreakAboard(api, world, pos, byPlayer, tell: true))
            {
                world.BlockAccessor.MarkBlockDirty(pos);
                return;
            }
            base.OnBlockBroken(world, pos, byPlayer, dropQuantityMultiplier);
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (RopeSystem.Rests(world.Api) || blockSel?.Position == null) return false;
            // Shift + right-click with empty hand explicitly casts a loose weight off (useful for deck-stowed weights).
            if (byPlayer?.Entity?.Controls == null || !(byPlayer.Entity.Controls.ShiftKey || byPlayer.Entity.Controls.Sneak)) return false;
            if (byPlayer.InventoryManager?.ActiveHotbarSlot?.Empty == false) return false;
            if (world.BlockAccessor.GetBlockEntity(blockSel.Position) is not RingEntity be) return false;
            if (world.Side == EnumAppSide.Server) be.CastOff(byPlayer as IServerPlayer);
            return true;
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer) =>
            RopeSystem.Rests(world.Api) ? Array.Empty<WorldInteraction>() : new[]
            {
                new WorldInteraction { ActionLangCode = "ropewerks:ring-help-cast", MouseButton = EnumMouseButton.Right, HotKeyCode = "shift", RequireFreeHand = true }
            };
    }

    public sealed class RingEntity : BlockEntity
    {
        IAtlasPhysicsApi atlas; readonly AtRest rest = new();
        /// <summary>Who bolted it on. Null on cargo aboard that is somebody else's. Wreck &amp; Salvage reads this and the tag atlasClaimOwners: name, meaning and moment (set before the game says DidPlaceBlock) stay as they are.</summary>
        public string OwnerUid;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (RopeSystem.Rests(api)) return;
            atlas = api.ObjectCache.TryGetValue("atlasphysics.api", out var raw) ? raw as IAtlasPhysicsApi : null;
            if (atlas != null && api is ICoreServerAPI) RegisterGameTickListener(Watch, 200, api.World.Rand.Next(200));
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            if (!string.IsNullOrEmpty(OwnerUid)) tree.SetString("ownerUid", OwnerUid);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldAccessForResolve)
        {
            base.FromTreeAttributes(tree, worldAccessForResolve);
            OwnerUid = tree.GetString("ownerUid");
        }

        BlockFacing Side => (Block as BlockRing)?.Side ?? BlockFacing.UP;

        void Watch(float dt)
        {
            if (atlas == null || Block is not BlockRing) return;
            if (atlas.TryFindAboard(Pos, out var ship, out var cell))
            {
                if (!ship.Tags.ContainsKey("atlasLoose") && !rest.Still(Api, ship)) WatchAboard(ship, cell);
            }
            else if (Pos.dimension == 0 && !rest.Still(Api, null))
            {
                WatchAshore();
            }
        }

        void WatchAshore()
        {
            var ba = Api.World.BlockAccessor;
            if (ba.GetBlock(Pos, BlockLayersAccess.Solid).Id != Block.Id) return;
            var load = WeightOps.CollectRingLoadAshore(Api.World, atlas, Pos, Side);
            if (load == null) { rest.Found(Api, null, null, null); return; }
            if (!WeightOps.IsSupportedAshore(ba, load, out var by))
            {
                if (WeightOps.CanAutoDropAcrossClaim(Api.World, load))
                    WeightOps.LoosenAshore(Api, atlas, load, false); else rest.Found(Api, null, load, null);          // somebody else's land: it stays
                return;
            }
            var (_, effWeight, grip) = WeightOps.WeighLoad(Api.World, atlas, load, null);
            var (pulled, _, _) = WeightOps.EvaluateRopes(Api, atlas, load, null, effWeight, grip);
            if (pulled) WeightOps.LoosenAshore(Api, atlas, load, false); else rest.Found(Api, null, load, by);
        }

        void WatchAboard(ISubGridBody ship, BlockPos cell)
        {
            var cells = WeightOps.CollectRingLoadAboard(Api.World, atlas, ship, cell, Side);
            if (cells == null) { rest.Found(Api, ship, null, null); return; }
            if (!WeightOps.IsConnectedToShip(ship, cells, out var by))
            {
                WeightOps.PartFromShip(Api, atlas, ship, cells, false);
                return;
            }
            var (_, effWeight, grip) = WeightOps.WeighLoad(Api.World, atlas, cells, ship);
            var (pulled, anyTied, releasingWinch) = WeightOps.EvaluateRopes(Api, atlas, cells, ship, effWeight, grip);
            if (pulled || (anyTied && releasingWinch && !WeightOps.IsSupportedAboard(ship, cells)))
                WeightOps.PartFromShip(Api, atlas, ship, cells, false);
            else rest.Found(Api, ship, cells, by);
        }

        public void CastOff(IServerPlayer by)
        {
            if (atlas == null || Block is not BlockRing) return;
            if (atlas.TryFindAboard(Pos, out var ship, out var cell))
            {
                if (ship.Tags.ContainsKey("atlasLoose")) return;
                var cells = WeightOps.CollectRingLoadAboard(Api.World, atlas, ship, cell, Side);
                if (cells == null) { Tell(by, "ring-cant-cast"); return; }
                if (!WeightOps.MayCastOff(Api, atlas, ship, cells, by)) { Tell(by, "ring-not-yours"); return; }
                WeightOps.PartFromShip(Api, atlas, ship, cells, false, by?.PlayerUID);
                return;
            }
            if (Pos.dimension != 0) return;
            var load = WeightOps.CollectRingLoadAshore(Api.World, atlas, Pos, Side);
            if (load == null) { Tell(by, "ring-cant-cast"); return; }
            if (by != null && load.Any(p => !Api.World.Claims.TryAccess(by, p, EnumBlockAccessFlags.BuildOrBreak))) { Tell(by, "ring-claimed"); return; }
            WeightOps.LoosenAshore(Api, atlas, load, false, by?.PlayerUID);
        }

        static void Tell(IServerPlayer p, string key) => p?.SendIngameError("ropewerks-" + key, Lang.GetL(p.LanguageCode ?? "en", "ropewerks:" + key));

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            if (Api is not ICoreClientAPI || atlas == null || Block is not BlockRing) return;
            if (atlas.TryFindAboard(Pos, out var ship, out var cell))
            {
                if (ship.Tags.ContainsKey("atlasLoose")) return;
                var cells = WeightOps.CollectRingLoadAboard(Api.World, atlas, ship, cell, Side);
                if (cells == null) { dsc.AppendLine(Lang.Get("ropewerks:ring-info-fixed", WeightOps.MaxPayloadBlocks)); return; }
                var (mass, _, _) = WeightOps.WeighLoad(Api.World, atlas, cells, ship);
                dsc.AppendLine(Lang.Get("ropewerks:ring-info-load", cells.Count, mass.ToString("0")));
                dsc.AppendLine(Lang.Get("ropewerks:ring-info-aboard"));
                return;
            }
            if (Pos.dimension != 0) return;
            var load = WeightOps.CollectRingLoadAshore(Api.World, atlas, Pos, Side);
            if (load == null) { dsc.AppendLine(Lang.Get("ropewerks:ring-info-fixed", WeightOps.MaxPayloadBlocks)); return; }
            var (m, _, _) = WeightOps.WeighLoad(Api.World, atlas, load, null);
            dsc.AppendLine(Lang.Get("ropewerks:ring-info-load", load.Count, m.ToString("0")));
        }
    }

    /// <summary>
    /// Forged wrought-iron bower anchor with twin flukes and an oak cross-stock (900 kg, atlasGrip = 4.0).
    /// Self-contained loose weight: stays a block at 0 CPU until dropped, pulled past its fluke holding force,
    /// or hauled straight up by a winch, and settles cleanly back into a block at rest.
    /// </summary>
    public sealed class BlockAnchor : Block
    {
        /// <summary>Shackle knot attachment point right at the top of the crown ring, aligned over COM.</summary>
        public static readonly Vec3d KnotOffset = new(0.5, 1.01, 0.5);

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            if (!base.TryPlaceBlock(world, byPlayer, itemstack, blockSel, ref failureCode)) return false;
            if (byPlayer?.PlayerUID is { Length: > 0 } uid && blockSel?.Position != null && world.BlockAccessor.GetBlockEntity(blockSel.Position) is AnchorEntity ae)
            {
                ae.OwnerUid = uid;
                ae.MarkDirty(false);
            }
            return true;
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (RopeSystem.Rests(world.Api) || blockSel?.Position == null) return false;
            if (byPlayer?.Entity?.Controls == null || !(byPlayer.Entity.Controls.ShiftKey || byPlayer.Entity.Controls.Sneak)) return false;
            if (byPlayer.InventoryManager?.ActiveHotbarSlot?.Empty == false) return false;
            if (world.BlockAccessor.GetBlockEntity(blockSel.Position) is not AnchorEntity be) return false;
            if (world.Side == EnumAppSide.Server) be.CastOff(byPlayer as IServerPlayer);
            return true;
        }

        public override void OnBlockBroken(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1f)
        {
            if (!WeightOps.MayBreakAboard(api, world, pos, byPlayer, tell: true))
            {
                world.BlockAccessor.MarkBlockDirty(pos);
                return;
            }
            base.OnBlockBroken(world, pos, byPlayer, dropQuantityMultiplier);
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer) =>
            RopeSystem.Rests(world.Api) ? Array.Empty<WorldInteraction>() : new[]
            {
                new WorldInteraction { ActionLangCode = "ropewerks:ring-help-cast", MouseButton = EnumMouseButton.Right, HotKeyCode = "shift", RequireFreeHand = true }
            };
    }

    public sealed class AnchorEntity : BlockEntity
    {
        IAtlasPhysicsApi atlas; readonly AtRest rest = new();
        public string OwnerUid;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (RopeSystem.Rests(api)) return;
            atlas = api.ObjectCache.TryGetValue("atlasphysics.api", out var raw) ? raw as IAtlasPhysicsApi : null;
            if (atlas != null && api is ICoreServerAPI) RegisterGameTickListener(Watch, 200, api.World.Rand.Next(200));
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            if (!string.IsNullOrEmpty(OwnerUid)) tree.SetString("ownerUid", OwnerUid);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldAccessForResolve)
        {
            base.FromTreeAttributes(tree, worldAccessForResolve);
            OwnerUid = tree.GetString("ownerUid");
        }

        void Watch(float dt)
        {
            if (atlas == null || Block is not BlockAnchor) return;
            if (atlas.TryFindAboard(Pos, out var ship, out var cell))
            {
                if (ship.Tags.ContainsKey("atlasLoose") || ship.BlockCount <= 1 || rest.Still(Api, ship)) return;
                var cells = new List<BlockPos> { cell.Copy() };
                if (!WeightOps.IsConnectedToShip(ship, cells, out var by))
                {
                    WeightOps.PartFromShip(Api, atlas, ship, cells, true);
                    return;
                }
                var (_, effWeight, grip) = WeightOps.WeighLoad(Api.World, atlas, cells, ship);
                var (pulled, anyTied, releasingWinch) = WeightOps.EvaluateRopes(Api, atlas, cells, ship, effWeight, grip);
                if (pulled || (anyTied && releasingWinch && !WeightOps.IsSupportedAboard(ship, cells)))
                    WeightOps.PartFromShip(Api, atlas, ship, cells, true);
                else rest.Found(Api, ship, cells, by);
            }
            else if (Pos.dimension == 0 && !rest.Still(Api, null))
            {
                var ba = Api.World.BlockAccessor;
                if (ba.GetBlock(Pos, BlockLayersAccess.Solid).Id != Block.Id) return;
                var load = new List<BlockPos> { Pos.Copy() };
                if (!WeightOps.IsSupportedAshore(ba, load, out var by))
                {
                    if (WeightOps.CanAutoDropAcrossClaim(Api.World, load))
                        WeightOps.LoosenAshore(Api, atlas, load, true); else rest.Found(Api, null, load, null);
                    return;
                }
                var (_, effWeight, grip) = WeightOps.WeighLoad(Api.World, atlas, load, null);
                var (pulled, _, _) = WeightOps.EvaluateRopes(Api, atlas, load, null, effWeight, grip);
                if (pulled) WeightOps.LoosenAshore(Api, atlas, load, true); else rest.Found(Api, null, load, by);
            }
        }

        public void CastOff(IServerPlayer by)
        {
            if (atlas == null || Block is not BlockAnchor) return;
            if (atlas.TryFindAboard(Pos, out var ship, out var cell))
            {
                if (ship.Tags.ContainsKey("atlasLoose") || ship.BlockCount <= 1) return;
                var cells = new List<BlockPos> { cell.Copy() };
                if (!WeightOps.MayCastOff(Api, atlas, ship, cells, by)) { by.SendIngameError("ropewerks-ring-not-yours", Lang.GetL(by.LanguageCode ?? "en", "ropewerks:ring-not-yours")); return; }
                WeightOps.PartFromShip(Api, atlas, ship, cells, true, by?.PlayerUID);
                return;
            }
            if (Pos.dimension != 0) return;
            if (by != null && !Api.World.Claims.TryAccess(by, Pos, EnumBlockAccessFlags.BuildOrBreak))
            {
                by.SendIngameError("ropewerks-ring-claimed", Lang.GetL(by.LanguageCode ?? "en", "ropewerks:ring-claimed"));
                return;
            }
            WeightOps.LoosenAshore(Api, atlas, new List<BlockPos> { Pos.Copy() }, true, by?.PlayerUID);
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            if (Api is not ICoreClientAPI || atlas == null || Block is not BlockAnchor) return;
            var (mass, wet, grip) = WeightOps.EstimateBlock(Api.World, Api.World.BlockAccessor, Pos, Block);
            double g = grip > 0 ? grip : WeightOps.AnchorGrip;
            double landHold = mass * g;
            double waterHold = Math.Max(0, mass - wet * 1000.0) * g;
            dsc.AppendLine(Lang.Get("ropewerks:ring-info-anchor", mass.ToString("0"), landHold.ToString("0"), waterHold.ToString("0")));
            if (atlas.TryFindAboard(Pos, out var ship, out _) && !ship.Tags.ContainsKey("atlasLoose"))
                dsc.AppendLine(Lang.Get("ropewerks:ring-info-aboard"));
        }
    }
}
