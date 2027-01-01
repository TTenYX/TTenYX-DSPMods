using System;
using System.Collections.Generic;
using UnityEngine;
using BlueprintPlus.BulkRemoval;
using BlueprintPlus.Decoration;

namespace BlueprintTweaks
{
    public class DragRemoveBuildTool : BuildTool
    {
        private const int RaycastLayerMask = 8720;
        private const float GroundRayDistance = 800f;
        private const float ProbeHeight = 10f;
        private const float ProbeDistance = 20f;
        private const float GroundClearance = 0.2f;
        private const float PoleCutoff = 1.5707864f;
        private const float PoleLatitude = 1.5707964f;
        private const float OpenPoleSpan = 628.31854f;
        private const float Pi = 3.1415927f;
        private const float TwoPi = 6.2831855f;
        private const int InitialPreviewCapacity = 256;
        private const int PreviewAnimStride = 20;
        private const int InserterRendererType = 2;
        private const int LabRendererType = 3;

        public int segment => planet.aux.activeGrid?.segment ?? 200;

        public bool castTerrain;

        public bool castGround;

        public Vector3 castGroundPos = Vector3.zero;

        public Vector3 castGroundPosSnapped = Vector3.zero;

        public int castObjectId;

        public Vector3 castObjectPos;

        public bool cursorValid;

        public Vector3 cursorTarget;

        public Vector3 startGroundPosSnapped = Vector3.zero;

        public Vector3 lastGroundPosSnapped = Vector3.zero;

        public BPGratBox selectGratBox = BPGratBox.zero;

        public BPGratBox lastSelectGratBox = BPGratBox.zero;

        public BPGratBox selectArcBox = BPGratBox.zero;

        public HashSet<int> selectObjIds;

        public BuildPreview[] bpPool;

        public AnimData[] animPool;

        public ComputeBuffer animBuffer;

        public int bpCursor = 1;

        public bool isSelecting;

        private int previewCapacity;

        private int[] previewRecycle;

        private int previewRecycleCursor;

        private List<int> chainBuffer;

        private UIMessageBox dismantleQueryBox;

        private bool waitingForPlayerInput;

        private struct PrebuildMark
        {
            public int ProtoId;
            public int ModelIndex;
            public Vector3 Pos;
        }

        private readonly Dictionary<int, PrebuildMark> selectedPrebuildMarks = new Dictionary<int, PrebuildMark>();
        private readonly Dictionary<int, RemovalNode> selectedIdentities = new Dictionary<int, RemovalNode>();
        private readonly HashSet<int> selectedRootIds = new HashSet<int>();
        private readonly List<DecorationVegetationSnapshot> selectedVegetation = new List<DecorationVegetationSnapshot>();

        public override void _OnInit()
        {
            selectObjIds = new HashSet<int>();
            selectedPrebuildMarks.Clear();
            selectedIdentities.Clear();
            selectedRootIds.Clear();
            selectedVegetation.Clear();

            ResizePreviewBuffers(InitialPreviewCapacity);
            waitingForPlayerInput = false;
        }

        public override void _OnFree()
        {
            selectObjIds = null;
            selectedPrebuildMarks.Clear();
            selectedIdentities.Clear();
            selectedRootIds.Clear();
            selectedVegetation.Clear();
            FreeBuildPreviews();
            waitingForPlayerInput = false;
        }

        public override void _OnOpen()
        {
            ClearSelection();
            ResetBuildPreviews();
            castTerrain = false;
            castGround = false;
            castGroundPos = Vector3.zero;
            ResetPointerState();
            isSelecting = false;
        }

        public override void _OnClose()
        {
            DismantleQueryRemove();
            ResetAfterSelection();
        }

        public override void NotifyBuilt(int preObjId, int postObjId)
        {
            base.NotifyBuilt(preObjId, postObjId);
            if (preObjId >= 0 || selectObjIds == null) return;

            // A selected planned object finished while its drag box or the
            // confirmation dialog was open. Follow it to the real entity id;
            // leaving the old negative id would silently skip it (or refer to
            // a different prebuild if the slot is reused).
            if (selectObjIds.Remove(preObjId))
            {
                selectObjIds.Add(postObjId);
            }
            selectedPrebuildMarks.Remove(preObjId);
            if (selectedIdentities.TryGetValue(preObjId, out RemovalNode identity))
            {
                selectedIdentities.Remove(preObjId);
                if (RemovalSnapshotBuilder.TryReadNode(factory, this, postObjId, out RemovalNode live))
                    selectedIdentities[postObjId] = live;
                if (selectedRootIds.Remove(preObjId)) selectedRootIds.Add(postObjId);
            }
        }

        public override void NotifyDismantled(int objId)
        {
            base.NotifyDismantled(objId);
            if (selectObjIds == null) return;
            selectObjIds.Remove(objId);
            if (objId < 0) selectedPrebuildMarks.Remove(objId);
            selectedIdentities.Remove(objId);
            selectedRootIds.Remove(objId);
        }

        private void ResetAfterSelection()
        {
            isSelecting = false;
            ClearSelection();
            ResetBuildPreviews();
            ResetPointerState();
        }

        private void ResetPointerState()
        {
            isSelecting = false;
            castGroundPosSnapped = Vector3.zero;
            startGroundPosSnapped = Vector3.zero;
            lastGroundPosSnapped = Vector3.zero;
            selectGratBox = BPGratBox.zero;
            lastSelectGratBox = BPGratBox.zero;
            selectArcBox = BPGratBox.zero;
            castObjectId = 0;
            castObjectPos = Vector3.zero;
            cursorValid = false;
            cursorTarget = Vector3.zero;
            waitingForPlayerInput = false;
        }

