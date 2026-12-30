using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RopeWerks;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace RopeRobot
{
    /// <summary>Answers for the things of a player that need a connection.</summary>
    public class Pretend : DispatchProxy
    {
        readonly Dictionary<string, System.Func<object[], object>> says = new();
        protected override object Invoke(MethodInfo m, object[] a) => says.TryGetValue(m.Name, out var f) ? f(a) : m.ReturnType == typeof(void) || !m.ReturnType.IsValueType ? null : Activator.CreateInstance(m.ReturnType);
        public static T Of<T>(params (string Name, System.Func<object[], object> Says)[] all) where T : class { var p = Create<T, Pretend>(); foreach (var (n, f) in all) ((Pretend)(object)p).says[n] = f; return p; }
    }

    /// <summary>Somebody who is not really there: a body, a hotbar, and what the mod has told them.</summary>
    public sealed class Guest
    {
        public readonly IServerPlayer Player; public readonly EntityPlayer Body; public readonly InventoryGeneric Bar; public readonly List<string> Told = new(); public bool Runs; public PlayerGroupMembership[] Groups = Array.Empty<PlayerGroupMembership>(); public EnumGameMode Mode = EnumGameMode.Survival;
        public ItemSlot Slot => Bar[0];
        /// <summary>Blocks of rope they have, all coils together, without one whose end is tied somewhere.</summary>
        public double Rope => Bar.Where(s => s.Itemstack?.Collectible is ItemCoil && ItemCoil.RopeOf(s.Itemstack) == null).Sum(s => ItemCoil.LengthOf(s.Itemstack));

        public Guest(ICoreServerAPI sapi, string name, ItemStack holds = null)
        {
            Body = new EntityPlayer { EntityId = 990000 + Guests.All.Count, World = sapi.World }; Body.LocalEyePos.Set(0, 1.7, 0); Bar = new InventoryGeneric(6, "hotbar-" + name, sapi); Bar[0].Itemstack = holds;
            var bag = Pretend.Of<IPlayerInventoryManager>(("get_ActiveHotbarSlot", _ => Bar[0]), ("get_OffhandHotbarSlot", _ => Bar[1]), ("GetOwnInventory", a => (string)a[0] == GlobalConstants.hotBarInvClassName ? Bar : null),
                // As the game does it: yes as soon as a part went in, and what did not stays in the stack.
                ("TryGiveItemstack", a => { var s = (ItemStack)a[0]; bool some = false; foreach (var x in Bar.OrderBy(x => x.Empty)) { if (s.StackSize <= 0) break; if (x.Empty) { x.Itemstack = s.Clone(); s.StackSize = 0; some = true; } else if (x.Itemstack.Equals(sapi.World, s, GlobalConstants.IgnoredStackAttributes)) { int n = Math.Min(s.StackSize, s.Collectible.MaxStackSize - x.StackSize); if (n > 0) { x.Itemstack.StackSize += n; s.StackSize -= n; some = true; } } } return some; }));
            Player = new Mask(this, name, bag, Pretend.Of<IWorldPlayerData>(("get_CurrentGameMode", _ => Mode), ("get_PickingRange", _ => 4.5f)), Pretend.Of<IPlayerRole>(("get_PrivilegeLevel", _ => 0))); Guests.All[Body.EntityId] = this;
        }

        /// <summary>The game's own player.</summary>
        sealed class Mask : Vintagestory.Server.ServerPlayer, IServerPlayer, IPlayer
        {
            readonly Guest who; readonly string name; readonly IPlayerInventoryManager bag; readonly IWorldPlayerData world; readonly IPlayerRole role;
            public Mask(Guest who, string name, IPlayerInventoryManager bag, IWorldPlayerData world, IPlayerRole role) : base(null, null) => (this.who, this.name, this.bag, this.world, this.role) = (who, name, bag, world, role);
            protected override void Init() { }
            public override string PlayerUID => name;
            public override IPlayerRole Role { get => role; set { } }
            public override bool HasPrivilege(string p) => who.Runs || p == Privilege.useblock || p == Privilege.buildblocks;
            string IPlayer.PlayerName => name;
            EntityPlayer IPlayer.Entity => who.Body;
            IPlayerInventoryManager IPlayer.InventoryManager => bag;
            IWorldPlayerData IPlayer.WorldData => world;
            PlayerGroupMembership[] IPlayer.Groups => who.Groups;
            void IServerPlayer.SendIngameError(string code, string message, params object[] with) => who.Told.Add(code);
        }
    }

    /// <summary>The game finds them by their number, and their player by their body, as it does with real ones.</summary>
    static class Guests
    {
        public static readonly Dictionary<long, Guest> All = new(); static bool hooked;
        /// <summary>Whom the server counts among its players right now. Only for a moment: it would send them things, and they have no connection.</summary>
        public static readonly List<Guest> Online = new();
        public static void Hook(ICoreServerAPI api)
        {
            if (hooked) return; hooked = true; var h = new Harmony("roperobot.guests");
            h.Patch(AccessTools.Method(api.World.GetType(), "GetEntityById"), postfix: new HarmonyMethod(typeof(Guests), nameof(ById)));
            h.Patch(AccessTools.PropertyGetter(api.World.GetType(), "AllOnlinePlayers"), postfix: new HarmonyMethod(typeof(Guests), nameof(There)));
            h.Patch(AccessTools.PropertyGetter(typeof(EntityPlayer), "Player"), postfix: new HarmonyMethod(typeof(Guests), nameof(Who)));
        }
        static void ById(long __0, ref Entity __result) { if (__result == null && All.TryGetValue(__0, out var g)) __result = g.Body; }
        static void There(ref IPlayer[] __result) { if (Online.Count > 0) __result = (__result ?? Array.Empty<IPlayer>()).Concat(Online.Select(g => (IPlayer)g.Player)).ToArray(); }
        static void Who(EntityPlayer __instance, ref IPlayer __result) { if (__result == null && All.TryGetValue(__instance.EntityId, out var g)) __result = g.Player; }
    }
}
