using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace MoreSlots
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "chiharul.moreslots";
        public const string Name = "moreslots";
        public const string Version = "1.0.3";

        public const int VanillaSlots = 3;
        public const int MaxSlots = 10;

        internal static ManualLogSource Log;
        internal static ConfigEntry<int> SlotCount;
        internal static ConfigEntry<Key> MenuKey;
        internal static ConfigEntry<string>[] Binds = new ConfigEntry<string>[MaxSlots];

        /// <summary>Slot count the current level's hotbar was built with.</summary>
        internal static int ActiveSlotCount = VanillaSlots;

        private void Awake()
        {
            Log = Logger;

            SlotCount = Config.Bind("General", "Slots", 5,
                new ConfigDescription("How many hotbar slots you get. Applies when the next level loads.",
                    new AcceptableValueRange<int>(VanillaSlots, MaxSlots)));
            MenuKey = Config.Bind("General", "Menu Key", Key.F8,
                "Key that opens the moreslots menu (slot count and keybinds).");

            for (int i = 0; i < MaxSlots; i++)
            {
                string def = i < 4 ? "<Keyboard>/" + (i + 1) : "";
                Binds[i] = Config.Bind("Keybinds", "Slot " + (i + 1), def,
                    "Input path like <Keyboard>/4 or <Mouse>/forwardButton. Empty = unassigned. Easier to set from the in-game menu.");
            }

            var go = new GameObject("moreslots.Runner");
            go.hideFlags = HideFlags.HideAndDontSave;
            DontDestroyOnLoad(go);
            go.AddComponent<HotbarRunner>();

            new Harmony(Guid).PatchAll(typeof(Patches));
            InputGlyphs.OnGlyphsChanged += Patches.RefreshLabels;
            Log.LogInfo($"{Name} {Version} loaded.");
        }

        internal static string DefaultBind(int i) => (string)Binds[i].DefaultValue;

        /// <summary>Long name for the menu.</summary>
        internal static string DisplayName(string path)
        {
            if (string.IsNullOrEmpty(path)) return "Unassigned";
            switch (path)
            {
                case "<Mouse>/middleButton": return "Middle Mouse";
                case "<Mouse>/forwardButton": return "Mouse 5";
                case "<Mouse>/backButton": return "Mouse 4";
            }
            try
            {
                return InputControlPath.ToHumanReadableString(path, InputControlPath.HumanReadableStringOptions.OmitDevice);
            }
            catch
            {
                return path;
            }
        }

        private static readonly System.Reflection.MethodInfo TagForPath =
            AccessTools.Method(typeof(InputGlyphs), "TagForPath");

        /// <summary>
        /// Slot label on the HUD, drawn the way the game draws its own 1/2/3 labels
        /// (keycap sprite when the game has one, otherwise its compact key name).
        /// </summary>
        internal static string HudLabel(string path)
        {
            if (string.IsNullOrEmpty(path)) return "-";
            if (TagForPath != null)
            {
                try
                {
                    var tag = (string)TagForPath.Invoke(null,
                        new object[] { path, InputDeviceType.KeyboardMouse, InputKey.Inventory1, true });
                    if (!string.IsNullOrEmpty(tag)) return tag;
                }
                catch (Exception e)
                {
                    Log.LogDebug("TagForPath: " + e.Message);
                }
            }
            return ShortName(path);
        }

        /// <summary>Short plain-text name, used if the game's glyph lookup isn't available.</summary>
        internal static string ShortName(string path)
        {
            if (string.IsNullOrEmpty(path)) return "-";
            switch (path)
            {
                case "<Mouse>/middleButton": return "MMB";
                case "<Mouse>/forwardButton": return "M5";
                case "<Mouse>/backButton": return "M4";
            }
            return DisplayName(path).ToUpperInvariant();
        }
    }

    internal class HotbarRunner : MonoBehaviour
    {
        private static readonly Action<InventorySpot> HandleInput =
            AccessTools.MethodDelegate<Action<InventorySpot>>(AccessTools.Method(typeof(InventorySpot), "HandleInput"));
        private static readonly AccessTools.FieldRef<ChatManager, bool> ChatActive =
            AccessTools.FieldRefAccess<ChatManager, bool>("chatActive");
        private static readonly AccessTools.FieldRef<MenuManager, MenuPage> CurrentMenuPage =
            AccessTools.FieldRefAccess<MenuManager, MenuPage>("currentMenuPage");
        private static readonly AccessTools.FieldRef<InputManager, float> DisableMovementTimer =
            AccessTools.FieldRefAccess<InputManager, float>("disableMovementTimer");
        private static readonly List<InputKey> NoKeys = new List<InputKey>();

        private readonly Dictionary<string, InputControl> controlCache = new Dictionary<string, InputControl>();

        private bool open;
        private int capturing = -1;
        private int captureStartFrame;
        private Rect windowRect = new Rect(60, 60, 380, 0);
        private GUIStyle titleStyle;

        private InventoryUI seenUI;
        private float uiSeenTime;
        private int uiRefreshStep;

        private void Update()
        {
            RefreshNewHud();

            var kb = Keyboard.current;

            if (capturing >= 0)
            {
                Capture(kb);
            }
            else if (kb != null && Plugin.MenuKey.Value != Key.None && kb[Plugin.MenuKey.Value].wasPressedThisFrame && !ChatOpen())
            {
                SetOpen(!open);
            }
            else if (open && kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                SetOpen(false);
            }

            if (open)
                BlockGameInput();
            else
                PollBinds();
        }

        /// <summary>
        /// Re-applies the slot labels shortly after each new hotbar appears, once the
        /// game's keycap icons have loaded. The later pass also logs what each label holds.
        /// </summary>
        private void RefreshNewHud()
        {
            var ui = InventoryUI.instance;
            if (ui != seenUI)
            {
                seenUI = ui;
                uiSeenTime = Time.unscaledTime;
                uiRefreshStep = 0;
            }
            if (ui == null) return;

            float age = Time.unscaledTime - uiSeenTime;
            if (uiRefreshStep == 0 && age > 0.5f) { uiRefreshStep = 1; Patches.RefreshLabels(); }
            else if (uiRefreshStep == 1 && age > 3f) { uiRefreshStep = 2; Patches.RefreshLabels(true); }
        }

        private void SetOpen(bool value)
        {
            open = value;
            capturing = -1;
            if (!open)
                Cursor.visible = false;
        }

        private static bool ChatOpen()
        {
            var chat = ChatManager.instance;
            return chat != null && ChatActive(chat);
        }

        private static void BlockGameInput()
        {
            try
            {
                if (InputManager.instance != null)
                {
                    InputManager.instance.DisableMovement(0.1f);
                    InputManager.instance.DisableAiming(0.1f);
                    InputManager.instance.DisableControlsExcept(0.1f, NoKeys);
                }
                if (CursorManager.instance != null)
                    CursorManager.instance.Unlock(0.1f);
            }
            catch (Exception e)
            {
                Plugin.Log.LogDebug("BlockGameInput: " + e.Message);
            }
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        // ---------------------------------------------------------------- slot keys

        private void PollBinds()
        {
            var inv = Inventory.instance;
            if (inv == null || !inv.isActiveAndEnabled) return;
            if (ChatOpen()) return;
            if (MenuManager.instance != null && CurrentMenuPage(MenuManager.instance) != null) return;
            if (InputManager.instance != null && DisableMovementTimer(InputManager.instance) > 0f) return;

            var spots = inv.GetAllSpots();
            int n = Mathf.Min(Plugin.ActiveSlotCount, spots.Count);
            for (int i = 0; i < n; i++)
            {
                if (!Pressed(Plugin.Binds[i].Value)) continue;
                var spot = spots[i];
                if (spot == null) continue;
                try { HandleInput(spot); }
                catch (Exception e) { Plugin.Log.LogWarning($"Slot {i + 1}: {e.Message}"); }
            }
        }

        private bool Pressed(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (!controlCache.TryGetValue(path, out var control) || control == null || !control.device.added)
            {
                control = InputSystem.FindControl(path);
                controlCache[path] = control;
            }
            return control is ButtonControl button && button.wasPressedThisFrame;
        }

        // ---------------------------------------------------------------- rebinding

        private void StartCapture(int slot)
        {
            capturing = slot;
            captureStartFrame = Time.frameCount;
        }

        private void Capture(Keyboard kb)
        {
            if (Time.frameCount <= captureStartFrame) return;

            if (kb != null)
            {
                if (kb.escapeKey.wasPressedThisFrame)
                {
                    SetBind(capturing, "");
                    return;
                }
                foreach (var key in kb.allKeys)
                {
                    if (key != null && key.wasPressedThisFrame)
                    {
                        SetBind(capturing, "<Keyboard>/" + key.name);
                        return;
                    }
                }
            }

            var mouse = Mouse.current;
            if (mouse != null)
            {
                // Left/right click are left alone so clicking around the menu doesn't bind them.
                if (mouse.middleButton.wasPressedThisFrame) { SetBind(capturing, "<Mouse>/middleButton"); return; }
                if (mouse.forwardButton.wasPressedThisFrame) { SetBind(capturing, "<Mouse>/forwardButton"); return; }
                if (mouse.backButton.wasPressedThisFrame) { SetBind(capturing, "<Mouse>/backButton"); return; }
            }
        }

        private void SetBind(int slot, string path)
        {
            if (!string.IsNullOrEmpty(path))
            {
                // One key, one slot: take it off any other slot that had it.
                for (int i = 0; i < Plugin.MaxSlots; i++)
                    if (i != slot && Plugin.Binds[i].Value == path)
                        Plugin.Binds[i].Value = "";
            }
            Plugin.Binds[slot].Value = path;
            capturing = -1;
            Patches.RefreshLabels();
        }

        // ---------------------------------------------------------------- menu

        private void OnGUI()
        {
            if (!open) return;

            float scale = Mathf.Max(1f, Screen.height / 1080f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));

            if (titleStyle == null)
                titleStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };

            windowRect = GUILayout.Window(0x48504C53, windowRect, DrawWindow, "moreslots");
        }

        private void DrawWindow(int id)
        {
            GUILayout.Space(4);

            GUILayout.BeginHorizontal();
            GUILayout.Label("Slots", titleStyle, GUILayout.Width(110));
            if (GUILayout.Button("-", GUILayout.Width(30)))
                Plugin.SlotCount.Value = Mathf.Max(Plugin.VanillaSlots, Plugin.SlotCount.Value - 1);
            GUILayout.Label(Plugin.SlotCount.Value.ToString(), GUILayout.Width(30));
            if (GUILayout.Button("+", GUILayout.Width(30)))
                Plugin.SlotCount.Value = Mathf.Min(Plugin.MaxSlots, Plugin.SlotCount.Value + 1);
            GUILayout.EndHorizontal();

            if (Plugin.SlotCount.Value != Plugin.ActiveSlotCount && Inventory.instance != null)
                GUILayout.Label("New slot count applies when the next level loads.");

            GUILayout.Space(8);
            GUILayout.Label("Keybinds  (click, then press a key. Esc = unassign)", titleStyle);

            for (int i = 0; i < Plugin.SlotCount.Value; i++)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Slot " + (i + 1), GUILayout.Width(110));
                string text = capturing == i ? "Press a key..." : Plugin.DisplayName(Plugin.Binds[i].Value);
                if (GUILayout.Button(text))
                    StartCapture(i);
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Reset keybinds"))
            {
                for (int i = 0; i < Plugin.MaxSlots; i++)
                    Plugin.Binds[i].Value = Plugin.DefaultBind(i);
                capturing = -1;
                Patches.RefreshLabels();
            }
            if (GUILayout.Button("Close"))
                SetOpen(false);
            GUILayout.EndHorizontal();

            GUILayout.Label($"Press {Plugin.MenuKey.Value} to open or close this menu.");

            GUI.DragWindow();
        }
    }

    [HarmonyPatch]
    internal static class Patches
    {
        private static bool inSpotUpdate;
        private static readonly HashSet<int> keyLabels = new HashSet<int>();

        // Non-host clients: item ViewID -> (real slot, time requested).
        private static readonly Dictionary<int, KeyValuePair<int, float>> pendingEquips = new Dictionary<int, KeyValuePair<int, float>>();

        // ---------------------------------------------------------------- building the slots

        [HarmonyPrefix]
        [HarmonyPatch(typeof(InventoryUI), "Awake")]
        private static void InventoryUIAwakePrefix(InventoryUI __instance)
        {
            int want = Mathf.Clamp(Plugin.SlotCount.Value, Plugin.VanillaSlots, Plugin.MaxSlots);
            var spots = __instance.GetComponentsInChildren<InventorySpot>(true);
            Array.Sort(spots, (a, b) => a.inventorySpotIndex.CompareTo(b.inventorySpotIndex));
            Plugin.ActiveSlotCount = Mathf.Max(want, spots.Length);
            if (spots.Length == 0 || spots.Length >= want) return;

            var last = spots[spots.Length - 1];
            float dx = spots.Length > 1
                ? last.transform.localPosition.x - spots[spots.Length - 2].transform.localPosition.x
                : 50f;
            if (Mathf.Abs(dx) < 1f) dx = 50f;

            // Clone while the template is inactive so nothing on the copy wakes up
            // before it's been given its new index.
            bool wasActive = last.gameObject.activeSelf;
            last.gameObject.SetActive(false);
            try
            {
                for (int i = spots.Length; i < want; i++)
                {
                    var go = UnityEngine.Object.Instantiate(last.gameObject, last.transform.parent);
                    go.name = "Inventory Spot " + (i + 1) + " (moreslots)";
                    var pv = go.GetComponent<PhotonView>();
                    if (pv != null) UnityEngine.Object.DestroyImmediate(pv);
                    go.GetComponent<InventorySpot>().inventorySpotIndex = i;
                    var pos = last.transform.localPosition;
                    pos.x += dx * (i - last.inventorySpotIndex);
                    go.transform.localPosition = pos;
                    go.SetActive(wasActive);
                }
            }
            finally
            {
                last.gameObject.SetActive(wasActive);
            }

            // If the player's inventory outlived the last hotbar, drop slots that no longer exist.
            var inv = Inventory.instance;
            if (inv != null)
            {
                var list = inv.GetAllSpots();
                if (list.Count > Plugin.ActiveSlotCount)
                    list.RemoveRange(Plugin.ActiveSlotCount, list.Count - Plugin.ActiveSlotCount);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(InventoryUI), "Awake")]
        private static void InventoryUIAwakePostfix() => RefreshLabels();

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Inventory), nameof(Inventory.InventorySpotAddAtIndex))]
        private static void InventorySpotAddAtIndexPrefix(Inventory __instance, int index)
        {
            var list = __instance.GetAllSpots();
            while (list.Count <= index) list.Add(null);
        }

        /// <summary>Writes each slot's keybind into its HUD label.</summary>
        internal static void RefreshLabels() => RefreshLabels(false);

        internal static void RefreshLabels(bool logDetails)
        {
            var ui = InventoryUI.instance;
            if (ui == null) return;
            foreach (var spot in ui.GetComponentsInChildren<InventorySpot>(true))
            {
                int i = spot.inventorySpotIndex;
                if (i < 0 || i >= Plugin.MaxSlots) continue;
                string label = Plugin.HudLabel(Plugin.Binds[i].Value);
                int found = 0;
                foreach (var glyph in spot.GetComponentsInChildren<InputGlyphText>(true))
                {
                    int key = glyph.GetInstanceID();
                    bool isKeyLabel = keyLabels.Contains(key)
                        || (glyph.template != null && glyph.template.IndexOf("[inventory", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!isKeyLabel) continue;
                    keyLabels.Add(key);
                    glyph.SetTemplate(label);
                    // Write the text ourselves too: other mods (R.E.P.O Fixes+) block
                    // InputGlyphText.Refresh on slots past 3, which would leave them blank.
                    var tmp = glyph.label != null ? glyph.label : glyph.GetComponent<TMPro.TMP_Text>();
                    if (tmp != null && tmp.text != label)
                        tmp.text = label;
                    found++;

                    if (logDetails)
                    {
                        Plugin.Log.LogDebug($"Slot {i + 1} label '{glyph.name}': text='{(tmp ? tmp.text : "<no label>")}' " +
                            $"active={glyph.gameObject.activeInHierarchy} enabled={(tmp && tmp.enabled)} " +
                            $"font={(tmp && tmp.font ? tmp.font.name : "<none>")} alpha={(tmp ? tmp.alpha : 0f)}");
                    }
                }
                if (logDetails && found == 0)
                    Plugin.Log.LogDebug($"Slot {i + 1}: no key label found on '{spot.name}'.");
            }
        }

        // ---------------------------------------------------------------- input

        [HarmonyPrefix]
        [HarmonyPatch(typeof(InventorySpot), "Update")]
        private static void InventorySpotUpdatePrefix() => inSpotUpdate = true;

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(InventorySpot), "Update")]
        private static void InventorySpotUpdateFinalizer() => inSpotUpdate = false;

        /// <summary>
        /// The vanilla 1/2/3 keys are replaced by moreslots keybinds on keyboard.
        /// Controllers keep the game's own buttons for the first three slots.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(typeof(SemiFunc), nameof(SemiFunc.InputDown))]
        private static bool InputDownPrefix(InputKey key, ref bool __result)
        {
            if (!inSpotUpdate) return true;
            if (key != InputKey.Inventory1 && key != InputKey.Inventory2 && key != InputKey.Inventory3) return true;
            if (SemiFunc.InputMode() != InputModes.MouseAndKeyboard) return true;
            __result = false;
            return false;
        }

        // ---------------------------------------------------------------- multiplayer (non-host)

        // The host only accepts slot numbers its own hotbar has. When we're not the host,
        // ask for a vanilla slot number and swap in the real one when the answer comes back.
        // Only our own client looks the slot up, so the host and other players never notice.

        [HarmonyPrefix]
        [HarmonyPatch(typeof(ItemEquippable), nameof(ItemEquippable.RequestEquip))]
        private static void RequestEquipPrefix(ItemEquippable __instance, ref int spot, int requestingPlayerId)
        {
            if (spot < Plugin.VanillaSlots) return;
            if (!SemiFunc.IsMultiplayer() || SemiFunc.IsMasterClientOrSingleplayer()) return;
            var grabber = PhysGrabber.instance;
            if (grabber == null || grabber.photonView == null || grabber.photonView.ViewID != requestingPlayerId) return;
            var itemView = __instance.GetComponent<PhotonView>();
            if (itemView == null) return;

            int wire = 0;
            for (int i = 0; i < Plugin.VanillaSlots; i++)
            {
                if (!Inventory.instance.IsSpotOccupied(i)) { wire = i; break; }
            }
            pendingEquips[itemView.ViewID] = new KeyValuePair<int, float>(spot, Time.time);
            spot = wire;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(ItemEquippable), "RPC_UpdateItemState")]
        private static void UpdateItemStatePrefix(ItemEquippable __instance, int state, ref int spotIndex, int ownerId)
        {
            if (state != 2 || pendingEquips.Count == 0) return;
            var itemView = __instance.GetComponent<PhotonView>();
            if (itemView == null || !pendingEquips.TryGetValue(itemView.ViewID, out var pending)) return;
            pendingEquips.Remove(itemView.ViewID);

            var grabber = PhysGrabber.instance;
            if (grabber == null || grabber.photonView == null || grabber.photonView.ViewID != ownerId) return;
            if (Time.time - pending.Value > 5f) return;
            spotIndex = pending.Key;
        }
    }
}