        public override void _OnTick(long time)
        {
            UpdateRaycast();
            Operating();
            if (active)
            {
                UpdatePreviewModels(actionBuild.model);
            }
        }

        public override bool DetermineActive()
        {
            if (actionBuild.blueprintMode != EBlueprintMode.None) return false;

            return BlueprintPlus.Config.ModConfig.DragRemove.Value && BlueprintPlus.Core.RuntimeState.WorldEditsAllowed && controller.cmd.mode == -1 && actionBuild.dismantleTool.cursorType == 2;
        }

        public void UpdateRaycast()
        {
            castTerrain = false;
            castGround = false;
            castGroundPos = Vector3.zero;
            castGroundPosSnapped = Vector3.zero;
            castObjectId = 0;
            castObjectPos = Vector3.zero;
            cursorValid = false;
            cursorTarget = Vector3.zero;

            if (!VFInput.onGUI && VFInput.inScreen)
            {
                if (Physics.Raycast(mouseRay, out RaycastHit groundHit, GroundRayDistance, RaycastLayerMask, QueryTriggerInteraction.Collide))
                {
                    castGround = true;
                    Layer hitLayer = (Layer)groundHit.collider.gameObject.layer;
                    castTerrain = hitLayer == Layer.Terrain || hitLayer == Layer.Water;

                    castGroundPos = groundHit.point;
                    controller.cmd.test = groundHit.point;
                    controller.cmd.target = groundHit.point;

                    Vector3 snappedSurface = actionBuild.planetAux.Snap(castGroundPos, castTerrain);
                    castGroundPosSnapped = SnapToShellAndProbe(snappedSurface);
                    cursorTarget = castGroundPosSnapped;
                    cursorValid = true;
                }

                int pickedObjectId = PickFirstRaycastObject();
                if (pickedObjectId != 0)
                {
                    castObjectId = pickedObjectId;
                    castObjectPos = GetObjectPose(pickedObjectId).position;
                    controller.cmd.test = castObjectPos;

                    castGroundPos = castObjectPos;
                    castGroundPosSnapped = SnapToShellAndProbe(castObjectPos);
                    cursorTarget = castGroundPosSnapped;
                    cursorValid = true;
                }
            }

            controller.cmd.state = cursorValid ? 1 : 0;
            controller.cmd.target = cursorValid ? cursorTarget : Vector3.zero;
        }

        private int PickFirstRaycastObject()
        {
            RaycastData[] hits = controller.cmd.raycast.castAll;
            int hitCount = controller.cmd.raycast.castAllCount;
            for (int i = 0; i < hitCount; i++)
            {
                EObjectType hitType = hits[i].objType;
                if (hitType == EObjectType.Entity)
                {
                    return hits[i].objId;
                }

                if (hitType == EObjectType.Prebuild)
                {
                    return -hits[i].objId;
                }
            }

            return 0;
        }

        private Vector3 SnapToShellAndProbe(Vector3 source)
        {
            Vector3 shellPoint = source.normalized * (planet.realRadius + GroundClearance);
            controller.cmd.test = shellPoint;

            Vector3 up = shellPoint.normalized;
            if (Physics.Raycast(new Ray(shellPoint + up * ProbeHeight, -up), out RaycastHit probeHit, ProbeDistance, RaycastLayerMask, QueryTriggerInteraction.Collide))
            {
                controller.cmd.test = probeHit.point;
            }

            return shellPoint;
        }

        public void Operating()
        {
            if (waitingForPlayerInput) return;

            if (!isSelecting && VFInput.blueprintCopyOperate0.onDown && cursorValid)
            {
                isSelecting = true;
                startGroundPosSnapped = castGroundPosSnapped;
                lastGroundPosSnapped = startGroundPosSnapped;
                SeedSelectionBox();
                VFInput.UseMouseLeft();
                DetermineSelectGratBox();
                DetermineAddSelection();
                lastSelectGratBox = selectGratBox;
            }

            if (isSelecting && !waitingForPlayerInput)
            {
                // Apply the cursor position from this frame before deciding on
                // release. Otherwise releasing after moving would confirm the
                // previous frame's box rather than the visible one.
                if (cursorValid)
                {
                    DetermineSelectGratBox();
                    if (lastSelectGratBox != selectGratBox)
                    {
                        DetermineAddSelection();
                        lastSelectGratBox = selectGratBox;
                    }
                }

                DragReleaseAction action = DragReleasePolicy.Decide(
                    isSelecting: true,
                    waitingForPlayerInput: false,
                    cancelReleased: VFInput.rtsCancel.onUp,
                    confirmReleased: VFInput.blueprintCopyOperate0.onUp,
                    explicitConfirm: VFInput.blueprintCopyOperate1.onDown,
                    cursorValid: cursorValid);

                if (action == DragReleaseAction.Cancel)
                {
                    isSelecting = false;
                    startGroundPosSnapped = castGroundPosSnapped;
                    lastGroundPosSnapped = startGroundPosSnapped;
                    ClearSelection();
                    ResetBuildPreviews();
                    return;
                }

                if (action == DragReleaseAction.Commit)
                {
                    CheckDismantle();
                    if (waitingForPlayerInput) return;

                    VFInput.UseMouseLeft();
                    VFInput.UseEnterConfirm();
                    return;
                }

                bool dragged = (castGroundPosSnapped - startGroundPosSnapped).sqrMagnitude > 0.01f;
                if (dragged)
                {
                    ReDeterminePreviews();
                }
                return;
            }

            if (!isSelecting)
            {
                startGroundPosSnapped = castGroundPosSnapped;
                ReDeterminePreviews();
            }
        }

