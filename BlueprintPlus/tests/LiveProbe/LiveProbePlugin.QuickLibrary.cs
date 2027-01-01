using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BlueprintPlus.LiveProbe
{
    public sealed partial class LiveProbePlugin
    {
        private IEnumerable<int> QuickScreenshot(string name)
        {
            string shot = Path.Combine(_dir, name);
            ScreenCapture.CaptureScreenshot(shot);
            yield return 3;
            // A large PNG can exist before Unity has finished writing it.
            // Wait until the writer releases the file, then let the caller read it.
            bool ready = false;
            for (int i = 0; i < 300 && !ready; i++)
            {
                if (File.Exists(shot))
                {
                    try
                    {
                        using (var stream = new FileStream(shot, FileMode.Open, FileAccess.Read, FileShare.None))
                            ready = stream.Length > 0;
                    }
                    catch (IOException) { }
                }
                if (!ready) yield return 1;
            }
            if (!ready) throw new IOException("Missing or unreadable screenshot: " + shot);
        }

        private IEnumerable<int> QuickPinChecks(Type feature)
        {
            var pin = QuickNode("QuickPin");
            var art = BatchControl<Graphic>(pin, "tack");
            var button = pin.GetComponent<UIButton>();
            var pointer = QuickRay(ScreenBounds(pin).center);
            var title = QuickNode("QuickTitle").GetComponent<Text>();
            var titleArea = LocalQuickBounds(title.rectTransform, QuickRoot());
            var pinArea = LocalQuickBounds(pin, QuickRoot());
            bool Straight() => Quaternion.Angle(art.rectTransform.localRotation, Quaternion.identity) < .1f &&
                Quaternion.Angle(pin.localRotation, Quaternion.identity) < .1f;
            void Hover(bool entering)
            {
                if (entering) ExecuteEvents.Execute(pin.gameObject, pointer, ExecuteEvents.pointerEnterHandler);
                else ExecuteEvents.Execute(pin.gameObject, pointer, ExecuteEvents.pointerExitHandler);
            }
            bool Pinned() => GetStatic<bool>(feature, "Pinned");
            string Rgba(Color color) => ColorUtility.ToHtmlStringRGBA(color);

            Hover(false);
            yield return 10;
            Color idle = art.color;
            bool idleState = !button.highlighted && !Pinned() && Straight();
            Hover(true);
            yield return 10;
            Color hover = art.color;
            Check("quick PF tack is upright and brightens from grey-white without being pinned",
                idleState && !button.highlighted && !Pinned() && Straight() && CanClick(pin, pointer) &&
                pin.rect.size == new Vector2(22, 22) && art.rectTransform.rect.size == new Vector2(20, 20) &&
                pin.GetComponent<Image>().color.a == 0 && art.canvasRenderer.GetMesh()?.vertexCount > 0 &&
                idle.r > .97f && idle.g > .97f && idle.b > .97f && Close(idle.a, .53f, .02f) && hover.a > idle.a + .025f &&
                pinArea.xMin >= titleArea.xMin + title.preferredWidth && Close(pinArea.center.y, titleArea.center.y, .1f),
                $"idle={Rgba(idle)} hover={Rgba(hover)} pin={pinArea}");

            QuickClick(pin);
            yield return 10;
            Color goldHover = art.color;
            bool hoveredPinned = button.highlighted && Pinned() && Straight();
            Hover(false);
            yield return 10;
            Color goldIdle = art.color;
            Check("quick PF tack stays gold and upright both on and off hover when highlighted",
                hoveredPinned && button.highlighted && Pinned() && Straight() &&
                Close(goldIdle.r, 1, .01f) && Close(goldIdle.g, .78f, .02f) && Close(goldIdle.b, .38f, .02f) &&
                goldIdle.a > .98f && Rgba(goldIdle) == Rgba(goldHover),
                $"goldIdle={Rgba(goldIdle)} goldHover={Rgba(goldHover)} highlighted={button.highlighted}");
        }

        private static UIBlueprintFileItem QuickLibraryItem(UIBlueprintBrowser browser, string fullPath) =>
            browser.fileItems.Single(item => item.active && item.isActiveAndEnabled && !item.isDirectory && SameQuickPath(item.fullPath, fullPath));

        private static RectTransform QuickLibraryCard(UIBlueprintBrowser browser, string fullPath) =>
            (RectTransform)QuickLibraryItem(browser, fullPath).button.transform;

        private static RectTransform QuickLibraryMenu()
        {
            var menu = UIRoot.instance.genericMenuTransform.Find("BlueprintPlus.QuickLibraryContext") as RectTransform;
            return menu && menu.gameObject.activeInHierarchy ? menu : null;
        }

        private static RectTransform QuickLibraryAddButton()
        {
            var menu = QuickLibraryMenu();
            if (!menu) throw new InvalidOperationException("Native blueprint card did not open its quick-library context");
            return BatchControl<Button>(menu, "quick-library-add").GetComponent<RectTransform>();
        }

        private void QuickLibraryName(UIBlueprintFileItem native, int index)
        {
            RectTransform slot = QuickSlot(index);
            var thumbnail = slot.GetComponentsInChildren<UIBlueprintFileItem>().Single();
            Text standard = native.shortText, quick = thumbnail.shortText;
            Text[] shown = slot.GetComponentsInChildren<Text>().Where(t => t.isActiveAndEnabled && !string.IsNullOrEmpty(t.text)).ToArray();
            Rect standardLabel = LocalQuickBounds(standard.rectTransform, native.rectTrans);
            Rect quickLabel = LocalQuickBounds(quick.rectTransform, thumbnail.rectTrans);
            Rect card = LocalQuickBounds(thumbnail.rectTrans, slot);
            Check("quick long title uses the active native file-card label and exactly its styling and size",
                SameQuickPath(thumbnail.fullPath, native.fullPath) && native.shortName == QuickLongName &&
                standard.text == QuickLongName.Substring(0, 40) && quick.text == standard.text &&
                standard.font != null && quick.font == standard.font && quick.fontStyle == standard.fontStyle &&
                quick.fontSize == standard.fontSize && quick.alignment == standard.alignment && quick.lineSpacing == standard.lineSpacing &&
                quick.resizeTextForBestFit == standard.resizeTextForBestFit && quick.resizeTextMinSize == standard.resizeTextMinSize &&
                quick.resizeTextMaxSize == standard.resizeTextMaxSize && quick.horizontalOverflow == standard.horizontalOverflow &&
                quick.verticalOverflow == standard.verticalOverflow && quick.supportRichText == standard.supportRichText &&
                thumbnail.rectTrans.rect.size == native.rectTrans.rect.size && (card.position - slot.rect.position).sqrMagnitude < .01f &&
                (card.size - slot.rect.size).sqrMagnitude < .01f && (quickLabel.position - standardLabel.position).sqrMagnitude < .01f &&
                (quickLabel.size - standardLabel.size).sqrMagnitude < .01f && shown.Length == 1 && shown[0] == quick &&
                quick.canvasRenderer.GetMesh()?.vertexCount > 0 && standard.canvasRenderer.GetMesh()?.vertexCount > 0,
                $"length={quick.text.Length}/{standard.text.Length} font={quick.font?.name}/{standard.font?.name} " +
                $"style={quick.fontStyle}/{standard.fontStyle} size={quick.fontSize}/{standard.fontSize} labels={string.Join(",", shown.Select(t => t.name))} " +
                $"rect={quickLabel}/{standardLabel} card={card}");
        }

        private IEnumerable<int> QuickLibraryChecks(Type feature, Type shelf, UIGame game, string library,
            string pathA, byte[] contentA, string pathB, byte[] contentB)
        {
            var browser = game.blueprintBrowser;
            var build = GameMain.mainPlayer.controller.actionBuild;
            string a = Path.GetFileName(pathA), b = Path.GetFileName(pathB);
            DateTime[] Stamps(string path) => new[] { File.GetLastWriteTimeUtc(path), File.GetCreationTimeUtc(path) };
            string[] Entries() => Directory.EnumerateFileSystemEntries(library).OrderBy(p => p, StringComparer.Ordinal).ToArray();
            var initialA = Stamps(pathA);
            var initialB = Stamps(pathB);
            var initialEntries = Entries();
            byte[] saved = ExportQuick(shelf);
            Vector2 position = GetStatic<Vector2>(feature, "Position");
            bool initialPinned = GetStatic<bool>(feature, "Pinned");

            bool Visible() => GetStatic<bool>(feature, "Active");
            bool Pinned() => GetStatic<bool>(feature, "Pinned");
            int Capacity() => GetStatic<int>(shelf, "Capacity");
            int Revision() => GetStatic<int>(shelf, "Revision");
            bool Resize(int slots) => (bool)StaticCall(shelf, "Resize", slots);
            void Refresh() => StaticCall(feature, "Refresh");
            void Move(Vector2 point) => StaticCall(feature, "MoveTo", point.x, point.y);
            bool Browsing() => browser.active && build.blueprintMode == EBlueprintMode.None && UIMessageBox.TopMessage() == null;
            bool Selected(string name) => Browsing() && browser.inspector.active && browser.inspector.blueprint != null &&
                browser.inspector.originalPath + ".txt" == name;
            bool Slots(params string[] expected) => Capacity() == expected.Length &&
                Enumerable.Range(0, expected.Length).All(i => (string)StaticCall(shelf, "Get", i) == expected[i]);
            void Seed(params string[] paths) => SeedGrid(5, paths);
            void SeedGrid(int columns, string[] paths)
            {
                StaticCall(shelf, "Reset");
                LayOutQuick(feature, shelf, paths.Length / columns, columns, 2);
                for (int i = 0; i < paths.Length; i++)
                    if (paths[i] != null && !(bool)StaticCall(shelf, "Set", i, paths[i]))
                        throw new InvalidOperationException($"Could not seed quick fixture slot {i}");
                Refresh();
            }
            void ClickCard(string path, bool right) => QuickClick(QuickLibraryCard(browser, path), right, nativeSelection: true);
            void ClickMenu() => QuickClick(QuickLibraryAddButton(), nativeSelection: true);
            IEnumerable<int> AddViaMenu(string path)
            {
                ClickCard(path, right: true);
                // The new popup joins the GraphicRaycaster on the next canvas pass.
                // Click only after it has actually rendered; retain the first-hit check.
                yield return 4;
                ClickMenu();
                yield return 5;
            }

            try
            {
                game.OpenBlueprintBrowser();
                LayOutQuick(feature, shelf, 4, 5, 4);
                yield return 5;
                // Find one side horizontally clear of both stock cards. Test both
                // the fully expanded four-row geometry and the later ten-row menu path.
                bool clear = false;
                float fullBottom = QuickFullBottomY(QuickRoot(), 556);
                foreach (var corner in new[] { new Vector2(1, fullBottom), new Vector2(0, fullBottom), Vector2.one, new Vector2(0, 1) })
                {
                    Move(corner);
                    yield return 3;
                    var area = ScreenBounds(QuickRoot());
                    clear = new[] { pathA, pathB }.All(path =>
                    {
                        var card = QuickLibraryItem(browser, path);
                        var target = (RectTransform)card.button.transform;
                        var cardArea = ScreenBounds(card.rectTrans);
                        return (area.xMax <= cardArea.xMin || area.xMin >= cardArea.xMax) && CanClick(target, QuickRay(ScreenBounds(target).center));
                    });
                    if (clear) break;
                }
                if (!clear) throw new InvalidOperationException("Could not expose both native blueprint cards beside the four-row shelf");

                // Two noncontiguous occupants distinguish 'first blank' from appending after the last one.
                Seed(b, null, null, b, null);
                yield return 3;
                byte[] seed = ExportQuick(shelf);
                ClickCard(pathB, right: false);
                yield return 3;
                Check("quick ordinary native left click still selects its blueprint with no menu or shortcut change",
                    Selected(b) && !QuickLibraryMenu() && ExportQuick(shelf).SequenceEqual(seed));
                browser.inspector._Close();
                yield return 3;

                ClickCard(pathA, right: true);
                yield return 4;
                var menu = QuickLibraryMenu();
                var add = QuickLibraryAddButton();
                var addPoint = ScreenBounds(add).center;
                Check("quick native right click opens a reachable add command above the pinned shelf without selecting or writing",
                    Browsing() && !browser.inspector.active && GetStatic<bool>(feature, "Pinned") &&
                    Within(ScreenBounds(menu), new Rect(0, 0, Screen.width, Screen.height)) &&
                    CanClick(add, QuickRay(addPoint)) && ExportQuick(shelf).SequenceEqual(seed) &&
                    add.GetComponentsInChildren<Text>().Any(t => t.text == "添加到快速蓝图库"), $"menu={ScreenBounds(menu)}");
                ClickMenu();
                yield return 6;
                Check("quick menu adds the first visible blank without overwriting existing bindings",
                    Browsing() && !browser.inspector.active && !QuickLibraryMenu() && Slots(b, a, null, b, null));
                QuickLibraryName(QuickLibraryItem(browser, pathA), 1);

                seed = ExportQuick(shelf);
                ClickCard(pathB, right: true);
                yield return 5;
                if (!QuickLibraryMenu()) throw new InvalidOperationException("Missing context for the long-name side-by-side screenshot");
                foreach (int frames in QuickScreenshot("quick-blueprint-library-menu.png")) yield return frames;

                ClickCard(pathA, right: false);
                yield return 4;
                Check("quick outside left click dismisses the context and still selects the intended stock card",
                    !QuickLibraryMenu() && Selected(a) && ExportQuick(shelf).SequenceEqual(seed));
                browser.inspector._Close();
                yield return 3;
                ClickCard(pathB, right: true);
                bool hadContext = QuickLibraryMenu() != null;
                browser.SetCurrentDirectory(library); // Refreshes the real pooled cards without touching any file.
                yield return 5;
                Check("quick rebuilding the native directory closes the stale context without adding",
                    hadContext && !QuickLibraryMenu() && Browsing() && !browser.inspector.active && ExportQuick(shelf).SequenceEqual(seed));

                // With the default two displayed rows full, native right-click grows logical capacity
                // only and immediately reveals the newly added eleventh card in the scroll viewport.
                var filledDefault = Enumerable.Repeat(a, 10).ToArray();
                Seed(filledDefault);
                yield return 4;
                var beforeAdd = CaptureQuickHeader();
                var firstBeforeAdd = QuickFirstRowBounds();
                var viewport = QuickNode("QuickCardViewport");
                var scroll = viewport.GetComponent<ScrollRect>();
                var track = QuickRoot().Find("QuickCardScrollbar").GetComponent<Scrollbar>();
                bool noInitialScroll = !track.gameObject.activeInHierarchy && !scroll.vertical;
                QuickClick(QuickNode(QuickGear));
                yield return 4;
                bool settings = QuickSettingsVisible() && QuickSettingsValues() == (2, 5, 2);
                foreach (var frames in AddViaMenu(pathB)) yield return frames;
                var added = filledDefault.Concat(new[] { b, null, null, null, null }).ToArray();
                var afterAdd = CaptureQuickHeader();
                Check("quick right-click on a full default shelf grows only total rows and immediately updates the open native sliders",
                    settings && QuickSettingsVisible() && QuickSettingsValues() == (3, 5, 2) && Browsing() && !QuickLibraryMenu() &&
                    QuickState(shelf) == (3, 5, 2) && Slots(added) && QuickRoot().rect.size == new Vector2(596, 316) &&
                    noInitialScroll && track.isActiveAndEnabled && scroll.vertical && Pinned() &&
                    QuickNode("QuickPin").GetComponent<UIButton>().highlighted);
                CloseQuickSettings();
                yield return 3;
                var addedCard = QuickSlot(10);
                Rect addedBounds = ScreenBounds(addedCard);
                bool autoRevealed = Within(addedBounds, ScreenBounds(viewport)) && CanClick(addedCard, QuickRay(addedBounds.center)) &&
                    QuickHit(feature, addedBounds.center, 10) && scroll.verticalNormalizedPosition < .01f;
                bool draggedTop = DragQuickScrollbar(track, toTop: true);
                yield return 3;
                Check("quick native auto-expansion keeps the entire frame fixed, scrolls to the newly bound card and can return to the first row",
                    autoRevealed && draggedTop && scroll.verticalNormalizedPosition > .99f &&
                    SameQuickHeader(beforeAdd, afterAdd) && Close(beforeAdd.frame.yMin, afterAdd.frame.yMin, .5f) &&
                    SameQuickRects(firstBeforeAdd, QuickFirstRowBounds()), $"frame={beforeAdd.frame}/{afterAdd.frame} added={addedBounds}");

                // Preserve skipping already occupied hidden cells when the next row is revealed.
                Seed(a, a, a, a, a, a, null, a, null, null);
                Resize(5);
                Refresh();
                yield return 3;
                foreach (var frames in AddViaMenu(pathB)) yield return frames;
                Check("quick full visible row expands exactly one row and skips occupied hidden slots",
                    Browsing() && !QuickLibraryMenu() && QuickState(shelf) == (2, 5, 2) && Slots(a, a, a, a, a, a, b, a, null, null) &&
                    QuickRoot().rect.size == new Vector2(596, 316) && QuickSlot(6).gameObject.activeInHierarchy);

                var ten = Enumerable.Repeat(a, 10).ToArray();
                Seed(ten);
                Resize(5);
                Refresh();
                yield return 3;
                foreach (var frames in AddViaMenu(pathB)) yield return frames;
                Check("quick an already full hidden row is revealed without replacement or skipping to another row",
                    Browsing() && !QuickLibraryMenu() && Slots(ten) &&
                    ExportQuick(shelf).SequenceEqual(LegacyQuickBlock(10, ten.Concat(new string[10]).ToArray())));

                var fifty = Enumerable.Repeat(a, 50).ToArray();
                // The 46th through 49th slots are already occupied but hidden.
                // Only the 50th slot should accept the native add command.
                fifty[49] = null;
                Seed(fifty);
                Resize(45);
                Refresh();
                yield return 3;
                foreach (var frames in AddViaMenu(pathB)) yield return frames;
                fifty[49] = b;
                Check("quick native library adds to slot 50 by expanding exactly one row without overwriting hidden bindings",
                    Browsing() && !QuickLibraryMenu() && QuickState(shelf) == (10, 5, 2) && Slots(fifty) &&
                    QuickHit(feature, ScreenBounds(QuickSlot(49)).center, 49));

                byte[] full = ExportQuick(shelf);
                yield return 3;
                int revision = Revision();
                foreach (var frames in AddViaMenu(pathA)) yield return frames;
                Check("quick ten full rows refuse the add command with no slot or revision change",
                    Browsing() && !QuickLibraryMenu() && Slots(fifty) && Revision() == revision && ExportQuick(shelf).SequenceEqual(full));

                // Repeat through the original browser with a ten-column extent. A nonblank
                // hidden last row must become reachable, not be overwritten to make room.
                var hundred = Enumerable.Repeat(a, 100).ToArray();
                hundred[99] = null;
                SeedGrid(10, hundred);
                LayOutQuick(feature, shelf, 9, 10, 2);
                Move(Vector2.one);
                yield return 4;
                var hundredFrame = CaptureQuickHeader();
                foreach (var frames in AddViaMenu(pathB)) yield return frames;
                hundred[99] = b;
                Rect visible = ScreenBounds(viewport);
                var last = QuickSlot(99);
                bool lastRowReachable = Enumerable.Range(90, 10).All(i =>
                {
                    var slot = QuickSlot(i);
                    var area = ScreenBounds(slot);
                    return Within(area, visible) && CanClick(slot, QuickRay(area.center)) && QuickHit(feature, area.center, i);
                });
                Check("quick native right-click expands to a hundred slots and scrolls to the untouched-index last row",
                    Browsing() && !QuickLibraryMenu() && QuickState(shelf) == (10, 10, 2) && Slots(hundred) && ActiveQuickCards() == 100 &&
                    QuickRoot().rect.size == new Vector2(1146, 316) && SameQuickHeader(hundredFrame, CaptureQuickHeader()) &&
                    Close(hundredFrame.frame.yMin, ScreenBounds(QuickRoot()).yMin, .5f) && lastRowReachable && scroll.verticalNormalizedPosition < .01f,
                    $"viewport={visible} last={ScreenBounds(last)} normalized={scroll.verticalNormalizedPosition:F3}");
                full = ExportQuick(shelf);
                revision = Revision();
                foreach (var frames in AddViaMenu(pathA)) yield return frames;
                Check("quick a full ten-by-ten shelf neither overwrites slot one hundred nor creates a hundred-and-first slot",
                    Browsing() && !QuickLibraryMenu() && QuickState(shelf) == (10, 10, 2) && Slots(hundred) &&
                    ExportQuick(shelf).SequenceEqual(full) && Revision() == revision && QuickHit(feature, ScreenBounds(last).center, 99));

                // A right-click add opens a hidden unpinned shelf at the new slot and leaves the tack unpinned.
                if (Pinned()) StaticCall(feature, "TogglePin");
                yield return 3;
                var hiddenTen = Enumerable.Repeat(a, 10).ToArray();
                Seed(hiddenTen);
                yield return 3;
                DispatchQuickChord();
                yield return 4;
                bool hidden = !Visible() && !GameObject.Find("BlueprintPlus.QuickBlueprintWindow");
                foreach (var frames in AddViaMenu(pathB)) yield return frames;
                var viewportAfterAdd = ScreenBounds(QuickNode("QuickCardViewport"));
                var addedAfterAdd = QuickSlot(10);
                var scrollAfterAdd = QuickNode("QuickCardViewport").GetComponent<ScrollRect>();
                bool openedAfterAdd = Visible() && !Pinned() && !QuickNode("QuickPin").GetComponent<UIButton>().highlighted &&
                    Browsing() && !QuickLibraryMenu() && QuickState(shelf) == (3, 5, 2) &&
                    Slots(hiddenTen.Concat(new[] { b, null, null, null, null }).ToArray()) &&
                    Within(ScreenBounds(addedAfterAdd), viewportAfterAdd) && scrollAfterAdd.vertical &&
                    scrollAfterAdd.verticalNormalizedPosition < .01f;
                Check("quick right-click add opens a hidden unpinned shelf at the new slot without pinning it",
                    hidden && openedAfterAdd,
                    $"hidden={hidden} visible={Visible()} pinned={Pinned()} state={QuickState(shelf)} added={ScreenBounds(addedAfterAdd)} viewport={viewportAfterAdd} normalized={scrollAfterAdd.verticalNormalizedPosition:F3}");

                Seed(a, null, null, null, null);
                yield return 3;
                browser.rectTrans.SetAsLastSibling();
                yield return 2;
                bool browserInFront = QuickRoot().GetSiblingIndex() < browser.rectTrans.GetSiblingIndex();
                foreach (var frames in AddViaMenu(pathB)) yield return frames;
                Check("quick right-click add raises an unpinned shelf above the browser without pinning it",
                    browserInFront && Visible() && !Pinned() && !QuickNode("QuickPin").GetComponent<UIButton>().highlighted &&
                    Browsing() && QuickRoot().GetSiblingIndex() > browser.rectTrans.GetSiblingIndex() &&
                    Slots(a, b, null, null, null),
                    $"front={browserInFront} pinned={Pinned()} siblings={QuickRoot().GetSiblingIndex()}/{browser.rectTrans.GetSiblingIndex()}");

                // Failed add commands must not open or pin a hidden shelf.
                var fullHidden = Enumerable.Repeat(a, 50).ToArray();
                Seed(fullHidden);
                yield return 3;
                if (Visible()) DispatchQuickChord();
                yield return 4;
                bool hiddenBeforeFull = !Visible() && !GameObject.Find("BlueprintPlus.QuickBlueprintWindow");
                byte[] fullBefore = ExportQuick(shelf);
                foreach (var frames in AddViaMenu(pathB)) yield return frames;
                bool fullStayedHidden = hiddenBeforeFull && !Visible() && !GameObject.Find("BlueprintPlus.QuickBlueprintWindow") &&
                    Browsing() && ExportQuick(shelf).SequenceEqual(fullBefore) && !Pinned();

                var expandedButFull = Enumerable.Repeat(a, 15).ToArray();
                Seed(expandedButFull);
                Resize(10);
                Refresh();
                yield return 3;
                bool hiddenBeforeExpanded = !Visible() && !GameObject.Find("BlueprintPlus.QuickBlueprintWindow");
                foreach (var frames in AddViaMenu(pathB)) yield return frames;
                bool expandedStayedHidden = hiddenBeforeExpanded && !Visible() && !GameObject.Find("BlueprintPlus.QuickBlueprintWindow") &&
                    Browsing() && QuickState(shelf) == (3, 5, 2) && Slots(expandedButFull) && !Pinned();
                Check("quick hidden shelf stays hidden when the add command is full or only expands a full row",
                    fullStayedHidden && expandedStayedHidden,
                    $"full={fullStayedHidden} expandedFull={expandedStayedHidden} visible={Visible()} state={QuickState(shelf)}");

                Check("quick library context never moves, copies or edits either original file",
                    Entries().SequenceEqual(initialEntries) && SampleMatches(pathA, contentA) && SampleMatches(pathB, contentB) &&
                    Stamps(pathA).SequenceEqual(initialA) && Stamps(pathB).SequenceEqual(initialB));
            }
            finally
            {
                if (browser.active) game.ShutBlueprintBrowser();
                ImportQuick(shelf, saved);
                Move(position);
                if (!Visible()) DispatchQuickChord();
                Refresh();
                if (Pinned() != initialPinned) StaticCall(feature, "TogglePin");
            }
            yield return 3;
        }
    }
}
