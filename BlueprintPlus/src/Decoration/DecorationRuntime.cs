using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;

namespace BlueprintPlus.Decoration
{
    /// <summary>
    /// Public facade of the built-in DecorationBlueprint-compatible feature.
    /// All members are main-thread only and fail soft: invalid input yields an empty
    /// result / false and is logged, never an exception into game or caller code.
    /// </summary>
    public static class DecorationRuntime
    {
        public const string HarmonyId = "TTenYX.DSP.BlueprintPlus.Decoration";
        public const string StandalonePluginGuid = "com.dspmod.decorationblueprint";

        private static Harmony _harmony;
        private static bool _initialized;
        private static bool _wasActive;
        private static bool _standaloneTakenOver;
        private static float _nextStandaloneProbe;
        private static DecorationCopySession _session;
        private static BuildTool_BlueprintCopy _sessionTool;

        // ------------------------------------------------------------------
        // Lifecycle (called by BlueprintPlusPlugin)
        // ------------------------------------------------------------------

        /// <summary>
        /// Installs the decoration patches on this feature's own Harmony instance.
        /// The passed instance is only reused when it is already ours; otherwise a
        /// private instance is created so Shutdown can unpatch this feature alone.
        /// </summary>
        public static void Initialize(Harmony harmony)
        {
            if (_initialized) return;
            try
            {
                Harmony own = harmony != null && harmony.Id == HarmonyId ? harmony : new Harmony(HarmonyId);
                _harmony = own;
                if (StandalonePluginPresent())
                {
                    DecorationLog.Info("Standalone DecorationBlueprint is loaded; it will be taken over while the decoration feature is active.");
                }
                DecorationPatches.Install(own);
                DecorationPasteUndoPositions.Install(own);
                DecorationBuildProtection.Install(own);
                _initialized = true;
                _standaloneTakenOver = false;
                _nextStandaloneProbe = 0f;
                _session = null;
                _sessionTool = null;
                _wasActive = DecorationGate.Active;
                DecorationLog.Info("Decoration runtime initialized (active=" + _wasActive + ", standaloneDetected=" + StandaloneDetected + ").");
            }
            catch (Exception e)
            {
                DecorationLog.Error("Decoration runtime initialization failed; decoration feature is unavailable.", e);
                try { _harmony?.UnpatchSelf(); } catch { }
                _harmony = null;
                _initialized = false;
            }
        }

        /// <summary>Stops the feature and removes only this feature's Harmony patches. The standalone plugin is never re-enabled.</summary>
        public static void Shutdown()
        {
            try { _session?.Reset(); } catch { }
            _session = null;
            _sessionTool = null;
            try { DecorationPasteRecorder.Clear(); } catch { }
            try { DecorationBuildProtection.Reset(); } catch { }
            DecorationPasteUndoPositions.Reset();
            try { _harmony?.UnpatchSelf(); } catch { }
            _harmony = null;
            _initialized = false;
            _wasActive = false;
            _standaloneTakenOver = false;
            _nextStandaloneProbe = 0f;
        }

        /// <summary>Per-frame maintenance: state cleanup when disabled, standalone takeover probe.</summary>
        public static void Tick()
        {
            if (!_initialized) return;
            try
            {
                if (!DecorationGate.Active)
                {
                    _nextStandaloneProbe = 0f;
                    bool wasActive = _wasActive;
                    _wasActive = false;
                    if (wasActive) DeactivateRuntime();
                    else if (_session != null)
                    {
                        _session = null;
                        _sessionTool = null;
                    }
                    return;
                }

                if (!_wasActive)
                {
                    _wasActive = true;
                    _nextStandaloneProbe = 0f;
                    RefreshRenderStateForActivation();
                    DecorationLog.Info("Decoration feature active.");
                }

                ProbeStandalone();
                MaintainSession();
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("tick", "Decoration Tick failed", e);
            }
        }

        // ------------------------------------------------------------------
        // Status / detection
        // ------------------------------------------------------------------

        /// <summary>True when the decoration feature is enabled and world edits are allowed right now.</summary>
        public static bool Active => DecorationGate.Active;

        public static bool StandaloneDetected => _standaloneTakenOver || StandalonePluginPresent();

        public static bool StandaloneTakenOver => _standaloneTakenOver;

        private static bool StandalonePluginPresent()
        {
            try { return Chainloader.PluginInfos.ContainsKey(StandalonePluginGuid); }
            catch { return false; }
        }

