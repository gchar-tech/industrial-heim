using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;

namespace IndustrialHeim.Bifrost
{
    [BepInPlugin("tech.gchar.industrialheim.bifrost", "Bifrost Logistics", "0.2.0")]
    [BepInDependency(Jotunn.Main.ModGuid)]
    [BepInDependency(Belts, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal const string Input = "ih_bifrost_sender", Output = "ih_bifrost_receiver";
        internal const string Channel = "ih_bifrost_channel", Full = "ih_bifrost_full";
        private const string Belts = "com.preyvik.conveyorbelts";

        private void Awake()
        {
            PrefabManager.OnVanillaPrefabsAvailable += Register;
            Logistics.Configure(Config, Logger);
            new HarmonyLib.Harmony("tech.gchar.industrialheim.bifrost").PatchAll(typeof(Plugin).Assembly);
            StartCoroutine(Logistics.Run());
        }

        private void Register()
        {
            PrefabManager.OnVanillaPrefabsAvailable -= Register;
            FuelPorts.Register();
            Create(false, new[] { Cost("FineWood", 20), Cost("RoundLog", 10),
                Cost("SurtlingCore", 2), Cost("GreydwarfEye", 10), Cost("Resin", 5) });
            Create(true, new[] { Cost("Stone", 40), Cost("FineWood", 30), Cost("Iron", 10),
                Cost("SurtlingCore", 5), Cost("GreydwarfEye", 20), Cost("Chain", 2) });
            if (!Chainloader.PluginInfos.TryGetValue(Belts, out var info)) return;
            try
            {
                var link = info.Instance.GetType().Assembly.GetType("ConveyorBelts.Link");
                var field = link?.GetField("Chests", BindingFlags.Static |
                    BindingFlags.NonPublic | BindingFlags.Public);
                if (!(field?.GetValue(null) is HashSet<string> chests))
                    throw new MissingFieldException("ConveyorBelts.Link.Chests");
                chests.Add(Input);
                chests.Add(Output);
                chests.Add(FuelPorts.Coal);
                chests.Add(FuelPorts.Eyes);
                FuelPorts.FilterBelts(link);
                Logger.LogInfo("Conveyor Belts cargo adapter enabled");
            }
            catch (Exception ex)
            {
                Logger.LogWarning("Conveyor Belts adapter unavailable: " + ex.Message);
            }
        }

        private static RequirementConfig Cost(string item, int count) =>
            new RequirementConfig(item, count, 0, true);

        private static void Create(bool receiver, RequirementConfig[] costs)
        {
            string label = receiver ? "Приёмник" : "Отправитель";
            var piece = new CustomPiece(receiver ? Output : Input,
                receiver ? "piece_chest" : "piece_chest_wood", new PieceConfig
                {
                    Name = label + " Bifrost",
                    Description = receiver ? "Слева уголь, справа глаза. Рычаг переключает полные партии." :
                        "Загрузите груз и задайте канал кнопкой на крышке.",
                    PieceTable = "Hammer", Category = "Misc",
                    CraftingStation = "piece_workbench", Requirements = costs
                });
            var root = piece.PiecePrefab;
            var chest = root.GetComponent<Container>();
            chest.m_name = label + " Bifrost";
            chest.m_width = receiver ? 8 : 5;
            chest.m_height = receiver ? 4 : 2;
            Control(root, false, new Vector3(-0.3f, receiver ? 1.08f : .85f, 0));
            if (receiver)
            {
                Control(root, true, new Vector3(0.3f, 1.15f, 0));
                root.AddComponent<FuelPorts>();
            }
            else root.AddComponent<SenderIdentity>();
            if (!PieceManager.Instance.AddPiece(piece)) throw new InvalidOperationException(label);
        }

        private static void Control(GameObject root, bool lever, Vector3 position)
        {
            var knob = GameObject.CreatePrimitive(lever ? PrimitiveType.Cylinder : PrimitiveType.Cube);
            knob.name = lever ? "Full loads" : "Channel";
            knob.layer = root.layer;
            knob.transform.SetParent(root.transform, false);
            knob.transform.localPosition = position;
            knob.transform.localScale = lever ? new Vector3(.1f, .22f, .1f) : new Vector3(.32f,.23f,.16f);
            knob.AddComponent<ControlPanel>().Lever = lever;
        }
    }

    public sealed class SenderIdentity : MonoBehaviour, IPlaced
    {
        public void OnPlaced() => GetComponent<ZNetView>().GetZDO()
            .Set(FuelPorts.Id, Guid.NewGuid().ToString("N"));
    }

    public sealed class ControlPanel : MonoBehaviour, Hoverable, Interactable, TextReceiver
    {
        public bool Lever;
        private ZNetView View => GetComponentInParent<ZNetView>();
        private ZDO Data => View ? View.GetZDO() : null;
        private bool FullOnly => Data?.GetBool(Plugin.Full, true) ?? true;

        private void Start()
        {
            if (Lever) InvokeRepeating(nameof(Display), 0f, .5f);
        }

        private void Display() =>
            transform.localRotation = Quaternion.Euler(0, 0, FullOnly ? -30 : 30);

        public float GetHoverOffset() => 0f;
        public string GetHoverName() => Lever ? "Только полные партии" : "Канал Bifrost";
        public string GetHoverText() => GetHoverName() + "  " +
            (Lever ? (FullOnly ? "ВКЛ" : "ВЫКЛ") : GetText()) + "\n[<color=yellow><b>$KEY_Use</b></color>] Изменить" +
            (Lever ? "\n" + Data?.GetString(Delivery.Status, "Ожидание") +
                "\n[Shift + $KEY_Use] Восстановить отсеки" : "");
        public string GetText() => Data?.GetString(Plugin.Channel, "") ?? "";
        private bool Allowed() => Data != null && !GetComponentInParent<Container>().IsInUse() &&
            PrivateArea.CheckAccess(transform.position, 0, true, false);

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold || !Allowed()) return false;
            if (Lever)
            {
                if (alt)
                {
                    GetComponentInParent<FuelPorts>().Restore();
                    return true;
                }
                View.ClaimOwnership();
                Data.Set(Plugin.Full, !FullOnly);
                Display();
            }
            else TextInput.instance.RequestText(this, GetHoverName(), 32);
            return true;
        }

        public void SetText(string text)
        {
            if (!Allowed() || text.Length > 32 || text.IndexOfAny(new[] {'<','>', '\n', '\r'}) >= 0) return;
            View.ClaimOwnership();
            Data.Set(Plugin.Channel, text.Trim());
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;
    }
}