        public void CheckDismantle()
        {
            RefreshSelectionTargets();
            if (selectObjIds.Count == 0)
            {
                DismantleAction();
                return;
            }

            bool instant = GameMain.preferences.instantDismantle && GameMain.sandboxToolsEnabled;
            if (BuildTool_Dismantle.showDemolishContainerQuery && !instant)
            {
                foreach (int objId in new List<int>(selectObjIds))
                {
                    if (objId <= 0) continue;

                    PrefabDesc desc = GetValidPrefab(objId);
                    if (desc == null) continue;
                    EntityData entity = factory.entityPool[objId];

                    if (desc.isStorage && !desc.isBattleBase &&
                        !factory.factoryStorage.TryTakeBackItems_Storage(player.package, entity.storageId))
                    {
                        ShowDismantleQuery("拆除储物仓标题", "拆除储物仓文字");
                        return;
                    }

                    if (desc.isTank && !factory.factoryStorage.TryTakeBackItems_Tank(player.package, entity.tankId))
                    {
                        ShowDismantleQuery("拆除储液罐标题", "拆除储液罐文字");
                        return;
                    }

                    if (desc.isStation)
                    {
                        StationComponent station = factory.transport.stationPool[entity.stationId];
                        if (station == null) continue;

                        if (station.isVeinCollector)
                        {
                            if (station.storage != null && station.storage.Length > 0 && station.storage[0].count > 0)
                            {
                                ShowDismantleQuery("拆除大型采矿机标题", "拆除大型采矿机文字");
                                return;
                            }
                            continue;
                        }

                        bool occupied = station.workDroneCount > 0 || station.workShipCount > 0;
                        if (!occupied && station.storage != null)
                        {
                            for (int i = 0; i < station.storage.Length; i++)
                            {
                                ref StationStore store = ref station.storage[i];
                                if (store.count > 0 ||
                                    store.remoteLogic == ELogisticStorage.Demand ||
                                    store.localLogic == ELogisticStorage.Demand ||
                                    store.localOrder != 0 ||
                                    store.remoteOrder != 0)
                                {
                                    occupied = true;
                                    break;
                                }
                            }
                        }

                        if (occupied)
                        {
                            ShowDismantleQuery("拆除物流站标题", "拆除物流站文字");
                            return;
                        }
                    }

                    if (desc.isBattleBase)
                    {
                        // The native dismantle precheck treats the battle base
                        // as two inventories: ordinary storage and fighters.
                        // Both must fit; otherwise the user is asked first.
                        bool storageFits = factory.factoryStorage.TryTakeBackItems_Storage(player.package, entity.storageId);
                        bool fightersFit = factory.defenseSystem.TryTakeBackItems_BattleBase(player.package, entity.battleBaseId);
                        if (!(storageFits && fightersFit))
                        {
                            ShowDismantleQuery("拆除战场分析基站标题", "拆除战场分析基站文字");
                            return;
                        }
                    }
                }
            }

            DismantleAction();
        }

        private void ShowDismantleQuery(string titleKey, string messageKey)
        {
            dismantleQueryBox = UIMessageBox.Show(titleKey.Translate(), messageKey.Translate(), "否".Translate(), "是".Translate(), 0, DismantleQueryCancel, DismantleQueryConfirm);
            waitingForPlayerInput = true;
        }

        public void DismantleAction()
        {
            RefreshSelectionTargets();
            if (selectObjIds.Count > 0 || selectedVegetation.Count > 0)
            {
                RemovalSnapshot expected = new RemovalSnapshot(selectedIdentities.Values);
                var vegetation = new List<DecorationVegetationSnapshot>(selectedVegetation);
                DismantleResult result = RemoveHelper.ExecutePlannedRemoval(
                    factory,
                    new List<int>(selectObjIds),
                    BlueprintTweaksPlugin.excludeStations.Value,
                    expected,
                    vegetation);
                if (result.Clean && result.FailedVegetationCount == 0 &&
                    (result.DeletedIds.Count > 0 || result.DeletedVegetationCount > 0))
                {
                    VFAudio.Create("demolish-large", null, GameMain.mainPlayer.position, true, 5);
                }
                else if (result.FailedIds.Count > 0 || result.StaleIds.Count > 0 || result.FailedVegetationCount > 0)
                {
                    BlueprintTweaksPlugin.logger.LogWarning(
                        $"F3 dismantle incomplete: deleted buildings {result.DeletedIds.Count}, vegetation {result.DeletedVegetationCount}; failed {result.FailedIds.Count}, stale {result.StaleIds.Count}, excluded {result.ExcludedIds.Count}, failed vegetation {result.FailedVegetationCount}.");
                }
            }

            ResetAfterSelection();
        }

        public void DismantleQueryCancel()
        {
            dismantleQueryBox = null;
            ResetAfterSelection();
        }

        public void DismantleQueryConfirm()
        {
            dismantleQueryBox = null;
            waitingForPlayerInput = false;
            DismantleAction();
        }

