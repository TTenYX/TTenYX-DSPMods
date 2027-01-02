using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using UnityEngine;

namespace AutoMiner.NebulaProbe
{
    [BepInPlugin("TTenYX.dsp.AutoMiner.NebulaProbe", "AutoMiner Nebula Probe", "0.0.1")]
    public sealed class NebulaProbePlugin : BaseUnityPlugin
    {
        private const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags C = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly string Dir = Path.Combine(Paths.PluginPath, "AutoMiner.NebulaProbe");
        private static readonly string Marker = Path.Combine(Dir, "RUN_TESTS");
        private static readonly string Report = Path.Combine(Dir, "selftest.log");
        private readonly List<string> lines = new();
        private readonly List<string> shots = new();
        private readonly string tracePath = Path.Combine(Dir, "probe-trace.log");
        private bool armed, started, finished;
        private string ip = "127.0.0.1";
        private int port = 18469;
        private int pass, fail;
        private float deadline;
        private Assembly miner;
        private int smallId = 2301, largeId = 2316, teslaId = 2201, terrainId = 1131;

        private void Awake()
        {
            if (!File.Exists(Marker)) { armed = false; return; }
            armed = true;
            smallId = ItemProto.kVeinMinerId;
            largeId = ItemProto.kAdvancedVeinMinerId;
            terrainId = ItemProto.kTerrainId;
            foreach (var raw in File.ReadAllLines(Marker))
            {
                var line = raw.Trim();
                if (line.StartsWith("ip=", StringComparison.OrdinalIgnoreCase)) ip = line.Substring(3).Trim();
                if (line.StartsWith("port=", StringComparison.OrdinalIgnoreCase) && int.TryParse(line.Substring(5).Trim(), out var p)) port = p;
            }
            try { DSPGame.globalOption.autoSaveTime = 99999; } catch { }
            deadline = Time.realtimeSinceStartup + 480f;
            try { File.WriteAllText(tracePath, ""); } catch { }
            Note($"armed realtime={Time.realtimeSinceStartup:F1} deadline={deadline:F1} starCount={20} dsp={GameConfig.gameVersion}");
            Logger.LogInfo($"[nebula-probe] armed ip={ip} port={port} dir={Dir}");
        }

        private void Update()
        {
            if (!armed || finished) return;
            try
            {
                if (!started)
                {
                    if (Time.realtimeSinceStartup > deadline)
                    {
                        Record("title ready", false, "timed out waiting for main menu");
                        Finish();
                        return;
                    }
                    if (!TitleReady()) return;
                    Note($"title ready realtime={Time.realtimeSinceStartup:F1}");
                    started = true;
                    StartCoroutine(GuardedRun());
                    return;
                }
                if (Time.realtimeSinceStartup > deadline)
                {
                    Note($"deadline exceeded realtime={Time.realtimeSinceStartup:F1}");
                    Record("probe timeout", false, "timed out waiting for checks");
                    Finish();
                }
            }
            catch (Exception ex)
            {
                Note("update exception " + ex);
                Record("probe update exception", false, ex.ToString());
                Finish();
            }
        }

        private void OnApplicationQuit()
        {
            Note("OnApplicationQuit");
        }

        private void Note(string message)
        {
            var line = $"{DateTime.Now:HH:mm:ss.fff} rt={Time.realtimeSinceStartup:F1} {message}";
            try { File.AppendAllText(tracePath, line + "\n"); } catch { }
            try { Logger.LogInfo("[nebula-probe] " + line); } catch { }
        }

        private static bool TitleReady()
        {
            var root = UIRoot.instance;
            return VFPreload.dbDone && root?.uiMainMenu != null && root.uiMainMenu.active &&
                   UIMessageBox.TopMessage() == null && (DSPGame.Game == null || DSPGame.MenuDemoLoaded);
        }