        private static void ProbeStandalone()
        {
            if (_standaloneTakenOver) return;
            float now = Time.realtimeSinceStartup;
            if (now < _nextStandaloneProbe) return;
            _nextStandaloneProbe = now + 0.5f;
            try
            {
                PluginInfo info;
                if (!Chainloader.PluginInfos.TryGetValue(StandalonePluginGuid, out info) || info == null) return;
                if (info.Instance == null) return;
                TakeOverStandalone(info);
            }
            catch (Exception e)
            {
                DecorationLog.WarnOnce("takeover-probe", "Standalone DecorationBlueprint probe failed: " + e.Message);
            }
        }

        private static void TakeOverStandalone(PluginInfo info)
        {
            if (_standaloneTakenOver || info == null) return;
            int before = CountOwnerPatches(StandalonePluginGuid);
            try { _harmony?.UnpatchAll(StandalonePluginGuid); }
            catch (Exception e) { DecorationLog.Warn("Could not remove DecorationBlueprint Harmony patches: " + e.Message); }
            int after = CountOwnerPatches(StandalonePluginGuid);

            bool disabled = false;
            MonoBehaviour behaviour = info.Instance as MonoBehaviour;
            if (behaviour != null)
            {
                try
                {
                    behaviour.enabled = false;
                    disabled = !behaviour.enabled;
                }
                catch (Exception e)
                {
                    DecorationLog.Warn("DecorationBlueprint plugin component could not be disabled: " + e.Message);
                }
            }

            _standaloneTakenOver = true;
            DecorationLog.Info("Standalone DecorationBlueprint takeover: Harmony patches removed=" + (before - after) + " (remaining=" + after + "); pluginDisabled=" + disabled);
            if (after > 0)
                DecorationLog.Warn("DecorationBlueprint still has " + after + " Harmony patch(es) installed; some standalone behaviour may remain active.");
        }

        private static int CountOwnerPatches(string owner)
        {
            int count = 0;
            try
            {
                foreach (MethodBase method in Harmony.GetAllPatchedMethods())
                {
                    Patches info = Harmony.GetPatchInfo(method);
                    if (info == null) continue;
                    count += CountOwned(info.Prefixes, owner);
                    count += CountOwned(info.Postfixes, owner);
                    count += CountOwned(info.Transpilers, owner);
                    count += CountOwned(info.Finalizers, owner);
                }
            }
            catch { }
            return count;
        }

        private static int CountOwned(IEnumerable<Patch> patches, string owner)
        {
            int count = 0;
            if (patches == null) return 0;
            foreach (Patch patch in patches)
            {
                if (patch != null && patch.owner == owner) count++;
            }
            return count;
        }

        // ------------------------------------------------------------------
        // Internal helpers shared with the patch / copy classes
        // ------------------------------------------------------------------

        internal static BuildTool_BlueprintCopy GetCopyTool()
        {
            try
            {
                PlayerController controller = GameMain.mainPlayer != null ? GameMain.mainPlayer.controller : null;
                PlayerAction_Build action = controller != null ? controller.actionBuild : null;
                return action != null ? action.blueprintCopyTool : null;
            }
            catch { return null; }
        }

        internal static DecorationCopySession GetSession(BuildTool_BlueprintCopy tool, bool create)
        {
            if (tool == null) return null;
            if (_session == null || !ReferenceEquals(_sessionTool, tool))
            {
                if (!create) return null;
                _session = new DecorationCopySession(tool);
                _sessionTool = tool;
            }
            return _session;
        }

        internal static DecorationCopySession PeekSession(BuildTool_BlueprintCopy tool)
        {
            if (_session == null || tool == null || !ReferenceEquals(_sessionTool, tool)) return null;
            return _session;
        }

        internal static void DropSessionSelection(BuildTool_BlueprintCopy tool)
        {
            if (tool == null || ReferenceEquals(_sessionTool, tool))
            {
                try { _session?.Reset(); } catch { }
                _session = null;
                _sessionTool = null;
            }
        }

        private static void MaintainSession()
        {
            BuildTool_BlueprintCopy tool = GetCopyTool();
            if (tool == null)
            {
                _session = null;
                _sessionTool = null;
                return;
            }
            if (_session != null && !ReferenceEquals(_sessionTool, tool))
            {
                _session = null;
                _sessionTool = null;
            }
        }