        public void DismantleQueryRemove()
        {
            if (dismantleQueryBox != null)
            {
                dismantleQueryBox.OnButton1Click();
                dismantleQueryBox = null;
            }

            waitingForPlayerInput = false;
        }

        private void SeedSelectionBox()
        {
            BlueprintUtils.GetMinimumGratBox(startGroundPosSnapped.normalized, ref selectGratBox);
            selectArcBox = selectGratBox;

            if (selectArcBox.y >= PoleCutoff)
            {
                selectArcBox.y = selectArcBox.w = PoleLatitude;
                selectArcBox.z = selectArcBox.x + OpenPoleSpan;
            }
            else if (selectArcBox.y <= -PoleCutoff)
            {
                selectArcBox.y = selectArcBox.w = -PoleLatitude;
                selectArcBox.z = selectArcBox.x + OpenPoleSpan;
            }

            lastSelectGratBox = selectGratBox;
        }

        public void DetermineSelectGratBox()
        {
            if (!cursorValid) return;

            Vector3 cursorNormalized = castGroundPosSnapped.normalized;
            Vector3 anchorNormalized = lastGroundPosSnapped.normalized;
            Vector3 startNormalized = startGroundPosSnapped.normalized;

            float cursorLongitude = BlueprintUtils.GetLongitudeRad(cursorNormalized);
            float anchorLongitude = BlueprintUtils.GetLongitudeRad(anchorNormalized);
            float cursorLatitude = BlueprintUtils.GetLatitudeRad(cursorNormalized);
            bool atPole = cursorLatitude >= PoleCutoff || cursorLatitude <= -PoleCutoff;

            float longitudeDelta = atPole ? 0f : cursorLongitude - anchorLongitude;
            longitudeDelta = Mathf.Repeat(longitudeDelta + Pi, TwoPi) - Pi;

            selectArcBox.endLongitudeRad += longitudeDelta;
            selectArcBox.endLatitudeRad = cursorLatitude;

            selectGratBox = selectArcBox;
            selectGratBox.x = Mathf.Min(selectArcBox.x, selectArcBox.z);
            selectGratBox.z = Mathf.Max(selectArcBox.x, selectArcBox.z);

            if (selectArcBox.x < selectArcBox.z)
            {
                float upperLimit = selectGratBox.x + TwoPi - 1E-05f - 4E-06f;
                if (selectGratBox.z > upperLimit)
                {
                    selectGratBox.z = upperLimit;
                }

                selectGratBox.z = Mathf.Repeat(selectGratBox.z + Pi, TwoPi) - Pi;
            }
            else
            {
                float lowerLimit = selectGratBox.z - TwoPi + 1E-05f + 4E-06f;
                if (selectGratBox.x < lowerLimit)
                {
                    selectGratBox.x = lowerLimit;
                }

                selectGratBox.x = Mathf.Repeat(selectGratBox.x + Pi, TwoPi) - Pi;
            }

            selectGratBox.y = Mathf.Min(selectArcBox.y, selectArcBox.w);
            selectGratBox.w = Mathf.Max(selectArcBox.y, selectArcBox.w);

            Vector3 marginReference = Mathf.Abs(castGroundPosSnapped.y) < Mathf.Abs(startGroundPosSnapped.y)
                ? cursorNormalized
                : startNormalized;
            float longitudeMargin = BlueprintUtils.GetLongitudeRadPerGrid(marginReference) * 0.33f;
            selectGratBox.Extend(longitudeMargin, 0.002f);

            if (!atPole)
            {
                lastGroundPosSnapped = castGroundPosSnapped;
            }
        }

