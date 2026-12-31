using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace ExtraHandsMod
{
    [BepInPlugin("com.aries.extrahands", "Extra Hands", "1.0.0")]
    public class ExtraHandsPlugin : BaseUnityPlugin
    {
        internal const string LeftActionName = "ExtraHand-Left";
        internal const string RightActionName = "ExtraHand-Right";
        internal const string NoneActionName = "ExtraHand-None";

        internal static ExtraHandsPlugin Instance;
        internal static ManualLogSource Log;
        internal static ConfigEntry<string> LeftKeyCfg, RightKeyCfg;
        internal static ConfigEntry<string> LeftSkinCfg, RightSkinCfg;
        internal static ConfigEntry<float> LeftVpX, LeftVpY, RightVpX, RightVpY;

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            LeftKeyCfg = Config.Bind("Controls", "Extra Left Hand Button", "Z", "Key (KeyCode name, e.g. Z, Mouse3, LeftAlt) that grabs/releases with the extra LEFT hand. Editable in Settings > Controls > Extra Hands.");
            RightKeyCfg = Config.Bind("Controls", "Extra Right Hand Button", "X", "Key (KeyCode name, e.g. X, Mouse4, RightAlt) that grabs/releases with the extra RIGHT hand. Editable in Settings > Controls > Extra Hands.");
            LeftSkinCfg = Config.Bind("Appearance", "Extra Left Hand Skin", "android", "Hand skin ID from the game's cosmetics. Default 'android' is the DDMA robot skin.");
            RightSkinCfg = Config.Bind("Appearance", "Extra Right Hand Skin", "android", "Hand skin ID from the game's cosmetics. Default 'android' is the DDMA robot skin.");
            LeftVpX = Config.Bind("Placement", "Extra Left Screen X", 0.15f, "Viewport X (0=left, 1=right) where the extra left hand rests.");
            LeftVpY = Config.Bind("Placement", "Extra Left Screen Y", 0.42f, "Viewport Y (0=bottom, 1=top) where the extra left hand rests.");
            RightVpX = Config.Bind("Placement", "Extra Right Screen X", 0.85f, "Viewport X where the extra right hand rests.");
            RightVpY = Config.Bind("Placement", "Extra Right Screen Y", 0.42f, "Viewport Y where the extra right hand rests.");

            var harmony = new Harmony("com.aries.extrahands");
            harmony.PatchAll(typeof(ExtraHandsPlugin).Assembly);

            var go = new GameObject("ExtraHandsManager");
            DontDestroyOnLoad(go);
            go.AddComponent<ExtraHandsManager>();
#if SELFTEST
            go.AddComponent<SelfTestScript>();
#endif
            Log.LogInfo("Extra Hands loaded: Harmony patched, manager spawned.");
        }
    }

    public class ExtraHandsManager : MonoBehaviour
    {
        public static ExtraHandsManager Instance;

        private readonly InputManager.ButtonInput leftBtn = new InputManager.ButtonInput { name = ExtraHandsPlugin.LeftActionName };
        private readonly InputManager.ButtonInput rightBtn = new InputManager.ButtonInput { name = ExtraHandsPlugin.RightActionName };
        private readonly InputManager.ButtonInput noneBtn = new InputManager.ButtonInput { name = ExtraHandsPlugin.NoneActionName };
        private bool leftToggleOn, rightToggleOn;

        private ENT_Player attachedPlayer;
        private readonly List<GameObject> cleanupObjects = new List<GameObject>();

        private float settingsRetryTimer;
        internal GameObject injectedTab;
        internal GameObject injectedTabButton;

        internal int listeningSlot = -1; // 0 = extra left, 1 = extra right
        private float listenStart;
        private Action onListenDone;
        private static KeyCode[] allKeyCodes;

        private static readonly MethodInfo startInteractionMethod = typeof(ENT_Player).GetMethod("StartInteraction", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo fakePosField = typeof(ENT_Player).GetField("grabAnywherePosition", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo fakeHitField = typeof(ENT_Player).GetField("grabAnywhereHit", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo cosmeticDictField = typeof(CL_CosmeticManager).GetField("cosmeticHandDict", BindingFlags.Static | BindingFlags.NonPublic);
        private static readonly FieldInfo handPlayerField = typeof(ENT_Player.Hand).GetField("player", BindingFlags.Instance | BindingFlags.NonPublic);

        public InputManager.ButtonInput GetCustomButton(string name)
        {
            if (name == ExtraHandsPlugin.LeftActionName) return leftBtn;
            if (name == ExtraHandsPlugin.RightActionName) return rightBtn;
            if (name == ExtraHandsPlugin.NoneActionName) return noneBtn;
            return null;
        }

        private void Awake()
        {
            Instance = this;
            allKeyCodes = (KeyCode[])Enum.GetValues(typeof(KeyCode));
        }

        private void Update()
        {
            UpdateButtonStates();

            // Poll for player to attach extra hands
            if (attachedPlayer == null || attachedPlayer.gameObject == null || !attachedPlayer.gameObject.activeInHierarchy || attachedPlayer.hands == null || attachedPlayer.hands.Length < 4)
            {
                ENT_Player p = ENT_Player.playerObject;
                if (p == null) p = UnityEngine.Object.FindAnyObjectByType<ENT_Player>();
                if (p != null && p.hands != null && p.hands.Length == 2 && p.isActiveAndEnabled)
                {
                    try
                    {
                        TryAttachToPlayer(p);
                    }
                    catch (Exception e)
                    {
                        ExtraHandsPlugin.Log.LogError("Attach failed: " + e);
                    }
                }
            }

            // Settings tab injection
            settingsRetryTimer -= Time.unscaledDeltaTime;
            if (settingsRetryTimer <= 0f)
            {
                settingsRetryTimer = 2.5f;
                ExtraHandSettingsTab.TryInject(this);
            }

            // Rebind listening
            if (listeningSlot >= 0)
            {
                float elapsed = Time.unscaledTime - listenStart;
                if (elapsed > 10f || (elapsed > 0.2f && Input.GetKeyDown(KeyCode.Escape)))
                {
                    CancelListening();
                    return;
                }
                if (elapsed > 0.2f)
                {
                    foreach (KeyCode kc in allKeyCodes)
                    {
                        if (kc == KeyCode.None) continue;
                        // Skip pure axis pseudo-keys that legacy input can report oddly
                        if (Input.GetKeyDown(kc))
                        {
                            var cfg = listeningSlot == 0 ? ExtraHandsPlugin.LeftKeyCfg : ExtraHandsPlugin.RightKeyCfg;
                            cfg.Value = kc.ToString();
                            ExtraHandsPlugin.Instance.Config.Save();
                            ExtraHandsPlugin.Log.LogInfo("Rebound slot " + listeningSlot + " to " + kc);
                            StopListening();
                            break;
                        }
                    }
                }
            }
        }

        public void StartListening(int slot, Action onDone)
        {
            if (listeningSlot >= 0) CancelListening();
            listeningSlot = slot;
            listenStart = Time.unscaledTime;
            onListenDone = onDone;
            try
            {
                var p = InputManager.GetPlayerInput();
                if (p != null) p.controllers.maps.SetMapsEnabled(false, "UI");
                if (UI_RebindOverlay.rebindOverlayInstance != null)
                {
                    UI_RebindOverlay.rebindOverlayInstance.gameObject.SetActive(true);
                    UI_RebindOverlay.rebindOverlayInstance.rebindText.text = "Press a key or mouse button (Esc to cancel)";
                }
            }
            catch (Exception e) { ExtraHandsPlugin.Log.LogWarning("StartListening UI: " + e.Message); }
        }

        public void CancelListening()
        {
            StopListening();
        }

        private void StopListening()
        {
            listeningSlot = -1;
            try
            {
                var p = InputManager.GetPlayerInput();
                if (p != null) p.controllers.maps.SetMapsEnabled(true, "UI");
                if (UI_RebindOverlay.rebindOverlayInstance != null)
                    UI_RebindOverlay.rebindOverlayInstance.gameObject.SetActive(false);
            }
            catch { }
            var cb = onListenDone;
            onListenDone = null;
            cb?.Invoke();
        }

        private void UpdateButtonStates()
        {
            leftBtn.Pressed = leftBtn.Down = leftBtn.Up = false;
            rightBtn.Pressed = rightBtn.Down = rightBtn.Up = false;
            if (listeningSlot >= 0) return;

            bool toggleGrab = SettingsManager.settings != null && SettingsManager.settings.toggleGrab;
            ApplyKeyToButton(ExtraHandsPlugin.LeftKeyCfg.Value, leftBtn, ref leftToggleOn, toggleGrab);
            ApplyKeyToButton(ExtraHandsPlugin.RightKeyCfg.Value, rightBtn, ref rightToggleOn, toggleGrab);
#if SELFTEST
            if (SelfTestScript.ForceLeftHeld) { leftBtn.Pressed = true; leftBtn.Down = SelfTestScript.ForceLeftDown; leftBtn.Up = false; SelfTestScript.ForceLeftDown = false; }
            if (SelfTestScript.ForceRightHeld) { rightBtn.Pressed = true; rightBtn.Down = SelfTestScript.ForceRightDown; rightBtn.Up = false; SelfTestScript.ForceRightDown = false; }
#endif
        }

        private static void ApplyKeyToButton(string keyStr, InputManager.ButtonInput btn, ref bool toggleOn, bool toggleGrab)
        {
            KeyCode key;
            if (string.IsNullOrEmpty(keyStr) || !Enum.TryParse(keyStr, true, out key) || key == KeyCode.None) return;

            bool down = Input.GetKeyDown(key);
            bool up = Input.GetKeyUp(key);
            bool held = Input.GetKey(key);

            if (toggleGrab)
            {
                if (down)
                {
                    if (toggleOn) { btn.Up = true; btn.Pressed = false; toggleOn = false; }
                    else { btn.Down = true; btn.Pressed = true; toggleOn = true; }
                }
                else if (toggleOn)
                {
                    btn.Pressed = true;
                }
            }
            else
            {
                btn.Down = down;
                btn.Up = up;
                btn.Pressed = held;
            }
        }

        internal void RefreshSkins()
        {
            if (attachedPlayer == null || attachedPlayer.hands == null || attachedPlayer.hands.Length < 4) return;
            try
            {
                ApplySkin(attachedPlayer.hands[2], ExtraHandsPlugin.LeftSkinCfg.Value);
                ApplySkin(attachedPlayer.hands[3], ExtraHandsPlugin.RightSkinCfg.Value);
                ExtraHandsPlugin.Log.LogInfo("Extra hand skins refreshed: L=" + ExtraHandsPlugin.LeftSkinCfg.Value + " R=" + ExtraHandsPlugin.RightSkinCfg.Value);
            }
            catch (Exception e) { ExtraHandsPlugin.Log.LogWarning("RefreshSkins: " + e); }
        }

        private void CleanupOldExtras()
        {
            foreach (var go in cleanupObjects)
                if (go != null) Destroy(go);
            cleanupObjects.Clear();
        }

        private void TryAttachToPlayer(ENT_Player p)
        {
            if (CL_UIManager.instance == null) return;
            var srcL = p.hands[0];
            var srcR = p.hands[1];
            if (srcL.handModel == null || srcR.handModel == null) return;

            CleanupOldExtras();
            ExtraHandsPlugin.Log.LogInfo("Attaching extra hands to player " + p.name + "...");
            LogPlacementInfo(p);

            // Expand UI interact overlays first so Hand.Initialize finds index 2 and 3
            var uiMgr = CL_UIManager.instance;
            Image ovL = null, ovR = null;
            if (uiMgr.interactOverlays != null && uiMgr.interactOverlays.Length >= 2 && uiMgr.interactOverlays[0] != null)
            {
                ovL = CloneOverlay(uiMgr.interactOverlays[0], "ExtraHandOverlay_Left", new Vector2(-150f, 55f));
                ovR = CloneOverlay(uiMgr.interactOverlays[1], "ExtraHandOverlay_Right", new Vector2(150f, 55f));
                var arr = new Image[4];
                Array.Copy(uiMgr.interactOverlays, arr, Mathf.Min(2, uiMgr.interactOverlays.Length));
                arr[2] = ovL; arr[3] = ovR;
                uiMgr.interactOverlays = arr;
                cleanupObjects.Add(ovL.gameObject);
                cleanupObjects.Add(ovR.gameObject);
            }

            // Expand grab-anywhere fake handholds and position arrays to length 4
            ExpandFakeHandholds(p);

            ENT_Player.Hand hL = BuildExtraHand(p, srcL, 2, true, ExtraHandsPlugin.LeftVpX.Value, ExtraHandsPlugin.LeftVpY.Value, ovL, out var iconL);
            ENT_Player.Hand hR = BuildExtraHand(p, srcR, 3, false, ExtraHandsPlugin.RightVpX.Value, ExtraHandsPlugin.RightVpY.Value, ovR, out var iconR);

            p.hands = new[] { srcL, srcR, hL, hR };
            ExpandInventoryHands(p, hL, hR);

            ApplySkin(hL, ExtraHandsPlugin.LeftSkinCfg.Value);
            ApplySkin(hR, ExtraHandsPlugin.RightSkinCfg.Value);

            hL.HideInteractionSprite();
            hR.HideInteractionSprite();
            if (hL.uiInteractOverlay != null) hL.uiInteractOverlay.gameObject.SetActive(false);
            if (hR.uiInteractOverlay != null) hR.uiInteractOverlay.gameObject.SetActive(false);

            attachedPlayer = p;
            ExtraHandsPlugin.Log.LogInfo(string.Format("Extra hands attached OK! hands.Length={0}, hL model={1} pos={2} active={3} handBase={4}, skinL={5}, skinR={6}",
                p.hands.Length, hL.handModel.name, hL.handModel.position, hL.handModel.gameObject.activeInHierarchy, hL.handBase != null, ExtraHandsPlugin.LeftSkinCfg.Value, ExtraHandsPlugin.RightSkinCfg.Value));
        }

        private void LogPlacementInfo(ENT_Player p)
        {
            Camera cam = p.inventoryCam;
            Vector3 localL = p.hands[0].handModel.parent.localPosition;
            Vector3 localR = p.hands[1].handModel.parent.localPosition;
            string vp = "";
            if (cam != null)
            {
                var vpL = cam.WorldToViewportPoint(p.hands[0].handModel.parent.position);
                var vpR = cam.WorldToViewportPoint(p.hands[1].handModel.parent.position);
                vp = string.Format("vanilla VP L={0} R={1}", vpL, vpR);
            }
            ExtraHandsPlugin.Log.LogInfo(string.Format("Placement info: vanilla target local L={0} R={1}, parent={2}, {3}", localL, localR, p.hands[0].handModel.parent.parent.name, vp));
            if (p.hands[0].uiInteract != null)
                ExtraHandsPlugin.Log.LogInfo("Vanilla uiInteract localPos=" + p.hands[0].uiInteract.rectTransform.localPosition + " rect=" + p.hands[0].uiInteract.rectTransform.rect);
        }

        private Image CloneOverlay(Image srcOv, string name, Vector2 offset)
        {
            var go = Instantiate(srcOv.gameObject, srcOv.transform.parent, false);
            go.name = name;
            var rt = go.GetComponent<RectTransform>();
            rt.localPosition = rt.localPosition + new Vector3(offset.x, offset.y, 0f);
            return go.GetComponent<Image>();
        }

        private ENT_Player.Hand BuildExtraHand(ENT_Player p, ENT_Player.Hand src, int id, bool isLeft, float vpX, float vpY, Image overlay, out Image icon)
        {
            Transform srcTarget = src.handModel.parent;
            Transform invRoot = srcTarget.parent;

            GameObject anchor = new GameObject(isLeft ? "ExtraHand_Target_Left" : "ExtraHand_Target_Right");
            anchor.transform.SetParent(invRoot, false);
            anchor.transform.localRotation = srcTarget.localRotation;
            anchor.transform.localScale = srcTarget.localScale;

            Camera cam = p.inventoryCam;
            Vector3 desiredWorld;
            if (cam != null)
            {
                float depth = cam.WorldToViewportPoint(srcTarget.position).z;
                if (depth < 0.05f) depth = 1f;
                desiredWorld = cam.ViewportToWorldPoint(new Vector3(vpX, vpY, depth));
                anchor.transform.position = desiredWorld;
            }
            else
            {
                anchor.transform.localPosition = srcTarget.localPosition + new Vector3(isLeft ? -0.25f : 0.25f, 0.08f, 0f);
            }

            GameObject model = Instantiate(src.handModel.gameObject, anchor.transform, false);
            model.name = src.handModel.name;
            model.transform.localPosition = src.handModel.localPosition;
            model.transform.localRotation = src.handModel.localRotation;
            model.transform.localScale = src.handModel.localScale;
            model.SetActive(false);

            SpriteRenderer hs = FindChildRenderer(src.handModel, model.transform, src.handSprite != null ? src.handSprite.transform : null);
            SpriteRenderer fg = FindChildRenderer(src.handModel, model.transform, src.handForegroundSprite != null ? src.handForegroundSprite.transform : null);
            var hb = model.GetComponentInChildren<Hand_Base>(true);
            var sway = model.GetComponentInChildren<ViewSway>(true);

            // Clone UI icon
            icon = null;
            if (src.uiInteract != null)
            {
                var iconGO = Instantiate(src.uiInteract.gameObject, src.uiInteract.transform.parent, false);
                iconGO.name = isLeft ? "ExtraHandIcon_Left" : "ExtraHandIcon_Right";
                var rt = iconGO.GetComponent<RectTransform>();
                Vector3 basePos = src.uiInteract.rectTransform.localPosition;
                rt.localPosition = basePos + new Vector3(isLeft ? -145f : 145f, 55f, 0f);
                icon = iconGO.GetComponent<Image>();
                if (icon != null) cleanupObjects.Add(iconGO);
                else Destroy(iconGO);
            }
            if (icon == null)
            {
                // Fallback: attach an Image next to overlay
                var go = new GameObject(isLeft ? "ExtraHandIconFallback_L" : "ExtraHandIconFallback_R", typeof(RectTransform), typeof(Image));
                go.transform.SetParent(overlay != null ? overlay.transform.parent : invRoot, false);
                icon = go.GetComponent<Image>();
                icon.sprite = src.handPoses != null && src.handPoses.Count > 0 ? src.handPoses[0].sprite : null;
                icon.rectTransform.sizeDelta = new Vector2(64, 64);
                cleanupObjects.Add(go);
            }

            var poses = new List<ENT_Player.Hand.HandPoses>();
            if (src.handPoses != null)
                foreach (var hp in src.handPoses)
                    poses.Add(new ENT_Player.Hand.HandPoses { id = hp.id, sprite = hp.sprite });

            var h = new ENT_Player.Hand
            {
                id = id,
                handModel = model.transform,
                handBase = hb,
                accessoryBase = null,
                handSprite = hs != null ? hs : CreateFallbackRenderer(model.transform, "Bg", src),
                handForegroundSprite = fg != null ? fg : CreateFallbackRenderer(model.transform, "Fg", src),
                handPoses = poses,
                fireButton = isLeft ? ExtraHandsPlugin.LeftActionName : ExtraHandsPlugin.RightActionName,
                throwButton = ExtraHandsPlugin.NoneActionName,
                gripStrength = src.gripStrength,
                uiInteract = icon,
                currentCosmetics = new List<Cosmetic_HandItem>(),
                inventoryHand = new Inventory.ItemHand { currentItem = null, currentItemNumber = -1, handModel = sway }
            };
            h.handForegroundSprite.enabled = false;
            if (h.handBase != null) h.handBase.hand = h;

            h.Initialize(p);
            h.uiInteract = icon;
            if (overlay != null) h.uiInteractOverlay = overlay;
            h.uiInteractOverlay?.gameObject.SetActive(false);

            model.SetActive(true);
            return h;
        }

        private SpriteRenderer CreateFallbackRenderer(Transform parent, string name, ENT_Player.Hand src)
        {
            var go = new GameObject(name, typeof(SpriteRenderer));
            go.transform.SetParent(parent, false);
            var sr = go.GetComponent<SpriteRenderer>();
            if (src.handSprite != null)
            {
                sr.sharedMaterial = src.handSprite.sharedMaterial;
                sr.sortingOrder = src.handSprite.sortingOrder;
            }
            return sr;
        }

        private static SpriteRenderer FindChildRenderer(Transform srcRoot, Transform cloneRoot, Transform srcChild)
        {
            if (srcChild == null) return null;
            string rel = RelPath(srcRoot, srcChild);
            var t = cloneRoot.Find(rel);
            return t != null ? t.GetComponent<SpriteRenderer>() : null;
        }

        internal static string RelPath(Transform root, Transform child)
        {
            if (child == null) return ".";
            if (child == root) return ".";
            var stack = new List<string>();
            while (child != null && child != root)
            {
                stack.Add(child.name);
                child = child.parent;
            }
            stack.Reverse();
            return string.Join("/", stack.ToArray());
        }

        private void ExpandFakeHandholds(ENT_Player p)
        {
            try
            {
                var old = p.grabAnywhereFakeHandholds;
                if (old == null || old.Length < 2) return;
                var next = new CL_Handhold[4];
                next[0] = old[0]; next[1] = old[1];
                for (int i = 2; i < 4; i++)
                {
                    var src = old[i - 2];
                    if (src == null) continue;
                    var go = Instantiate(src.gameObject, src.transform.parent, false);
                    go.name = "Player_Fake_Handhold_Extra_" + i;
                    go.transform.localPosition = src.transform.localPosition;
                    go.SetActive(false);
                    next[i] = go.GetComponent<CL_Handhold>();
                    cleanupObjects.Add(go);
                }
                p.grabAnywhereFakeHandholds = next;

                if (fakePosField != null)
                {
                    var v = fakePosField.GetValue(p) as Vector3[];
                    if (v != null && v.Length < 4) { var nv = new Vector3[4]; Array.Copy(v, nv, v.Length); fakePosField.SetValue(p, nv); }
                }
                if (fakeHitField != null)
                {
                    var h = fakeHitField.GetValue(p) as Transform[];
                    if (h != null && h.Length < 4) { var nh = new Transform[4]; Array.Copy(h, nh, h.Length); fakeHitField.SetValue(p, nh); }
                }
            }
            catch (Exception e) { ExtraHandsPlugin.Log.LogWarning("ExpandFakeHandholds: " + e.Message); }
        }

        private void ExpandInventoryHands(ENT_Player p, ENT_Player.Hand hL, ENT_Player.Hand hR)
        {
            try
            {
                Inventory inv = p.GetComponent<Inventory>();
                if (inv == null || inv.itemHands == null || inv.itemHands.Length < 2) return;
                var ihL = BuildItemHand(inv, 0, hL, "Extra_Left_Hand_Item", new Vector3(-0.22f, 0.06f, 0f));
                var ihR = BuildItemHand(inv, 1, hR, "Extra_Right_Hand_Item", new Vector3(0.22f, 0.06f, 0f));
                inv.itemHands = new[] { inv.itemHands[0], inv.itemHands[1], ihL, ihR };
                hL.inventoryHand = ihL;
                hR.inventoryHand = ihR;
            }
            catch (Exception e)
            {
                ExtraHandsPlugin.Log.LogWarning("ExpandInventoryHands (using standalone itemHand fallback): " + e.Message);
            }
        }

        private Inventory.ItemHand BuildItemHand(Inventory inv, int srcIdx, ENT_Player.Hand h, string name, Vector3 localOffset)
        {
            var srcIH = inv.itemHands[srcIdx];
            Transform root = null;
            ViewSway vm = h.handModel.GetComponent<ViewSway>();
            if (srcIH.handInventoryRoot != null)
            {
                var clone = Instantiate(srcIH.handInventoryRoot.gameObject, srcIH.handInventoryRoot.parent, false);
                clone.name = name;
                clone.transform.localPosition = srcIH.handInventoryRoot.localPosition + localOffset;
                root = clone.transform;
                if (srcIH.handModel != null)
                {
                    var found = root.Find(RelPath(srcIH.handInventoryRoot, srcIH.handModel.transform));
                    if (found != null) vm = found.GetComponent<ViewSway>();
                }
                if (vm == null) vm = root.GetComponentInChildren<ViewSway>(true);
                cleanupObjects.Add(clone);
            }
            return new Inventory.ItemHand
            {
                hand = h,
                handInventoryRoot = root,
                handModel = vm,
                currentItem = null,
                currentItemNumber = -1
            };
        }

        private static void ApplySkin(ENT_Player.Hand h, string skinId)
        {
            var dict = cosmeticDictField != null ? cosmeticDictField.GetValue(null) as Dictionary<string, Cosmetic_HandItem> : null;
            Cosmetic_HandItem c = null;
            if (dict != null)
            {
                if (!string.IsNullOrEmpty(skinId)) dict.TryGetValue(skinId, out c);
                if (c == null) dict.TryGetValue("android", out c);
                if (c == null) dict.TryGetValue("default", out c);
            }
            h.currentCosmetics = new List<Cosmetic_HandItem>();
            if (c != null)
            {
                try { typeof(Cosmetic_HandItem).GetMethod("Initialize", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.Invoke(c, null); } catch { }
                h.currentCosmetics.Add(c);
            }
        }

        public static List<string> GetSkinIds()
        {
            var list = new List<string>();
            var dict = cosmeticDictField != null ? cosmeticDictField.GetValue(null) as Dictionary<string, Cosmetic_HandItem> : null;
            if (dict == null) return list;
            foreach (var kv in dict)
            {
                string k = kv.Key;
                if (string.IsNullOrEmpty(k) || k == "template" || k.StartsWith("item_")) continue;
                var c = kv.Value;
                if (c == null || c.cosmeticData == null) continue;
                bool hasSwaps = c.cosmeticData.swapSprites != null && c.cosmeticData.swapSprites.Count > 0;
                if (!hasSwaps && k != "default" && k != "android") continue;
                list.Add(k);
            }
            list.Sort((a, b) =>
            {
                if (a == "android") return -1;
                if (b == "android") return 1;
                if (a == "default") return -1;
                if (b == "default") return 1;
                return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        public static string GetSkinDisplayName(string id)
        {
            if (id == "android") return "DDMA (Robot)";
            if (id == "default") return "Default Hands";
            var dict = cosmeticDictField != null ? cosmeticDictField.GetValue(null) as Dictionary<string, Cosmetic_HandItem> : null;
            Cosmetic_HandItem c = null;
            if (dict != null) dict.TryGetValue(id, out c);
            if (c != null && c.cosmeticInfo != null && !string.IsNullOrEmpty(c.cosmeticInfo.cosmeticName))
                return c.cosmeticInfo.cosmeticName;
            return string.IsNullOrEmpty(id) ? "?" : id;
        }

        private void OnDestroy()
        {
            if (listeningSlot >= 0) CancelListening();
            CleanupOldExtras();
        }
    }

    [HarmonyPatch(typeof(InputManager), "GetButton", new Type[] { typeof(string) })]
    public static class GetButtonPatch
    {
        public static bool Prefix(string name, ref InputManager.ButtonInput __result)
        {
            if (ExtraHandsManager.Instance == null) return true;
            if (name == ExtraHandsPlugin.LeftActionName || name == ExtraHandsPlugin.RightActionName || name == ExtraHandsPlugin.NoneActionName)
            {
                __result = ExtraHandsManager.Instance.GetCustomButton(name);
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(ENT_Player), "Actions")]
    public static class ActionsPatch
    {
        private static MethodInfo startInteraction = typeof(ENT_Player).GetMethod("StartInteraction", BindingFlags.Instance | BindingFlags.NonPublic);
        private static int errorCount;

        public static void Postfix(ENT_Player __instance)
        {
            if (__instance == null || __instance.hands == null || __instance.hands.Length < 4) return;
            if (CL_GameManager.gMan != null && CL_GameManager.gMan.isPaused) return;
            try
            {
                startInteraction.Invoke(__instance, new object[] { 2 });
                startInteraction.Invoke(__instance, new object[] { 3 });
            }
            catch (Exception e)
            {
                if (errorCount++ < 5) ExtraHandsPlugin.Log.LogError("Extra hand interaction error: " + e);
            }
        }
    }

    [HarmonyPatch(typeof(ENT_Player), "LateUpdate")]
    public static class LateUpdatePatch
    {
        public static void Postfix(ENT_Player __instance)
        {
            if (__instance == null || __instance.hands == null || __instance.hands.Length < 4) return;
            if (CL_GameManager.gMan != null && CL_GameManager.gMan.isPaused) return;
            try
            {
                if (fakePosField == null || fakeHitField == null) return;
                var pos = fakePosField.GetValue(__instance) as Vector3[];
                var hit = fakeHitField.GetValue(__instance) as Transform[];
                var fakes = __instance.grabAnywhereFakeHandholds;
                if (pos == null || hit == null || fakes == null || pos.Length < 4 || hit.Length < 4 || fakes.Length < 4) return;
                for (int i = 2; i < 4; i++)
                {
                    if (hit[i] != null && fakes[i] != null)
                    {
                        fakes[i].transform.position = hit[i].TransformPoint(pos[i]);
                        fakes[i].transform.rotation = Quaternion.identity;
                    }
                }
            }
            catch { }
        }

        private static readonly FieldInfo fakePosField = typeof(ENT_Player).GetField("grabAnywherePosition", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo fakeHitField = typeof(ENT_Player).GetField("grabAnywhereHit", BindingFlags.Instance | BindingFlags.NonPublic);
    }

    [HarmonyPatch(typeof(OS_Manager), "Update")]
    public static class OSManagerHandPositionsPatch
    {
        public static void Prefix(OS_Manager __instance)
        {
            try
            {
                var wi = __instance.worldInterface;
                if (wi == null || wi.handPositions == null || wi.handPositions.Length < 2) return;
                ENT_Player pl = ENT_Player.playerObject;
                if (pl == null || pl.hands == null) return;
                int targetLen = pl.hands.Length;
                if (wi.handPositions.Length >= targetLen) return;

                var arr = new Transform[targetLen];
                Array.Copy(wi.handPositions, arr, wi.handPositions.Length);
                for (int i = wi.handPositions.Length; i < targetLen; i++)
                {
                    var src = wi.handPositions[i - 2];
                    if (src == null) src = wi.handPositions[0];
                    if (src == null) continue;
                    var go = new GameObject("ExtraHandPos_" + i);
                    go.transform.SetParent(src.parent, false);
                    go.transform.localPosition = src.localPosition + new Vector3(i % 2 == 0 ? -0.06f : 0.06f, -0.04f, 0f);
                    go.transform.localRotation = src.localRotation;
                    arr[i] = go.transform;
                }
                wi.handPositions = arr;
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(PerkModule_HoldDrop), "Update")]
    public static class HoldDropSafetyPatch
    {
        public static void Prefix(PerkModule_HoldDrop __instance)
        {
            ENT_Player pl = ENT_Player.playerObject;
            if (__instance == null || pl == null || pl.hands == null) return;
            int len = Mathf.Max(4, pl.hands.Length);
            string[] floatArrays = { "holdTime", "recoveryTime" };
            string[] boolArrays = { "holding" };
            foreach (var n in floatArrays) ResizeFloat(__instance, n, len);
            foreach (var n in boolArrays) ResizeBool(__instance, n, len);
        }

        private static void ResizeFloat(object obj, string field, int len)
        {
            var f = obj.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (f == null) return;
            var arr = f.GetValue(obj) as float[];
            if (arr != null && arr.Length < len) { var na = new float[len]; Array.Copy(arr, na, arr.Length); f.SetValue(obj, na); }
        }

        private static void ResizeBool(object obj, string field, int len)
        {
            var f = obj.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (f == null) return;
            var arr = f.GetValue(obj) as bool[];
            if (arr != null && arr.Length < len) { var na = new bool[len]; Array.Copy(arr, na, arr.Length); f.SetValue(obj, na); }
        }
    }
}
