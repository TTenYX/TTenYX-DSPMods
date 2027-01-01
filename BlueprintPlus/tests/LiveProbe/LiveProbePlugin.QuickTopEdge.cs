using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BlueprintPlus.LiveProbe
{
    public sealed partial class LiveProbePlugin
    {
        private static float QuickFullBottomY(RectTransform root, float targetHeight)
        {
            const float singleRowHeight = 196f;
            var canvas = ((RectTransform)root.parent).rect;
            float scale = Mathf.Min(1f, Mathf.Min(canvas.height / singleRowHeight, canvas.width / 596f));
            float travel = canvas.height - singleRowHeight * scale;
            return travel > 0 ? Mathf.Clamp01((targetHeight - singleRowHeight) * scale / travel) : 0f;
        }

        private static (Rect frame, Rect[] controls) CaptureQuickHeader()
        {
            var root = QuickRoot();
            var controls = new[] { "QuickTitle", "QuickPin", QuickGear }
                .Select(name => ScreenBounds(QuickNode(name)));
            var close = (RectTransform)root.Find("panel-bg/btn-box/close-wnd-btn");
            return (ScreenBounds(root), controls.Append(ScreenBounds(close)).ToArray());
        }

        private static Rect[] QuickFirstRowBounds() => Enumerable.Range(0, 5).Select(i => ScreenBounds(QuickSlot(i))).ToArray();

        private static bool SameQuickRects(Rect[] before, Rect[] after) => before.Length == after.Length &&
            before.Zip(after, (a, b) => Close(a.xMin, b.xMin, .5f) && Close(a.xMax, b.xMax, .5f) &&
                Close(a.yMin, b.yMin, .5f) && Close(a.yMax, b.yMax, .5f)).All(equal => equal);

        private static bool SameQuickHeader((Rect frame, Rect[] controls) before, (Rect frame, Rect[] controls) after) =>
            Close(before.frame.xMin, after.frame.xMin, .5f) && Close(before.frame.xMax, after.frame.xMax, .5f) &&
            Close(before.frame.yMax, after.frame.yMax, .5f) && SameQuickRects(before.controls, after.controls);

        private IEnumerable<int> QuickResizeTopEdgeChecks(Type feature, Type shelf)
        {
            var originalPosition = GetStatic<Vector2>(feature, "Position");
            byte[] saved = ExportQuick(shelf);
            var anchor = new Vector2(.08f, .66f);
            try
            {
                LayOutQuick(feature, shelf, 1, 5, 1);
                StaticCall(feature, "MoveTo", anchor.x, anchor.y);
                yield return 4;
                var first = CaptureQuickHeader();
                var cards = QuickFirstRowBounds();
                QuickClick(QuickNode(QuickGear));
                yield return 4;

                DragQuickSlider(QuickDisplayRows, 2);
                yield return 4;
                var grown = CaptureQuickHeader();
                float step = 120 * first.frame.width / 596;
                Check("quick the display-row slider grows only below the fixed header and never creates fake slots",
                    SameQuickHeader(first, grown) && SameQuickRects(cards, QuickFirstRowBounds()) &&
                    GetStatic<Vector2>(feature, "Position") == anchor && QuickRoot().rect.size == new Vector2(596, 316) &&
                    Close(first.frame.yMin - grown.frame.yMin, step, .5f) && QuickState(shelf) == (1, 5, 2) &&
                    QuickSettingsValues() == (1, 5, 2) && ActiveQuickCards() == 5 &&
                    !QuickRoot().Find("QuickCardScrollbar").gameObject.activeInHierarchy,
                    $"one={first.frame} two={grown.frame} step={step:F2} slots={ActiveQuickCards()}");

                DragQuickSlider(QuickDisplayRows, 1);
                yield return 4;
                var shrunk = CaptureQuickHeader();
                Check("quick the display-row slider shrinks the viewport without moving the top, buttons or first row",
                    SameQuickHeader(first, shrunk) && SameQuickRects(cards, QuickFirstRowBounds()) &&
                    GetStatic<Vector2>(feature, "Position") == anchor && QuickRoot().rect.size == new Vector2(596, 196) &&
                    QuickState(shelf) == (1, 5, 1) && QuickSettingsValues() == (1, 5, 1) &&
                    Close(shrunk.frame.yMin - grown.frame.yMin, step, .5f) && Close(shrunk.frame.yMin, first.frame.yMin, .5f),
                    $"two={grown.frame} restored={shrunk.frame}");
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

        private static bool QuickWheelDown(ScrollRect scroll, Vector2 point)
        {
            var p = QuickRay(point);
            if (!p.pointerEnter || ExecuteEvents.GetEventHandler<IScrollHandler>(p.pointerEnter) != scroll.gameObject) return false;
            p.scrollDelta = new Vector2(0, -1);
            return ExecuteEvents.ExecuteHierarchy(p.pointerEnter, p, ExecuteEvents.scrollHandler) == scroll.gameObject;
        }

        private static bool DragQuickScrollbar(Scrollbar bar, bool toTop)
        {
            var target = bar.gameObject;
            var p = QuickRay(ScreenBounds(bar.handleRect).center);
            if (!p.pointerEnter || ExecuteEvents.GetEventHandler<IPointerDownHandler>(p.pointerEnter) != target ||
                ExecuteEvents.GetEventHandler<IDragHandler>(p.pointerEnter) != target) return false;
            var track = ScreenBounds((RectTransform)bar.transform);
            var end = QuickRay(new Vector2(track.center.x, toTop ? track.yMax - 1 : track.yMin + 1));
            p.button = PointerEventData.InputButton.Left;
            p.pointerId = -1;
            p.rawPointerPress = p.pointerEnter;
            p.pointerPress = p.pointerDrag = target;
            if (!ExecuteEvents.Execute(target, p, ExecuteEvents.pointerDownHandler)) return false;
            try
            {
                ExecuteEvents.Execute(target, p, ExecuteEvents.initializePotentialDrag);
                if (!ExecuteEvents.Execute(target, p, ExecuteEvents.beginDragHandler)) return false;
                p.dragging = true;
                p.delta = end.position - p.position;
                p.position = end.position;
                p.pointerCurrentRaycast = end.pointerCurrentRaycast;
                p.pointerEnter = end.pointerEnter;
                return ExecuteEvents.Execute(target, p, ExecuteEvents.dragHandler);
            }
            finally
            {
                ExecuteEvents.Execute(target, p, ExecuteEvents.pointerUpHandler);
                if (p.dragging) ExecuteEvents.Execute(target, p, ExecuteEvents.endDragHandler);
            }
        }

        private IEnumerable<int> QuickOverflowChecks(Type feature, Type shelf, string firstSample, string lastSample)
        {
            var originalPosition = GetStatic<Vector2>(feature, "Position");
            byte[] saved = ExportQuick(shelf);
            int Capacity() => GetStatic<int>(shelf, "Capacity");
            string Slot(int i) => (string)StaticCall(shelf, "Get", i);
            bool Set(int i, string file) => (bool)StaticCall(shelf, "Set", i, file);
            try
            {
                if (!ConfigureQuick(shelf, 4, 5, 1) || !Set(15, firstSample) || !Set(19, lastSample))
                    throw new InvalidOperationException("Could not seed the private quick overflow fixture");
                LayOutQuick(feature, shelf, 1, 5, 1);
                StaticCall(feature, "MoveTo", 0f, 0f);
                yield return 4;
                var first = CaptureQuickHeader();
                var firstRow = QuickFirstRowBounds();
                var scrollbar = QuickRoot().Find("QuickCardScrollbar");
                bool anchoredAtEachStep = scrollbar && !scrollbar.gameObject.activeInHierarchy;
                for (int rows = 2; rows <= 4; rows++)
                {
                    LayOutQuick(feature, shelf, rows, 5, 1);
                    yield return 3;
                    var current = CaptureQuickHeader();
                    anchoredAtEachStep &= Capacity() == rows * 5 && SameQuickHeader(first, current) &&
                        Close(first.frame.yMin, current.frame.yMin, .5f) && SameQuickRects(firstRow, QuickFirstRowBounds()) &&
                        scrollbar && scrollbar.gameObject.activeInHierarchy;
                }

                var viewport = QuickNode("QuickCardViewport");
                var content = QuickNode("QuickCardContent");
                var scroll = viewport.GetComponent<ScrollRect>();
                var mask = viewport.GetComponent<RectMask2D>();
                var bar = QuickNode("QuickCardScrollbar").GetComponent<Scrollbar>();
                var expanded = CaptureQuickHeader();
                var visible = ScreenBounds(viewport);
                var screen = new Rect(0, 0, Screen.width, Screen.height);
                var last = QuickSlot(19);
                var lastImage = last.GetComponent<Image>();
                var lastBounds = ScreenBounds(last);
                bool linked = scroll && mask && bar && scroll.isActiveAndEnabled && mask.isActiveAndEnabled && bar.isActiveAndEnabled &&
                    scroll.viewport == viewport && scroll.content == content && scroll.verticalScrollbar == bar &&
                    content.parent == viewport && last.IsChildOf(content) && scroll.vertical && !scroll.horizontal;
                Check("quick bottom-edge expansion preserves its upper edge and limits overflow to the card viewport",
                    linked && UICanvasScalerHandler.uiLayoutHeight == 1200 && Capacity() == 20 && Slot(19) == lastSample &&
                    anchoredAtEachStep &&
                    GetStatic<Vector2>(feature, "Position") == Vector2.zero && QuickRoot().rect.size == new Vector2(596, 196) &&
                    Close(expanded.frame.xMin, 0, 1) && Close(expanded.frame.yMin, 0, 1) && Within(expanded.frame, screen) &&
                    Within(visible, expanded.frame) && Close(content.rect.height - viewport.rect.height, 360, .1f) &&
                    Close(content.anchoredPosition.y, 0f, .1f) && scroll.verticalNormalizedPosition > .99f,
                    $"one={first.frame} four={expanded.frame} view={visible} content={content.rect.height:F2}");
                if (!linked) yield break;

                bool fullyCulled = last.gameObject.activeInHierarchy && lastImage.canvasRenderer.cull && lastBounds.yMax < visible.yMin &&
                    !CanClick(last, QuickRay(lastBounds.center)) && !QuickHit(feature, lastBounds.center, 19);
                bool partiallyClipped = false, partialSafe = true;
                int wheelSteps = 0;
                var wheelPoint = firstRow[0].center; // Fixed pointer within the viewport; never move the OS cursor.
                while (scroll.verticalNormalizedPosition > .01f && wheelSteps < 25 && QuickWheelDown(scroll, wheelPoint))
                {
                    wheelSteps++;
                    yield return 1;
                    Rect card = ScreenBounds(last);
                    float clippedBottom = Mathf.Max(card.yMin, expanded.frame.yMin, screen.yMin);
                    if (clippedBottom < visible.yMin - 2 && card.yMax > visible.yMin + 2)
                    {
                        // Both points are inside the physical screen and the same card. A
                        // missing mask cannot pass simply because the fourth row was off-screen.
                        partiallyClipped = true;
                        var outside = new Vector2(card.center.x, (clippedBottom + visible.yMin) * .5f);
                        var inside = new Vector2(card.center.x, (visible.yMin + card.yMax) * .5f);
                        partialSafe &= lastImage.canvasRenderer.hasRectClipping && !lastImage.canvasRenderer.cull &&
                            !CanClick(last, QuickRay(outside)) && !QuickHit(feature, outside, 19) &&
                            CanClick(last, QuickRay(inside)) && QuickHit(feature, inside, 19);
                    }
                }
                yield return 3;
                Check("quick the mask culls a hidden active last card and rejects only its clipped portion while scrolling",
                    fullyCulled && partiallyClipped && partialSafe,
                    $"lastInitially={lastBounds} view={visible} culled={fullyCulled} partial={partiallyClipped}/{partialSafe}");
                Rect arrived = ScreenBounds(last);
                Rect scrolledOffFirst = ScreenBounds(QuickSlot(0));
                Check("quick Unity wheel events reach the last row while the header stays put and off-viewport cards cannot receive hits",
                    wheelSteps > 0 && scroll.verticalNormalizedPosition < .01f && !lastImage.canvasRenderer.cull && Within(arrived, visible) &&
                    SameQuickHeader(first, CaptureQuickHeader()) && CanClick(last, QuickRay(arrived.center)) && QuickHit(feature, arrived.center, 19) &&
                    scrolledOffFirst.yMin > visible.yMax && screen.Contains(scrolledOffFirst.center) &&
                    !CanClick(QuickSlot(0), QuickRay(scrolledOffFirst.center)) && !QuickHit(feature, scrolledOffFirst.center, 0),
                    $"steps={wheelSteps} normalized={scroll.verticalNormalizedPosition:F3} last={arrived} off={scrolledOffFirst}");
                foreach (int frames in QuickScreenshot("quick-blueprint-scroll-1200.png")) yield return frames;

                bool draggedUp = DragQuickScrollbar(bar, toTop: true);
                yield return 3;
                float top = scroll.verticalNormalizedPosition;
                bool originalCards = SameQuickRects(firstRow, QuickFirstRowBounds());
                bool draggedDown = DragQuickScrollbar(bar, toTop: false);
                yield return 3;
                Check("quick dragging the scrollbar handle through Unity returns to the first and last rows",
                    draggedUp && draggedDown && top > .99f && originalCards && scroll.verticalNormalizedPosition < .01f &&
                    SameQuickHeader(first, CaptureQuickHeader()) && CanClick(last, QuickRay(ScreenBounds(last).center)),
                    $"dragged={draggedUp}/{draggedDown} top={top:F3} bottom={scroll.verticalNormalizedPosition:F3}");

                QuickClick(last, right: true);
                yield return 4;
                var menu = QuickNode("QuickMenu");
                var remove = QuickNode("QuickRemove");
                bool menuFits = Within(ScreenBounds(menu), ScreenBounds(QuickRoot())) && CanClick(remove, QuickRay(ScreenBounds(remove).center));
                QuickClick(remove);
                yield return 3;
                Check("quick right-click in the scrolled last row opens the correct shortcut menu and only removes that slot",
                    menuFits && Slot(19) == null && Slot(15) == firstSample && Slot(0) == firstSample && !menu.gameObject.activeSelf);

                for (int rows = 3; rows >= 1; rows--)
                {
                    LayOutQuick(feature, shelf, rows, 5, 1);
                    yield return 3;
                }
                var shrunk = CaptureQuickHeader();
                Check("quick shrinking a bottom-scrolled shelf back to one row hides the scrollbar and clears the content offset",
                    Capacity() == 5 && !bar.gameObject.activeInHierarchy && !scroll.vertical &&
                    content.anchoredPosition.sqrMagnitude < .01f && Close(viewport.rect.height, content.rect.height, .1f) &&
                    SameQuickHeader(first, shrunk) && SameQuickRects(firstRow, QuickFirstRowBounds()) &&
                    Close(shrunk.frame.yMin, first.frame.yMin, .5f) && CanClick(QuickSlot(0), QuickRay(firstRow[0].center)),
                    $"offset={content.anchoredPosition} bar={bar.gameObject.activeSelf} restored={shrunk.frame}");
            }
            finally
            {
                ImportQuick(shelf, saved);
                StaticCall(feature, "Refresh");
                StaticCall(feature, "MoveTo", originalPosition.x, originalPosition.y);
            }
            yield return 3;
        }
    }
}