        public void DetermineAddSelection()
        {
            selectObjIds.Clear();
            selectedIdentities.Clear();
            selectedRootIds.Clear();
            selectedVegetation.Clear();

            bool tinyArc = Mathf.Abs(selectArcBox.x - selectArcBox.z) < 0.01f
                && Mathf.Abs(selectArcBox.y - selectArcBox.w) < 0.01f;
            var roots = new List<int>();
            if (tinyArc && castObjectId != 0)
            {
                if (ShouldAddObject(castObjectId))
                {
                    roots.Add(castObjectId);
                }
            }
            else
            {
                EntityData[] entities = factory.entityPool;
                for (int i = 1; i < factory.entityCursor; i++)
                {
                    if (entities[i].id == i && selectGratBox.InGratBox(entities[i].pos) && ShouldAddObject(i))
                    {
                        roots.Add(i);
                    }
                }

                PrebuildData[] prebuilds = factory.prebuildPool;
                for (int i = 1; i < factory.prebuildCursor; i++)
                {
                    if (prebuilds[i].id == i && selectGratBox.InGratBox(prebuilds[i].pos) && ShouldAddObject(-i))
                    {
                        roots.Add(-i);
                    }
                }
            }

            // Vegetation is part of the F3 box selection too (only when the
            // decoration runtime is active). A tiny click that hit a building
            // must not also grab nearby trees.
            if (DecorationRuntime.Active && !(tinyArc && castObjectId != 0))
            {
                List<int> vegeIds = DecorationSnapshotUtil.CollectInBox(factory, selectGratBox);
                var seenVege = new HashSet<int>();
                for (int i = 0; i < vegeIds.Count; i++)
                {
                    int vegeId = vegeIds[i];
                    if (vegeId == 0 || !seenVege.Add(vegeId)) continue;
                    if (DecorationSnapshotUtil.TryCapture(factory, vegeId, out DecorationVegetationSnapshot snap) && snap != null)
                        selectedVegetation.Add(snap);
                }
            }

            if (roots.Count == 0 && selectedVegetation.Count == 0)
            {
                RememberSelectedPrebuilds();
                DeterminePreviews();
                return;
            }

            // Main-thread freeze of the reachable graph (complete fixed-point
            // input), then the legacy chain-reaction pre-selection as extra
            // roots (gated by ShouldAddObject), then the pure planner.
            RemovalSnapshot snapshot = RemovalSnapshotBuilder.CaptureGraph(factory, this, roots, RemovalMode.DragRemove);
            if (VFInput._chainReaction)
            {
                var rootLookup = new HashSet<int>(roots);
                var extraRoots = new List<int>();
                for (int r = 0; r < roots.Count; r++)
                {
                    if (!snapshot.TryGet(roots[r], out RemovalNode rootNode)) continue;
                    int slotCount = Mathf.Min(rootNode.SlotCount, RemovalNode.PortCount);
                    for (int port = 0; port < slotCount; port++)
                    {
                        int linkedId = rootNode.Links[port];
                        if (linkedId == 0 || !rootLookup.Add(linkedId)) continue;
                        if (ShouldAddObject(linkedId)) extraRoots.Add(linkedId);
                    }
                }
                if (extraRoots.Count > 0)
                {
                    roots.AddRange(extraRoots);
                    snapshot = RemovalSnapshotBuilder.CaptureGraph(factory, this, roots, RemovalMode.DragRemove);
                }
            }

            RemovalPlan plan = RemovalPlanner.Plan(snapshot, RemovalMode.DragRemove, roots);
            for (int i = 0; i < plan.PlannedIds.Length; i++)
            {
                int id = plan.PlannedIds[i];
                if (!snapshot.TryGet(id, out RemovalNode node)) continue;
                selectObjIds.Add(id);
                selectedIdentities[id] = node;
            }
            for (int i = 0; i < plan.RootIds.Length; i++) selectedRootIds.Add(plan.RootIds[i]);

            RememberSelectedPrebuilds();
            DeterminePreviews();
        }

        private void RememberSelectedPrebuilds()
        {
            selectedPrebuildMarks.Clear();
            PrebuildData[] prebuilds = factory.prebuildPool;
            foreach (int objId in selectObjIds)
            {
                if (objId >= 0) continue;
                int index = -objId;
                if (index >= prebuilds.Length || prebuilds[index].id != index) continue;
                selectedPrebuildMarks[objId] = new PrebuildMark
                {
                    ProtoId = prebuilds[index].protoId,
                    ModelIndex = prebuilds[index].modelIndex,
                    Pos = prebuilds[index].pos
                };
            }
        }

        /// <summary>
        /// Revalidates the stored selection against the live factory and current
        /// reach/coverage/filter rules. A negative id only survives while its
        /// recorded prebuild still occupies that slot with the same identity.
        /// </summary>
        public void RefreshSelectionTargets()
        {
            if (selectObjIds == null) return;

            // Revalidation BEFORE deletion: every selected object must still
            // have the same frozen identity. Root eligibility (ShouldAddObject:
            // filter/range/coverage) is rechecked for ROOTS only; dependencies
            // added by the closure are not dropped by the root filters.
            var invalid = new List<int>();
            foreach (int objId in new List<int>(selectObjIds))
            {
                if (!RemovalSnapshotBuilder.TryReadNode(factory, this, objId, out RemovalNode live))
                {
                    invalid.Add(objId);
                    continue;
                }
                if (!selectedIdentities.TryGetValue(objId, out RemovalNode expected))
                {
                    // Should not happen for selections created by this build;
                    // adopt the live node rather than silently dropping it.
                    selectedIdentities[objId] = live;
                    selectedRootIds.Add(objId);
                    expected = live;
                }
                if (!expected.SameIdentity(live))
                {
                    invalid.Add(objId);
                    continue;
                }
                if (selectedRootIds.Contains(objId) && !ShouldAddObject(objId))
                {
                    invalid.Add(objId);
                }
            }

            for (int i = 0; i < invalid.Count; i++)
            {
                int objId = invalid[i];
                selectObjIds.Remove(objId);
                selectedIdentities.Remove(objId);
                selectedRootIds.Remove(objId);
                selectedPrebuildMarks.Remove(objId);
            }

            // Vegetation roots: drop only entries that vanished, changed
            // identity, or when the decoration runtime became inactive.
            for (int i = selectedVegetation.Count - 1; i >= 0; i--)
            {
                DecorationVegetationSnapshot snap = selectedVegetation[i];
                if (snap == null || !DecorationRuntime.Active ||
                    !DecorationSnapshotUtil.TryCapture(factory, snap.Id, out DecorationVegetationSnapshot live) ||
                    !DecorationSnapshotUtil.SameIdentity(snap, live))
                {
                    selectedVegetation.RemoveAt(i);
                }
            }
        }

        private PrefabDesc GetValidPrefab(int objId)
        {
            if (objId > 0)
            {
                if (objId >= factory.entityPool.Length || factory.entityPool[objId].id != objId) return null;
            }
            else if (objId < 0)
            {
                int index = -objId;
                if (index >= factory.prebuildPool.Length || factory.prebuildPool[index].id != index) return null;
            }
            else
            {
                return null;
            }

            try
            {
                return GetPrefabDesc(objId);
            }
            catch (Exception)
            {
                return null;
            }
        }