        private IEnumerator Run()
        {
            string setupError = null;
            var setup = false;
            try { setup = PrepareJoin(out setupError); }
            catch (Exception ex) { setupError = ex.ToString(); }
            if (!setup)
            {
                Record("nebula join setup", false, setupError ?? "failed");
                yield return QuitSoon();
                Finish();
                yield break;
            }
            Note("join requested; waiting for lobby");
            var lobbyStarted = false;
            var lobbyDeadline = Time.realtimeSinceStartup + 90f;
            var until = Time.realtimeSinceStartup + 300f;
            while (Time.realtimeSinceStartup < until)
            {
                if (WorldReady()) break;
                if (!lobbyStarted)
                {
                    string detail;
                    if (LobbyReady(out detail))
                    {
                        lobbyStarted = true;
                        var galaxySelect = UIRoot.instance.galaxySelect;
                        var galaxy = GalaxyDesc(galaxySelect);
                        var slider = galaxySelect.starCountSlider;
                        var inRange = galaxy.starCount >= slider.minValue && galaxy.starCount <= slider.maxValue;
                        Record("multiplayer lobby star map", inRange && galaxy.galaxySeed == 1234567,
                            $"seed={galaxy.galaxySeed} stars={galaxy.starCount} slider={slider.minValue}..{slider.maxValue} {detail}");
                        if (inRange && galaxy.galaxySeed == 1234567)
                        {
                            Note("lobby ready; invoking start (ApplySetting)");
                            galaxySelect.ApplySetting();
                            Note("ApplySetting returned");
                        }
                    }
                    else if (Time.realtimeSinceStartup > lobbyDeadline)
                    {
                        Record("multiplayer lobby star map", false, "timeout " + detail);
                        yield return QuitSoon();
                        Finish();
                        yield break;
                    }
                }
                yield return null;
            }
            if (!WorldReady())
            {
                string detail;
                var inLobby = LobbyReady(out detail);
                Record("join world", false,
                    $"timed out; lobbyStarted={lobbyStarted} inLobby={inLobby} {detail} top={(UIMessageBox.TopMessage() == null ? "none" : "message")}");
                yield return QuitSoon();
                Finish();
                yield break;
            }
            GameSave.dontSaveToLastExit = true;
            for (var i = 0; i < 90; ++i) yield return null;
            Logger.LogInfo("[nebula-probe] world ready");
            yield return Safe(RunChecks());
            Finish();
        }

        // Drive nested enumerators ourselves so an exception in any check
        // (e.g. a reflected property that is briefly null) is recorded instead
        // of silently killing Unity's coroutine chain and leaving no report.
        private IEnumerator GuardedRun()
        {
            yield return Safe(Run());
            Finish();
        }

        private IEnumerator Safe(IEnumerator inner)
        {
            while (true)
            {
                bool moved;
                object current = null;
                Exception error = null;
                try
                {
                    moved = inner.MoveNext();
                    if (moved) current = inner.Current;
                }
                catch (Exception ex)
                {
                    moved = false;
                    error = ex;
                }
                if (error != null)
                {
                    Record("checks exception", false, error.ToString());
                    yield break;
                }
                if (!moved) yield break;
                if (current is IEnumerator nested) yield return Safe(nested);
                else yield return current;
            }
        }

