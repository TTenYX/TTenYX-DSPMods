using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace BlueprintPlus.LiveProbe
{
    public sealed partial class LiveProbePlugin
    {
        private const uint QuickV2Magic = 0x32534251u;
        private const string QuickTenShot = "quick-blueprint-10-rows-1200.png";

        private static Color32[] ReadQuickThumbnailFrame(string path, int width, int height)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!texture.LoadImage(File.ReadAllBytes(path), false) || texture.width != width || texture.height != height)
                    throw new IOException("Unreadable quick thumbnail control frame: " + path);
                return texture.GetPixels32();
            }
            finally { Destroy(texture); }
        }

        private static (int changed, int total) QuickThumbnailPixelDelta(Color32[] drawn, Color32[] hidden, Rect band, int width, int height)
        {
            int x0 = Mathf.Clamp(Mathf.CeilToInt(band.xMin), 0, width), x1 = Mathf.Clamp(Mathf.FloorToInt(band.xMax), 0, width);
            int y0 = Mathf.Clamp(Mathf.CeilToInt(band.yMin), 0, height), y1 = Mathf.Clamp(Mathf.FloorToInt(band.yMax), 0, height);
            int changed = 0, total = 0;
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    // Readback rows and ScreenBounds both use a bottom-left origin.
                    Color32 a = drawn[y * width + x], b = hidden[y * width + x];
                    if (Math.Abs(a.r - b.r) >= 40 || Math.Abs(a.g - b.g) >= 40 || Math.Abs(a.b - b.b) >= 40) changed++;
                    total++;
                }
            return (changed, total);
        }

        private IEnumerable<int> QuickThumbnailClipChecks(RectTransform partialSlot, RectTransform witnessSlot, Rect viewport, Rect frame)
        {
            const string hiddenShot = "quick-thumbnail-hidden-control.png"; // Private scratch, not a delivered screenshot.
            var thumb = partialSlot.GetComponentsInChildren<UIBlueprintFileItem>().Single();
            var witness = witnessSlot.GetComponentsInChildren<UIBlueprintFileItem>().Single();
            var stock = UIRoot.instance.uiGame.blueprintBrowser.fileItemPrefab;
            var icon = thumb.iconImage0;
            var art = ScreenBounds(thumb.bgImage.rectTransform);
            var iconArea = ScreenBounds(icon.rectTransform);
            bool straddles = art.yMin < viewport.yMax - 6 && art.yMax > viewport.yMax + 6 &&
                iconArea.yMin < viewport.yMax && iconArea.yMax > viewport.yMax;
            var graphics = thumb.GetComponentsInChildren<MaskableGraphic>().Where(g => g.isActiveAndEnabled).ToArray();
            bool nativeArt = SameQuickPath(thumb.fullPath, witness.fullPath) && thumb.bgImage.sprite == stock.fileSprite &&
                thumb.shortText.font == stock.shortText.font && icon.sprite && icon.sprite == witness.iconImage0.sprite &&
                icon.color == Color.white && icon.material.shader == stock.iconImage0.material.shader &&
                icon.canvasRenderer.GetMesh()?.vertexCount > 0;
            bool clipState = graphics.Contains(thumb.bgImage) && graphics.Contains(icon) && graphics.Contains(thumb.shortText) &&
                graphics.All(g => g.maskable && g.canvasRenderer.hasRectClipping) &&
                !thumb.bgImage.canvasRenderer.cull && !icon.canvasRenderer.cull;
            string state = string.Join(",", graphics.Select(g => $"{g.name}:{g.maskable}/{g.canvasRenderer.hasRectClipping}/{g.canvasRenderer.cull}"));

            int width = Screen.width, height = Screen.height;
            Color32[] drawn = ReadQuickThumbnailFrame(Path.Combine(_dir, QuickTenShot), width, height);
            // The controls, pane, camera and scroll stay put; hide only the leaking native clone.
            // Comparing two rendered frames catches shader leaks even if hasRectClipping says true.
            Color32[] hidden;
            try
            {
                thumb.gameObject.SetActive(false);
                yield return 3;
                foreach (int frames in QuickScreenshot(hiddenShot)) yield return frames;
                if (thumb.gameObject.activeSelf) throw new InvalidOperationException("The control thumbnail was reactivated before readback");
                hidden = ReadQuickThumbnailFrame(Path.Combine(_dir, hiddenShot), width, height);
            }
            finally { thumb.gameObject.SetActive(true); }
            yield return 3;

            // Use bands internal to the pane and separated by three pixels from the mask edge.
            // An obvious in-view delta is required so two untouched frames cannot give a false pass.
            float left = Mathf.Max(art.xMin + 5, viewport.xMin + 3), right = Mathf.Min(art.xMax - 5, viewport.xMax - 3);
            var above = Rect.MinMaxRect(left, viewport.yMax + 3, right, Mathf.Min(art.yMax - 3, frame.yMax - 4));
            var inside = Rect.MinMaxRect(left, Mathf.Max(art.yMin + 3, viewport.yMin + 3), right, viewport.yMax - 3);
            var outsideDiff = QuickThumbnailPixelDelta(drawn, hidden, above, width, height);
            var insideDiff = QuickThumbnailPixelDelta(drawn, hidden, inside, width, height);
            Check("quick scrolled native thumbnail is visibly clipped at the viewport without changing its icon shader",
                straddles && nativeArt && clipState && outsideDiff.total >= 256 && outsideDiff.changed <= 2 &&
                insideDiff.total >= 256 && insideDiff.changed * 4 >= insideDiff.total,
                $"slot={partialSlot.name} clipY={viewport.yMax:F1} art={art} icon={iconArea} native={nativeArt} renderers={state} " +
                $"outside={outsideDiff.changed}/{outsideDiff.total} inside={insideDiff.changed}/{insideDiff.total}");
        }

        private void QuickExtendedSnapshots(Type shelf, string a, string b)
        {
            int Capacity() => GetStatic<int>(shelf, "Capacity");
            int Revision() => GetStatic<int>(shelf, "Revision");
            string Slot(int i) => (string)StaticCall(shelf, "Get", i);
            bool Resize(int n) => (bool)StaticCall(shelf, "Resize", n);
            bool Set(int i, string value) => (bool)StaticCall(shelf, "Set", i, value);

            // Real mod save callbacks, with independently authored bytes and no save file.
            var paths = Enumerable.Range(0, 50).Select(i => i % 3 == 0 ? a : i % 3 == 1 ? b : null).ToArray();
            paths[49] = "星球/" + b;
            byte[] full = QuickBlock(QuickV2Magic, 50, paths);
            byte[] saved = ExportQuick(shelf);
            try
            {
                bool seeded = Resize(50);
                for (int i = 0; i < paths.Length; i++)
                    if (paths[i] != null) seeded &= Set(i, paths[i]);
                int revision = Revision();
                bool boundary = Slot(49) == paths[49] && Slot(50) == null && !Set(50, a) && !Resize(55) && Revision() == revision;
                Check("quick QBS2 export matches the independent 50-slot wire block and rejects slot 51 within five columns",
                    seeded && boundary && QuickState(shelf) == (10, 5, 2) && Capacity() == 50 && ExportQuick(shelf).SequenceEqual(full));

                StaticCall(shelf, "Reset");
                ImportQuick(shelf, full);
                Check("quick importing an independent QBS2 block restores all fifty indexed slots",
                    QuickState(shelf) == (10, 5, 2) && Capacity() == 50 && Enumerable.Range(0, 50).All(i => Slot(i) == paths[i]));

                bool shrank = Resize(5) && Slot(20) == null && Slot(49) == null;
                StaticCall(shelf, "BeforeSave");
                bool edited = Set(0, b);
                byte[] snapshot = ExportQuick(shelf);
                ImportQuick(shelf, snapshot);
                Check("quick a compact save retains hidden high bindings and the pre-save edit snapshot in QBS2",
                    shrank && edited && snapshot.SequenceEqual(QuickBlock(QuickV2Magic, 5, paths)) && Capacity() == 5 &&
                    Slot(0) == a && Slot(49) == null && Resize(50) && Enumerable.Range(0, 50).All(i => Slot(i) == paths[i]));

                var low = paths.Take(20).ToArray();
                ImportQuick(shelf, LegacyQuickBlock(20, low));
                bool legacy = Capacity() == 20 && ExportQuick(shelf).SequenceEqual(LegacyQuickBlock(20, low));
                Check("quick old-range data still exports byte-for-byte QBS1, but an empty high range at capacity 25 requires QBS2",
                    legacy && Resize(25) && Enumerable.Range(20, 5).All(i => Slot(i) == null) &&
                    ExportQuick(shelf).SequenceEqual(QuickBlock(QuickV2Magic, 25, low.Concat(new string[30]).ToArray())));

                ImportQuick(shelf, full);
                var corrupt = (byte[])full.Clone();
                corrupt[corrupt.Length - 1] ^= 0x80;
                ImportQuick(shelf, corrupt);
                Check("quick a QBS2 checksum failure resets every slot instead of leaking an old or partial binding",
                    QuickState(shelf) == (2, 5, 2) && Capacity() == 10 && Resize(50) && Enumerable.Range(0, 50).All(i => Slot(i) == null));
            }
            finally { ImportQuick(shelf, saved); }
        }

        private IEnumerable<int> QuickTenRowsChecks(Type feature, Type shelf, string a, string b)
        {
            var originalPosition = GetStatic<Vector2>(feature, "Position");
            byte[] saved = ExportQuick(shelf);
            int Capacity() => GetStatic<int>(shelf, "Capacity");
            int Revision() => GetStatic<int>(shelf, "Revision");
            string Slot(int i) => (string)StaticCall(shelf, "Get", i);
            bool Resize(int n) => (bool)StaticCall(shelf, "Resize", n);
            try
            {
                // Populate distinct corners of the new extent, and all five cards of the
                // tenth row for the bottom-scrolled evidence. Prepare data, not window state.
                if (!ConfigureQuick(shelf, 10, 5, 1)) throw new InvalidOperationException("Could not seed the 50-slot quick fixture");
                foreach (int i in new[] { 5, 12, 18, 24, 25, 31, 37, 43, 45, 46, 47, 48, 49 })
                {
                    string path = i % 2 == 0 ? a : b;
                    if (Slot(i) != path && !(bool)StaticCall(shelf, "Set", i, path))
                        throw new InvalidOperationException($"Could not seed quick slot {i}");
                }
                var seeded = Enumerable.Range(0, 50).Select(Slot).ToArray();
                LayOutQuick(feature, shelf, 1, 5, 1);
                var anchor = new Vector2(0, .9f);
                StaticCall(feature, "MoveTo", anchor.x, anchor.y);
                yield return 4;

                var root = QuickRoot();
                var viewport = QuickNode("QuickCardViewport");
                var content = QuickNode("QuickCardContent");
                var scroll = viewport.GetComponent<ScrollRect>();
                var mask = viewport.GetComponent<RectMask2D>();
                var track = root.Find("QuickCardScrollbar");
                var bar = track.GetComponent<Scrollbar>();
                var screen = new Rect(0, 0, Screen.width, Screen.height);
                var first = CaptureQuickHeader();
                var firstRow = QuickFirstRowBounds();
                float scale = first.frame.width / 596;
                bool RowState(int total, int display)
                {
                    var now = CaptureQuickHeader();
                    float bottom = Mathf.Max(screen.yMin, first.frame.yMax - scale * (196 + (display - 1) * 120));
                    return QuickState(shelf) == (total, 5, display) && QuickSettingsValues() == (total, 5, display) &&
                        Capacity() == total * 5 && ActiveQuickCards() == total * 5 &&
                        QuickSliderNumber(QuickSlider(QuickRows)) == total.ToString(System.Globalization.CultureInfo.InvariantCulture) &&
                        QuickSliderNumber(QuickSlider(QuickDisplayRows)) == display.ToString(System.Globalization.CultureInfo.InvariantCulture) &&
                        SameQuickHeader(first, now) && Close(now.frame.yMin, bottom, .5f) && Within(now.frame, screen);
                }

                QuickClick(QuickNode(QuickGear));
                yield return 4;
                bool rowSteps = RowState(1, 1);
                int revision = Revision();
                DragQuickSlider(QuickRows, 0);
                yield return 2;
                rowSteps &= RowState(1, 1) && Revision() == revision;
                for (int rows = 2; rows <= 10; rows++)
                {
                    DragQuickSlider(QuickRows, rows);
                    // The native event must commit both model and geometry this frame, before Update can refresh.
                    rowSteps &= RowState(rows, 1) && SameQuickRects(firstRow, QuickFirstRowBounds());
                    yield return 2;
                }
                revision = Revision();
                DragQuickSlider(QuickRows, 11);
                yield return 2;
                rowSteps &= RowState(10, 1) && Revision() == revision;
                if (Capacity() != 50) throw new InvalidOperationException($"Quick row slider stopped at {Capacity()} of 50 slots");

                bool displaySteps = RowState(10, 1);
                for (int display = 2; display <= 10; display++)
                {
                    DragQuickSlider(QuickDisplayRows, display);
                    displaySteps &= RowState(10, display) && SameQuickRects(firstRow, QuickFirstRowBounds());
                    yield return 2;
                }
                revision = Revision();
                DragQuickSlider(QuickDisplayRows, 11);
                displaySteps &= RowState(10, 10) && Revision() == revision;
                Check("quick display rows slider moves from one to ten independently of capacity and clamps at the screen edge", displaySteps);
                CloseQuickSettings();
                yield return 3;

                var slots = Enumerable.Range(0, 50).Select(QuickSlot).ToArray();
                bool grid = slots.Select((slot, i) => (slot, i)).All(entry =>
                {
                    var (slot, i) = entry;
                    Rect local = LocalQuickBounds(slot, content);
                    return slot.parent == content && slot.rect.size == new Vector2(100, 110) &&
                        Close(local.xMin - content.rect.xMin, 2 + i % 5 * 110, .1f) &&
                        Close(content.rect.yMax - local.yMax, 2 + i / 5 * 120, .1f);
                });
                Check("quick ten-row shelf lays out exactly fifty native-size cards in five fixed columns",
                    UICanvasScalerHandler.uiLayoutHeight == 1200 && ActiveQuickCards() == 50 && grid,
                    $"slots={ActiveQuickCards()} layout={QuickState(shelf)}");

                var expanded = CaptureQuickHeader();
                var clip = ScreenBounds(viewport);
                var last = slots[49];
                var lastBefore = ScreenBounds(last);
                bool linked = scroll && mask && bar && scroll.vertical && !scroll.horizontal && mask.isActiveAndEnabled &&
                    bar.isActiveAndEnabled && scroll.viewport == viewport && scroll.content == content && scroll.verticalScrollbar == bar;
                Check("quick ten-row shelf preserves the fixed header and clips only the overflow card area",
                    linked && Within(clip, expanded.frame) && Close(expanded.frame.yMin, screen.yMin, .5f) &&
                    Close(content.rect.height, 1194f, .1f) && content.rect.height > viewport.rect.height &&
                    scroll.verticalNormalizedPosition > .99f && lastBefore.yMax < clip.yMin && last.GetComponent<Image>().canvasRenderer.cull &&
                    !CanClick(last, QuickRay(lastBefore.center)) && !QuickHit(feature, lastBefore.center, 49),
                    $"frame={expanded.frame} clip={clip} last={lastBefore}");
                if (!linked) yield break;

                int steps = 0;
                while (scroll.verticalNormalizedPosition > .01f && steps < 40 && QuickWheelDown(scroll, firstRow[0].center))
                {
                    steps++;
                    yield return 1;
                }
                yield return 3;
                bool lastRow = Enumerable.Range(45, 5).All(i =>
                {
                    var slot = slots[i];
                    Rect area = ScreenBounds(slot);
                    return Slot(i) == seeded[i] && Within(area, clip) && !slot.GetComponent<Image>().canvasRenderer.cull &&
                        CanClick(slot, QuickRay(area.center)) && QuickHit(feature, area.center, i);
                });
                Check("quick Unity wheel events make every tenth-row card reachable while the header stays put",
                    steps > 0 && scroll.verticalNormalizedPosition < .01f && lastRow && SameQuickHeader(expanded, CaptureQuickHeader()) &&
                    !CanClick(slots[0], QuickRay(ScreenBounds(slots[0]).center)),
                    $"steps={steps} normalized={scroll.verticalNormalizedPosition:F3} last={ScreenBounds(last)}");
                foreach (int frames in QuickScreenshot(QuickTenShot)) yield return frames;
                foreach (int frames in QuickThumbnailClipChecks(slots[5], slots[45], clip, expanded.frame)) yield return frames;

                QuickClick(QuickNode(QuickGear));
                yield return 4;
                DragQuickSlider(QuickDisplayRows, 0);
                yield return 2;
                rowSteps &= RowState(10, 1);
                for (int rows = 9; rows >= 1; rows--)
                {
                    DragQuickSlider(QuickRows, rows);
                    rowSteps &= RowState(rows, 1);
                    yield return 2;
                }
                revision = Revision();
                DragQuickSlider(QuickRows, 0);
                Check("quick the native rows slider resizes one row at a time from one to ten and back without changing the display rows",
                    rowSteps && RowState(1, 1) && Revision() == revision && GetStatic<Vector2>(feature, "Position") == anchor);
                CloseQuickSettings();
                yield return 3;

                bool collapsed = Capacity() == 5 && !bar.gameObject.activeInHierarchy && !scroll.vertical &&
                    content.anchoredPosition.sqrMagnitude < .01f && Close(content.rect.height, viewport.rect.height, .1f) &&
                    SameQuickRects(firstRow, QuickFirstRowBounds()) && Enumerable.Range(5, 45).All(i => Slot(i) == null && !slots[i].gameObject.activeInHierarchy);
                bool expandedAgain = Resize(50);
                StaticCall(feature, "Refresh");
                yield return 3;
                Check("quick shrinking from ten rows clears scroll and re-expansion restores every binding unchanged",
                    collapsed && expandedAgain && Enumerable.Range(0, 50).All(i => Slot(i) == seeded[i]) &&
                    last.gameObject.activeInHierarchy && last.GetComponent<UIButton>().tips.tipText.Contains(seeded[49]) &&
                    scroll.verticalNormalizedPosition > .99f && SameQuickHeader(first, CaptureQuickHeader()),
                    $"collapsed={collapsed} expanded={expandedAgain} capacity={Capacity()}");
            }
            finally
            {
                if (QuickSettingsVisible()) CloseQuickSettings();
                ImportQuick(shelf, saved);
                StaticCall(feature, "Refresh");
                StaticCall(feature, "MoveTo", originalPosition.x, originalPosition.y);
            }
            yield return 3;
        }
    }
}
