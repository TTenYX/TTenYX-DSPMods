using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BlueprintPlus.LiveProbe;

public sealed partial class LiveProbePlugin
{
    private IEnumerable<int> FooterFallbackChecks(UIGame game, string pathA, string pathB, byte[] belt, byte[] pole)
    {
        var browser = game.blueprintBrowser;
        int layout = GetStatic<int>(typeof(UICanvasScalerHandler), "_uiLayoutHeight_config");
        string oldPath = browser.openPath;
        string library = Path.GetDirectoryName(pathA);
        string stationPath = Path.Combine(library, "FooterStation-" + Path.GetFileNameWithoutExtension(pathA) + ".txt");
        byte[] stationBytes = null;
        Vector2 Point(Rect rect, float x, float y) => new Vector2(rect.xMin + x * rect.width, rect.yMin + y * rect.height);
        try
        {
            UICanvasScalerHandler.uiLayoutHeight = 1200;
            yield return 8;
            browser.openPath = library;
            game.OpenBlueprintBrowser();
            yield return 10;
            QuickClick(QuickLibraryCard(browser, pathA), nativeSelection: true);
            yield return 10;
            var inspector = browser.inspector;
            var scroll = inspector.inspectorScroll;
            var buttons = new[] { inspector.deleteButton, inspector.saveChangesButton };
            bool Hits(Button b, float x, float y)
            {
                var rt = (RectTransform)b.transform;
                return CanClick(rt, QuickRay(Point(ScreenBounds(rt), x, y)));
            }
            bool AllNine(Button b)
            {
                var samples = new[] { .12f, .5f, .88f };
                return samples.Sum(x => samples.Count(y => Hits(b, x, y))) == 9;
            }
            bool HasClip() => scroll.viewport.GetComponent<Mask>() != null || scroll.viewport.GetComponent<RectMask2D>() != null;
            bool AboveFooter()
            {
                Rect viewport = ScreenBounds(scroll.viewport);
                float buttonTop = buttons.Max(b => ScreenBounds((RectTransform)b.transform).yMax);
                return viewport.yMin > buttonTop + .5f;
            }
            Check("quick footer verifies active stock targets and the rolled-out clone", browser.active && inspector.active &&
                inspector.originalPath + ".txt" == Path.GetFileName(pathA) && scroll.name == "BlueprintPlus-panel-scroll" &&
                buttons.All(b => b.isActiveAndEnabled && b.IsInteractable() && !b.transform.IsChildOf(scroll.transform)),
                $"selected={inspector.originalPath} scroll={scroll.name}");
            foreach (Button b in buttons)
            {
                Check(b == inspector.deleteButton ? "quick footer full grid delete-button" : "quick footer full grid save-changes-button",
                    AllNine(b), $"hits={(AllNine(b) ? 9 : 0)}/9");
            }
            Check("quick footer native viewport clips above both buttons", HasClip() && AboveFooter(),
                $"viewport={ScreenBounds(scroll.viewport)} buttonTop={buttons.Max(b => ScreenBounds((RectTransform)b.transform).yMax)} clip={HasClip()}");

            // Fold-header polish: every visible header uses the native-blue
            // triangle sprite (not the old cyan ▼/▶ glyph) and its centre sits
            // on the title row's centre, including the 24px facilities row.
            var headerNames = new[]
            {
                "BpDescHeader", "BpSizeHeader", "BpFacilitiesHeader", "BpDecorationHeader",
                "BpRecipeHeader", "BpLogisticsHeader", "BpHintsHeader", "BpKeyHintsHeader"
            };
            var allRects = inspector.GetComponentsInChildren<RectTransform>(true);
            var headers = headerNames
                .Select(n => allRects.FirstOrDefault(t => t.name == n))
                .Where(t => t != null && t.gameObject.activeInHierarchy)
                .ToArray();
            var arrowIssues = new List<string>();
            var alignIssues = new List<string>();
            Vector3[] corners = new Vector3[4];
            Vector2 Centre(RectTransform rt)
            {
                rt.GetWorldCorners(corners);
                return new Vector2((corners[0].x + corners[2].x) * .5f, (corners[0].y + corners[2].y) * .5f);
            }
            foreach (var header in headers)
            {
                var arrowRt = header.Find("arrow") as RectTransform;
                var arrow = arrowRt != null ? arrowRt.GetComponent<Image>() : null;
                if (arrow == null || !arrow.gameObject.activeInHierarchy || arrow.sprite == null || arrow.sprite.name != "BlueprintPlus-fold-arrow" ||
                    arrow.raycastTarget || Mathf.Abs(arrow.color.r - .297f) > .02f ||
                    Mathf.Abs(arrow.color.g - .689f) > .02f || Mathf.Abs(arrow.color.b - 1f) > .02f)
                    arrowIssues.Add(header.name);
                RectTransform titleRt;
                if (header.name == "BpFacilitiesHeader")
                {
                    var native = header.parent.GetComponentsInChildren<Text>(false)
                        .FirstOrDefault(t => t.name == "label" && t.text.Contains("包含设施"));
                    titleRt = native != null ? native.rectTransform : null;
                }
                else
                {
                    titleRt = header.Find("title") as RectTransform;
                }
                if (arrowRt == null || titleRt == null)
                {
                    alignIssues.Add(header.name + ":missing");
                    continue;
                }
                header.GetWorldCorners(corners);
                float headerLeft = corners.Min(v => v.x);
                float headerWidth = corners.Max(v => v.x) - headerLeft;
                float scaleX = header.rect.width > .01f ? headerWidth / header.rect.width : 1f;
                float dx = Centre(arrowRt).x - (headerLeft + 6f * scaleX);
                float dy = Mathf.Abs(Centre(arrowRt).y - Centre(titleRt).y);
                if (Mathf.Abs(dx) > .15f || dy > .75f)
                    alignIssues.Add($"{header.name}:dx={dx:F2},dy={dy:F2},hdrW={header.rect.width:F1},worldW={headerWidth:F1}");
            }
            Check("quick inspector fold arrows use native-blue triangle sprites", headers.Length >= 7 && arrowIssues.Count == 0,
                $"headers={headers.Length} issues={string.Join("|", arrowIssues)}");
            Check("quick inspector fold arrows are centred on every title row", headers.Length >= 7 && alignIssues.Count == 0,
                $"headers={headers.Length} issues={string.Join("|", alignIssues)}");

            var hintHeader = allRects.FirstOrDefault(t => t.name == "BpHintsHeader");
            var hintTitle = hintHeader != null ? hintHeader.Find("title")?.GetComponent<Text>() : null;
            Check("quick inspector belt marker header uses the new label",
                hintTitle != null && hintTitle.text == "传送带标记", $"title={hintTitle?.text}");

            // Native hover tint on the custom recipe/logistics/belt-marker tiles:
            // blue 30/255 on hover, 10/255 pressed, 0.3s fade (from the prefab).
            bool HoverSkin(Button b)
            {
                if (b == null || b.transition != Selectable.Transition.ColorTint || b.targetGraphic == null) return false;
                ColorBlock c = b.colors;
                return Mathf.Abs(c.normalColor.a) < .002f &&
                    Mathf.Abs(c.highlightedColor.a - 30f / 255f) < .003f &&
                    Mathf.Abs(c.pressedColor.a - 10f / 255f) < .003f &&
                    Mathf.Abs(c.fadeDuration - .3f) < .02f;
            }
            int oldSignal = 0, oldHintCount = 0;
            int[] oldBeltParameters = null;
            BlueprintBuilding[] originalBuildings = inspector.blueprint.buildings;
            BlueprintBuilding beltBuilding = originalBuildings.FirstOrDefault(b =>
            {
                ItemProto p = b != null ? LDB.items.Select(b.itemId) : null;
                return p != null && p.prefabDesc != null && p.prefabDesc.isBelt;
            });
            SignalProto signal = LDB.signals.dataArray.FirstOrDefault(s => s != null && s.ID > 0);
            ItemProto assemblerProto = null;
            RecipeProto assemblerRecipe = null;
            foreach (ItemProto p in LDB.items.dataArray)
            {
                if (p == null || p.prefabDesc == null) continue;
                ERecipeType type = p.prefabDesc.assemblerRecipeType;
                if (type == ERecipeType.None || type == ERecipeType.Research) continue;
                RecipeProto r = LDB.recipes.dataArray.FirstOrDefault(x => x != null && x.Type == type);
                if (r != null) { assemblerProto = p; assemblerRecipe = r; break; }
            }
            ItemProto hoverStationProto = LDB.items.Select(2104);
            if (hoverStationProto == null || hoverStationProto.prefabDesc == null || !hoverStationProto.prefabDesc.isStellarStation)
                hoverStationProto = LDB.items.dataArray.FirstOrDefault(p => p != null && p.prefabDesc != null &&
                    p.prefabDesc.isStation && p.prefabDesc.isStellarStation && !p.prefabDesc.isCollectStation);
            bool combinedFixture = beltBuilding != null && signal != null && assemblerProto != null &&
                assemblerRecipe != null && hoverStationProto != null;
            if (combinedFixture)
            {
                oldBeltParameters = beltBuilding.parameters;
                int[] parameters = oldBeltParameters != null && oldBeltParameters.Length >= 2 ? oldBeltParameters : new int[2];
                oldSignal = parameters[0];
                oldHintCount = parameters[1];
                parameters[0] = signal.ID;
                parameters[1] = 1;
                beltBuilding.parameters = parameters;
                var combined = new List<BlueprintBuilding>(originalBuildings);
                int nextIndex = combined.Count;
                combined.Add(new BlueprintBuilding
                {
                    index = nextIndex, areaIndex = 0, itemId = (short)assemblerProto.ID,
                    modelIndex = (short)assemblerProto.ModelIndex, recipeId = assemblerRecipe.ID,
                    localOffset_x = 2, localOffset_x2 = 2, localOffset_y = 0, localOffset_y2 = 0,
                    localOffset_z = 0, yaw = 0, parameters = new int[0]
                });
                combined.Add(new BlueprintBuilding
                {
                    index = nextIndex + 1, areaIndex = 0, itemId = (short)assemblerProto.ID,
                    modelIndex = (short)assemblerProto.ModelIndex, recipeId = 0,
                    localOffset_x = 3, localOffset_x2 = 3, localOffset_y = 0, localOffset_y2 = 0,
                    localOffset_z = 0, yaw = 0, parameters = new int[0]
                });
                var hoverStation = new BlueprintBuilding
                {
                    index = nextIndex + 2, areaIndex = 0, itemId = (short)hoverStationProto.ID, modelIndex = 0,
                    localOffset_x = 4, localOffset_x2 = 4, localOffset_y = 0, localOffset_y2 = 0,
                    localOffset_z = 0, yaw = 0, parameters = new int[2048]
                };
                hoverStation.parameters[0] = 1101;
                hoverStation.parameters[1] = (int)ELogisticStorage.Demand;
                hoverStation.parameters[2] = (int)ELogisticStorage.Demand;
                hoverStation.parameters[3] = 10000;
                combined.Add(hoverStation);
                inspector.blueprint.buildings = combined.ToArray();
                inspector.Refresh(false, true, false);
                yield return 8;
            }
            var tileRects = inspector.GetComponentsInChildren<RectTransform>(true);
            Button[] recipeButtons = tileRects.Where(t => t.name == "recipe-tile" && t.gameObject.activeInHierarchy)
                .Select(t => t.GetComponent<Button>()).Where(b => b != null).ToArray();
            Button[] logisticsButtons = tileRects.Where(t => t.name == "logistics-tile" && t.gameObject.activeInHierarchy)
                .Select(t => t.GetComponent<Button>()).Where(b => b != null).ToArray();
            Button[] hintButtons = tileRects.Where(t => t.name == "hint-tile" && t.gameObject.activeInHierarchy)
                .Select(t => t.GetComponent<Button>()).Where(b => b != null).ToArray();
            bool hoverConfigOk = recipeButtons.Length > 0 && logisticsButtons.Length > 0 && hintButtons.Length > 0 &&
                recipeButtons.All(HoverSkin) && logisticsButtons.All(HoverSkin) && hintButtons.All(HoverSkin);
            Check("quick inspector recipe, logistics and belt-marker tiles use the native hover tint", hoverConfigOk,
                $"recipes={recipeButtons.Length} logistics={logisticsButtons.Length} hints={hintButtons.Length} combined={combinedFixture} signal={signal?.ID} assembler={assemblerProto?.ID} station={hoverStationProto?.ID}");

            Text hintCountText = hintButtons.Length > 0 ? hintButtons[0].GetComponentInChildren<Text>(true) : null;
            UIBlueprintComponentItem nativeTile = inspector.GetComponentsInChildren<UIBlueprintComponentItem>(true)
                .FirstOrDefault(i => i != null && i.countText != null);
            Text nativeCountText = nativeTile != null ? nativeTile.countText : null;
            bool countStyleOk = hintCountText != null && nativeCountText != null &&
                hintCountText.font == nativeCountText.font &&
                hintCountText.fontSize == nativeCountText.fontSize &&
                hintCountText.alignment == nativeCountText.alignment &&
                Mathf.Abs(hintCountText.color.r - .382f) <= .02f &&
                Mathf.Abs(hintCountText.color.g - .8455f) <= .02f &&
                Mathf.Abs(hintCountText.color.b - 1f) <= .02f &&
                Mathf.Abs(hintCountText.color.a - .8f) <= .02f &&
                (hintCountText.material == nativeCountText.material ||
                 (hintCountText.material != null && nativeCountText.material != null &&
                  hintCountText.material.shader == nativeCountText.material.shader));
            Check("quick inspector belt-marker counts reuse the native facility count style", countStyleOk,
                $"font={hintCountText?.font?.name}/{nativeCountText?.font?.name} size={hintCountText?.fontSize}/{nativeCountText?.fontSize} " +
                $"align={hintCountText?.alignment}/{nativeCountText?.alignment} color={hintCountText?.color} mat={hintCountText?.material?.name}/{nativeCountText?.material?.name}");

            Button hoverButton = recipeButtons.FirstOrDefault();
            Image hoverImage = hoverButton != null ? hoverButton.targetGraphic as Image : null;
            bool hoverLit = false, hoverCleared = false;
            float hoverAlphaLit = -1f, hoverAlphaCleared = -1f;
            if (hoverButton != null)
            {
                var pointer = new PointerEventData(EventSystem.current);
                hoverButton.OnPointerEnter(pointer);
                yield return 60;
                hoverAlphaLit = hoverImage != null ? hoverImage.canvasRenderer.GetColor().a : -1f;
                hoverLit = hoverAlphaLit > .08f;
                ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "blueprint-browser-inspector-hover.png"));
                yield return 4;
                hoverButton.OnPointerExit(pointer);
                yield return 60;
                hoverAlphaCleared = hoverImage != null ? hoverImage.canvasRenderer.GetColor().a : -1f;
                hoverCleared = hoverAlphaCleared < .02f;
            }
            Check("quick inspector hover tint appears and clears on pointer enter/exit", hoverLit && hoverCleared,
                $"lit={hoverAlphaLit:F3} cleared={hoverAlphaCleared:F3}");
            if (combinedFixture && beltBuilding != null && assemblerRecipe != null && signal != null)
            {
                // Hover tooltips on the three custom tile kinds; the native
                // facility tile's tips remain the source for delay/corner/offset.
                Type tileTipType = Type.GetType("BlueprintPlus.UI.TileTip, BlueprintPlus");
                object TipField(RectTransform rt, string field)
                {
                    if (tileTipType == null || rt == null) return null;
                    Component c = rt.GetComponent(tileTipType);
                    if (c == null) return null;
                    return tileTipType.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(c);
                }
                T ActiveTip<T>() where T : MonoBehaviour =>
                    Resources.FindObjectsOfTypeAll<T>().FirstOrDefault(t => t != null && t.isActiveAndEnabled);
                void PointerEnter(GameObject go) =>
                    ExecuteEvents.Execute(go, new PointerEventData(EventSystem.current), ExecuteEvents.pointerEnterHandler);
                void PointerExit(GameObject go) =>
                    ExecuteEvents.Execute(go, new PointerEventData(EventSystem.current), ExecuteEvents.pointerExitHandler);

                UIBlueprintComponentItem nativeTipItem = inspector.GetComponentsInChildren<UIBlueprintComponentItem>(true)
                    .FirstOrDefault(i => i != null && i.button != null && i.button.tips.corner != 0);
                UIButton.TipSettings nativeTips = nativeTipItem != null ? nativeTipItem.button.tips : default;
                RectTransform recipeRect = recipeButtons.Select(b => (RectTransform)b.transform)
                    .FirstOrDefault(t => (TipField(t, "_kind")?.ToString() ?? "") == "Recipe");
                RectTransform placeholderRect = recipeButtons.Select(b => (RectTransform)b.transform)
                    .FirstOrDefault(t => (TipField(t, "_kind")?.ToString() ?? "") == "Simple");
                bool settingsOk = nativeTipItem != null && recipeRect != null && tileTipType != null && nativeTips.corner != 0 &&
                    Mathf.Abs(Convert.ToSingle(TipField(recipeRect, "_delay") ?? -1f) - nativeTips.delay) < .001f &&
                    Convert.ToInt32(TipField(recipeRect, "_corner") ?? -1) == nativeTips.corner &&
                    (Vector2)(TipField(recipeRect, "_offset") ?? Vector2.zero) == nativeTips.offset &&
                    Convert.ToBoolean(TipField(recipeRect, "_topLevel") ?? false) == nativeTips.topLevel &&
                    Convert.ToInt32(TipField(recipeRect, "_level") ?? -1) == nativeTips.level;
                Check("quick inspector tooltip settings inherit native facility tips", settingsOk,
                    $"native delay={nativeTips.delay} corner={nativeTips.corner} offset={nativeTips.offset} level={nativeTips.level} " +
                    $"ours delay={TipField(recipeRect, "_delay")} corner={TipField(recipeRect, "_corner")} offset={TipField(recipeRect, "_offset")} level={TipField(recipeRect, "_level")}");

                bool recipeTipShown = false, recipeTipCleared = true;
                UIItemTip recipeTip = null;
                string recipeDetail = "no tip";
                if (recipeRect != null)
                {
                    scroll.verticalNormalizedPosition = 1f;
                    yield return 6;
                    PointerEnter(recipeRect.gameObject);
                    yield return 60;
                    recipeTip = ActiveTip<UIItemTip>();
                    recipeTipShown = recipeTip != null && recipeTip.showingItemId == -assemblerRecipe.ID &&
                        recipeTip.recipeEntry != null && recipeTip.recipeEntry.gameObject.activeInHierarchy &&
                        !string.IsNullOrEmpty(recipeTip.nameText.text) &&
                        recipeTip.propsText.text.Contains("制造于") && !string.IsNullOrEmpty(recipeTip.valuesText.text);
                    if (recipeTip != null)
                        recipeDetail = $"tip={recipeTip.showingItemId} entry={recipeTip.recipeEntry != null} values={recipeTip.valuesText.text.Length}";
                    if (recipeTipShown)
                    {
                        ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "blueprint-browser-inspector-tooltip.png"));
                        yield return 4;
                    }
                    PointerExit(recipeRect.gameObject);
                    yield return 4;
                    recipeTipCleared = recipeTip == null || !recipeTip.gameObject.activeInHierarchy;
                }
                Check("quick inspector recipe tile shows the native recipe tooltip", recipeTipShown,
                    $"{recipeDetail} expected={-assemblerRecipe.ID}");

                bool placeholderShown = false, placeholderCleared = true;
                UIButtonTip placeholderTip = null;
                string placeholderDetail = "no tip";
                if (placeholderRect != null)
                {
                    PointerEnter(placeholderRect.gameObject);
                    yield return 60;
                    placeholderTip = ActiveTip<UIButtonTip>();
                    placeholderShown = placeholderTip != null && placeholderTip.titleComp.text == "选择配方" &&
                        placeholderTip.subTextComp.text == "左键点击更改配方";
                    if (placeholderTip != null)
                        placeholderDetail = $"title={placeholderTip.titleComp.text} body={placeholderTip.subTextComp.text}";
                    PointerExit(placeholderRect.gameObject);
                    yield return 4;
                    placeholderCleared = placeholderTip == null || !placeholderTip.gameObject.activeInHierarchy;
                }
                Check("quick inspector placeholder recipe tile shows a simple hint", placeholderShown,
                    placeholderDetail);

                // Bring the logistics rows and belt markers into the viewport for
                // real pointer-hit evidence and readable screenshots.
                scroll.verticalNormalizedPosition = 0f;
                yield return 6;
                RectTransform logisticsRect = logisticsButtons.Select(b => (RectTransform)b.transform)
                    .FirstOrDefault(t => (TipField(t, "_kind")?.ToString() ?? "") == "Item");
                bool logisticsTipShown = false, logisticsTipCleared = true;
                UIItemTip logisticsTip = null;
                string logisticsDetail = "no tip";
                if (logisticsRect != null)
                {
                    Text limitText = logisticsRect.Find("item-limit")?.GetComponent<Text>();
                    Text limitCaption = logisticsRect.Find("item-limit-caption")?.GetComponent<Text>();
                    bool limitOk = limitText != null && limitText.text == "10000" &&
                        limitText.alignment == TextAnchor.MiddleRight && limitText.fontSize == 16 &&
                        limitCaption != null && limitCaption.text == "上限" && limitCaption.fontSize == 12;
                    PointerEnter(logisticsRect.gameObject);
                    yield return 60;
                    logisticsTip = ActiveTip<UIItemTip>();
                    logisticsTipShown = limitOk && logisticsTip != null && logisticsTip.showingItemId == 1101 &&
                        !string.IsNullOrEmpty(logisticsTip.valuesText.text);
                    if (logisticsTip != null)
                        logisticsDetail = $"tip={logisticsTip.showingItemId} values={logisticsTip.valuesText.text.Length} limit={(limitText != null ? limitText.text : "missing")}";
                    if (logisticsTipShown)
                    {
                        ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "blueprint-browser-inspector-logistics-tooltip.png"));
                        yield return 4;
                    }
                    PointerExit(logisticsRect.gameObject);
                    yield return 4;
                    logisticsTipCleared = logisticsTip == null || !logisticsTip.gameObject.activeInHierarchy;
                }
                Check("quick inspector logistics row shows its item tooltip and slot limit", logisticsTipShown,
                    logisticsDetail);

                RectTransform hintRect = hintButtons.Length > 0 ? (RectTransform)hintButtons[0].transform : null;
                bool generalTipShown = false, generalTipCleared = true;
                UIButtonTip generalTip = null;
                string generalDetail = "no tip";
                if (hintRect != null)
                {
                    PointerEnter(hintRect.gameObject);
                    yield return 60;
                    generalTip = ActiveTip<UIButtonTip>();
                    generalTipShown = generalTip != null && generalTip.titleComp.text == signal.name &&
                        (string.IsNullOrEmpty(signal.description) || generalTip.subTextComp.text == signal.description);
                    if (generalTip != null)
                        generalDetail = $"title={generalTip.titleComp.text} expected={signal.name} body={generalTip.subTextComp.text.Length}";
                    PointerExit(hintRect.gameObject);
                    yield return 4;
                    generalTipCleared = generalTip == null || !generalTip.gameObject.activeInHierarchy;
                }
                Check("quick inspector belt marker shows a simple tooltip for general signals", generalTipShown,
                    generalDetail);

                TechProto longTech = LDB.techs != null
                    ? LDB.techs.dataArray.FirstOrDefault(t => t != null && t.ID > 0 && t.Published && !t.IsObsolete &&
                        !string.IsNullOrEmpty(t.description) && t.description.Length > 18)
                    : null;
                bool techSignalShown = false, techSignalCleared = true, techTipInside = false;
                UIButtonTip techSignalTip = null;
                string techSignalDetail = "no tech";
                if (hintRect != null && longTech != null)
                {
                    int[] p = beltBuilding.parameters;
                    p[0] = 40000 + longTech.ID;
                    p[1] = 1;
                    inspector.Refresh(false, true, false);
                    yield return 8;
                    PointerEnter(hintRect.gameObject);
                    yield return 60;
                    techSignalTip = ActiveTip<UIButtonTip>();
                    if (techSignalTip != null)
                    {
                        Rect tipRect = ScreenBounds(techSignalTip.trans);
                        techTipInside = tipRect.xMin >= -1f && tipRect.yMin >= -1f &&
                            tipRect.xMax <= Screen.width + 1f && tipRect.yMax <= Screen.height + 1f;
                        techSignalDetail = $"title={techSignalTip.titleComp.text} expected={longTech.name} " +
                            $"body={techSignalTip.subTextComp.text.Length} rect={tipRect} screen={Screen.width}x{Screen.height}";
                    }
                    techSignalShown = techSignalTip != null && techSignalTip.titleComp.text == longTech.name &&
                        techSignalTip.subTextComp.text == longTech.description && techTipInside;
                    if (techSignalShown)
                    {
                        ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "blueprint-browser-inspector-hint-tooltip.png"));
                        yield return 4;
                    }
                    PointerExit(hintRect.gameObject);
                    yield return 4;
                    techSignalCleared = techSignalTip == null || !techSignalTip.gameObject.activeInHierarchy;
                }
                Check("quick inspector belt marker shows a wrapped simple tooltip for tech signals", techSignalShown,
                    techSignalDetail);

                bool itemSignalShown = false, itemSignalCleared = true;
                UIItemTip itemSignalTip = null;
                string itemSignalDetail = "no tip";
                if (hintRect != null)
                {
                    int[] p = beltBuilding.parameters;
                    p[0] = 1001;
                    p[1] = 1;
                    inspector.Refresh(false, true, false);
                    yield return 8;
                    PointerEnter(hintRect.gameObject);
                    yield return 60;
                    itemSignalTip = ActiveTip<UIItemTip>();
                    itemSignalShown = itemSignalTip != null && itemSignalTip.showingItemId == 1001 &&
                        itemSignalTip.nameText.text == LDB.items.Select(1001).name;
                    if (itemSignalTip != null)
                        itemSignalDetail = $"tip={itemSignalTip.showingItemId} name={itemSignalTip.nameText.text}";
                    PointerExit(hintRect.gameObject);
                    yield return 4;
                    itemSignalCleared = itemSignalTip == null || !itemSignalTip.gameObject.activeInHierarchy;
                }
                Check("quick inspector belt marker shows the item tooltip for item signals", itemSignalShown,
                    itemSignalDetail);

                bool recipeSignalShown = false, recipeSignalCleared = true;
                UIItemTip recipeSignalTip = null;
                string recipeSignalDetail = "no tip";
                if (hintRect != null)
                {
                    int[] p = beltBuilding.parameters;
                    p[0] = 20000 + assemblerRecipe.ID;
                    p[1] = 1;
                    inspector.Refresh(false, true, false);
                    yield return 8;
                    PointerEnter(hintRect.gameObject);
                    yield return 60;
                    recipeSignalTip = ActiveTip<UIItemTip>();
                    recipeSignalShown = recipeSignalTip != null && recipeSignalTip.showingItemId == -assemblerRecipe.ID &&
                        recipeSignalTip.recipeEntry != null && recipeSignalTip.recipeEntry.gameObject.activeInHierarchy;
                    if (recipeSignalTip != null)
                        recipeSignalDetail = $"tip={recipeSignalTip.showingItemId} entry={recipeSignalTip.recipeEntry != null}";
                    PointerExit(hintRect.gameObject);
                    yield return 4;
                    recipeSignalCleared = recipeSignalTip == null || !recipeSignalTip.gameObject.activeInHierarchy;
                    if (oldBeltParameters != null && oldBeltParameters.Length >= 2)
                    {
                        oldBeltParameters[0] = oldSignal;
                        oldBeltParameters[1] = oldHintCount;
                    }
                    beltBuilding.parameters = oldBeltParameters;
                    inspector.Refresh(false, true, false);
                    yield return 4;
                }
                Check("quick inspector belt marker shows the recipe tooltip for recipe signals", recipeSignalShown,
                    $"{recipeSignalDetail} expected={-assemblerRecipe.ID}");
                Check("quick inspector tile tooltips clear on pointer exit",
                    recipeTipCleared && placeholderCleared && logisticsTipCleared && generalTipCleared && techSignalCleared &&
                    itemSignalCleared && recipeSignalCleared,
                    $"recipe={recipeTipCleared} placeholder={placeholderCleared} logistics={logisticsTipCleared} general={generalTipCleared} tech={techSignalCleared} item={itemSignalCleared} recipeSignal={recipeSignalCleared}");
            }
            if (combinedFixture && beltBuilding != null)
            {
                if (oldBeltParameters != null && oldBeltParameters.Length >= 2)
                {
                    oldBeltParameters[0] = oldSignal;
                    oldBeltParameters[1] = oldHintCount;
                }
                beltBuilding.parameters = oldBeltParameters;
                inspector.blueprint.buildings = originalBuildings;
                inspector.Refresh(false, true, false);
                yield return 4;
            }

            string oldFields = inspector.blueprint.externalFields;
            try
            {
                inspector.blueprint.externalFields = string.Concat(Enumerable.Range(1, 16).Select(i => $"FooterProbe{i}:sample;"));
                inspector.Refresh(false, true, false);
                scroll.verticalNormalizedPosition = 1;
                yield return 5;
                float before = scroll.content.anchoredPosition.y;
                bool routed = QuickWheelDown(scroll, ScreenBounds(scroll.viewport).center);
                yield return 4;
                float after = scroll.content.anchoredPosition.y;
                bool hitAfter = buttons.All(b => Hits(b, .5f, .88f));
                Check("quick footer body scrolls and the upper buttons are reachable afterward", routed && after > before + .1f && hitAfter,
                    $"routed={routed} scroll={before}->{after} topReachable={hitAfter}");
            }
            finally
            {
                inspector.blueprint.externalFields = oldFields;
                inspector.Refresh(false, true, false);
            }
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "blueprint-browser-footer.png"));
            yield return 4;

            var stationProto = LDB.items.Select(2104);
            if (stationProto == null || stationProto.prefabDesc == null || !stationProto.prefabDesc.isStellarStation)
                stationProto = LDB.items.dataArray.FirstOrDefault(p => p != null && p.prefabDesc != null && p.prefabDesc.isStation &&
                    p.prefabDesc.isStellarStation && !p.prefabDesc.isCollectStation);
            if (stationProto == null) throw new InvalidOperationException("No stellar station proto for footer fixture");
            var station = BlueprintData.CreateNew();
            station.dragBoxSize_x = 4;
            station.dragBoxSize_y = 4;
            station.shortDesc = "Footer station";
            station.desc = "footer station fixture";
            station.buildings = new[]
            {
                new BlueprintBuilding
                {
                    index = 0, areaIndex = 0, itemId = (short)stationProto.ID, modelIndex = 0,
                    localOffset_x = 0, localOffset_y = 0, localOffset_z = 0, yaw = 0,
                    parameters = new int[2048]
                }
            };
            station.buildings[0].parameters[0] = 1101;
            station.buildings[0].parameters[1] = (int)ELogisticStorage.Demand;
            station.buildings[0].parameters[2] = (int)ELogisticStorage.Demand;
            station.buildings[0].parameters[3] = 10000;
            station.buildings[0].parameters[6] = 1104;
            station.buildings[0].parameters[7] = (int)ELogisticStorage.Demand;
            station.buildings[0].parameters[8] = (int)ELogisticStorage.Demand;
            station.buildings[0].parameters[9] = 0;
            stationBytes = Encoding.UTF8.GetBytes(station.ToBase64String());
            if (stationBytes.Length == 0) throw new InvalidDataException("Station fixture failed to serialize");
            CreateQuickSample(stationPath, stationBytes);
            browser.SetCurrentDirectory(library);
            yield return 6;
            QuickClick(QuickLibraryCard(browser, stationPath), nativeSelection: true);
            yield return 10;

            var logisticsRoot = inspector.GetComponentsInChildren<RectTransform>(true).FirstOrDefault(t => t.name == "BpLogisticsPanel");
            var tiles = inspector.GetComponentsInChildren<RectTransform>(true)
                .Where(t => t.name == "logistics-tile" && t.gameObject.activeInHierarchy).ToArray();
            string[] localLabels = tiles.Select(t => t.Find("local-setting")?.GetComponent<Text>()?.text ?? "").ToArray();
            string[] remoteLabels = tiles.Select(t => t.Find("remote-setting")?.GetComponent<Text>()?.text ?? "").ToArray();
            bool stationRows = inspector.blueprint != null && inspector.blueprint.buildings != null &&
                inspector.blueprint.buildings.Length == 1 && inspector.blueprint.buildings[0].itemId == stationProto.ID &&
                logisticsRoot != null && logisticsRoot.gameObject.activeInHierarchy && tiles.Length > 0 &&
                localLabels.Contains("本地需求") && remoteLabels.Contains("星际需求");
            Check("quick footer station fixture exposes native logistics rows", stationRows,
                $"proto={stationProto.ID}/{stationProto.name} tiles={tiles.Length} local={string.Join("|", localLabels)} remote={string.Join("|", remoteLabels)}");
            string[] limitLabels = tiles.Select(t => t.Find("item-limit")?.GetComponent<Text>()?.text ?? "").ToArray();
            bool stationLimits = tiles.Length == 2 && limitLabels.Contains("10000") && limitLabels.Contains("0") &&
                tiles.All(t => t.Find("item-limit")?.GetComponent<Text>()?.alignment == TextAnchor.MiddleRight);
            Check("quick logistics rows show blueprint slot limits including zero", stationLimits,
                $"limits={string.Join("|", limitLabels)}");

            scroll.verticalNormalizedPosition = 0f;
            yield return 6;
            if (tiles.Length > 0)
            {
                // Bring the lowest logistics row to the viewport bottom: the same
                // adjacency as the reported footer overlap, without touching the files.
                var lowestTile = tiles.OrderBy(t => ScreenBounds(t).yMin).First();
                Rect tileBefore = ScreenBounds(lowestTile);
                Rect viewportBefore = ScreenBounds(scroll.viewport);
                float maxOffset = Mathf.Max(0f, scroll.content.rect.height - scroll.viewport.rect.height);
                float targetOffset = Mathf.Clamp(scroll.content.anchoredPosition.y - (tileBefore.yMin - viewportBefore.yMin), 0f, maxOffset);
                scroll.content.anchoredPosition = new Vector2(scroll.content.anchoredPosition.x, targetOffset);
                yield return 6;
            }
            Rect stationViewport = ScreenBounds(scroll.viewport);
            float stationButtonTop = buttons.Max(b => ScreenBounds((RectTransform)b.transform).yMax);
            bool tilesAboveFooter = tiles.Length > 0 && tiles.All(t => ScreenBounds(t).yMin >= stationViewport.yMin - 1f);
            bool stationClip = HasClip() && stationViewport.yMin > stationButtonTop + .5f;
            Check("quick footer station logistics content is clipped above the native buttons", stationRows && stationClip && tilesAboveFooter,
                $"viewport={stationViewport} buttonTop={stationButtonTop} tiles={string.Join("/", tiles.Select(t => ScreenBounds(t).yMin))} clip={HasClip()}");
            bool stationHits = buttons.All(AllNine);
            Check("quick footer station rows do not intercept any native button samples", stationRows && stationHits,
                $"delete={AllNine(inspector.deleteButton)} save={AllNine(inspector.saveChangesButton)}");
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "blueprint-browser-footer-logistics.png"));
            yield return 4;

            foreach (int frames in InspectorLayoutChecks(inspector, stationPath, stationProto)) yield return frames;

            Check("quick footer raycasts leave both private blueprint files byte-identical", File.ReadAllBytes(pathA).SequenceEqual(belt) &&
                File.ReadAllBytes(pathB).SequenceEqual(pole) && File.ReadAllBytes(stationPath).SequenceEqual(stationBytes));
        }
        finally
        {
            if (browser.active) browser._Close();
            browser.openPath = oldPath;
            UICanvasScalerHandler.uiLayoutHeight = layout;
            if (stationBytes != null && File.Exists(stationPath) && SampleMatches(stationPath, stationBytes))
            {
                try { File.Delete(stationPath); }
                catch (Exception e) { Log("footer station cleanup failed: " + e.Message); }
            }
        }
        yield return 4;
    }

    // A UI sample, not a buildable factory. Only the in-memory selection changes;
    // no library writes, real blueprint lookup, clipboard, or factory placement.
    private static BlueprintData InspectorLayoutSample(ItemProto station)
    {
        BlueprintData bp = BlueprintData.CreateNew();
        bp.dragBoxSize_x = bp.areas[0].width = 221;
        bp.dragBoxSize_y = bp.areas[0].height = 24;
        bp.shortDesc = "2160 蓝带 · 布局示例";
        bp.author = "检查器测试";
        bp.customVersion = "1.0";
        bp.desc = "三座星际物流站，十一组货槽。\n蓝色传送带，二十种物料标记。\n仅用于检查界面布局。";
        bp.layout = EIconLayout.TwoIcon46;
        bp.icon0 = 2003;
        bp.icon1 = station.ID;
        var buildings = new List<BlueprintBuilding>();
        BlueprintBuilding Add(int itemId, params int[] parameters)
        {
            var entry = new BlueprintBuilding
            {
                index = buildings.Count, localOffset_x = buildings.Count, localOffset_x2 = buildings.Count,
                itemId = (short)itemId, modelIndex = (short)LDB.items.Select(itemId).ModelIndex, parameters = parameters
            };
            buildings.Add(entry);
            return entry;
        }

        int[] items = { 1001, 1002, 1006, 1011, 1101, 2003, 1201, 1202, 1003, 1004, 1005 };
        int slots = station.prefabDesc.stationMaxItemKinds;
        for (int i = 0; i < items.Length; i++)
        {
            int slot = i % slots * 6;
            if (slot == 0) Add(station.ID, new int[2048]);
            int[] parameters = buildings[buildings.Count - 1].parameters;
            parameters[slot] = items[i];
            parameters[slot + 1] = (int)(i == 8 ? ELogisticStorage.Supply : i == 9 ? ELogisticStorage.Demand : ELogisticStorage.None);
            parameters[slot + 2] = (int)(i == 5 || i == 6 ? ELogisticStorage.Supply : i == 9 ? ELogisticStorage.None : ELogisticStorage.Demand);
            parameters[slot + 3] = i == 7 ? 1000 : 20000;
        }
        foreach (int id in new[] { 2302, 2303 })
        {
            ERecipeType kind = LDB.items.Select(id).prefabDesc.assemblerRecipeType;
            foreach (var recipe in LDB.recipes.dataArray.Where(r => r != null && r.Type == kind && r.iconSprite != null).Take(id == 2302 ? 4 : 9))
                Add(id).recipeId = recipe.ID;
        }
        foreach (int signal in new[] { 1001, 1002, 1006, 1011, 1101, 1102, 1104, 1103, 1202, 1201,
                                      1203, 1204, 1205, 2001, 2002, 1123, 2003, 1209, 1301, 1107 })
            Add(2003, signal, 0);
        foreach (int id in new[] { 2013, 2201, 2101, 2202 }) Add(id);
        bp.buildings = buildings.ToArray();
        return bp;
    }

    private IEnumerable<int> InspectorLayoutChecks(UIBlueprintInspector inspector, string privatePath, ItemProto station)
    {
        ScrollRect scroll = inspector.inspectorScroll;
        RectTransform pane = scroll.content;
        RectTransform Node(string path) => (RectTransform)pane.Find(path);
        bool Visible(RectTransform rt) => rt != null && rt.gameObject.activeInHierarchy && Within(ScreenBounds(rt), ScreenBounds(scroll.viewport));
        bool TopHit(RectTransform rt) => CanClick(rt, QuickRay(ScreenBounds(rt).center));
        bool Hit(RectTransform rt) => Visible(rt) && TopHit(rt);
        void ScrollTo(float offset)
        {
            scroll.StopMovement();
            scroll.content.anchoredPosition = new Vector2(0, Mathf.Clamp(offset, 0, pane.rect.height - scroll.viewport.rect.height));
        }
        var cfg = ModType(ModAssembly(), "BlueprintPlus.Config.ModConfig");
        bool collapsed = ConfigBoolValue(cfg, "CollapseKeyHints");
        BlueprintData previous = inspector.blueprint;
        var sample = InspectorLayoutSample(station);
        try
        {
            SetConfigBoolValue(cfg, "CollapseKeyHints", false);
            inspector.SetBlueprint(sample, privatePath);
            // Observe the first frame, not the settled state after the hover
            // fade. New tiles used to flash for the first 0.3 s.
            var fresh = pane.GetComponentsInChildren<Button>().Where(b => b.name == "recipe-tile" ||
                b.name == "logistics-tile" || b.name == "hint-tile").ToArray();
            float maxAlpha = fresh.Length == 0 ? -1f : fresh.Max(b => b.targetGraphic.canvasRenderer.GetColor().a);
            Check("quick inspector newly created tiles start transparent", fresh.Length == 44 && maxAlpha >= 0 && maxAlpha <= .001f,
                $"tiles={fresh.Length} maxAlpha={maxAlpha:F3}");
            yield return 10;
            Graphic[] Skins() => inspector.GetComponentsInChildren<Graphic>(true)
                .Where(g => g.name.StartsWith("bpto-style-", StringComparison.Ordinal)).ToArray();
            int before = Skins().Length;
            inspector.Refresh(false, true, true);
            ScrollTo(0);
            yield return 8;
            Graphic[] skins = Skins();
            bool PassiveLine(Graphic g) => g.name == "bpto-style-divider" && !g.raycastTarget &&
                g.color.a > 0 && g.color.a <= .10f && Mathf.Min(g.rectTransform.rect.width, g.rectTransform.rect.height) <= 1f;
            var views = Resources.FindObjectsOfTypeAll<UIBlueprintInspector>()
                .Where(v => v.inspectorScroll != null && v.inspectorScroll.name == "BlueprintPlus-panel-scroll").ToArray();
            Check("quick inspector refresh leaves only passive thin dividers", before == skins.Length &&
                skins.Length == 8 && skins.All(PassiveLine) && views.Contains(inspector) &&
                views.All(v => v.GetComponentsInChildren<Graphic>(true)
                    .Where(g => g.name.StartsWith("bpto-style-", StringComparison.Ordinal)).All(PassiveLine)),
                $"graphics={before}->{skins.Length} inspectors={views.Length} unexpected={string.Join(",", skins.Where(g => !PassiveLine(g)).Select(g => g.name))}");
            var stock = inspector.rectTrans.parent.Find("inspector-group-bg")?.GetComponent<Image>();
            Check("quick inspector browser keeps its native translucent backing", stock != null && stock.isActiveAndEnabled &&
                stock.color.a > .1f && stock.color.a < .95f && !inspector.rectTrans.Find("bpto-style-panel"),
                $"native background={stock?.name} tint={stock?.color}");
            var size = Node("BpSizePanel/body");
            var sizePanel = Node("BpSizePanel");
            var width = (RectTransform)size.Find("width-input");
            var height = (RectTransform)size.Find("height-input");
            var anchors = Enumerable.Range(0, 9).Select(i => (RectTransform)size.Find("anchor-" + i)).ToArray();
            var fields = new[] { inspector.savePathInput, inspector.shortTextInput, inspector.authorTextInput,
                inspector.customVersionTextInput, inspector.descTextInput, width.GetComponent<InputField>(), height.GetComponent<InputField>() };
            bool FieldHit(InputField field)
            {
                var rect = (RectTransform)field.transform;
                var hit = QuickRay(ScreenBounds(rect).center).pointerEnter;
                return hit != null && (hit.transform == rect || hit.transform.IsChildOf(rect));
            }
            bool NativeField(InputField field) => field.GetComponent<Image>() != null &&
                field.transform.parent.Find("bpto-style-field") == null &&
                (field.transform.IsChildOf(size) || FieldHit(field));
            Check("quick inspector native fields retain their original hit targets", fields.All(NativeField) &&
                width.GetComponent<Image>().sprite == inspector.savePathInput.GetComponent<Image>().sprite &&
                height.GetComponent<Image>().sprite == inspector.savePathInput.GetComponent<Image>().sprite,
                string.Join(";", fields.Select(f => f.name + "=" + NativeField(f))));
            Check("quick inspector width and height share a compact column", Close(size.rect.height, 96) &&
                new[] { width, height }.All(rt => Close(rt.anchoredPosition.x, 58) && rt.rect.size == new Vector2(120, 26)) &&
                width.GetComponent<InputField>().text == "221" && height.GetComponent<InputField>().text == "24" &&
                ScreenBounds(height).yMax < ScreenBounds(width).yMin,
                $"body={size.rect} width={ScreenBounds(width)} height={ScreenBounds(height)}");
            Check("quick inspector anchor grid preserves nine distinct targets", anchors.Select((rt, i) =>
                rt.anchoredPosition == new Vector2(280 + i % 3 * 31, -2 - i / 3 * 31) && rt.rect.size == new Vector2(26, 26) &&
                Within(ScreenBounds(rt), ScreenBounds(size)) && rt.GetComponent<Button>().interactable == (i % 2 == 0)).All(ok => ok),
                $"first={anchors[0].anchoredPosition} last={anchors[8].anchoredPosition}");
            int facilityCount = inspector.group2.GetComponentsInChildren<UIBlueprintComponentItem>().Count(t => t.itemId > 0);
            var recipes = Node("BpRecipePanel/body").GetComponentsInChildren<Button>().Where(b => b.name == "recipe-tile").ToArray();
            var orderedSections = new[] { Node("group-1"), Node("group-2"), Node("BpRecipePanel"), Node("BpHintsPanel"),
                Node("BpLogisticsPanel"), sizePanel, Node("BpKeyHintsPanel"), Node("group-3") };
            var tops = orderedSections.Select(t => ScreenBounds(t).yMax).ToArray();
            bool ordered = Enumerable.Range(0, tops.Length - 1).All(i => tops[i] > tops[i + 1] + 1f);
            Check("quick inspector sections follow the confirmed order", ordered && Visible((RectTransform)inspector.descTextInput.transform),
                string.Join(" > ", orderedSections.Select(t => t.name + "@" + ScreenBounds(t).yMax.ToString("F1"))));
            Check("quick inspector first page shows eight facilities and a full recipe row", facilityCount == 8 && recipes.Length > 8 &&
                recipes.Take(8).All(b => Hit((RectTransform)b.transform)) && Visible((RectTransform)inspector.descTextInput.transform) &&
                Hit(Node("BpRecipePanel/BpRecipeHeader")),
                $"facilities={facilityCount} recipes={recipes.Length} viewport={ScreenBounds(scroll.viewport)}");
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "blueprint-browser-layout-top.png"));
            yield return 4;

            var logistics = Node("BpLogisticsPanel");
            var markersPanel = Node("BpHintsPanel");
            var rows = logistics.GetComponentsInChildren<RectTransform>().Where(t => t.name == "logistics-tile").ToArray();
            var markers = markersPanel.GetComponentsInChildren<RectTransform>().Where(t => t.name == "hint-tile").ToArray();
            ScrollTo(-markersPanel.anchoredPosition.y - 10);
            yield return 6;
            Check("quick inspector eleven two-column slots and twenty markers remain clickable", rows.Length == 11 &&
                rows.Select((t,i) => t.rect.size == new Vector2(184, 46) &&
                    t.anchoredPosition == new Vector2(12 + i % 2 * 184, -46 * (i / 2)) && Hit(t)).All(ok => ok) &&
                markers.Length == 20 && markers.All(t => Hit(t) && t.Find("icon").GetComponent<Image>().sprite != null),
                $"slots={rows.Length} markers={markers.Length} viewport={ScreenBounds(scroll.viewport)}");
            var modes = rows.SelectMany(t => new[] { t.Find("local-setting").GetComponent<Text>(), t.Find("remote-setting").GetComponent<Text>() }).ToArray();
            bool Matching(string suffix, Func<Color, bool> colour)
            {
                var matching = modes.Where(t => t.text.EndsWith(suffix, StringComparison.Ordinal)).ToArray();
                return matching.Any(t => t.text.StartsWith("本地")) && matching.Any(t => t.text.StartsWith("星际")) && matching.All(t => colour(t.color));
            }
            bool NativeColor(Color c, int r, int g, int b) =>
                Mathf.RoundToInt(c.r * 255f) == r && Mathf.RoundToInt(c.g * 255f) == g && Mathf.RoundToInt(c.b * 255f) == b;
            // Same serialized colours as the native UIStationStorage prefab fields.
            Check("quick inspector logistics modes use the original supply demand and storage base colours",
                Matching("供应", c => NativeColor(c, 0x3C, 0x8B, 0xA6)) &&
                Matching("需求", c => NativeColor(c, 0xE0, 0x8C, 0x5E)) &&
                Matching("仓储", c => NativeColor(c, 0xB2, 0xB2, 0xB2)),
                string.Join(";", modes.GroupBy(t => t.text).Select(g => g.Key + "=" + g.First().color)));
            var limits = rows.Select(t => t.Find("item-limit").GetComponent<Text>()).ToArray();
            var limitCaptions = rows.Select(t => t.Find("item-limit-caption").GetComponent<Text>()).ToArray();
            bool limitsOk = limits.Length == 11 && limitCaptions.Length == 11;
            float captionColumn = limitCaptions.Length > 0 ? limitCaptions[0].rectTransform.anchoredPosition.x : float.NaN;
            limitsOk &= limitCaptions.All(c => Close(c.rectTransform.anchoredPosition.x, captionColumn, .01f));
            for (int i = 0; i < limits.Length && limitsOk; i++)
            {
                Text t = limits[i], caption = limitCaptions[i];
                Rect digitRect = ScreenBounds(t.rectTransform), captionRect = ScreenBounds(caption.rectTransform);
                float scale = digitRect.width / t.rectTransform.rect.width;
                float digitLeft = digitRect.xMax - t.preferredWidth * scale;
                RectTransform row = rows[i];
                var modeBounds = new[] { row.Find("local-setting"), row.Find("remote-setting") }
                    .Select(n => ScreenBounds((RectTransform)n)).ToArray();
                Text localText = row.Find("local-setting").GetComponent<Text>();
                Text remoteText = row.Find("remote-setting").GetComponent<Text>();
                limitsOk &= t.text == (i == 7 ? "1000" : "20000") && t.fontSize == 16 && t.alignment == TextAnchor.MiddleRight &&
                    Mathf.Min(t.color.r, t.color.g, t.color.b) > .85f && t.preferredWidth <= t.rectTransform.rect.width + 1f &&
                    localText.preferredHeight <= 20f && remoteText.preferredHeight <= 20f &&
                    caption.text == "上限" && caption.fontSize == 12 && caption.alignment == TextAnchor.MiddleRight &&
                    caption.color.a > .55f && caption.color.a < .9f &&
                    modeBounds.Max(r => r.xMax) + 2f * scale <= captionRect.xMin + 1f &&
                    captionRect.xMax + 4f * scale <= digitLeft + 1f &&
                    Close(digitRect.center.y, captionRect.center.y, 1f);
            }
            Check("quick inspector every slot shows 16-point digits with a caption to their left", limitsOk,
                $"column={captionColumn:F1} " + string.Join("/", limits.Select(t => t.text)));
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "blueprint-browser-layout-logistics.png"));
            yield return 4;

            var keysRoot = Node("BpKeyHintsPanel/body");
            var header = Node("BpKeyHintsPanel/BpKeyHintsHeader");
            var share = new[] { inspector.copyButton, inspector.pasteButton, inspector.pasteOnlyFacilityButton };
            ScrollTo(-sizePanel.anchoredPosition.y - 10);
            yield return 6;
            Check("quick inspector size controls stay reachable after logistics", new[] { width, height }.All(rt =>
                    Visible(rt) && FieldHit(rt.GetComponent<InputField>())) &&
                anchors.Where((rt, i) => i % 2 == 0).All(rt => Hit(rt)) &&
                Hit(Node("BpSizePanel/BpSizeHeader")), $"size={ScreenBounds(sizePanel)}");
            var shortcutHeader = header.Find("title").GetComponent<Text>();
            Check("quick inspector renames the shortcut section", shortcutHeader.text == "快捷键说明",
                $"title={shortcutHeader.text}");
            RectTransform[] Ordered(string name) => keysRoot.GetComponentsInChildren<RectTransform>()
                .Where(t => t.name == name).OrderByDescending(t => LocalQuickBounds(t, keysRoot).center.y).ToArray();
            var keys = Ordered("key");
            var labels = Ordered("desc");
            Check("quick inspector fifteen unboxed shortcuts align with descriptions", keys.Length == 15 && labels.Length == 15 &&
                keysRoot.GetComponentsInChildren<Image>(true).All(PassiveLine) &&
                keys.Select((k,i) => Visible(k) && Visible(labels[i]) &&
                    Close(ScreenBounds(k).center.y, ScreenBounds(labels[i]).center.y, 1f) &&
                    ScreenBounds(k).xMax < ScreenBounds(labels[i]).xMin).All(ok => ok),
                $"keys={keys.Length} labels={labels.Length} dividers={Ordered("bpto-style-divider").Length}");
            var centers = keys.Select(t => LocalQuickBounds(t, keysRoot).center.y).ToArray();
            var pitches = centers.Zip(centers.Skip(1), (a,b) => a-b).ToArray();
            Check("quick inspector key rows leave two group breaks", pitches.Length == 14 && pitches.All(v => v >= 21.9f) &&
                pitches[5] >= 26.9f && pitches[11] >= 26.9f && pitches.Count(v => v >= 26.9f) == 2, string.Join(",", pitches.Select(v => v.ToString("F1"))));
            var footer = (RectTransform)keysRoot.Find("footer");
            Check("quick inspector share commands clear the key legend and fixed footer", Visible(footer) && share.All(b => Hit((RectTransform)b.transform)) &&
                ScreenBounds(footer).yMin > share.Max(b => ScreenBounds((RectTransform)b.transform).yMax) &&
                TopHit((RectTransform)inspector.deleteButton.transform) && TopHit((RectTransform)inspector.saveChangesButton.transform),
                $"legend={ScreenBounds(footer)} copy={ScreenBounds(inspector.copyBtnTrans)} viewport={ScreenBounds(scroll.viewport)}");
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "blueprint-browser-layout-keys.png"));
            yield return 4;

            float expandedHeight = pane.rect.height;
            QuickClick(header);
            yield return 8;
            bool compact = !keysRoot.gameObject.activeInHierarchy && ConfigBoolValue(cfg, "CollapseKeyHints") &&
                pane.rect.height < expandedHeight - 15 * 22 && Hit(header);
            if (compact) QuickClick(header);
            yield return 8;
            Check("quick inspector folding and reopening preserves keys and dividers", compact && keysRoot.gameObject.activeInHierarchy &&
                !ConfigBoolValue(cfg, "CollapseKeyHints") && Close(pane.rect.height, expandedHeight, .1f) &&
                Ordered("key").Length == 15 && Ordered("bpto-style-divider").Length == 2 && Skins().Length == before,
                $"collapsed={compact} heights={expandedHeight}->{pane.rect.height}");
        }
        finally
        {
            SetConfigBoolValue(cfg, "CollapseKeyHints", collapsed);
            inspector.SetBlueprint(previous, privatePath);
        }
        yield return 8;
        Check("quick inspector restores private selection and pooled rows", ReferenceEquals(inspector.blueprint, previous) &&
            ConfigBoolValue(cfg, "CollapseKeyHints") == collapsed &&
            pane.GetComponentsInChildren<RectTransform>().Count(t => t.name == "logistics-tile") == 2 &&
            !pane.GetComponentsInChildren<RectTransform>().Any(t => t.name == "hint-tile" || t.name == "recipe-tile"));
    }
}
