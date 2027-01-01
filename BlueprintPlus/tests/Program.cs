using System.Text;
using BlueprintPlus.Data;
using BlueprintTweaks;
using BlueprintPlus.BulkRemoval;
using BlueprintPlus.Decoration;
using BlueprintPlus.Features;
using BlueprintPlus.UI;
using BlueprintTweaks.FactoryUndo;
using UnityEngine;

int pass = 0, fail = 0;

void Check(string name, bool ok, string detail = "")
{
    if (ok) { pass++; Console.WriteLine($"PASS {name}" + (detail.Length > 0 ? " :: " + detail : "")); }
    else { fail++; Console.WriteLine($"FAIL {name}" + (detail.Length > 0 ? " :: " + detail : "")); }
}

Check("crc32 known value", Crc32.Compute(Encoding.ASCII.GetBytes("123456789"), 0, 9) == 0xCBF43926u);

BlueprintExtensionData empty = BlueprintExtensionCodec.Decode(Array.Empty<byte>());
Check("empty tail has no v4", !empty.HasV4 && empty.Error == null);

var state = new BlueprintExtensionData { AnchorType = 2, AutoReformMode = 3 };
state.CustomTlvs.Add(new RawBlueprintTlv { Key = "other.mod:data", Data = new byte[] { 1, 2, 3, 4 } });
byte[] encoded = BlueprintExtensionCodec.Encode(state);
Check("v4 prefix is BlueprintTweaks compatible", encoded.Length > 4 && encoded[0] == 4 && encoded[1] == 0 && encoded[2] == 2 && encoded[3] == 3);
BlueprintExtensionData decoded = BlueprintExtensionCodec.Decode(encoded);
Check("roundtrip anchor", decoded.HasV4 && decoded.AnchorType == 2);
Check("roundtrip auto reform", decoded.AutoReformMode == 3);
Check("roundtrip TLV", decoded.CustomTlvs.Count == 1 && decoded.CustomTlvs[0].Key == "other.mod:data" && decoded.CustomTlvs[0].Data.SequenceEqual(new byte[] { 1, 2, 3, 4 }));
Check("checksum valid", decoded.HasChecksumBlock && decoded.ChecksumValid && decoded.Error == null);

byte[] corrupt = (byte[])encoded.Clone();
corrupt[corrupt.Length - 1] ^= 0x01;
BlueprintExtensionData badCrc = BlueprintExtensionCodec.Decode(corrupt);
Check("corrupt checksum is flagged but v4 still readable", badCrc.HasV4 && badCrc.HasChecksumBlock && !badCrc.ChecksumValid && badCrc.AnchorType == 2);

byte[] noFooter = encoded.Take(encoded.Length - 20).ToArray();
BlueprintExtensionData noCrc = BlueprintExtensionCodec.Decode(noFooter);
Check("legacy v4 without footer is accepted", noCrc.HasV4 && noCrc.AnchorType == 2 && noCrc.AutoReformMode == 3 && !noCrc.HasChecksumBlock);

BlueprintExtensionData unknown = BlueprintExtensionCodec.Decode(new byte[] { 5, 0, 1, 2, 0 });
Check("unknown BPT version does not crash", !unknown.HasV4 && !string.IsNullOrEmpty(unknown.Error));

BlueprintExtensionData truncated = BlueprintExtensionCodec.Decode(encoded.Take(2).ToArray());
Check("truncated tail fails soft", !truncated.HasV4 && !string.IsNullOrEmpty(truncated.Error));

var legacy = new BlueprintExtensionData { AnchorType = 1 };
byte[] again = BlueprintExtensionCodec.Encode(legacy);
BlueprintExtensionData plain = BlueprintExtensionCodec.Decode(again);
Check("default TLV list is empty", plain.CustomTlvs.Count == 0);
Check("two encodes are deterministic", BlueprintExtensionCodec.Encode(legacy).SequenceEqual(again));

var completeBatch = new DismantleResult(2);
completeBatch.DeletedIds.Add(10);
completeBatch.DeletedIds.Add(-20);
Check("batch complete only after every requested object was deleted", completeBatch.Complete);

var partialBatch = new DismantleResult(3);
partialBatch.DeletedIds.Add(10);
partialBatch.FailedIds.Add(11);
partialBatch.SkippedIds.Add(12);
Check("partial batch is not reported as complete", !partialBatch.Complete && partialBatch.DeletedIds.Count == 1);

var skippedBatch = new DismantleResult(1);
skippedBatch.SkippedIds.Add(10);
Check("skipped-only batch is not reported as complete", !skippedBatch.Complete);