        public bool ShouldAddObject(int objId)
        {
            PrefabDesc desc = GetValidPrefab(objId);
            if (desc == null) return false;

            bool allowed;
            if (desc.isStation)
            {
                allowed = !BlueprintTweaksPlugin.excludeStations.Value;
            }
            else if (desc.isInserter)
            {
                allowed = actionBuild.dismantleTool.filterInserter;
            }
            else if (desc.isBelt)
            {
                allowed = actionBuild.dismantleTool.filterBelt;
            }
            else
            {
                allowed = actionBuild.dismantleTool.filterFacility;
            }

            if (!allowed) return false;
            if (!IsWithinBuildReach(objId)) return false;
            if (IsCovered(objId, desc)) return false;
            return true;
        }

        private bool IsWithinBuildReach(int objId)
        {
            Vector3 origin = player.position;
            PlanetData planetData = player.planetData;
            if (planetData != null && planetData.type == EPlanetType.Gas)
            {
                origin = origin.normalized;
                origin *= planetData.realRadius;
            }

            Vector3 objectPos = GetObjectPose(objId).position;
            float range = player.mecha.buildArea;
            return (objectPos - origin).sqrMagnitude <= range * range;
        }

        private bool IsCovered(int objId, PrefabDesc desc)
        {
            if (!desc.multiLevel && !desc.isBattleBase) return false;

            factory.ReadObjectConn(objId, 15, out _, out int otherObjId, out _);
            if (otherObjId != 0) return true;

            factory.ReadObjectConn(objId, 13, out _, out otherObjId, out _);
            return otherObjId != 0;
        }

        public void DetermineChainSelection()
        {
            if (!VFInput._chainReaction) return;

            if (chainBuffer == null)
            {
                chainBuffer = new List<int>();
            }

            chainBuffer.Clear();
            foreach (int objId in selectObjIds)
            {
                int slotCount = GetPrefabDesc(objId).slotPoses.Length;
                for (int port = 0; port < slotCount; port++)
                {
                    int linkedId = ReadConnection(objId, port);
                    if (linkedId != 0)
                    {
                        chainBuffer.Add(linkedId);
                    }
                }
            }

            foreach (int linkedId in chainBuffer)
            {
                if (ShouldAddObject(linkedId))
                {
                    selectObjIds.Add(linkedId);
                }
            }

            chainBuffer.Clear();
        }

        private int ReadConnection(int objId, int port)
        {
            factory.ReadObjectConn(objId, port, out _, out int linkedId, out _);
            return linkedId;
        }

        public void ClearSelection()
        {
            selectObjIds?.Clear();
            selectedPrebuildMarks.Clear();
            selectedIdentities.Clear();
            selectedRootIds.Clear();
            selectedVegetation.Clear();
            lastSelectGratBox = selectGratBox = selectArcBox = BPGratBox.zero;
        }

        public void ReDeterminePreviews()
        {
            ResetBuildPreviews();

            foreach (int objId in selectObjIds)
            {
                AddBPGPUIModel(GetBuildPreview(objId));
            }

            if (castObjectId != 0)
            {
                AddBPGPUIModel(GetBuildPreview(castObjectId));
            }

            PushPreviewModelsToGpu();
        }

        private bool IsBeltOrInserter(int objId)
        {
            if (objId == 0) return false;

            int protoId = objId > 0
                ? factory.entityPool[objId].protoId
                : factory.prebuildPool[-objId].protoId;
            ItemProto item = LDB.items.Select(protoId);
            return item != null && (item.prefabDesc.isBelt || item.prefabDesc.isInserter);
        }

        private void ExpandAttachedPreviewSelection()
        {
            HashSet<int> extraIds = new HashSet<int>();

            foreach (int objId in selectObjIds)
            {
                PrefabDesc desc = GetPrefabDesc(objId);
                if (desc.isInserter) continue;

                if (desc.isBelt)
                {
                    if (ConnectsToNonLogistics(objId))
                    {
                        for (int port = 0; port < 16; port++)
                        {
                            QueueLogisticsConnection(objId, port, extraIds);
                        }
                    }

                    for (int port = 0; port < 4; port++)
                    {
                        int adjacentBelt = ReadConnection(objId, port);
                        if (adjacentBelt == 0
                            || !ObjectIsBelt(adjacentBelt)
                            || !ShouldAddObject(adjacentBelt)
                            || selectObjIds.Contains(adjacentBelt)
                            || extraIds.Contains(adjacentBelt))
                        {
                            continue;
                        }

                        if (HasUnselectedNonLogistics(adjacentBelt, extraIds))
                        {
                            extraIds.Add(adjacentBelt);
                        }
                    }

                    continue;
                }

                if (desc.addonType == EAddonType.Belt) continue;

                for (int port = 0; port < 16; port++)
                {
                    QueueLogisticsConnection(objId, port, extraIds);
                }
            }

            selectObjIds.UnionWith(extraIds);
        }

        private bool ConnectsToNonLogistics(int objId)
        {
            for (int port = 0; port < 2; port++)
            {
                int linkedId = ReadConnection(objId, port);
                if (linkedId != 0 && !IsBeltOrInserter(linkedId))
                {
                    return true;
                }
            }

            return false;
        }

