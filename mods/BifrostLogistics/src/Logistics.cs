using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;

namespace IndustrialHeim.Bifrost
{
    internal static class Logistics
    {
        private static ConfigEntry<int> seconds, size, coal, eyes;
        private static ManualLogSource log;
        internal static void Configure(ConfigFile file, ManualLogSource logger)
        {
            log = logger;
            ConfigEntry<int> Setting(string key, int value, int max, string description) =>
                file.Bind("Server", key, value, new ConfigDescription(description,
                    new AcceptableValueRange<int>(1, max)));
            seconds = Setting("Interval", 15, 3600, "Seconds between collection attempts.");
            size = Setting("Batch", 10, 500, "Maximum units per shipment.");
            coal = Setting("Coal", 2, 100, "Coal per successful shipment.");
            eyes = Setting("Eyes", 1, 100, "Greydwarf eyes per successful shipment.");
        }

        internal static IEnumerator Run()
        {
            ZRoutedRpc registered = null;
            while (true)
            {
                yield return new WaitForSeconds(.5f);
                if (ZRoutedRpc.instance == null || !ZNet.instance) continue;
                if (registered != ZRoutedRpc.instance)
                {
                    registered = ZRoutedRpc.instance;
                    Ownership.Register(registered);
                }
                if (!ZNet.instance.IsServer() || !ZNetScene.instance || !ObjectDB.instance) continue;
                var world = ZDOMan.instance;
                if (world == null) continue;
                float deadline = Time.time + seconds.Value;
                var outputs = new List<ZDO>();
                var inputs = new List<ZDO>();
                yield return Scan(world, Plugin.Output, outputs);
                if (outputs.Count > 0) yield return Scan(world, Plugin.Input, inputs);
                if (world != ZDOMan.instance) continue;
                var senders = Unique(inputs, Plugin.Input);
                foreach (var group in Unique(outputs, Plugin.Output).GroupBy(Delivery.Channel))
                {
                    if (world != ZDOMan.instance) break;
                    var receivers = group.ToArray();
                    var sources = senders.Where(z => z.IsValid() && Delivery.Channel(z) == group.Key).ToArray();
                    var receiver = receivers[0];
                    using (var lease = new Ownership())
                    {
                        try
                        {
                            lease.Acquire(receivers.Concat(sources).Concat(new[] {
                                FuelPorts.Get(receiver, FuelPorts.Coal), FuelPorts.Get(receiver, FuelPorts.Eyes) }));
                        }
                        catch (Exception ex) { log.LogError(ex); continue; }
                        float timeout = Time.realtimeSinceStartup + 2f;
                        while (world == ZDOMan.instance && lease.Pending && Time.realtimeSinceStartup < timeout)
                            yield return null;
                        if (world != ZDOMan.instance) break;
                        try
                        {
                            if (receivers.Length > 1)
                            {
                                foreach (var r in receivers.Where(Ownership.Ready))
                                    r.Set(Delivery.Status, "Конфликт приёмников");
                                continue;
                            }
                            if (!Ownership.Ready(receiver) || Delivery.Channel(receiver) != group.Key) continue;
                            string result = Delivery.Try(receiver, sources, size.Value, coal.Value, eyes.Value);
                            receiver.Set(Delivery.Status, result);
                            log.LogDebug($"Receiver {receiver.m_uid}: {result}");
                        }
                        catch (Exception ex) { log.LogError(ex); }
                    }
                }
                while (world == ZDOMan.instance && Time.time < deadline - .5f) yield return null;
            }
        }

        private static ZDO[] Unique(IEnumerable<ZDO> items, string prefab) =>
            items.Where(z => z.IsValid() && z.GetPrefab() == prefab.GetStableHashCode() &&
                Delivery.Channel(z).Length > 0).GroupBy(z => z.m_uid).Select(g => g.First()).ToArray();

        private static IEnumerator Scan(ZDOMan world, string name, List<ZDO> results)
        {
            int cursor = 0;
            while (world == ZDOMan.instance &&
                   !world.GetAllZDOsWithPrefabIterative(name, results, ref cursor))
                yield return null;
        }
    }
}