        private bool PrepareJoin(out string error)
        {
            error = null;
            miner = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "AutoMiner");
            Record("AutoMiner assembly", miner != null, miner?.Location ?? "missing");
            var menu = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("NebulaPatcher.Patches.Dynamic.UIMainMenu_Patch")).FirstOrDefault(t => t != null);
            Record("Nebula menu patch", menu != null, menu?.FullName ?? "missing");
            if (miner == null || menu == null) { error = "missing assembly or menu patch"; return false; }
            var join = menu.GetMethod("JoinGame", F);
            if (join == null) { error = "Nebula JoinGame missing"; return false; }
            // The real menu sets this in OnMultiplayerButtonClick; we call JoinGame
            // directly from the title, so set it to keep Nebula's lobby/start branch.
            var mp = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("NebulaWorld.Multiplayer")).FirstOrDefault(t => t != null);
            var inMenu = mp?.GetProperty("IsInMultiplayerMenu", F);
            if (inMenu == null) { error = "Nebula IsInMultiplayerMenu missing"; return false; }
            inMenu.SetValue(null, true);
            join.Invoke(null, new object[] { ip + ":" + port, "" });
            Logger.LogInfo($"[nebula-probe] join requested {ip}:{port}");
            return true;
        }

        private static bool LobbyReady(out string detail)
        {
            detail = "";
            try
            {
                var root = UIRoot.instance;
                var gs = root?.galaxySelect;
                var mp = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("NebulaWorld.Multiplayer")).FirstOrDefault(t => t != null);
                var session = mp?.GetProperty("Session", F)?.GetValue(null);
                var inLobby = session == null ? null : session.GetType().GetProperty("IsInLobby", F)?.GetValue(session);
                var active = gs != null && gs.active;
                var galaxy = gs == null ? null : GalaxyDesc(gs);
                var slider = gs?.starCountSlider;
                detail = $"active={active} inLobby={inLobby} seed={galaxy?.galaxySeed} stars={galaxy?.starCount} " +
                    $"slider={(slider == null ? "missing" : $"{slider.minValue}..{slider.maxValue}")} gameDesc={(galaxy != null)}";
                return active && inLobby is bool b && b && galaxy != null &&
                    slider != null && galaxy.starCount >= slider.minValue && galaxy.starCount <= slider.maxValue &&
                    galaxy.galaxySeed == 1234567;
            }
            catch (Exception ex)
            {
                detail = "probe error " + ex.Message;
                return false;
            }
        }

        private static GameDesc GalaxyDesc(UIGalaxySelect galaxySelect) =>
            galaxySelect == null ? null : typeof(UIGalaxySelect).GetField("gameDesc", F)?.GetValue(galaxySelect) as GameDesc;

        private static bool WorldReady()
        {
            return GameMain.isRunning && !DSPGame.IsMenuDemo && GameMain.data?.localLoadedPlanetFactory != null &&
                   GameMain.mainPlayer?.factory != null && GameMain.gameTick >= 2 && UIRoot.instance?.uiGame?.active == true;
        }

        private IEnumerator QuitSoon()
        {
            for (var i = 0; i < 20; ++i) yield return null;
        }

        private IEnumerator RunChecks()
        {
            var player = GameMain.mainPlayer;
            var planet = GameMain.localPlanet;
            var factory = planet?.factory;
            var placement = TypeOf("AutoMiner.NebulaPlacement");
            var active = placement == null ? false : (bool)GetProp(null, placement, "Active");
            Record("multiplayer session active", active, $"AutoMiner.NebulaPlacement.Active={active}");
            Record("world context", factory != null && player.factory == factory, $"planet={planet?.id ?? 0}, veins={factory?.veinCursor ?? 0}");

            // Give the client its own stock. In multiplayer AutoMiner only spends
            // from the personal hand/inventory; no planet storage is touched.
            AddItem(player, smallId, 30);
            AddItem(player, largeId, 8);
            AddItem(player, teslaId, 120);
            AddItem(player, terrainId, 4000);
            try { player.SetHandItems(0, 0); player.controller.cmd.SetNoneCommand(); } catch { }
            Record("personal stock", Stock(player, smallId) >= 20 && Stock(player, largeId) >= 6 && Stock(player, teslaId) >= 100,
                $"small={Stock(player, smallId)} large={Stock(player, largeId)} tesla={Stock(player, teslaId)} foundation={Stock(player, terrainId)} sand={player.sandCount}");

            if (factory == null) { yield return null; yield break; }
            var groups = CollectDeposits(factory);
            Record("natural deposits", groups.Count >= 3, string.Join("; ", groups.Take(6).Select(g => $"{g.Key.Type}#{g.Key.Group}:{g.Value.Count}")));
            if (groups.Count < 1) { yield return null; yield break; }

            var rules = Rules();
            var click = player.controller?.actionBuild?.clickTool;
            HashSet<int> firstTargets = null;
            string firstOutcome = null;
            // 1. Single small miner through the real OreWork + Nebula submission path.
            {
                var group = groups[0];
                MovePlayerNear(group.Value[0].pos);
                for (var i = 0; i < 4; ++i) yield return null;
                var outcome = default(string);
                yield return RunMiner(player, planet, factory, click, smallId, group.Value[0].pos, rules, false, null,
                    (job, sub) => { firstTargets = new HashSet<int>((HashSet<int>)GetProp(job, job.GetType(), "TargetVeinIds")); outcome = sub; },
                    (ok, detail) => Record("single small miner (Nebula)", ok, detail));
                firstOutcome = outcome;
            }
            yield return null;
            // 2. Single advanced miner on a second deposit.
            if (groups.Count > 1)
            {
                var group = groups[1];
                MovePlayerNear(group.Value[0].pos);
                for (var i = 0; i < 4; ++i) yield return null;
                yield return RunMiner(player, planet, factory, click, largeId, group.Value[0].pos, rules, false, null,
                    null, (ok, detail) => Record("single advanced miner (Nebula)", ok, detail));
            }
            yield return null;
            // 3. Batch advanced miner on a third deposit (same submit kind as the batch panel).
            if (groups.Count > 2)
            {
                var group = groups[2];
                MovePlayerNear(group.Value[0].pos);
                for (var i = 0; i < 4; ++i) yield return null;
                var batchRules = CallStatic(TypeOf("AutoMiner.PlacementRules"), "ForPlanet", false, false);
                yield return RunMiner(player, planet, factory, click, largeId, group.Value[0].pos, batchRules, true, group.Value,
                    null, (ok, detail) => Record("batch advanced miner (Nebula)", ok, detail));
            }
            yield return null;

            // 4. Automatic power coverage for the first deposit's miners. This
            // drives the real PowerWork multiplayer batch path (personal stock,
            // <=16 nodes per request, replay checked by NebulaPlacement).
            if (firstTargets != null && firstTargets.Count > 0)
            {
                yield return RunPowerCover(player, planet, factory, firstTargets);
            }
            else Record("auto power coverage (Nebula)", false, "no seeds from first placement");
            yield return null;

            // 5. Confirm-dialog UI: must show the requested warning and stay off
            // after closing it without confirming.
            var compat = TypeOf("AutoMiner.NebulaCompat");
            var confirm = TypeOf("AutoMiner.AutoMinerPlugin")?.GetMethod("ConfirmNebulaFeature", F);
            if (compat != null && confirm != null)
            {
                var before = (bool)CallStatic(compat, "Allowed", "LargeMinerReuse");
                confirm.Invoke(null, new object[] { "LargeMinerReuse", "大矿机矿点复用", "Advanced-miner vein reuse", new Action(() => { }) });
                for (var i = 0; i < 12; ++i) yield return null;
                var shown = UIMessageBox.activeCount > 0;
                yield return Shot("mp-warning.png");
                for (var i = 0; i < 4; ++i) yield return null;
                UIMessageBox.CloseAllMessage();
                for (var i = 0; i < 10; ++i) yield return null;
                var after = (bool)CallStatic(compat, "Allowed", "LargeMinerReuse");
                Record("compatibility warning dialog", shown && !before && !after,
                    $"shown={shown} before={before} after={after}");
            }
            else Record("compatibility warning dialog", false, "types missing");

            // 6. Main panel / settings screenshot in multiplayer state.
            var plugin = Instance();
            if (plugin != null)
            {
                var panel = GetField(plugin, "panel");
                if (panel != null && !(bool)GetProp(panel, panel.GetType(), "IsOpen"))
                {
                    var intent = GetField(panel, "intent");
                    Invoke(intent, intent.GetType(), "ToggleMainShortcut");
                    SetField(panel, "intent", intent);
                }
                for (var i = 0; i < 25; ++i) yield return null;
                yield return Shot("mp-panel.png");
                var main = panel == null ? null : GetField(panel, "main");
                var activeMain = main is Component c && c.gameObject.activeInHierarchy;
                Record("multiplayer main panel visible", activeMain, $"main={(main == null ? "missing" : "built")}");
                try
                {
                    var panelType = TypeOf("AutoMiner.NativePanel");
                    panelType?.GetMethod("OpenSettings", F)?.Invoke(panel, null);
                }
                catch (Exception ex) { Logger.LogWarning("[nebula-probe] settings open: " + ex.Message); }
                for (var i = 0; i < 25; ++i) yield return null;
                yield return Shot("mp-settings.png");
                var settings = panel == null ? null : GetField(panel, "settings");
                Record("multiplayer settings visible", settings is Component sc && sc.gameObject.activeInHierarchy,
                    $"settings={(settings == null ? "missing" : "built")}");
            }
            yield return null;
        }

        private IEnumerator RunMiner(Player player, PlanetData planet, PlanetFactory factory, BuildTool_Click click,
            int itemId, Vector3 aim, object rules, bool batch, List<VeinData> group,
            Action<object, string> inspect, Action<bool, string> report)
        {
            var oreType = TypeOf("AutoMiner.OreWork");
            var item = LDB.items.Select(itemId);
            var beforeStock = Stock(player, itemId);
            var beforeCount = CountAll(factory, itemId);
            object job = null;
            try
            {
                if (!batch)
                {
                    var start = oreType.GetMethods(F).Single(m => m.Name == "Start");
                    var args = new object[] { player, planet, click, item, item?.prefabDesc, rules, null, aim, (Func<bool>)(() => true), false };
                    job = start.Invoke(null, args);
                }
                else
                {
                    var depositType = TypeOf("AutoMiner.BatchDeposit");
                    var deposit = Activator.CreateInstance(depositType, C, null, new object[] { group[0].groupIndex, group[0].type }, null);
                    var seeds = (List<int>)GetField(deposit, "Seeds");
                    seeds.AddRange(group.Select(v => v.id));
                    var ores = new List<VeinData>();
                    for (var id = 1; id < factory.veinCursor && id < factory.veinPool.Length; ++id)
                        if (factory.veinPool[id].id == id && factory.veinPool[id].type != EVeinType.Oil) ores.Add(factory.veinPool[id]);
                    var startBatch = oreType.GetMethods(F).Single(m => m.Name == "StartBatch");
                    var args = new object[] { player, planet, item, deposit, ores, rules, (Func<bool>)(() => true), null };
                    job = startBatch.Invoke(null, args);
                }
            }
            catch (Exception ex)
            {
                report(false, "start threw: " + ex);
                yield break;
            }
            if (job == null) { report(false, "OreWork.Start returned null"); yield break; }
            var tick = oreType.GetMethod("Tick", F);
            var until = Time.realtimeSinceStartup + 60f;
            var tickDone = false;
            var sub = default(object);
            var sawWaiting = false;
            while (Time.realtimeSinceStartup < until)
            {
                if (!tickDone) tickDone = (bool)tick.Invoke(job, null);
                sub = GetProp(job, oreType, "Submission");
                if (sub != null)
                {
                    var outcome = GetProp(sub, sub.GetType(), "Outcome");
                    // Outcome is Nullable<BatchResult>: reflection returns null
                    // while pending and boxes BatchResult once confirmed.
                    var has = outcome != null;
                    if (!has) { sawWaiting = true; yield return null; continue; }
                    if (tickDone) break;
                }
                else if (tickDone) break;
                yield return null;
            }
            var finalOutcome = GetProp(job, oreType, "FinalOutcome")?.ToString() ?? "null";
            var requested = 0;
            if (sub != null)
            {
                var expected = (Array)GetProp(sub, sub.GetType(), "Expected");
                requested = expected?.Length ?? 0;
            }
            if (requested == 0) requested = beforeCount - CountAll(factory, itemId);
            var afterCount = CountAll(factory, itemId);
            var afterStock = Stock(player, itemId);
            var placed = afterCount - beforeCount;
            var spent = beforeStock - afterStock;
            inspect?.Invoke(job, finalOutcome);
            var ok = finalOutcome == "Placed" && sub != null && placed == requested && spent == requested;
            report(ok, $"kind={(batch ? "batch" : "single")} item={itemId} outcome={finalOutcome} requested={requested} placedDelta={placed} stockDelta={spent} waitingSeen={sawWaiting} tickDone={tickDone}");
            try { oreType.GetMethod("Dispose", F)?.Invoke(job, null); } catch { }
            yield return null;
        }

        private IEnumerator RunPowerCover(Player player, PlanetData planet, PlanetFactory factory, HashSet<int> seeds)
        {
            var powerType = TypeOf("AutoMiner.PowerWork");
            var beforeStock = Stock(player, teslaId);
            var beforeNodes = CountAll(factory, teslaId);
            object work = null;
            try
            {
                work = Activator.CreateInstance(powerType, C, null,
                    new object[] { player, planet, teslaId, false, new HashSet<int>(seeds), (Func<bool>)(() => true) }, null);
            }
            catch (Exception ex) { Record("auto power coverage (Nebula)", false, "ctor threw: " + ex); yield break; }
            var tick = powerType.GetMethod("Tick", F);
            var until = Time.realtimeSinceStartup + 90f;
            var done = false;
            var sawWaiting = false;
            while (Time.realtimeSinceStartup < until)
            {
                done = (bool)tick.Invoke(work, null);
                if ((bool)GetProp(work, powerType, "WaitingServer")) sawWaiting = true;
                if (done) break;
                yield return null;
            }
            var halted = (bool)GetProp(work, powerType, "ServerHalted");
            var committed = Convert.ToInt32(GetProp(work, powerType, "CommittedSites"));
            var funded = Convert.ToInt32(GetProp(work, powerType, "FundedCount"));
            var white = Convert.ToInt32(GetProp(work, powerType, "WhiteCount"));
            var summary = (string)GetProp(work, powerType, "SummaryEn") ?? "";
            var afterNodes = CountAll(factory, teslaId);
            var afterStock = Stock(player, teslaId);
            var nodeDelta = afterNodes - beforeNodes;
            var spent = beforeStock - afterStock;
            var foundations = Convert.ToInt32(GetField(work, "foundationsLaid"));
            var ok = done && !halted && white == 0 && committed > 0 && nodeDelta == committed && spent == committed;
            Record("auto power coverage (Nebula)", ok,
                $"done={done} waitingSeen={sawWaiting} halted={halted} committed={committed} funded={funded} white={white} nodesDelta={nodeDelta} stockDelta={spent} foundations={foundations} summary={summary}");
            try { powerType.GetMethod("Dispose", F)?.Invoke(work, null); } catch { }
            yield return null;
        }

        private static object Rules()
        {
            var type = TypeOf("AutoMiner.PlacementRules");
            return type == null ? null : Activator.CreateInstance(type, C, null,
                new object[] { 4, false, false, false, false, false, false }, null);
        }

        private static void MovePlayerNear(Vector3 target)
        {
            var player = GameMain.mainPlayer;
            var planet = GameMain.localPlanet;
            if (player == null || planet == null) return;
            if ((player.position - target).magnitude < player.mecha.buildArea * 0.6f) return;
            var up = target.normalized;
            var side = Vector3.Cross(up, Vector3.up);
            if (side.sqrMagnitude < 1e-4f) side = Vector3.Cross(up, Vector3.forward);
            var direction = (target + side.normalized * 5f).normalized;
            var ground = planet.data.QueryModifiedHeight(direction);
            var position = direction * (Mathf.Max(ground, planet.realRadius) + 1f);
            player.position = position;
            player.uPosition = GameMain.data.relativePos + Maths.QRotateLF(GameMain.data.relativeRot, position);
        }

        private static List<KeyValuePair<(EVeinType Type, int Group), List<VeinData>>> CollectDeposits(PlanetFactory factory)
        {
            var map = new Dictionary<(EVeinType, int), List<VeinData>>();
            for (var id = 1; id < factory.veinCursor && id < factory.veinPool.Length; ++id)
            {
                ref var vein = ref factory.veinPool[id];
                if (vein.id != id || vein.type == EVeinType.Oil || vein.groupIndex <= 0 ||
                    vein.pos.magnitude < factory.planet.realRadius - 1f) continue;
                var key = (vein.type, vein.groupIndex);
                if (!map.TryGetValue(key, out var list)) map[key] = list = new List<VeinData>();
                list.Add(vein);
            }
            return map.Where(kv => kv.Value.Count >= 6).OrderByDescending(kv => kv.Value.Count)
                .ThenBy(kv => kv.Key.Item2).Take(8).ToList();
        }

        private static void AddItem(Player player, int itemId, int count)
        {
            try { player.package.AddItem(itemId, count, 0, out _); } catch { }
            if (player.package.GetItemCount(itemId) < count / 2)
                try { player.TryAddItemToPackage(itemId, count, 0, false); } catch { }
        }

        private static int Stock(Player player, int itemId) =>
            player.package.GetItemCount(itemId) + (player.inhandItemId == itemId ? player.inhandItemCount : 0);

        private static int CountAll(PlanetFactory factory, int protoId)
        {
            var count = 0;
            if (factory?.prebuildPool != null)
                for (var i = 1; i < factory.prebuildCursor && i < factory.prebuildPool.Length; ++i)
                    if (factory.prebuildPool[i].id == i && !factory.prebuildPool[i].isDestroyed && factory.prebuildPool[i].protoId == protoId) ++count;
            if (factory?.entityPool != null)
                for (var i = 1; i < factory.entityCursor && i < factory.entityPool.Length; ++i)
                    if (factory.entityPool[i].id == i && factory.entityPool[i].protoId == protoId) ++count;
            return count;
        }

        private IEnumerator Shot(string name)
        {
            try
            {
                var path = Path.Combine(Dir, name);
                ScreenCapture.CaptureScreenshot(path);
                shots.Add(path);
            }
            catch (Exception ex) { Logger.LogWarning("[nebula-probe] screenshot: " + ex.Message); }
            for (var i = 0; i < 12; ++i) yield return null;
        }

        private void Record(string name, bool ok, string detail)
        {
            if (ok) ++pass; else ++fail;
            var line = $"{(ok ? "PASS" : "FAIL")} {pass + fail} {name} :: {detail}";
            lines.Add(line);
            try { File.AppendAllText(Report, line + "\n", new System.Text.UTF8Encoding(false)); } catch { }
            if (ok) Logger.LogInfo("[nebula-probe] " + line);
            else Logger.LogWarning("[nebula-probe] " + line);
        }

        private void Finish()
        {
            if (finished) return;
            finished = true;
            try
            {
                lines.Add($"SUMMARY PASS={pass} FAIL={fail}");
                File.WriteAllLines(Report, lines, new System.Text.UTF8Encoding(false));
                Note($"report written pass={pass} fail={fail}");
            }
            catch (Exception ex)
            {
                try { Logger.LogError("[nebula-probe] report failed: " + ex); } catch { }
            }
            StartCoroutine(QuitAfter());
        }

        private IEnumerator QuitAfter()
        {
            for (var i = 0; i < 30; ++i) yield return null;
            Logger.LogInfo("[nebula-probe] quitting");
            Application.Quit();
        }

        private static object Instance()
        {
            try
            {
                var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "AutoMiner");
                var type = asm?.GetType("AutoMiner.AutoMinerPlugin");
                return type?.GetField("instance", F)?.GetValue(null);
            }
            catch { return null; }
        }

        private static Type TypeOf(string fullName)
        {
            var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "AutoMiner");
            return asm?.GetType(fullName);
        }

        private static object CallStatic(Type type, string name, params object[] args)
        {
            if (type == null) return null;
            foreach (var method in type.GetMethods(F).Where(m => m.Name == name && m.GetParameters().Length == args.Length))
            {
                try { return method.Invoke(null, args); } catch { }
            }
            return null;
        }

        private static object GetProp(object target, Type type, string name)
        {
            var prop = type.GetProperty(name, F);
            if (prop != null) return prop.GetValue(target);
            var field = type.GetField(name, F);
            return field?.GetValue(target);
        }

        private static object GetField(object target, string name)
        {
            if (target == null) return null;
            for (var type = target.GetType(); type != null; type = type.BaseType)
            {
                var field = type.GetField(name, F);
                if (field != null) return field.GetValue(target);
            }
            return null;
        }

        private static void SetField(object target, string name, object value)
        {
            if (target == null) return;
            for (var type = target.GetType(); type != null; type = type.BaseType)
            {
                var field = type.GetField(name, F);
                if (field != null) { field.SetValue(target, value); return; }
            }
        }

        private static object Invoke(object target, Type type, string name, params object[] args)
        {
            var method = type.GetMethod(name, F);
            return method?.Invoke(target, args);
        }
    }
}