        private void QueueLogisticsConnection(int objId, int port, HashSet<int> pending)
        {
            int linkedId = ReadConnection(objId, port);
            if (linkedId != 0
                && !selectObjIds.Contains(linkedId)
                && !pending.Contains(linkedId)
                && ShouldAddObject(linkedId)
                && IsBeltOrInserter(linkedId))
            {
                pending.Add(linkedId);
            }
        }

        private bool HasUnselectedNonLogistics(int objId, HashSet<int> pending)
        {
            for (int port = 0; port < 2; port++)
            {
                int linkedId = ReadConnection(objId, port);
                if (linkedId == 0
                    || selectObjIds.Contains(linkedId)
                    || pending.Contains(linkedId)
                    || IsBeltOrInserter(linkedId))
                {
                    continue;
                }

                return true;
            }

            return false;
        }

        public void DeterminePreviews()
        {
            HashSet<int> missingIds = new HashSet<int>(selectObjIds);

            for (int i = 1; i < bpCursor; i++)
            {
                BuildPreview preview = bpPool[i];
                if (preview == null || preview.bpgpuiModelId <= 0) continue;

                if (!selectObjIds.Contains(preview.objId))
                {
                    if (preview.bpgpuiModelInstIndex >= 0)
                    {
                        planet.factoryModel.bpgpuiManager.RemoveBuildPreviewModel(preview.desc.modelIndex, preview.bpgpuiModelInstIndex, false);
                    }

                    RemoveBuildPreview(i);
                }
                else
                {
                    missingIds.Remove(preview.objId);
                }
            }

            foreach (int objId in missingIds)
            {
                AddBPGPUIModel(GetBuildPreview(objId));
            }

            if (castObjectId != 0)
            {
                AddBPGPUIModel(GetBuildPreview(castObjectId));
            }

            PushPreviewModelsToGpu();
        }

        private void PushPreviewModelsToGpu()
        {
            SyncAnimBuffer();
            planet.factoryModel.bpgpuiManager.animBuffer = animBuffer;
            planet.factoryModel.bpgpuiManager.SyncAllGPUBuffer();
        }

        public override void UpdatePreviewModels(BuildModel model)
        {
            for (int i = 1; i < bpCursor; i++)
            {
                BuildPreview preview = bpPool[i];
                if (preview == null || preview.bpgpuiModelId <= 0 || !preview.isConnNode) continue;

                if (preview.objId > 0)
                {
                    factory.cargoTraffic.SetBeltSelected(factory.entityPool[preview.objId].beltId);
                }
                else
                {
                    uint color = (uint)preview.desc.beltSpeed;
                    if (preview.outputObjId == 0 || preview.inputObjId == 0 || preview.coverbp != null)
                    {
                        model.connRenderer.AddBlueprintBeltMajorPoint(preview.lpos, preview.lrot, color);
                    }
                    else
                    {
                        model.connRenderer.AddBlueprintBeltPoint(preview.lpos, preview.lrot, color);
                    }
                }

                model.connRenderer.AddXSign(preview.lpos, preview.lrot);
            }
        }

        public void AddBPGPUIModel(BuildPreview preview)
        {
            if (preview == null || preview.bpgpuiModelId <= 0) return;
            if (!preview.needModel) return;

            ModelProto modelProto = LDB.models.Select(preview.desc.modelIndex);
            uint state = EncodePreviewState(Configs.builtin.copyErrorColor);
            int modelIndex = preview.desc.modelIndex;
            int previewSlot = preview.bpgpuiModelId;

            if (modelProto.RendererType == InserterRendererType)
            {
                GetInserterT1T2(preview.objId, out bool t1, out bool t2);
                PreparePreviewAnimation(previewSlot, preview.objId, state);
                planet.factoryModel.bpgpuiManager.AddBuildPreviewModel(
                    modelIndex,
                    out preview.bpgpuiModelInstIndex,
                    previewSlot,
                    preview.lpos,
                    preview.lrot,
                    preview.lpos2,
                    preview.lrot2,
                    t1 ? 1 : 0,
                    t2 ? 1 : 0,
                    false);
                return;
            }

            if (modelProto.RendererType == LabRendererType)
            {
                int linkedId = ReadConnection(preview.objId, 14);
                PreparePreviewAnimation(previewSlot, preview.objId, state);
                planet.factoryModel.bpgpuiManager.AddBuildPreviewModel(
                    modelIndex,
                    out preview.bpgpuiModelInstIndex,
                    previewSlot,
                    preview.lpos,
                    preview.lrot,
                    linkedId != 0 ? 1U : 0U,
                    false);
                return;
            }

            PreparePreviewAnimation(previewSlot, preview.objId, state);
            if (preview.objId > 0 && preview.desc.isEjector)
            {
                animPool[previewSlot].power = factory.factorySystem.ejectorPool[factory.entityPool[preview.objId].ejectorId].localDir.z;
            }

            planet.factoryModel.bpgpuiManager.AddBuildPreviewModel(
                modelIndex,
                out preview.bpgpuiModelInstIndex,
                previewSlot,
                preview.lpos,
                preview.lrot,
                false);
        }

        private static uint EncodePreviewState(Color32 tint)
        {
            return ((uint)tint.r << 24) | ((uint)tint.g << 16) | ((uint)tint.b << 8) | tint.a;
        }

        private void PreparePreviewAnimation(int slot, int objId, uint state)
        {
            if (objId > 0)
            {
                animPool[slot] = factory.entityAnimPool[objId];
            }

            animPool[slot].state = state;
        }

