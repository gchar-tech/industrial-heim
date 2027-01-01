using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using UnityEngine;

namespace IndustrialHeim.Bifrost
{
    // Diagnostic build. Read serialized copies only, including for unloaded zones.
    internal static class Preview
    {
        internal static IEnumerator Run(ManualLogSource log)
        {
            while (true)
            {
                yield return new WaitForSeconds(15);
                var world = ZDOMan.instance;
                if (world == null || !ZNet.instance || !ZNet.instance.IsServer()) continue;
                var receivers = new List<ZDO>();
                var senders = new List<ZDO>();
                yield return Scan(world, Plugin.Output, receivers);
                if (world != ZDOMan.instance || receivers.Count == 0) continue;
                yield return Scan(world, Plugin.Input, senders);
                if (world != ZDOMan.instance) continue;
                try
                {
                    foreach (var group in receivers.Where(Linked).GroupBy(Channel))
                    {
                        if (group.Count() != 1)
                        {
                            log.LogWarning("Bifrost preview: conflicting receivers");
                            continue;
                        }
                        var receiver = group.Single();
                        var cargo = Read(receiver, 8, 4);
                        var sources = senders.Where(x => Linked(x) && Channel(x) == group.Key)
                            .Select(x => new Sender(x.m_uid.ToString(), Items(Read(x, 5, 2))));
                        var plan = Dispatch.Select(sources, receiver.GetString("ih_bifrost_last", ""),
                            Items(cargo), cargo.GetEmptySlots(), 10, receiver.GetBool(Plugin.Full, true));
                        log.LogInfo($"Bifrost preview {receiver.m_uid}: " +
                            (plan == null ? "waiting" : $"{plan.Count} units from {plan.Source}"));
                    }
                }
                catch (Exception ex) { log.LogWarning("Bifrost preview skipped: " + ex.Message); }
            }
        }

        private static IEnumerator Scan(ZDOMan world, string name, List<ZDO> results)
        {
            int cursor = 0;
            while (world == ZDOMan.instance &&
                   !world.GetAllZDOsWithPrefabIterative(name, results, ref cursor))
                yield return null;
        }

        private static string Channel(ZDO z) => z.GetString(Plugin.Channel, "");
        private static bool Linked(ZDO z) => z.IsValid() && Channel(z).Length > 0;

        private static Inventory Read(ZDO z, int width, int height)
        {
            var inv = new Inventory("Bifrost", null, width, height);
            byte[] data = z.GetByteArray(ZDOVars.s_items, null);
            if (data != null && data.Length > 0) inv.Load(new ZPackage(data));
            return inv;
        }

        private static Stack[] Items(Inventory inventory)
        {
            return inventory.GetAllItems()
                .Where(i => i.m_dropPrefab && i.m_customData.Count == 0)
                .Select(i => new Stack(i.m_gridPos.y * inventory.GetWidth() + i.m_gridPos.x,
                    $"{i.m_dropPrefab.name}:{i.m_quality}:{i.m_variant}:{i.m_worldLevel}",
                    i.m_stack, i.m_shared.m_maxStackSize)).ToArray();
        }
    }
}