        private static void DeactivateRuntime()
        {
            try { _session?.Reset(); } catch { }
            _session = null;
            _sessionTool = null;
            try { DecorationPasteRecorder.Clear(); } catch { }
            DecorationLog.ClearRateLimit();

            BuildTool_BlueprintCopy tool = GetCopyTool();
            if (tool != null && tool.active && tool.blueprint != null)
            {
                try { tool.RefreshBlueprintData(); }
                catch (Exception e) { DecorationLog.WarnOnce("deactivate-refresh", "Could not refresh blueprint data after disabling decoration support: " + e.Message); }
                try { tool.DeterminePreviews(); }
                catch (Exception e) { DecorationLog.WarnOnce("deactivate-previews", "Could not clear decoration copy previews: " + e.Message); }
            }

            try
            {
                PlanetData planet = GameMain.localPlanet;
                if (planet != null && planet.factoryModel != null && FactoryModel.whiteMode0)
                    planet.factoryModel.SetGlobalRenderState();
            }
            catch (Exception e)
            {
                DecorationLog.WarnOnce("deactivate-render", "Could not restore vegetation render state: " + e.Message);
            }
        }

        /// <summary>
        /// When the feature is switched on while a blueprint mode is already active,
        /// re-run the game's render-state switch so the patched postfix can restore
        /// coloured vegetation in white mode immediately.
        /// </summary>
        private static void RefreshRenderStateForActivation()
        {
            try
            {
                PlanetData planet = GameMain.localPlanet;
                if (planet != null && planet.factoryModel != null && FactoryModel.whiteMode0)
                    planet.factoryModel.SetGlobalRenderState();
            }
            catch (Exception e)
            {
                DecorationLog.WarnOnce("activate-render", "Could not refresh vegetation render state: " + e.Message);
            }
        }

        // ------------------------------------------------------------------
        // Public feature API
        // ------------------------------------------------------------------

        public static bool IsPlaceholder(BlueprintBuilding building)
        {
            try { return DecorationCodec.IsPlaceholder(building); }
            catch { return false; }
        }

        public static bool IsPlaceholder(BuildPreview preview)
        {
            try { return DecorationCodec.IsPlaceholder(preview); }
            catch { return false; }
        }

        public static bool IsCopyableVegetation(VegeProto proto)
        {
            try { return DecorationCodec.IsCopyableProto(proto); }
            catch { return false; }
        }

        public static bool IsCopyableVegetation(VegeData vege)
        {
            try { return DecorationCodec.IsCopyableVege(vege); }
            catch { return false; }
        }

        /// <summary>Committed copy-tool vegetation selection ids (copy). Hover / uncommitted drag box never appears here.</summary>
        public static int[] GetSelectedVegetationIds()
        {
            try
            {
                if (!DecorationGate.Active || _session == null) return Array.Empty<int>();
                return _session.SnapshotSelectedIds();
            }
            catch { return Array.Empty<int>(); }
        }

        public static bool HasCommittedVegetationSelection()
        {
            try { return DecorationGate.Active && _session != null && _session.SelectedCount > 0; }
            catch { return false; }
        }

        /// <summary>
        /// Alt+A: commit every live copyable decoration/vegetation on the local
        /// planet into the copy tool's decoration selection. Returns the count.
        /// </summary>
        public static int SelectAllCopyableVegetation()
        {
            try
            {
                if (!DecorationGate.Active) return 0;
                BuildTool_BlueprintCopy tool = GetCopyTool();
                if (tool == null || !tool.active || tool.factory == null) return 0;
                DecorationCopySession session = GetSession(tool, true);
                return session != null ? session.SelectAllCopyable(tool.factory) : 0;
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("select-all", "SelectAllCopyableVegetation failed", e);
                return 0;
            }
        }

        /// <summary>Snapshots of the committed copy-tool vegetation selection; ids that are no longer alive are skipped.</summary>
        public static DecorationVegetationSnapshot[] CaptureSelectedVegetation()
        {
            try
            {
                if (!DecorationGate.Active || _session == null) return Array.Empty<DecorationVegetationSnapshot>();
                PlanetFactory factory = _sessionTool != null && _sessionTool.factory != null
                    ? _sessionTool.factory
                    : (GameMain.localPlanet != null ? GameMain.localPlanet.factory : null);
                if (factory == null) return Array.Empty<DecorationVegetationSnapshot>();
                int[] ids = _session.SnapshotSelectedIds();
                List<DecorationVegetationSnapshot> result = new List<DecorationVegetationSnapshot>(ids.Length);
                for (int i = 0; i < ids.Length; i++)
                {
                    DecorationVegetationSnapshot snapshot;
                    if (TryCaptureVegetation(factory, ids[i], out snapshot)) result.Add(snapshot);
                }
                return result.ToArray();
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("capture-selected", "CaptureSelectedVegetation failed", e);
                return Array.Empty<DecorationVegetationSnapshot>();
            }
        }

