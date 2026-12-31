using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ExtraHandsMod
{
    public static class ExtraHandSettingsTab
    {
        private static Text labelLeftBind, labelRightBind;
        private static Text labelLeftSkin, labelRightSkin;

        public static void TryInject(ExtraHandsManager mgr)
        {
            var groups = Resources.FindObjectsOfTypeAll<UI_TabGroup>()
                .Where(tg => tg != null && tg.gameObject.scene.IsValid() && tg.tabs != null && tg.tabs.Any(t => t.tabObject != null && t.tabObject.name == "KBM Bindings Tab"))
                .ToList();
            foreach (var tg in groups)
            {
                try { InjectSingle(mgr, tg); }
                catch (Exception e) { ExtraHandsPlugin.Log.LogWarning("Settings tab inject: " + e.Message); }
            }
        }

        private static void InjectSingle(ExtraHandsManager mgr, UI_TabGroup tabGroup)
        {
            if (tabGroup == null) return;

            var existingTab = tabGroup.tabs.FirstOrDefault(t => t.name == "ExtraHandsTab" && t.tabObject != null);
            if (existingTab != null)
            {
                mgr.injectedTab = existingTab.tabObject;
                if (existingTab.button != null) mgr.injectedTabButton = existingTab.button.gameObject;
                return;
            }

            var kbmTab = tabGroup.tabs.First(t => t.tabObject != null && t.tabObject.name == "KBM Bindings Tab");
            Transform tabParent = kbmTab.tabObject.transform.parent;

            // Find template row: parent of a RebindUIPrefab binder that sits under KBM Bindings Layout Group
            GameObject templateRow = null;
            foreach (var b in Resources.FindObjectsOfTypeAll<ControlSettingBinder>())
            {
                if (b == null || b.gameObject.scene != tabGroup.gameObject.scene) continue;
                if (b.name != "RebindUIPrefab" && b.name != "RebindUIPrefab.01") continue;
                var row = b.transform.parent;
                if (row != null && row.name.StartsWith("Rebind + Alt Prefab"))
                {
                    templateRow = row.gameObject;
                    break;
                }
            }
            if (templateRow == null) return;

            Font labelFont = null;
            Color labelColor = Color.white;
            var tmpFontText = templateRow.GetComponentInChildren<Text>(true);
            if (tmpFontText != null)
            {
                labelFont = tmpFontText.font;
                labelColor = tmpFontText.color;
            }
            if (labelFont == null)
            {
                var allTxt = templateRow.GetComponentsInChildren<Text>(true);
                if (allTxt.Length > 0) { labelFont = allTxt[0].font; labelColor = allTxt[0].color; }
            }

            // Create tab content panel
            GameObject tabGO = new GameObject("Extra Hands Tab", typeof(RectTransform));
            tabGO.transform.SetParent(tabParent, false);
            var rt = tabGO.GetComponent<RectTransform>();
            var srcRT = kbmTab.tabObject.GetComponent<RectTransform>();
            rt.anchorMin = srcRT.anchorMin;
            rt.anchorMax = srcRT.anchorMax;
            rt.pivot = srcRT.pivot;
            rt.offsetMin = srcRT.offsetMin;
            rt.offsetMax = srcRT.offsetMax;
            rt.localScale = Vector3.one;

            var vlg = tabGO.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(30, 30, 25, 20);
            vlg.spacing = 12;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childForceExpandWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandHeight = false;

            // Header info text
            var headerGO = new GameObject("ExtraHandsHeader", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
            headerGO.transform.SetParent(tabGO.transform, false);
            var hle = headerGO.GetComponent<LayoutElement>();
            hle.minHeight = 50; hle.preferredHeight = 50;
            var htxt = headerGO.GetComponent<Text>();
            htxt.font = labelFont;
            htxt.fontSize = 20;
            htxt.alignment = TextAnchor.MiddleCenter;
            htxt.color = labelColor;
            htxt.text = "Extra Robot Hands - click a button to bind (Esc cancels). Use < and > to cycle hand skins.";

            // Keybind rows
            MakeRow(mgr, templateRow, tabGO.transform, labelFont, "Extra Left Hand", "key-left",
                () => ExtraHandsPlugin.LeftKeyCfg.Value, () => ExtraHandsPlugin.LeftKeyCfg.Value = "Z");
            MakeRow(mgr, templateRow, tabGO.transform, labelFont, "Extra Right Hand", "key-right",
                () => ExtraHandsPlugin.RightKeyCfg.Value, () => ExtraHandsPlugin.RightKeyCfg.Value = "X");

            // Skin rows
            MakeRow(mgr, templateRow, tabGO.transform, labelFont, "Extra Left Skin", "skin-left", null, null);
            MakeRow(mgr, templateRow, tabGO.transform, labelFont, "Extra Right Skin", "skin-right", null, null);

            RefreshLabels();

            // Tab button cloned from KBM button
            GameObject btnGO = UnityEngine.Object.Instantiate(kbmTab.button.gameObject, tabGroup.transform, false);
            btnGO.name = "TabButton_ExtraHands";
            var btn = btnGO.GetComponent<Button>();
            if (btn != null)
            {
                btn.onClick.RemoveAllListeners();
                string tabName = "ExtraHandsTab";
                btn.onClick.AddListener(() => tabGroup.SelectTab(tabName));
            }

            TMP_Text tmpLabel = btnGO.GetComponentInChildren<TMP_Text>(true);
            if (tmpLabel != null) tmpLabel.text = "EXTRA HANDS";
            foreach (var legacy in btnGO.GetComponentsInChildren<Text>(true))
                legacy.text = "EXTRA HANDS";

            var tab = new UI_TabGroup.Tab
            {
                name = "ExtraHandsTab",
                button = btn,
                tabObject = tabGO,
                buttonText = tmpLabel != null ? tmpLabel : kbmTab.buttonText,
                firstSelect = FindFirstSelectable(tabGO),
                onlyDev = false
            };
            tabGroup.tabs.Add(tab);
            tabGO.SetActive(false);

            ExtraHandsManager.Instance.StartCoroutine(ReinitTabGroup(tabGroup));

            // Expose button labels so clicking refreshes labels via manager Update loop below
            var helper = tabGO.AddComponent<ExtraHandRowRefresher>();
            helper.tabGroup = tabGroup;

            // Store references through static fields populated by MakeRow
            ExtraHandsPlugin.Log.LogInfo("Settings tab 'EXTRA HANDS' injected successfully (button found=" + (btn != null) + ")");

            mgr.injectedTab = tabGO;
            mgr.injectedTabButton = btnGO;
        }

        private static System.Collections.IEnumerator ReinitTabGroup(UI_TabGroup tg)
        {
            yield return null;
            // Nothing needed; tab buttons are wired manually. Keep method for future layout refresh.
        }

        private static Selectable FindFirstSelectable(GameObject root)
        {
            var s = root.GetComponentsInChildren<Selectable>(true);
            foreach (var x in s) if (x.gameObject.activeSelf && x.interactable) return x;
            return null;
        }

        private static void MakeRow(ExtraHandsManager mgr, GameObject templateRow, Transform parent, Font font, string title, string kind, Func<string> getValue, Action resetDefault)
        {
            GameObject row = UnityEngine.Object.Instantiate(templateRow, parent, false);
            row.name = "ExtraHandsRow_" + kind;
            row.SetActive(true);

            var le = row.GetComponent<LayoutElement>() ?? row.AddComponent<LayoutElement>();
            le.minHeight = 62; le.preferredHeight = 62;

            var binder = row.GetComponentInChildren<ControlSettingBinder>(true);
            GameObject inner = binder != null ? binder.gameObject : row;

            // Strip vanilla ControlSettingBinder so Rewired never touches our cloned buttons
            foreach (var cb in row.GetComponentsInChildren<ControlSettingBinder>(true))
            {
                cb.enabled = false;
                UnityEngine.Object.Destroy(cb);
            }

            // Action label
            var nameT = FindDeep(row.transform, "ActionNameText");
            Text actionTxt = nameT != null ? nameT.GetComponent<Text>() : row.GetComponentInChildren<Text>(true);
            if (actionTxt != null)
            {
                actionTxt.text = title;
                if (font != null && actionTxt.font == null) actionTxt.font = font;
            }
            Font useFont = font != null ? font : (actionTxt != null ? actionTxt.font : null);
            Color useColor = actionTxt != null ? actionTxt.color : Color.white;

            // Main button
            var btnT = FindDeep(row.transform, "TriggerRebindButton");
            Button mainBtn = btnT != null ? btnT.GetComponent<Button>() : inner.GetComponentInChildren<Button>(true);
            if (mainBtn != null)
            {
                mainBtn.onClick.RemoveAllListeners();
                foreach (var comp in mainBtn.GetComponents<Component>().ToArray())
                {
                    if (comp != null && comp.GetType().Name == "UnityUIControllerElementGlyph")
                    {
                        var b = comp as Behaviour;
                        if (b != null) b.enabled = false;
                        UnityEngine.Object.Destroy(comp);
                    }
                }
                // Remove any child TMP glyph text so it doesn't overlap our label
                foreach (Transform ch in btnT)
                {
                    if (ch.name != "ExtraHandsLabel") UnityEngine.Object.Destroy(ch.gameObject);
                }

                Text lbl = CreateLabel(mainBtn.transform, useFont, useColor);
                lbl.text = kind == "key-left" ? ExtraHandsPlugin.LeftKeyCfg.Value :
                           kind == "key-right" ? ExtraHandsPlugin.RightKeyCfg.Value :
                           kind == "skin-left" ? ExtraHandsPlugin.LeftSkinCfg.Value : ExtraHandsPlugin.RightSkinCfg.Value;

                if (kind == "key-left")
                {
                    labelLeftBind = lbl;
                    mainBtn.onClick.AddListener(() => mgr.StartListening(0, RefreshLabels));
                }
                else if (kind == "key-right")
                {
                    labelRightBind = lbl;
                    mainBtn.onClick.AddListener(() => mgr.StartListening(1, RefreshLabels));
                }
                else if (kind == "skin-left")
                {
                    labelLeftSkin = lbl;
                    mainBtn.onClick.AddListener(() => CycleSkin(ExtraHandsPlugin.LeftSkinCfg, 1));
                }
                else if (kind == "skin-right")
                {
                    labelRightSkin = lbl;
                    mainBtn.onClick.AddListener(() => CycleSkin(ExtraHandsPlugin.RightSkinCfg, 1));
                }
            }

            // Reset / secondary button
            var resetT = FindDeep(row.transform, "ResetToDefaultButton");
            var removeT = FindDeep(row.transform, "RemoveBindingButton");

            if (kind == "key-left" || kind == "key-right")
            {
                if (removeT != null) removeT.gameObject.SetActive(false);
                if (resetT != null)
                {
                    resetT.gameObject.SetActive(true);
                    var rb = resetT.GetComponent<Button>();
                    if (rb != null)
                    {
                        rb.onClick.RemoveAllListeners();
                        rb.onClick.AddListener(() =>
                        {
                            resetDefault?.Invoke();
                            ExtraHandsPlugin.Instance.Config.Save();
                            RefreshLabels();
                        });
                    }
                    SetButtonCaption(resetT, "Def");
                }
            }
            else
            {
                var cfg = kind == "skin-left" ? ExtraHandsPlugin.LeftSkinCfg : ExtraHandsPlugin.RightSkinCfg;
                if (resetT != null)
                {
                    resetT.gameObject.SetActive(true);
                    var rb = resetT.GetComponent<Button>();
                    if (rb != null) { rb.onClick.RemoveAllListeners(); rb.onClick.AddListener(() => CycleSkin(cfg, -1)); }
                    SetButtonCaption(resetT, "<");
                }
                if (removeT != null)
                {
                    removeT.gameObject.SetActive(true);
                    var rb = removeT.GetComponent<Button>();
                    if (rb != null) { rb.onClick.RemoveAllListeners(); rb.onClick.AddListener(() => CycleSkin(cfg, 1)); }
                    SetButtonCaption(removeT, ">");
                }
            }
        }

        private static void SetButtonCaption(Transform btnRoot, string caption)
        {
            var tmp = btnRoot.GetComponentInChildren<TMP_Text>(true);
            if (tmp != null) { tmp.text = caption; return; }
            var t = btnRoot.GetComponentInChildren<Text>(true);
            if (t != null) t.text = caption;
        }

        private static Text CreateLabel(Transform parent, Font font, Color color)
        {
            var go = new GameObject("ExtraHandsLabel", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            var t = go.GetComponent<Text>();
            t.font = font;
            t.fontSize = 22;
            t.fontStyle = FontStyle.Bold;
            t.alignment = TextAnchor.MiddleCenter;
            t.color = color.a > 0.2f ? color : Color.white;
            t.raycastTarget = false;
            t.supportRichText = false;
            return t;
        }

        private static void CycleSkin(BepInEx.Configuration.ConfigEntry<string> cfg, int delta)
        {
            var ids = ExtraHandsManager.GetSkinIds();
            if (ids.Count == 0) return;
            int idx = ids.IndexOf(cfg.Value);
            if (idx < 0) idx = 0;
            else idx = ((idx + delta) % ids.Count + ids.Count) % ids.Count;
            cfg.Value = ids[idx];
            ExtraHandsPlugin.Instance.Config.Save();
            ExtraHandsManager.Instance.RefreshSkins();
            RefreshLabels();
        }

        internal static void RefreshLabels()
        {
            if (labelLeftBind != null) labelLeftBind.text = ExtraHandsPlugin.LeftKeyCfg.Value;
            if (labelRightBind != null) labelRightBind.text = ExtraHandsPlugin.RightKeyCfg.Value;
            if (labelLeftSkin != null) labelLeftSkin.text = ExtraHandsManager.GetSkinDisplayName(ExtraHandsPlugin.LeftSkinCfg.Value);
            if (labelRightSkin != null) labelRightSkin.text = ExtraHandsManager.GetSkinDisplayName(ExtraHandsPlugin.RightSkinCfg.Value);
        }

        private static Transform FindDeep(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
    }

    public class ExtraHandRowRefresher : MonoBehaviour
    {
        public UI_TabGroup tabGroup;
        private float t;

        private void Update()
        {
            t -= Time.unscaledDeltaTime;
            if (t <= 0f)
            {
                t = 0.25f;
                ExtraHandSettingsTab.RefreshLabels();
            }
        }
    }
}