Check("stationary click release commits",
    DragReleasePolicy.Decide(true, false, false, true, false, true) == DragReleaseAction.Commit);
Check("drag release commits even when cursor became invalid",
    DragReleasePolicy.Decide(true, false, false, true, false, false) == DragReleaseAction.Commit);
Check("right-button cancel wins over release",
    DragReleasePolicy.Decide(true, false, true, true, false, true) == DragReleaseAction.Cancel);
Check("waiting query ignores mouse input",
    DragReleasePolicy.Decide(true, true, true, true, true, true) == DragReleaseAction.None);
Check("held selection without release continues",
    DragReleasePolicy.Decide(true, false, false, false, false, true) == DragReleaseAction.Continue);


// ---- Bulk removal closure, deterministic ordering, outcomes and ledger ----
RemovalNode Node(int id, int proto, bool belt = false, bool inserter = false, bool attachment = false, params (int port, int other)[] links)
{
    var n = new RemovalNode { ObjId = id, ProtoId = proto, ModelIndex = proto, IsEntity = id > 0,
        IsBelt = belt, IsInserter = inserter, IsBeltAddon = attachment && false, IsAttachment = attachment, Pos = new Vector3(id, 0, 0), Rot = Quaternion.identity };
    foreach (var l in links) n.Links[l.port] = l.other;
    return n;
}
// Ctrl+X minimal closure: root machine 10 -> sorter 20 (attached) and belt 30 (adjacent, not selected).
// Belt 30 carries sorter 21 in slot 5 and continues to belt 40. Only sorter 20 may be added.
var minimalSnap = new RemovalSnapshot(new[] {
    Node(10, 2306, links: new[]{(0,20),(1,30)}),
    Node(20, 2011, inserter:true, links:new[]{(0,10),(1,30)}),
    Node(30, 2001, belt:true, links:new[]{(0,10),(1,40),(5,21)}),
    Node(21, 2012, inserter:true, links:new[]{(0,30),(1,50)}),
    Node(40, 2001, belt:true, links:new[]{(0,30)}),
    Node(50, 2306)
});
var minPlan = RemovalPlanner.Plan(minimalSnap, RemovalMode.BlueprintSelection, new[]{10});
Check("Ctrl+X minimal closure adds direct inserter only", minPlan.Contains(10) && minPlan.Contains(20) && !minPlan.Contains(30) && !minPlan.Contains(21) && !minPlan.Contains(40), string.Join(",", minPlan.PlannedIds));
Check("Ctrl+X order deletes sorter before machine", Array.IndexOf(minPlan.PlannedIds,20) < Array.IndexOf(minPlan.PlannedIds,10));
// Root belt explicitly selected: all its attached sorters are direct dependencies, adjacent belt stays.
var beltRootPlan = RemovalPlanner.Plan(minimalSnap, RemovalMode.BlueprintSelection, new[]{30});
Check("Ctrl+X belt root closes over sorter on slot 5 only", beltRootPlan.Contains(30) && beltRootPlan.Contains(21) && !beltRootPlan.Contains(20) && !beltRootPlan.Contains(40) && !beltRootPlan.Contains(10), string.Join(",", beltRootPlan.PlannedIds));
// F3: new belts go back on the worklist; sorter beyond a newly added belt must be included (the old one-round gap).
var f3Snap = new RemovalSnapshot(new[] {
    Node(10, 2306, links:new[]{(0,30)}),
    Node(30, 2001, belt:true, links:new[]{(0,10),(1,40),(5,21)}),
    Node(21, 2012, inserter:true, links:new[]{(0,30),(1,50)}),
    // Belt 40 is reached only in this round and itself touches a non-logistics object on port 0.
    // Its sorter sits at slot 5; only a second expansion round reaches it.
    Node(40, 2001, belt:true, links:new[]{(0,70),(1,30),(3,60)}),
    Node(70, 2310),
    Node(60, 2013, inserter:true, links:new[]{(0,40)}),
    Node(50, 2306), Node(9, 2306)
});
var f3Plan = RemovalPlanner.Plan(f3Snap, RemovalMode.DragRemove, new[]{10});
Check("F3 fixed point expands new belts and slot5 inserters", f3Plan.Contains(10) && f3Plan.Contains(30) && f3Plan.Contains(21) && f3Plan.Contains(40) && f3Plan.Contains(60), string.Join(",", f3Plan.PlannedIds));
Check("F3 does not add unrelated facility 50 or neighbouring facility 70", !f3Plan.Contains(50) && !f3Plan.Contains(70));
Check("removal order inserters before belts before facilities", f3Plan.PlannedIds.SequenceEqual(new[]{21,60,30,40,10}), string.Join(",", f3Plan.PlannedIds));
Check("missing roots reported and not invented", RemovalPlanner.Plan(minimalSnap, RemovalMode.BlueprintSelection, new[]{999,10}).MissingRootIds.SequenceEqual(new[]{999}));
Check("duplicate roots collapse", RemovalPlanner.Plan(minimalSnap, RemovalMode.BlueprintSelection, new[]{10,10,10}).RootIds.SequenceEqual(new[]{10}));
Check("empty selection is a no-op", RemovalPlanner.Plan(minimalSnap, RemovalMode.BlueprintSelection, Array.Empty<int>()).PlannedIds.Length == 0);
// A cycle must terminate and remain deterministic.
var cycle = new RemovalSnapshot(new[] { Node(1, 2001, belt:true, links:new[]{(0,2)}), Node(2, 2001, belt:true, links:new[]{(0,1)}) });
var cycleA = RemovalPlanner.Plan(cycle, RemovalMode.DragRemove, new[]{1,2});
var cycleB = RemovalPlanner.Plan(cycle, RemovalMode.DragRemove, new[]{2,1});
Check("cyclic logistics snapshot terminates deterministically", cycleA.PlannedIds.SequenceEqual(cycleB.PlannedIds) && cycleA.PlannedIds.Length == 2);
// Large dataset exercises the parallel classifier threshold (2048) and stable merge order.
var many = new List<RemovalNode>();
for (int i = 0; i < 2300; i++)
{
    int id = 10000 + i;
    int next = i + 1 < 2300 ? 10000 + i + 1 : 0;
    // Every belt touches its own facility on port 0, continues to the next belt on port 1,
    // and carries a sorter on slot 5. The parallel classifier marks each belt independently.
    many.Add(Node(id, 2001, belt:true, links:new[]{(0,50000+i),(1,next),(5,id + 10000)}));
    many.Add(Node(50000+i, 2306));
    many.Add(Node(id + 10000, 2011, inserter:true, links:new[]{(0,id)}));
}
var bigSnap = new RemovalSnapshot(many);
int[] bigRoots = Enumerable.Range(10000, 2300).ToArray();
var bigA = RemovalPlanner.Plan(bigSnap, RemovalMode.DragRemove, bigRoots);
var bigB = RemovalPlanner.Plan(bigSnap, RemovalMode.DragRemove, bigRoots);
Check("large parallel planning includes every belt and its sorter", bigA.PlannedIds.Length == 4600, "planned=" + bigA.PlannedIds.Length);
Check("parallel planning repeated result identical and sorted", bigA.PlannedIds.SequenceEqual(bigB.PlannedIds) && bigA.PlannedIds.All(x => x >= 10000));
Check("parallel plan runs inserters before belts with stable ids", bigA.PlannedIds[0] == 20000 && bigA.PlannedIds[2299] == 22299 && bigA.PlannedIds[2300] == 10000, "first=" + bigA.PlannedIds[0] + " mid=" + bigA.PlannedIds[2299]);

