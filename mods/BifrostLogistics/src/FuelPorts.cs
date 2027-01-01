using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;

namespace IndustrialHeim.Bifrost
{
    // Each pod has its own vanilla inventory, network identity and belt collider.
    public sealed class FuelPorts : MonoBehaviour, IPlaced
    {
        internal const string Coal = "ih_bifrost_coal", Eyes = "ih_bifrost_eyes";
        internal const string Parent = "ih_bifrost_parent";
        internal const string Id = "ih_bifrost_id";

        internal static void Register()
        {
            foreach (var name in new[] { Coal, Eyes })
            {
                var root = PrefabManager.Instance.CreateClonedPrefab(name, "piece_chest_wood");
                var piece = root.GetComponent<Piece>();
                var box = root.GetComponent<Container>();
                piece.m_name = box.m_name = name == Coal ? "Bifrost · Уголь" : "Bifrost · Глаза грейдворфов";
                piece.m_resources = Array.Empty<Piece.Requirement>();
                box.m_width = 2;
                box.m_height = 1;
                root.GetComponent<WearNTear>().m_noSupportWear = false;
                PrefabManager.Instance.AddPrefab(root);
            }
        }

        public void OnPlaced() => Restore();

        public void Restore()
        {
            var view = GetComponent<ZNetView>();
            if (!view || !view.IsValid()) return;
            var z = view.GetZDO();
            view.ClaimOwnership();
            if (z.GetString(Id, "") == "") z.Set(Id, Guid.NewGuid().ToString("N"));
            foreach (var kind in new[] { Coal, Eyes })
            {
                if (Get(z, kind) != null) continue;
                var pos = transform.TransformPoint(kind == Coal ? -1.72f : 1.72f, 0, 0);
                var pod = Instantiate(ZNetScene.instance.GetPrefab(kind), pos, transform.rotation);
                var child = pod.GetComponent<ZNetView>().GetZDO();
                child.Set(Parent, z.GetString(Id, ""));
                child.Set(ZDOVars.s_creator, z.GetLong(ZDOVars.s_creator, 0));
                z.Set(kind, child.m_uid);
                pod.GetComponent<WearNTear>().OnPlaced();
            }
        }

        internal static ZDO Get(ZDO parent, string kind)
        {
            var id = parent.GetZDOID(kind);
            var pod = id.IsNone() ? null : ZDOMan.instance.GetZDO(id);
            string key = parent.GetString(Id, "");
            if (key.Length == 0) return null;
            bool Matches(ZDO z) => z != null && z.GetPrefab() == kind.GetStableHashCode() &&
                z.GetString(Parent, "") == key && Vector3.Distance(z.GetPosition(), parent.GetPosition()) < 3f;
            if (Matches(pod)) return pod;
            // Valheim reassigns ZDOIDs on world load. Resolve the persisted pair
            // without waking the sector, even when it straddles a zone boundary.
            var nearby = new List<ZDO>();
            ZDOMan.instance.FindSectorObjects(ZoneSystem.GetZone(parent.GetPosition()),
                new SimulationDistance(1, 0), nearby);
            return nearby.FirstOrDefault(Matches);
        }

        internal static void FilterBelts(Type link)
        {
            var method = AccessTools.Method(link, "FeedChest");
            if (method == null || method.ReturnType != typeof(int)) throw new MissingMethodException("FeedChest");
            new Harmony("tech.gchar.industrialheim.bifrost.belts").Patch(method,
                prefix: new HarmonyMethod(typeof(FuelPorts), nameof(Accept)));
        }

        private static bool Accept(Container __0, ItemDrop.ItemData __1, ref int __result)
        {
            var view = __0.GetComponent<ZNetView>();
            if (!view || !view.IsValid()) return true;
            int hash = view.GetZDO().GetPrefab();
            string fuel = hash == Coal.GetStableHashCode() ? "Coal" :
                hash == Eyes.GetStableHashCode() ? "GreydwarfEye" : null;
            if (fuel == null || (__1.m_dropPrefab && __1.m_dropPrefab.name == fuel)) return true;
            __result = 0;
            return false;
        }
    }
}
