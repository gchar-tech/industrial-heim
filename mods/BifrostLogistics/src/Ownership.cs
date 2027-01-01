using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace IndustrialHeim.Bifrost
{
    internal sealed class Ownership : IDisposable
    {
        private const string Release = "IH_Bifrost_Release_v2";
        private static readonly MethodInfo Load = AccessTools.Method(typeof(Container), "Load");
        private static readonly HashSet<ZDOID> Held = new HashSet<ZDOID>();
        private static readonly HashSet<int> Types = new HashSet<int>(
            new[] { Plugin.Input, Plugin.Output, FuelPorts.Coal, FuelPorts.Eyes }
                .Select(s => s.GetStableHashCode()));
        private readonly Dictionary<ZDOID, long> owners = new Dictionary<ZDOID, long>();
        private readonly ZDOMan world = ZDOMan.instance;

        internal static void Register(ZRoutedRpc rpc)
        {
            rpc.Register<ZDOID>(Release, (sender, id) =>
            {
                if (ZNet.instance.IsServer() || ZNet.instance.GetServerPeer()?.m_uid != sender) return;
                var z = ZDOMan.instance.GetZDO(id);
                if (z == null || !Types.Contains(z.GetPrefab()) || !z.IsOwner() || Busy(z)) return;
                z.SetOwner(sender);
                ZDOMan.instance.ForceSendZDO(sender, id);
            });
        }

        internal void Acquire(IEnumerable<ZDO> boxes)
        {
            foreach (var z in boxes)
            {
                if (z == null || !z.IsValid() || !Types.Contains(z.GetPrefab()) || Busy(z)) continue;
                if (!Held.Add(z.m_uid)) continue;
                long uid = z.GetOwner();
                owners.Add(z.m_uid, uid);
                if (!z.HasOwner() || z.IsOwner()) continue;
                var peer = ZNet.instance.GetPeer(uid);
                if (peer == null || !ZNetScene.InActiveArea(z.GetPosition(), peer.GetRefPos()))
                    z.SetOwner(ZDOMan.GetSessionID());
                else
                    ZRoutedRpc.instance.InvokeRoutedRPC(uid, Release, z.m_uid);
            }
        }

        internal bool Pending => owners.Keys.Any(id =>
        {
            var z = world.GetZDO(id);
            return z != null && z.HasOwner() && !z.IsOwner();
        });

        private static Container Live(ZDO z)
        {
            var view = ZNetScene.instance ? ZNetScene.instance.FindInstance(z) : null;
            return view ? view.GetComponent<Container>() : null;
        }

        private static bool Busy(ZDO z)
        {
            var box = Live(z);
            return box && box.IsInUse();
        }

        internal static bool Ready(ZDO z) => z != null && z.IsValid() &&
            (!z.HasOwner() || z.IsOwner()) && !Busy(z);

        internal static void Refresh(ZDO z)
        {
            var box = Live(z);
            if (box && !box.IsInUse()) Load.Invoke(box, null);
        }

        // Hold only the Bifrost objects explicitly released by their clients.
        // Valheim would otherwise give them back during its periodic sector sweep.
        [HarmonyPatch(typeof(ZDO), nameof(ZDO.SetOwner))]
        private static class Pin
        {
            private static bool Prefix(ZDO __instance, long __0) =>
                Held.Count == 0 || !Held.Contains(__instance.m_uid) ||
                __0 == ZDOMan.GetSessionID() || (__instance.HasOwner() && !__instance.IsOwner());
        }

        [HarmonyPatch(typeof(ZDO), nameof(ZDO.Deserialize))]
        private static class Reload
        {
            private static void Postfix(ZDO __instance)
            {
                if (Types.Contains(__instance.GetPrefab()) && __instance.IsOwner())
                    Refresh(__instance);
            }
        }

        public void Dispose()
        {
            Held.ExceptWith(owners.Keys);
            if (world != ZDOMan.instance || !ZNet.instance) return;
            foreach (var p in owners)
            {
                var z = world.GetZDO(p.Key);
                if (z == null || !z.IsOwner() || p.Value == ZDOMan.GetSessionID()) continue;
                var peer = ZNet.instance.GetPeer(p.Value);
                if (peer != null && ZNetScene.InActiveArea(z.GetPosition(), peer.GetRefPos()))
                {
                    z.SetOwner(p.Value);
                    world.ForceSendZDO(p.Value, p.Key);
                }
                else z.SetOwner(0L);
            }
        }
    }
}