// ---- Outcome classification and actual-deleted-only ledger ----
Check("precheck missing is AlreadyGone", RemovalClassification.Precheck(false, false, false) == PrecheckStatus.AlreadyGone);
Check("precheck present different identity is Stale", RemovalClassification.Precheck(true, false, false) == PrecheckStatus.Stale);
Check("precheck excluded wins", RemovalClassification.Precheck(true, true, true) == PrecheckStatus.Excluded);
Check("delete exception with object gone is AlreadyGone", RemovalClassification.AfterCall(false, true, false) == RemovalOutcome.AlreadyGone);
Check("delete false with object still present is Failed", RemovalClassification.AfterCall(false, false, true) == RemovalOutcome.Failed);
Check("delete true is DeletedNow", RemovalClassification.AfterCall(true, false, true) == RemovalOutcome.DeletedNow);
var ledger = new RemovalLedger();
ledger.Add(10, "building", RemovalOutcome.DeletedNow, RemovalPhase.Execute);
ledger.Add(20, "vegetation", RemovalOutcome.DeletedNow, RemovalPhase.Execute);
ledger.Add(30, "building", RemovalOutcome.Failed, RemovalPhase.Execute, "native false");
ledger.Add(40, "building", RemovalOutcome.AlreadyGone, RemovalPhase.Precheck);
ledger.Add(50, "building", RemovalOutcome.Stale, RemovalPhase.Precheck);
Check("partial ledger keeps actual building deletions only", ledger.DeletedBuildingIds().SequenceEqual(new[]{10}));
Check("partial ledger reports failure and stale separately", ledger.FailedCount == 1 && ledger.StaleCount == 1 && ledger.AlreadyGoneCount == 1 && ledger.DeletedNowCount == 2);
Check("partial ledger is not clean but keeps exactly deleted buildings and vegetation", !ledger.Clean && ledger.Ids(RemovalOutcome.DeletedNow).SequenceEqual(new[]{10,20}));

