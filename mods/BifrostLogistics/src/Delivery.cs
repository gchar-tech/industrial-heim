using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace IndustrialHeim.Bifrost
{
    internal sealed class Box
    {
        internal readonly ZDO Data;
        internal readonly Inventory Bag;
        internal readonly byte[] Before;
        private readonly uint revision;
        internal Box(ZDO data, int width, int height)
        {
            Data = data;
            revision = data.DataRevision;
            Before = data.GetByteArray(ZDOVars.s_items, null);
            Bag = new Inventory("Bifrost", null, width, height);
            if (Before == null || Before.Length == 0) return;
            Bag.Load(new ZPackage(Before));
            // Reject unresolved mod items or a changed serialization format instead of
            // silently dropping data when writing the inventory back.
            if (!Encode().SequenceEqual(Before))
                throw new InvalidOperationException("Inventory does not round-trip: " + data.m_uid);
        }

        internal bool Current => Data.IsValid() && revision == Data.DataRevision;

        internal byte[] Encode()
        {
            var pkg = new ZPackage();
            Bag.Save(pkg);
            return pkg.GetArray();
        }

        internal Stack[] Stacks() => Bag.GetAllItems()
            .Where(i => i.m_dropPrefab && (i.m_customData == null || i.m_customData.Count == 0))
            .Select(i => new Stack(i.m_gridPos.y * Bag.GetWidth() + i.m_gridPos.x,
                Key(i), i.m_stack, i.m_shared.m_maxStackSize)).ToArray();

        private static string Key(ItemDrop.ItemData item) =>
            $"{item.m_dropPrefab.name}:{item.m_quality}:{item.m_variant}:{item.m_worldLevel}";

        internal bool Spend(string name, int amount)
        {
            foreach (var item in Bag.GetAllItems().ToArray())
            {
                if (!item.m_dropPrefab || item.m_dropPrefab.name != name) continue;
                int take = Math.Min(amount, item.m_stack);
                if (take > 0 && !Bag.RemoveItem(item, take)) return false;
                amount -= take;
                if (amount == 0) break;
            }
            return amount == 0;
        }

        internal bool Pack(Box source, Shipment plan)
        {
            foreach (var row in plan.UnitsBySlot)
            {
                int width = source.Bag.GetWidth();
                var item = source.Bag.GetItemAt(row.Key % width, row.Key / width);
                if (item == null || item.m_stack < row.Value) return false;
                int remaining = row.Value;
                foreach (var dst in Bag.GetAllItems())
                {
                    if (!dst.m_dropPrefab || Key(dst) != Key(item) || dst.m_customData?.Count > 0) continue;
                    int n = Math.Min(remaining, dst.m_shared.m_maxStackSize - dst.m_stack);
                    if (n <= 0) continue;
                    dst.m_stack += n;
                    dst.m_cheated |= item.m_cheated;
                    remaining -= n;
                    if (remaining == 0) break;
                }
                if (remaining > 0)
                {
                    var copy = item.Clone();
                    copy.m_stack = remaining;
                    int index = Enumerable.Range(0, Bag.GetWidth() * Bag.GetHeight())
                        .FirstOrDefault(i => Bag.GetItemAt(i % Bag.GetWidth(), i / Bag.GetWidth()) == null);
                    var pos = new Vector2i(index % Bag.GetWidth(), index / Bag.GetWidth());
                    if (Bag.GetItemAt(pos.x, pos.y) != null) return false;
                    // This is a private snapshot. Vanilla AddItem may merge a
                    // different variant into a metadata-bearing stack.
                    copy.m_gridPos = pos;
                    Bag.GetAllItems().Add(copy);
                }
                if (!source.Bag.RemoveItem(item, row.Value)) return false;
            }
            return true;
        }
    }

    internal static class Delivery
    {
        internal const string Last = "ih_bifrost_last";
        internal const string Status = "ih_bifrost_status";
        internal static string Channel(ZDO z) => z.GetString(Plugin.Channel, "");

        internal static string Try(ZDO receiver, IEnumerable<ZDO> sources, int limit,
            int coalCost, int eyeCost, Action<int> checkpoint = null)
        {
            var coal = FuelPorts.Get(receiver, FuelPorts.Coal);
            var eyes = FuelPorts.Get(receiver, FuelPorts.Eyes);
            if (coal == null || eyes == null) return "Нет отсеков · Shift+E на рычаге";
            if (!new[] { receiver, coal, eyes }.All(Ownership.Ready)) return "Приёмник занят";
            var furnace = new Box(coal, 2, 1);
            var runes = new Box(eyes, 2, 1);
            if (!furnace.Spend("Coal", coalCost)) return "Нужен уголь";
            if (!runes.Spend("GreydwarfEye", eyeCost)) return "Нужны глаза грейдворфов";
            var cargo = new Box(receiver, 8, 4);
            var boxes = sources.Where(z => Ownership.Ready(z) && Channel(z) == Channel(receiver))
                .ToDictionary(z => z.GetString(FuelPorts.Id, z.m_uid.ToString()), z => new Box(z, 5, 2));
            if (boxes.Count == 0) return "Нет доступных отправителей";
            var all = boxes.Select(p => new Sender(p.Key, p.Value.Stacks())).ToArray();
            var cursor = receiver.GetString(Last, "");
            var plan = Dispatch.Select(all, cursor, cargo.Stacks(), cargo.Bag.GetEmptySlots(), limit, false);
            if (all.All(s => s.Items.Length == 0)) return "Нет груза";
            if (plan == null) return "Нет места";
            if (receiver.GetBool(Plugin.Full, true) && plan.Count < limit)
                return $"Ожидание партии · {plan.Count}/{limit}";
            var source = boxes[plan.Source];
            if (!cargo.Pack(source, plan)) return "Ошибка упаковки";
            var batch = new[] { source, furnace, runes, cargo };
            var after = batch.Select(b => b.Encode()).ToArray();
            if (batch.Any(b => !b.Current || !Ownership.Ready(b.Data))) return "Инвентарь изменился";

            // One Unity main-thread operation. No yields, RPCs or live inventory
            // mutations between snapshots. A world save cannot start mid-commit.
            int written = 0;
            try
            {
                for (int i = 0; i < batch.Length; ++i)
                {
                    batch[i].Data.Set(ZDOVars.s_items, after[i]);
                    written++;
                    checkpoint?.Invoke(written);
                }
                receiver.Set(Last, plan.Source);
            }
            catch
            {
                for (int i = 0; i < written; i++)
                {
                    var b = batch[i];
                    b.Data.Set(ZDOVars.s_items, b.Before ?? EmptyInventory());
                }
                receiver.Set(Last, cursor);
                throw;
            }
            finally
            {
                foreach (var b in batch) Ownership.Refresh(b.Data);
            }
            return $"Доставлено · {plan.Count}";
        }

        private static byte[] EmptyInventory()
        {
            var pkg = new ZPackage();
            new Inventory("Empty", null, 1, 1).Save(pkg);
            return pkg.GetArray();
        }
    }
}