        public void GeneratePreviewByObjId(BuildPreview preview, int objId)
        {
            ItemProto item = GetItemProto(objId);
            PrefabDesc desc = GetPrefabDesc(objId);
            if (item == null || desc == null)
            {
                preview.ResetAll();
                return;
            }

            Pose objectPose = GetObjectPose(objId);
            Pose endPose = desc.isInserter ? GetObjectPose2(objId) : objectPose;

            preview.item = item;
            preview.desc = desc;
            preview.objId = objId;
            preview.lpos = objectPose.position;
            preview.lrot = objectPose.rotation;
            preview.lpos2 = objectPose.position;
            preview.lrot2 = objectPose.rotation;
            preview.genNearColliderArea2 = 0f;
            preview.needModel = desc.lodCount > 0 && desc.lodMeshes != null && desc.lodMeshes[0] != null;
            preview.isConnNode = desc.isBelt;

            if (desc.isBelt)
            {
                for (int port = 0; port < 4; port++)
                {
                    factory.ReadObjectConn(objId, port, out bool isOutput, out int linkedId, out _);
                    if (linkedId == 0) continue;

                    if (isOutput)
                    {
                        preview.outputObjId = linkedId;
                    }
                    else if (preview.inputObjId == 0)
                    {
                        preview.inputObjId = linkedId;
                    }
                    else
                    {
                        preview.coverbp = preview;
                    }
                }
            }

            if (desc.isInserter)
            {
                preview.lpos2 = endPose.position;
                preview.lrot2 = endPose.rotation;
            }
        }

        public void ResetBuildPreviews()
        {
            ResetPreviewManager();

            for (int i = 0; i < bpPool.Length; i++)
            {
                if (bpPool[i] != null)
                {
                    bpPool[i].ResetAll();
                }
            }

            Array.Clear(animPool, 0, previewCapacity);
            Array.Clear(previewRecycle, 0, previewCapacity);
            bpCursor = 1;
            previewRecycleCursor = 0;
            animBuffer.SetData(animPool);
        }

        public void FreeBuildPreviews()
        {
            ResetPreviewManager();

            for (int i = 0; i < bpPool.Length; i++)
            {
                if (bpPool[i] != null)
                {
                    bpPool[i].Free();
                    bpPool[i] = null;
                }
            }

            animPool = null;
            bpPool = null;
            bpCursor = 1;
            previewCapacity = 0;
            previewRecycle = null;
            previewRecycleCursor = 0;
            if (animBuffer != null)
            {
                animBuffer.Release();
                animBuffer = null;
            }
        }

        private void ResetPreviewManager()
        {
            if (planet != null && planet.factoryModel != null && planet.factoryModel.bpgpuiManager != null)
            {
                planet.factoryModel.bpgpuiManager.Reset();
            }
        }

        private void ResizePreviewBuffers(int capacity)
        {
            BuildPreview[] oldPreviews = bpPool;
            AnimData[] oldAnimations = animPool;

            bpPool = new BuildPreview[capacity];
            animPool = new AnimData[capacity];
            previewRecycle = new int[capacity];

            if (oldPreviews != null)
            {
                int copyCount = Math.Min(capacity, previewCapacity);
                Array.Copy(oldPreviews, bpPool, copyCount);
                Array.Copy(oldAnimations, animPool, copyCount);
            }

            previewCapacity = capacity;
            animBuffer?.Release();
            animBuffer = new ComputeBuffer(capacity, PreviewAnimStride, ComputeBufferType.Default);
        }

        public void RemoveBuildPreview(int id)
        {
            BuildPreview preview = bpPool[id];
            if (preview == null || preview.bpgpuiModelInstIndex < 0) return;

            animPool[id].time = 0f;
            animPool[id].prepare_length = 0f;
            animPool[id].working_length = 0f;
            animPool[id].state = 0U;
            animPool[id].power = 0f;
            preview.ResetAll();

            previewRecycle[previewRecycleCursor] = id;
            previewRecycleCursor++;
        }

        public BuildPreview GetBuildPreview(int objId)
        {
            int slot;
            if (previewRecycleCursor > 0)
            {
                previewRecycleCursor--;
                slot = previewRecycle[previewRecycleCursor];
            }
            else
            {
                slot = bpCursor;
                bpCursor++;
                if (slot == previewCapacity)
                {
                    ResizePreviewBuffers(previewCapacity * 2);
                }
            }

            BuildPreview preview = bpPool[slot];
            if (preview == null)
            {
                preview = new BuildPreview();
                bpPool[slot] = preview;
            }

            GeneratePreviewByObjId(preview, objId);
            animPool[slot] = default;
            preview.previewIndex = slot;
            preview.bpgpuiModelId = slot;
            return preview;
        }

        public void SyncAnimBuffer()
        {
            animBuffer?.SetData(animPool);
        }

        public override void EscLogic()
        {
            bool outsideGui = !VFInput.onGUI && VFInput.inScreen && !VFInput.inputing;
            bool escape = VFInput.escKey.onDown || VFInput.escape;
            bool rtsCancel = !VFInput._godModeMechaMove && VFInput.rtsCancel.onDown && outsideGui;

            if (rtsCancel || escape)
            {
                player.SetHandItems(0, 0);
                _Close();
                actionBuild.Close();
            }

            if (escape)
            {
                VFInput.UseEscape();
            }

            if (rtsCancel)
            {
                VFInput.UseMouseRight();
            }
        }
    }
}