// ---- Decoration paste capture is bounded and not accidentally armed ----
DecorationPasteRecorder.Clear();
Check("paste capture empty after clear", DecorationPasteRecorder.CapturedIds.Count == 0 && !DecorationPasteRecorder.IsRecording);
DecorationPasteRecorder.Begin();
Check("paste capture records only explicit planting, none here", DecorationPasteRecorder.CapturedIds.Count == 0 && DecorationPasteRecorder.IsRecording);
DecorationPasteRecorder.End();
Check("paste capture stops on End", !DecorationPasteRecorder.IsRecording);

// ---- A paste undo record selects only the entries the paste actually committed ----
bool[] noneCommitted = PasteCommitSelection.Build(3, null);
Check("empty commit list selects nothing", noneCommitted.Length == 3 && PasteCommitSelection.Count(noneCommitted) == 0);
bool[] mixedCommitted = PasteCommitSelection.Build(4, new[] { 1, 3, 3, -1, 4, 99 });
Check("mixed commit list marks only valid entries once", mixedCommitted.SequenceEqual(new[] { false, true, false, true }) && PasteCommitSelection.Count(mixedCommitted) == 2);
Check("zero-entry paste has no selectable commit", PasteCommitSelection.Build(0, new[] { 0 }).Length == 0);
DecorationPasteRecorder.Clear();
Check("paste capture exposes no entry indices after clear", DecorationPasteRecorder.CapturedEntryIndices.Count == 0);
DecorationPasteRecorder.Begin();
Check("paste entry indices stay empty without plant reports", DecorationPasteRecorder.CapturedEntryIndices.Count == 0);
DecorationPasteRecorder.End();

// The model strip is not a scroll view. Width is measured in canvas units, not screen pixels.
var layout = new BatchModelLayout();
var tiles = Enumerable.Range(0, 16).Select(_ => layout.Place(7.5f)).ToArray();
Check("sixteen single-digit model tiles fit in one row", layout.Rows == 1 && tiles.All(t => t.width == 39 && t.y == 144) &&
    tiles[^1].x + tiles[^1].width <= BatchModelLayout.Width && layout.FieldRows == 5);
var wrapped = layout.Place(7);
Check("next model wraps below the first row without losing the fourth field", wrapped.x == 0 && wrapped.y == 180 &&
    layout.Rows == 2 && layout.FieldRows == 4 && layout.ExtraHeight == 0);
var large = layout.Place(43.4f);
Check("only the tile with a large count grows", large.width >= BatchModelLayout.CountX + 44 + 2 && layout.Place(6).width == 39);
var production = new BatchModelLayout();
for (int i = 0; i < 16; ++i) production.Place(i == 2 || i == 3 ? 13 : 6);
Check("two 12-count labels do not strand the last lab on its own row", production.Rows == 1);
bool inside = true, separated = true;
var manyModels = new BatchModelLayout();
int lastY = -1, lastRight = 0;
for (int i = 0; i < 160; i++)
{
    float textWidth = 6.25f * (1 + i % 10);
    var cell = manyModels.Place(textWidth);
    inside &= cell.x >= 0 && cell.x + cell.width <= BatchModelLayout.Width &&
        cell.width - BatchModelLayout.CountX - 2 >= textWidth && cell.y + BatchModelLayout.TileHeight < manyModels.GroupsTop;
    separated &= (lastY == cell.y ? cell.x > lastRight : cell.y > lastY && cell.x == 0) &&
        manyModels.TableTop + 27 + manyModels.FieldRows * 39 < 480 + manyModels.ExtraHeight;
    lastY = cell.y;
    lastRight = cell.x + cell.width;
}
Check("mixed-width model tiles stay in bounds over many rows", inside && manyModels.Rows > 2);
Check("model grid, groups, settings and status have separate space", separated && manyModels.ExtraHeight > 0);
QuickBlueprintShelfChecks.Run(Check);
Check("quick library fits a 1-column header and matches approved stock-size cards and window sizes",
    QuickBlueprintLayout.Size(1,1,false) == (304,196) && QuickBlueprintLayout.Size(2,2,false) == (304,316) &&
    QuickBlueprintLayout.Size(5,2,false) == (596,316) && QuickBlueprintLayout.Size(5,4,false) == (596,556) &&
    QuickBlueprintLayout.Size(10,10,false) == (1146,1276) && QuickBlueprintLayout.Size(10,10,true) == (1146,1314));