        /// <summary>Clears the committed and pending vegetation copy selection.</summary>
        public static void ClearSelection()
        {
            try
            {
                if (_session != null) _session.Reset();
                BuildTool_BlueprintCopy tool = GetCopyTool();
                if (tool != null && tool.active && tool.blueprint != null)
                {
                    try { tool.RefreshBlueprintData(); } catch { }
                    try { tool.DeterminePreviews(); } catch { }
                }
            }
            catch (Exception e)
            {
                DecorationLog.WarnOnce("clear-selection", "ClearSelection failed: " + e.Message);
            }
        }

        /// <summary>
        /// Pure query: live, copyable vegetation ids whose position falls inside
        /// <paramref name="box"/>. Does not read or change the copy selection.
        /// A degenerate box (zero width and height) matches vegetation within 2 metres
        /// of the box direction ray, like the game's own point/box selection.
        /// </summary>
        public static List<int> CollectVegetationInBox(PlanetFactory factory, BPGratBox box)
        {
            try { return DecorationCopyLogic.CollectInBox(factory, box); }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("collect-box", "CollectVegetationInBox failed", e);
                return new List<int>();
            }
        }

        internal static bool IsLiveVege(PlanetFactory factory, int id)
        {
            if (factory == null || factory.vegePool == null) return false;
            if (id <= 0 || id >= factory.vegeCursor || id >= factory.vegePool.Length) return false;
            return factory.vegePool[id].id == id;
        }

        /// <summary>Captures every field needed to re-create one live vegetation. Returns false for a stale or invalid id.</summary>
        public static bool TryCaptureVegetation(PlanetFactory factory, int id, out DecorationVegetationSnapshot snapshot)
        {
            snapshot = null;
            try
            {
                if (!IsLiveVege(factory, id)) return false;
                VegeData vege = factory.vegePool[id];
                DecorationVegetationSnapshot captured = new DecorationVegetationSnapshot();
                captured.Id = id;
                captured.ProtoId = vege.protoId;
                captured.ModelIndex = vege.modelIndex;
                captured.Pos = vege.pos;
                captured.Rot = vege.rot;
                captured.Scl = vege.scl;
                captured.StateFlags = vege.stateFlags;
                captured.HashBits = vege.hash.bits;
                captured.CombatStatId = vege.combatStatId;
                snapshot = captured;
                return true;
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("capture-fail", "TryCaptureVegetation failed for id " + id, e);
                snapshot = null;
                return false;
            }
        }

        /// <summary>
        /// Removes one live vegetation with the game's standard removal path (model,
        /// collider, spatial hash and combat-stat cleanup). Does not touch the paste
        /// recorder. Returns false when the feature is inactive, the id is stale, or
        /// removal failed.
        /// </summary>
        public static bool RemoveVegetation(PlanetFactory factory, int id)
        {
            try
            {
                if (!DecorationGate.Active)
                {
                    DecorationLog.WarnOnce("remove-gate", "RemoveVegetation skipped: decoration feature is disabled or world edits are not allowed.");
                    return false;
                }
                if (!IsLiveVege(factory, id)) return false;
                factory.RemoveVegeWithComponents(id);
                bool removed = !IsLiveVege(factory, id);
                if (!removed) DecorationLog.WarnOnce("remove-not-cleared", "RemoveVegetation(" + id + ") did not clear the vegetation slot.");
                return removed;
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("remove-fail", "RemoveVegetation failed for id " + id, e);
                return false;
            }
        }

        /// <summary>Re-creates a captured vegetation. Returns the new vegetation id, or 0 on failure.</summary>
        public static int RestoreVegetation(PlanetFactory factory, DecorationVegetationSnapshot snapshot)
        {
            int newId;
            RestoreVegetation(factory, snapshot, out newId);
            return newId;
        }

