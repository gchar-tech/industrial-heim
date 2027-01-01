using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialHeim.Bifrost
{
    // Key identifies interchangeable units, including quality and other stack restrictions.
    public sealed class Stack
    {
        public readonly int Slot, Count, Capacity;
        public readonly string Key;

        public Stack(int slot, string key, int count, int capacity)
        {
            if (slot < 0 || string.IsNullOrEmpty(key) || count < 1 || count > capacity)
                throw new ArgumentException("Invalid cargo stack");
            Slot = slot;
            Key = key;
            Count = count;
            Capacity = capacity;
        }
    }

    public sealed class Sender
    {
        public readonly string Id;
        public readonly Stack[] Items;

        public Sender(string id, params Stack[] items)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException(nameof(id));
            Id = id;
            Items = items.OrderBy(x => x.Slot).ToArray();
        }
    }

    public sealed class Shipment
    {
        public readonly string Source;
        public readonly IReadOnlyDictionary<int, int> UnitsBySlot;
        public readonly int Count;

        internal Shipment(string source, Dictionary<int, int> units)
        {
            Source = source;
            UnitsBySlot = units;
            Count = units.Values.Sum();
        }
    }

    public static class Dispatch
    {
        // The caller persists Source as the cursor only after committing this shipment.
        public static Shipment Select(IEnumerable<Sender> senders, string last,
            IEnumerable<Stack> stored, int freeSlots, int limit, bool fullOnly)
        {
            if (limit <= 0 || freeSlots < 0) throw new ArgumentOutOfRangeException();
            var room = stored.GroupBy(x => x.Key)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Capacity - x.Count));
            Shipment best = null;
            var order = senders.OrderBy(s => string.CompareOrdinal(s.Id, last) <= 0)
                               .ThenBy(s => s.Id, StringComparer.Ordinal);
            foreach (var sender in order)
            {
                var plan = Fit(sender, room, freeSlots, limit);
                if (plan.Count == limit) return plan;
                if (!fullOnly && plan.Count > (best?.Count ?? 0)) best = plan;
            }
            return best;
        }

        private static Shipment Fit(Sender sender, Dictionary<string, int> room,
            int freeSlots, int limit)
        {
            var amounts = new Dictionary<int, int>();
            var choices = new List<(Stack[] items, int size)>();
            int remaining = limit;
            void Take(Stack[] items, int count)
            {
                foreach (var item in items)
                {
                    if (count == 0 || remaining == 0) break;
                    amounts.TryGetValue(item.Slot, out int used);
                    int n = Math.Min(remaining, Math.Min(item.Count - used, count));
                    if (n <= 0) continue;
                    amounts[item.Slot] = used + n;
                    remaining -= n;
                    count -= n;
                }
            }

            // Existing partial stacks cost no slots. Each additional slot can hold
            // one stack, so taking the largest remaining chunks maximizes the load.
            foreach (var group in sender.Items.GroupBy(x => x.Key))
            {
                var items = group.ToArray();
                room.TryGetValue(group.Key, out int space);
                Take(items, space);
                if (remaining == 0) break;
                int left = items.Sum(x => x.Count) - space;
                int capacity = items[0].Capacity;
                for (int i = 0; i < freeSlots && left > 0; i++, left -= capacity)
                    choices.Add((items, Math.Min(left, capacity)));
            }
            foreach (var choice in choices.OrderByDescending(x => x.size).Take(freeSlots))
            {
                if (remaining == 0) break;
                Take(choice.items, choice.size);
            }
            return new Shipment(sender.Id, amounts);
        }
    }
}