Check("the PF gear and pin share a baseline and retain space before the close button at minimum width",
    QuickBlueprintLayout.GearSize == 32 && QuickBlueprintLayout.PinSize == 22 &&
    QuickBlueprintLayout.GearTop + QuickBlueprintLayout.GearSize / 2 == QuickBlueprintLayout.PinTop + QuickBlueprintLayout.PinSize / 2 &&
    QuickBlueprintLayout.Top - QuickBlueprintLayout.GearTop - QuickBlueprintLayout.GearSize == 6 &&
    QuickBlueprintLayout.MinimumWidth - QuickBlueprintLayout.HeaderRight - QuickBlueprintLayout.GearSize -
        QuickBlueprintLayout.GearGap - QuickBlueprintLayout.PinSize >= 121);
bool fits = true, proportional = true;
for (int cols = 1; cols <= 10; cols++)
for (int shownRows = 1; shownRows <= 10; shownRows++)
foreach (bool pick in new[] { false, true })
{
    var (width, height) = QuickBlueprintLayout.Size(cols, shownRows, pick);
    int contentW = QuickBlueprintLayout.CardWidth(cols);
    fits &= contentW == (cols - 1) * 110 + 100 && width >= contentW + 56 &&
            58 + (shownRows-1)*120 + 110 == height - (pick ? 66 : 28);
    foreach (int canvasH in new[] {900,960,1000,1024,1080,1120,1152,1200,1260,1280,1350,1440})
    foreach (float aspect in new[] {4f/3, 16f/9, 21f/9})
    {
        var (scale, dx, dy) = QuickBlueprintLayout.AnchorRange(canvasH*aspect, canvasH, width);
        var (shown, cards) = QuickBlueprintLayout.ExtendBelow(canvasH, scale, 0, height, pick);
        proportional &= scale == 1 && dx >= 0 && dy >= 0 && Math.Abs(dx + width - canvasH*aspect) < .001f &&
            dy + QuickBlueprintLayout.MinimumHeight == canvasH && shown == Math.Min(canvasH, height) &&
            cards == shown - (pick ? 124 : 86);
    }
}
Check("all 100 dimension pairs leave native-size cards clear of the title, frame and picker", fits);
Check("both window edges stay reachable for all 12 native heights at 4:3, 16:9 and 21:9", proportional);
var tiny = QuickBlueprintLayout.Fit(298,373,596,596);
Check("tiny custom canvas uses a single uniform downscale", tiny == (.5f,0f,75f));

var anchor = QuickBlueprintLayout.AnchorRange(1600, 900, 596);
Check("header's range is based on one row and leaves space for every title button", anchor == (1f,1004f,704f));
var shortAtSameTop = QuickBlueprintLayout.ExtendBelow(900, 1, 200, 196, false);
var tallAtSameTop = QuickBlueprintLayout.ExtendBelow(900, 1, 200, 316, false);
Check("showing one more row extends only the bottom by 120 units and retains a full-size first card",
    shortAtSameTop == (196f,110f) && tallAtSameTop == (316f,230f));
var limited = QuickBlueprintLayout.ExtendBelow(900, 1, 648, 316, false);
var pickingAtEdge = QuickBlueprintLayout.ExtendBelow(900, 1, 704, 234, true);
Check("screen bottom clips the card viewport, while the picker bar reserves its space below it",
    limited == (252f,166f) && pickingAtEdge == (196f,72f));
var tenRowsAtTop = QuickBlueprintLayout.ExtendBelow(1200, 1, 0, 1276, false);
var tenRowsAtBottom = QuickBlueprintLayout.ExtendBelow(1200, 1, 1004, 1276, false);
Check("ten rows keep native-size cards and the last row reachable at either edge of a 1200-unit canvas",
    tenRowsAtTop == (1200f,1114f) && tenRowsAtBottom == (196f,110f) &&
    1190 - tenRowsAtTop.cards == 76 && 1190 - tenRowsAtBottom.cards == 1080);
Check("auto-expansion from two to three rows leaves the two-row viewport unchanged and reveals the added row",
    QuickBlueprintLayout.Size(5, 2, false) == (596,316) && QuickBlueprintLayout.CardHeight(2) == 230 &&
    QuickBlueprintLayout.RevealRow(1, 0, 230, 350) == 0 && QuickBlueprintLayout.RevealRow(2, 0, 230, 350) == 120);