        /// <summary>Re-creates a captured vegetation. Does not write to the paste recorder.</summary>
        public static bool RestoreVegetation(PlanetFactory factory, DecorationVegetationSnapshot snapshot, out int newId)
        {
            newId = 0;
            try
            {
                if (!DecorationGate.Active)
                {
                    DecorationLog.WarnOnce("restore-gate", "RestoreVegetation skipped: decoration feature is disabled or world edits are not allowed.");
                    return false;
                }
                if (snapshot == null) return false;
                if (factory == null || factory.planet == null || factory.planet.factoryModel == null) return false;
                ProtoSet<VegeProto> veges = LDB.veges;
                VegeProto proto = veges != null ? veges.Select((int)snapshot.ProtoId) : null;
                if (proto == null)
                {
                    DecorationLog.WarnOnce("restore-proto-" + snapshot.ProtoId, "RestoreVegetation skipped: proto " + snapshot.ProtoId + " does not exist.");
                    return false;
                }
                if (!DecorationCodec.IsFinite(snapshot.Pos) || snapshot.Pos.sqrMagnitude < 1E-08f)
                {
                    DecorationLog.WarnOnce("restore-pos", "RestoreVegetation skipped: invalid position in snapshot.");
                    return false;
                }
                Vector3 scl = snapshot.Scl;
                if (!DecorationCodec.IsFinite(scl) || scl.x <= 0f || scl.y <= 0f || scl.z <= 0f) scl = Vector3.one;
                Quaternion rot = snapshot.Rot;
                if (!DecorationCodec.IsFinite(rot) || rot.x * rot.x + rot.y * rot.y + rot.z * rot.z + rot.w * rot.w < 1E-08f) rot = Quaternion.identity;
                int modelIndex = snapshot.ModelIndex > 0 ? (int)snapshot.ModelIndex : proto.ModelIndex;
                int id = PlantCore(factory, proto, modelIndex, snapshot.Pos, rot, scl, snapshot.StateFlags, snapshot.HashBits, false, "restore");
                if (id <= 0) return false;
                newId = id;
                return true;
            }
            catch (Exception e)
            {
                DecorationLog.ErrorOnce("restore-fail", "RestoreVegetation failed", e);
                newId = 0;
                return false;
            }
        }

        /// <summary>
        /// Shared planting core (AddVegeData + model + colliders). Records the new id
        /// in the paste recorder only when <paramref name="record"/> is true. Rolls the
        /// vegetation back if any later step throws.
        /// </summary>
        internal static int PlantCore(PlanetFactory factory, VegeProto proto, int modelIndex, Vector3 pos, Quaternion rot, Vector3 scl, byte stateFlags, uint hashBits, bool record, string source)
        {
            if (factory == null || factory.planet == null || factory.planet.factoryModel == null || proto == null) return 0;
            int id = 0;
            try
            {
                VegeData vege = default(VegeData);
                vege.protoId = (short)proto.ID;
                vege.modelIndex = unchecked((short)modelIndex);
                vege.pos = pos;
                vege.rot = rot;
                vege.scl = scl;
                vege.stateFlags = stateFlags;
                if (hashBits != 0u) vege.hash.bits = hashBits;
                else vege.hash.InitHashBits(pos.x, pos.y, pos.z);

                id = factory.AddVegeData(vege);
                if (id <= 0 || id >= factory.vegePool.Length || factory.vegePool[id].id != id)
                {
                    DecorationLog.WarnOnce("plant-add-fail", "Plant(" + source + "): AddVegeData returned an invalid id.");
                    return 0;
                }

                GPUInstancingManager gpui = factory.planet.factoryModel.gpuiManager;
                if (gpui != null)
                {
                    factory.vegePool[id].modelId = gpui.AddModel(modelIndex, id, pos, rot, true);
                }
                else
                {
                    DecorationLog.WarnOnce("plant-no-gpui", "Plant(" + source + "): gpuiManager is null; vegetation added without a model.");
                }

                ColliderData[] colliders = proto.prefabDesc != null ? proto.prefabDesc.colliders : null;
                if (colliders != null && factory.planet.physics != null)
                {
                    for (int i = 0; i < colliders.Length; i++)
                    {
                        factory.vegePool[id].colliderId = factory.planet.physics.AddColliderData(
                            colliders[i].BindToObject(id, factory.vegePool[id].colliderId, EObjectType.Vegetable, pos, rot, scl));
                    }
                    factory.planet.physics.SetPlanetPhysicsColliderDirty();
                }

                if (record) DecorationPasteRecorder.Record(id);
                return id;
            }
            catch (Exception e)
            {
                if (id > 0)
                {
                    try
                    {
                        if (id < factory.vegePool.Length && factory.vegePool[id].id == id) factory.RemoveVegeWithComponents(id);
                    }
                    catch { }
                }
                DecorationLog.ErrorOnce("plant-fail", "Plant(" + source + ") failed", e);
                return 0;
            }
        }
    }
}