Check("auto-scroll clamps at the ends, brings hidden earlier rows back and works with blank reserved height",
    QuickBlueprintLayout.RevealRow(9, 0, 110, 1190) == 1080 && QuickBlueprintLayout.RevealRow(0, 1080, 110, 1190) == 0 &&
    QuickBlueprintLayout.RevealRow(0, 0, 230, 110) == 0 && QuickBlueprintLayout.RevealRow(9, 0, 72, 1190) == 1080);

bool anchoredInside = true, oldPlacement = true;
foreach (var (cw,ch) in new[] { (1600f,900f), (2133.333f,1200f), (2560f,1440f), (200f,120f), (1000f,80f) })
{
    foreach (float savedY in new[] { 0f, .1f, .5f, .9f, 1f })
    for (int cols = 1; cols <= 10; cols++)
    for (int shownRows = 1; shownRows <= 10; shownRows++)
    foreach (bool pick in new[] { false,true })
    {
        var (w,h) = QuickBlueprintLayout.Size(cols,shownRows,pick);
        var (s, tx, ty) = QuickBlueprintLayout.AnchorRange(cw,ch,w);
        float gap = (1-savedY)*ty;
        var (shown, cards) = QuickBlueprintLayout.ExtendBelow(ch,s,gap,h,pick);
        anchoredInside &= shown <= h && cards >= (pick ? 72f : 110f) &&
            Math.Abs(tx + w*s - cw) < .002f && gap >= 0 && gap + shown*s <= ch + .002f;
        if (cols == 5 && shownRows <= 4)
        {
            var old = QuickBlueprintLayout.Fit(cw,ch,w,h);
            float fromTop = (1-savedY)*old.travelY;
            float migrated = QuickBlueprintLayout.NormalizeTop(fromTop,ty,savedY);
            oldPlacement &= Math.Abs((1-migrated)*ty - fromTop) < .002f;
        }
    }
}
Check("new anchor and window bottom remain on-screen at all sizes, including tiny canvases", anchoredInside);
Check("four-field legacy positions migrate without changing their distance from the top", oldPlacement);
var clicks = new QuickClickPair();
Check("only double-click on one slot counts, and not the third click", !clicks.Accept(0,0) && !clicks.Accept(1,.1f) &&
    clicks.Accept(1,.2f) && !clicks.Accept(1,.25f));
clicks.Clear();
Check("cancelled drag and timeout both break a click pair", !clicks.Accept(1,.3f) && !clicks.Accept(1,.61f) && clicks.Accept(1,.88f));

// Inspector skin: native pane width is 394 - 2*6. Assert against native
// positions, not just a comparison of two derived values from the same class.
Check("inspector description leaves UXA and BeltSaver controls unobstructed",
    InspectorLayout.DescriptionHit < 12 + 61 && InspectorLayout.DescriptionHit >= 14 + 4*13 &&
    InspectorLayout.DescriptionInputTop >= 2+24+4 && InspectorLayout.DescriptionRow >= 2+24);
Check("inspector description keeps three short lines and grows with native input",
    InspectorLayout.DescriptionHeight(60) == 64 && InspectorLayout.DescriptionHeight(86) == 66 &&
    InspectorLayout.DescriptionHeight(440) == 420 && InspectorLayout.DescriptionHeight(60) == 64);
Check("inspector size column and anchor grid have separate hit rectangles",
    InspectorLayout.SizeInputX + InspectorLayout.SizeInputWidth < 202 && 202 < InspectorLayout.AnchorX &&
    InspectorLayout.AnchorPitch > InspectorLayout.AnchorSide && InspectorLayout.AnchorSide == 26 &&
    InspectorLayout.AnchorX + 2*InspectorLayout.AnchorPitch + InspectorLayout.AnchorSide <= 382 - 12 &&
    InspectorLayout.AnchorY + 2*InspectorLayout.AnchorPitch + InspectorLayout.AnchorSide <= InspectorLayout.SizeHeight);
Check("inspector section order puts logistics before size and shortcuts last",
    InspectorLayout.SectionOrder.SequenceEqual(new[] {
        InspectorSection.Description, InspectorSection.Facilities, InspectorSection.Foundation,
        InspectorSection.Decorations, InspectorSection.Recipes, InspectorSection.BeltMarkers,
        InspectorSection.Logistics, InspectorSection.SizeAnchor, InspectorSection.Shortcuts, InspectorSection.Share }));
Check("inspector top page fits intro, facilities and a full recipe row",
    160 + InspectorLayout.DescriptionInputTop + InspectorLayout.DescriptionHeight(82) + 3*InspectorLayout.Gap +
    44 + 46 + 26 + 2*InspectorLayout.Cell <= 657-30-55);
Check("inspector grids occupy the same span and stay inside viewport",
    InspectorLayout.GridX + 8*InspectorLayout.Cell == 380 && 2*InspectorLayout.LogisticsWidth == 368 &&
    InspectorLayout.Columns == 8 && InspectorLayout.LogisticsWidth == 184);
Check("inspector grids handle empty, incomplete and full rows for 0..256 entries",
    new[]{2,8}.All(n => Enumerable.Range(0,257).All(count =>
        InspectorLayout.Rows(count,n) == (int)Math.Ceiling(count/(double)n))));
Check("inspector slot limit digits are 16 with a 12-point caption to their left",
    InspectorLayout.LimitFontSize == 16 && InspectorLayout.LimitCaptionSize == 12 &&
    InspectorLayout.LimitCaptionWidth > 0 && InspectorLayout.LimitCaptionGap > 0 &&
    InspectorLayout.LimitBoxWidth >= 38 && InspectorLayout.LimitBoxWidth < InspectorLayout.LogisticsWidth);
Check("inspector slot captions reserve space between mode text and right-aligned digits",
    new[]{7f,19f,38f,40f,43f}.All(width =>
        InspectorLayout.LimitCaptionXFor(width) == InspectorLayout.LimitCaptionX &&
        InspectorLayout.ModeWidthFor(width) == InspectorLayout.ModeWidth &&
        InspectorLayout.ModeLeft + InspectorLayout.ModeWidth + 2f <= InspectorLayout.LimitCaptionX &&
        InspectorLayout.LimitCaptionX + InspectorLayout.LimitCaptionWidth + InspectorLayout.LimitCaptionGap <=
        InspectorLayout.LimitRight - width + .01f) && InspectorLayout.ModeWidth >= 52f);
Check("inspector slot captions stay in one column and only shift for unusually wide counts",
    new[]{57f,76f}.All(width =>
        InspectorLayout.LimitCaptionXFor(width) < InspectorLayout.LimitCaptionX &&
        InspectorLayout.LimitCaptionXFor(width) + InspectorLayout.LimitCaptionWidth + InspectorLayout.LimitCaptionGap <=
        InspectorLayout.LimitRight - width + .01f &&
        InspectorLayout.ModeWidthFor(width) > 1f &&
        InspectorLayout.ModeLeft + InspectorLayout.ModeWidthFor(width) + 2f <= InspectorLayout.LimitCaptionXFor(width)));
Check("inspector keycap and description do not overlap",
    12+InspectorLayout.KeyWidth+12 <= InspectorLayout.HelpX && InspectorLayout.HelpX + InspectorLayout.HelpWidth <= 382-12);
Check("inspector key legend fits, with two visible breaks and wrapped translations",
    Enumerable.Range(0,15).Where(i => InspectorLayout.GroupGap(i) > 0).SequenceEqual(new[]{6,12}) &&
    Enumerable.Range(0,15).Sum(i => InspectorLayout.GroupGap(i) + InspectorLayout.KeyHeight(18)) +
        InspectorLayout.KeyFooterHeight == 366 && InspectorLayout.KeyHeight(35.1f) == 38);

// Inspector hover tooltips and the logistics slot limit.
Check("inspector signal ranges mirror native icon lookup",
    InspectorTipRules.ClassifySignal(0) == HintSignalKind.Unknown &&
    InspectorTipRules.ClassifySignal(1) == HintSignalKind.General &&
    InspectorTipRules.ClassifySignal(999) == HintSignalKind.General &&
    InspectorTipRules.ClassifySignal(1000) == HintSignalKind.Item &&
    InspectorTipRules.ClassifySignal(11999) == HintSignalKind.Item &&
    InspectorTipRules.ClassifySignal(12000) == HintSignalKind.Vein &&
    InspectorTipRules.ClassifySignal(19999) == HintSignalKind.Vein &&
    InspectorTipRules.ClassifySignal(20000) == HintSignalKind.Recipe &&
    InspectorTipRules.ClassifySignal(39999) == HintSignalKind.Recipe &&
    InspectorTipRules.ClassifySignal(40000) == HintSignalKind.Tech &&
    InspectorTipRules.ClassifySignal(59999) == HintSignalKind.Tech &&
    InspectorTipRules.ClassifySignal(60000) == HintSignalKind.Unknown);
var stationParams = new int[2048];
stationParams[3] = 10000;
stationParams[6 + 3] = 0;
stationParams[12 + 3] = -7;
Check("logistics slot limit reads itemCountMax at offset 3",
    InspectorTipRules.ReadItemCountMax(stationParams, 0) == 10000 &&
    InspectorTipRules.ReadItemCountMax(stationParams, 1) == 0 &&
    InspectorTipRules.ReadItemCountMax(stationParams, 2) == 0);
Check("logistics slot limit tolerates missing or out-of-range parameters",
    InspectorTipRules.ReadItemCountMax(null, 0) == 0 &&
    InspectorTipRules.ReadItemCountMax(new[] { 1, 2, 3 }, 0) == 0 &&
    InspectorTipRules.ReadItemCountMax(stationParams, -1) == 0 &&
    InspectorTipRules.ReadItemCountMax(stationParams, 400) == 0);
var tipCanvas = new Rect(0f, 0f, 1600f, 900f);
var tipBox = new Rect(-129f, -69f, 258f, 69f);
Check("tooltip clamp keeps an in-bounds simple tip unchanged",
    InspectorTipRules.ClampTipPosition(new Vector2(671f, 300f), new Vector2(.5f, 0f), tipCanvas, tipBox) == new Vector2(671f, 300f));
Check("tooltip clamp pulls left, right, bottom and top edge tips inside the canvas",
    InspectorTipRules.ClampTipPosition(new Vector2(800f, 300f), new Vector2(.5f, 0f), tipCanvas, tipBox) == new Vector2(671f, 300f) &&
    InspectorTipRules.ClampTipPosition(new Vector2(-900f, 300f), new Vector2(.5f, 0f), tipCanvas, tipBox) == new Vector2(-671f, 300f) &&
    InspectorTipRules.ClampTipPosition(new Vector2(671f, 20f), new Vector2(.5f, 0f), tipCanvas, tipBox) == new Vector2(671f, 69f) &&
    InspectorTipRules.ClampTipPosition(new Vector2(671f, 950f), new Vector2(.5f, 0f), tipCanvas, tipBox) == new Vector2(671f, 900f));

// Space auto-foundation vein burial: mirror native AddReformGridId cell mapping.
const int GridSegment = 200;
const int GridLatitudeCount = 500;
static int GridId(int x, int y) => (x << 16) | y;
static int EquatorLongitudeCount(int _) => 200;
static Vector3 EquatorPoint(float longitudeRad, float latitudeRad = 0f)
{
    float cosLat = MathF.Cos(latitudeRad);
    return new Vector3(cosLat * MathF.Sin(longitudeRad), MathF.Sin(latitudeRad), -cosLat * MathF.Cos(longitudeRad));
}
var cellOneZero = new HashSet<int> { GridId(1, 0) };
var cellZeroZero = new HashSet<int> { GridId(0, 0) };
var cellFiveHundredZero = new HashSet<int> { GridId(500, 0) };
Check("auto-foundation grid map: equator origin belongs to cell 1,0",
    AutoFoundationGridMap.IsUnderAnyGrid(EquatorPoint(0f), cellOneZero, GridSegment, GridLatitudeCount, EquatorLongitudeCount) &&
    !AutoFoundationGridMap.IsUnderAnyGrid(EquatorPoint(0f), cellZeroZero, GridSegment, GridLatitudeCount, EquatorLongitudeCount));
Check("auto-foundation grid map: half-cell boundary checks both adjacent cells",
    AutoFoundationGridMap.IsUnderAnyGrid(EquatorPoint(0.5f * 2f * MathF.PI / (200f * 5f)), cellFiveHundredZero, GridSegment, GridLatitudeCount, EquatorLongitudeCount) &&
    AutoFoundationGridMap.IsUnderAnyGrid(EquatorPoint(0.5f * 2f * MathF.PI / (200f * 5f)), cellOneZero, GridSegment, GridLatitudeCount, EquatorLongitudeCount) &&
    !AutoFoundationGridMap.IsUnderAnyGrid(EquatorPoint(0.5f * 2f * MathF.PI / (200f * 5f)), new HashSet<int> { GridId(2, 0) }, GridSegment, GridLatitudeCount, EquatorLongitudeCount));
Check("auto-foundation grid map: empty, degenerate and invalid inputs stay false",
    !AutoFoundationGridMap.IsUnderAnyGrid(EquatorPoint(0f), new HashSet<int>(), GridSegment, GridLatitudeCount, EquatorLongitudeCount) &&
    !AutoFoundationGridMap.IsUnderAnyGrid(Vector3.zero, cellOneZero, GridSegment, GridLatitudeCount, EquatorLongitudeCount) &&
    !AutoFoundationGridMap.IsUnderAnyGrid(EquatorPoint(0f), cellOneZero, 0, GridLatitudeCount, EquatorLongitudeCount));
(int hotkeyPass, int hotkeyFail) = HotkeyPlanChecks.Run();
pass += hotkeyPass; fail += hotkeyFail;
Console.WriteLine($"SUMMARY PASS={pass} FAIL={fail}");
return fail == 0 ? 0 : 1;
