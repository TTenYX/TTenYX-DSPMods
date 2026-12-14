using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Threading;
using BepInEx;
using BepInEx.Bootstrap;
using UnityEngine;
using UnityEngine.UI;
using NQ = System.Numerics.Quaternion;
using NV = System.Numerics.Vector3;

namespace AutoMiner.SelfTest
{
    // Runs a sandbox or a named save at the title screen, then checks the whole
    // feature set through the mod's own entry points. Triggered by RUN_TESTS.
    [BepInPlugin(Guid, "AutoMiner.SelfTest", "1.0")]
    [BepInDependency("TTenYX.dsp.AutoMiner", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class SelfTestPlugin : BaseUnityPlugin
    {
        internal const string Guid = "TTenYX.dsp.AutoMiner.SelfTest";
        private const int Seed = 20261213, StarCount = 1, BoxProto = 2101, LargeProto = 2316;
        private static readonly string Dir = Path.Combine(Paths.PluginPath, "AutoMiner.SelfTest");
        private static readonly string Marker = Path.Combine(Dir, "RUN_TESTS");
        private static readonly string Report = Path.Combine(Dir, "selftest.log");

        private readonly List<string> lines = new();
        private int pass, fail;
        private Stage stage;
        private float deadline;
        private GameDesc description;
        private bool started;
        private string saveName;
        private int captureFrames;
        private bool captureShot;
        private int dialogGhost;

        private enum Stage { Title, Load, Test, CapturePanel, CaptureDialog, Done }

        private void Awake()
        {
            if (!File.Exists(Marker)) { enabled = false; return; }
            foreach (var line in File.ReadAllLines(Marker))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("save=", StringComparison.OrdinalIgnoreCase))
                    saveName = trimmed.Substring(5).Trim();
            }
            try { DSPGame.globalOption.autoSaveTime = 99999; } catch { }
            Application.quitting += Quit;
        }

        private void Quit()
        {
            if (stage == Stage.Done) return;
            Record("quit", false, "game quit before the fixture finished");
            WriteReport();
        }

        private void Update()
        {
            if (stage == Stage.Done) return;
            try
            {
                if (stage == Stage.Title && !EnterTitle()) return;
                if (stage == Stage.Load && !EnterLoad()) return;
                if (stage == Stage.Test) RunTests();
                if (stage == Stage.CapturePanel) CapturePanel();
                if (stage == Stage.CaptureDialog) CaptureDialog();
            }
            catch (Exception error)
            {
                Record("fatal", false, error.ToString());
                Finish(false);
            }
        }

        private bool EnterTitle()
        {
            if (started) return false;
            if (GameMain.isRunning && !DSPGame.IsMenuDemo) return false;
            var root = UIRoot.instance;
            if (!VFPreload.dbDone || root?.uiMainMenu == null || !root.uiMainMenu.active ||
                UIMessageBox.TopMessage() != null || (DSPGame.Game != null && !DSPGame.MenuDemoLoaded)) return false;
            started = true;
            stage = Stage.Load;
            deadline = Time.realtimeSinceStartup + 1200f;
            if (!string.IsNullOrEmpty(saveName))
            {
                Logger.LogInfo("[selftest] loading save " + saveName);
                DSPGame.StartGame(saveName);
                return false;
            }
            description = new GameDesc();
            description.SetForNewGame(UniverseGen.algoVersion, Seed, StarCount, 1, 1f);
            description.isSandboxMode = true;
            description.isPeaceMode = true;
            description.goalLevel = EGoalLevel.Off;
            Logger.LogInfo("[selftest] starting sandbox world");
            DSPGame.StartGameSkipPrologue(description);
            return false;
        }

        private bool EnterLoad()
        {
            if (Time.realtimeSinceStartup > deadline)
            {
                Record("load", false, "timed out waiting for the world");
                Finish(false);
                return false;
            }
            var data = GameMain.data;
            var player = GameMain.mainPlayer;
            if (!GameMain.isRunning || DSPGame.IsMenuDemo || data?.localLoadedPlanetFactory == null || player?.factory == null ||
                GameMain.gameTick < 2 || UIRoot.instance == null || !UIRoot.instance.uiGame.active) return false;
            GameSave.dontSaveToLastExit = true;
            stage = Stage.Test;
            return true;
        }

        private void RunTests()
        {
            stage = Stage.Done;
            var data = GameMain.data;
            var factory = data.localLoadedPlanetFactory;
            var player = GameMain.mainPlayer;
            Record("load", true, $"planet={factory.planetId} game={data.gameName} save={(string.IsNullOrEmpty(saveName) ? "sandbox" : saveName)} tick={GameMain.gameTick}");

            var plugin = Chainloader.PluginInfos.TryGetValue("TTenYX.dsp.AutoMiner", out var info) && info.Instance != null;
            Record("mod loaded", plugin, "AutoMiner plugin instance present");
            if (!plugin) { Finish(false); return; }
            var config = info.Instance.Config;
            var supplyEntry = config.TryGetEntry<bool>("Placement", "AutoSupplyPendingMiners", out var supply);
            var speedEntry = config.TryGetEntry<bool>("Placement", "LargeMinerSpeed300", out var speed);
            Record("config keys", supplyEntry && speedEntry, "AutoSupplyPendingMiners + LargeMinerSpeed300 exist");

            var stockType = ResolveType("AutoMiner.WorldOps");
            var box = BuildBox(factory, player, out var storageId);
            var component = box > 0 ? factory.factoryStorage.storagePool[storageId] : null;
            var seeded = component?.AddItem(LargeProto, 3, 0, out _) ?? 0;
            Record("storage box", box > 0 && seeded == 3, $"entity={box} seeded={seeded}");
            if (component == null) { Finish(false); return; }

            var stock = (int)Invoke(stockType, "PlanetStock", new object[] { factory, LargeProto });
            var before = (int)Invoke(stockType, "Stock", new object[] { player, LargeProto });
            var moved = (int)Invoke(stockType, "TopUp", new object[] { player, factory, LargeProto, 2 });
            var after = (int)Invoke(stockType, "Stock", new object[] { player, LargeProto });
            var left = (int)Invoke(stockType, "PlanetStock", new object[] { factory, LargeProto });
            // A full mecha must refuse the move and leave the box untouched
            // instead of silently dropping the items.
            var filled = after - before == 2 && left == 1;
            var refused = after == before && left == 3;
            Record("planet stock", stock == 3 && ((moved == 2 && filled) || (moved == 0 && refused)),
                $"stock={stock} moved={moved} package {before}->{after} left={left}{(refused ? " (mecha full)" : "")}");

            // Every check is independent: one exception must not hide the rest,
            // so a single launch always produces a complete report.
            Safe("speed sweep", () => CheckSpeed(factory, player, speed, speedEntry));
            Safe("supply ghost", () => CheckSupply(factory, player, supply, supplyEntry));
            Safe("pair search", () => CheckPairSearch(factory));
            Safe("dialog", () => CheckDialog(factory, player, supply, supplyEntry));

            captureFrames = 0;
            stage = Stage.CapturePanel;
        }

        private void CheckSpeed(PlanetFactory factory, Player player, BepInEx.Configuration.ConfigEntry<bool> speed, bool hasEntry)
        {
            var miners = factory.factorySystem.minerPool;
            var entities = factory.entityPool;
            var target = -1;
            for (var i = 1; i < factory.factorySystem.minerCursor && i < miners.Length; ++i)
                if (miners[i].id == i && miners[i].entityId > 0 && entities[miners[i].entityId].protoId == LargeProto) { target = i; break; }
            if (target < 0)
            {
                var built = BuildMinerPrebuild(factory, player, white: false, out _);
                if (built > 0) target = factory.entityPool[built].minerId;
            }
            if (target < 0) { Record("speed sweep", false, "no built advanced miner and none could be created"); return; }
            var prior = miners[target].speed;
            var priorFlag = speed.Value;
            try
            {
                speed.Value = true;
                var speedType = ResolveType("AutoMiner.MinerSpeed");
                speedType.GetField("nextSweep", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, 0f);
                var tick = speedType.GetMethod("Tick", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                tick?.Invoke(null, new object[] { factory });
                tick?.Invoke(null, new object[] { factory });
                Record("speed sweep", miners[target].speed == 30000, $"miner={target} speed {prior}->{miners[target].speed}");
            }
            finally
            {
                miners[target].speed = prior;
                speed.Value = priorFlag;
            }
        }

        private void CheckSupply(PlanetFactory factory, Player player, BepInEx.Configuration.ConfigEntry<bool> supply, bool hasEntry)
        {
            BuildMinerPrebuild(factory, player, white: true, out var ghost);
            if (ghost <= 0) { Record("supply ghost", false, "could not create a white prebuild"); return; }
            var priorFlag = supply.Value;
            try
            {
                supply.Value = true;
                var supplyType = ResolveType("AutoMiner.PrebuildSupply");
                var enabled = (bool)ResolveType("AutoMiner.AutoMinerPlugin")
                    .GetProperty("AutoSupplyEnabled", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(null);
                supplyType.GetField("nextSupply", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, 0f);
                var tick = supplyType.GetMethod("Tick", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                Logger.LogInfo("[selftest] supply enabled=" + enabled);
                tick?.Invoke(null, new object[] { player, factory.planet, false });
                tick?.Invoke(null, new object[] { player, factory.planet, false });
                var funded = factory.prebuildPool[ghost].id == ghost && factory.prebuildPool[ghost].itemRequired == 0;
                Record("supply ghost", funded,
                    $"prebuild={ghost} cursor={factory.prebuildCursor} destroyed={factory.prebuildPool[ghost].isDestroyed} required={factory.prebuildPool[ghost].itemRequired}");
            }
            finally
            {
                supply.Value = priorFlag;
                try { factory.RemovePrebuildWithComponents(ghost); } catch { }
            }
        }

        private void CheckPairSearch(PlanetFactory factory)
        {
            var veins = factory.veinPool;
            var groups = new Dictionary<int, List<VeinData>>();
            for (var i = 1; i < factory.veinCursor && i < veins.Length; ++i)
            {
                ref var vein = ref veins[i];
                if (vein.id != i || vein.type == EVeinType.None || vein.type == EVeinType.Oil || vein.groupIndex <= 0) continue;
                if (!groups.TryGetValue(vein.groupIndex, out var list)) groups[vein.groupIndex] = list = new List<VeinData>();
                list.Add(vein);
            }
            var group = groups.Values.Where(list => list.Count >= 6).OrderByDescending(list => list.Count).FirstOrDefault();
            if (group == null) { Record("pair search", false, "no deposit with six or more veins"); return; }

            var item = LDB.items.Select(LargeProto);
            var desc = item.prefabDesc;
            var oreType = ResolveType("AutoMiner.Planning.OreSample");
            var boxType = ResolveType("AutoMiner.Planning.LocalBox");
            var preview = Boxes(boxType, desc.buildColliders);
            var body = Boxes(boxType, desc.colliders);
            var ores = Array.CreateInstance(oreType, group.Count);
            for (var i = 0; i < group.Count; ++i)
            {
                var p = group[i].pos.normalized * 200f;
                var oreArgs = new object[] { group[i].id, (int)group[i].type, new NV(p.x, p.y, p.z), true };
                ores.SetValue(Activator.CreateInstance(oreType,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, oreArgs, null), i);
            }
            var aim = group[0].pos.normalized;
            var search = ResolveType("AutoMiner.Planning.StrictPairSearch");
            var build = search.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .First(m => m.Name == "Build" && m.GetParameters().Length == 8);
            var cursor = build.Invoke(null, new object[]
            {
                ores, new NV(aim.x, aim.y, aim.z), factory.planet.realRadius + 0.2f, preview, body,
                Array.Empty<int>(), null, CancellationToken.None
            });
            var pairType = search.GetNestedType("Pair", BindingFlags.Public | BindingFlags.NonPublic);
            var tryNext = cursor.GetType().GetMethod("TryNext",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                new[] { pairType.MakeByRefType(), typeof(CancellationToken) }, null);
            var args = new object[] { null, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token };
            var ok = (bool)tryNext.Invoke(cursor, args);
            var bindings = ok ? (int)pairType.GetField("Bindings", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(args[0]) : 0;
            Record("pair search", ok && bindings > 0, $"veins={group.Count} found={ok} bindings={bindings}");
        }

        private static Array Boxes(Type boxType, ColliderData[] source)
        {
            var list = new List<object>();
            foreach (var mesh in source ?? Array.Empty<ColliderData>())
            {
                if (mesh.shape != EColliderShape.Box) continue;
                var boxArgs = new object[]
                {
                    new NV(mesh.pos.x, mesh.pos.y, mesh.pos.z),
                    new NV(mesh.ext.x, mesh.ext.y, mesh.ext.z),
                    new NQ(mesh.q.x, mesh.q.y, mesh.q.z, mesh.q.w)
                };
                list.Add(Activator.CreateInstance(boxType,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, boxArgs, null));
            }
            var array = Array.CreateInstance(boxType, list.Count);
            for (var i = 0; i < list.Count; ++i) array.SetValue(list[i], i);
            return array;
        }

        // A miner prebuild carries its vein ids in parameters; vein collectors
        // reserve the first 2048 slots. Building one without them overflows.
        private static int BuildMinerPrebuild(PlanetFactory factory, Player player, bool white, out int prebuildOut)
        {
            prebuildOut = 0;
            var item = LDB.items.Select(LargeProto);
            var desc = item.prefabDesc;
            var offset = desc.isVeinCollector ? 2048 : 0;
            var veins = factory.veinPool;
            for (var i = 1; i < factory.veinCursor && i < veins.Length; ++i)
            {
                ref var vein = ref veins[i];
                if (vein.id != i || vein.type == EVeinType.None || vein.type == EVeinType.Oil) continue;
                var pos = vein.pos.normalized * (factory.planet.realRadius + 0.2f);
                var rot = Maths.SphericalRotation(pos, 0f);
                var pose = new Pose(pos, rot);
                var ids = new List<int>();
                for (var j = 1; j < factory.veinCursor && j < veins.Length; ++j)
                    if (veins[j].id == j && veins[j].type == vein.type && MinerComponent.IsTargetVeinInRange(veins[j].pos, pose, desc))
                        ids.Add(veins[j].id);
                if (ids.Count == 0) continue;
                var parameters = new int[offset + ids.Count];
                for (var k = 0; k < ids.Count; ++k) parameters[offset + k] = ids[k];
                var prebuild = factory.AddPrebuildDataWithComponents(new PrebuildData
                {
                    protoId = LargeProto, modelIndex = (short)item.ModelIndex, pos = pos, rot = rot, pos2 = pos, rot2 = rot,
                    parameters = parameters, paramCount = parameters.Length, itemRequired = white ? (short)1 : (short)0
                });
                if (prebuild <= 0) continue;
                prebuildOut = prebuild;
                if (white) return 0;
                var entity = 0;
                void OnBuilt(PlanetFactory owner, int newEntity, int oldPrebuild)
                {
                    if (ReferenceEquals(owner, factory) && oldPrebuild == prebuild) entity = newEntity;
                }
                PlanetFactory.onFactoryBuildEntity += OnBuilt;
                try { factory.BuildFinally(player, prebuild, true, false); }
                finally { PlanetFactory.onFactoryBuildEntity -= OnBuilt; }
                if (entity > 0 && factory.entityPool[entity].minerId > 0) return entity;
            }
            return 0;
        }

        // A white ghost with nothing left to draw from must raise the shortfall
        // dialog, name the missing miner, and switch the option off on confirm.
        private void CheckDialog(PlanetFactory factory, Player player, BepInEx.Configuration.ConfigEntry<bool> supply, bool hasEntry)
        {
            BuildMinerPrebuild(factory, player, white: true, out var ghost);
            if (ghost <= 0) { Record("dialog", false, "could not create a white prebuild"); return; }
            var prior = supply.Value;
            try
            {
                supply.Value = true;
                var supplyType = ResolveType("AutoMiner.PrebuildSupply");
                supplyType.GetField("shortfallSince", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, Time.unscaledTime - 5f);
                // Call the shortfall report directly: with stock available Tick would
                // fund the ghost first and no dialog would be due.
                var shortfall = supplyType.GetMethod("Shortfall", BindingFlags.NonPublic | BindingFlags.Static);
                shortfall?.Invoke(null, new object[] { player, factory, Time.unscaledTime });
                var box = UIMessageBox.TopMessage();
                var body = box?.m_MessageText;
                var shown = body != null && body.text != null && body.text.Contains("缺少");
                Record("dialog", shown, shown ? body.text.Replace("\n", " | ") : "no shortfall dialog");
                UIMessageBox.CloseAllMessage();
            }
            finally
            {
                supply.Value = prior;
                try { factory.RemovePrebuildWithComponents(ghost); } catch { }
            }
        }

        private static object AutoMinerInstance() =>
            Chainloader.PluginInfos.TryGetValue("TTenYX.dsp.AutoMiner", out var info) ? info.Instance : null;

        // Captures the main window and the shortfall dialog so a UI change can be
        // reviewed without asking the player to reproduce it by hand.
        private void CapturePanel()
        {
            if (!captureShot) { OpenPanel(); captureShot = true; captureFrames = 0; }
            if (++captureFrames < 20) return;
            ScreenShot("panel.png");
            SetPanelRequest(false);
            captureShot = false;
            captureFrames = 0;
            stage = Stage.CaptureDialog;
        }

        private void CaptureDialog()
        {
            if (!captureShot)
            {
                BuildMinerPrebuild(GameMain.data.localLoadedPlanetFactory, GameMain.mainPlayer, white: true, out dialogGhost);
                var supply = ResolveType("AutoMiner.AutoMinerPlugin")
                    .GetProperty("AutoSupplyEnabled", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                var type = ResolveType("AutoMiner.PrebuildSupply");
                type.GetField("shortfallSince", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, Time.unscaledTime - 5f);
                type.GetMethod("Shortfall", BindingFlags.NonPublic | BindingFlags.Static)
                    ?.Invoke(null, new object[] { GameMain.mainPlayer, GameMain.data.localLoadedPlanetFactory, Time.unscaledTime });
                captureShot = true;
                captureFrames = 0;
                return;
            }
            if (++captureFrames < 4) return;
            ScreenShot("dialog.png");
            UIMessageBox.CloseAllMessage();
            try { GameMain.data.localLoadedPlanetFactory.RemovePrebuildWithComponents(dialogGhost); } catch { }
            captureShot = false;
            Finish(fail == 0);
        }

        private void ScreenShot(string name)
        {
            try { UnityEngine.ScreenCapture.CaptureScreenshot(Path.Combine(Dir, name)); }
            catch (Exception error) { Logger.LogWarning("[selftest] screenshot failed: " + error.Message); }
        }

        private static void SetPanelRequest(bool value) =>
            ResolveType("AutoMiner.AutoMinerPlugin")
                .GetField("RequestPanelOpen", BindingFlags.Static | BindingFlags.NonPublic)
                ?.SetValue(null, value);

        private void OpenPanel()
        {
            SetPanelRequest(true);
            try
            {
                var panel = ResolveType("AutoMiner.NativePanel");
                var open = panel.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .FirstOrDefault(m => m.Name == "Open" && m.GetParameters().Length == 0);
                var plugin = AutoMinerInstance();
                var target = plugin == null ? null : plugin.GetType()
                    .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .Select(f => f.GetValue(plugin)).FirstOrDefault(v => v != null && panel.IsInstanceOfType(v));
                open?.Invoke(target, null);
            }
            catch (Exception error) { Logger.LogWarning("[selftest] panel open failed: " + error.Message); }
        }

        private void Safe(string name, Action action)
        {
            try { action(); }
            catch (Exception error) { Record(name, false, error.GetType().Name + ": " + error.Message); }
        }

        private static int BuildBox(PlanetFactory factory, Player player, out int storageId)
        {
            storageId = 0;
            var item = LDB.items.Select(BoxProto);
            if (item == null) return 0;
            var pos = player.position.normalized * (factory.planet.realRadius + 0.2f);
            var data = new PrebuildData
            {
                protoId = BoxProto, modelIndex = (short)item.ModelIndex, pos = pos,
                rot = Maths.SphericalRotation(pos, 0f), pos2 = pos, rot2 = Maths.SphericalRotation(pos, 0f)
            };
            var prebuild = factory.AddPrebuildDataWithComponents(data);
            if (prebuild <= 0) return 0;
            var entity = 0;
            void OnBuilt(PlanetFactory owner, int newEntity, int oldPrebuild)
            {
                if (ReferenceEquals(owner, factory) && oldPrebuild == prebuild) entity = newEntity;
            }
            PlanetFactory.onFactoryBuildEntity += OnBuilt;
            try { factory.BuildFinally(player, prebuild, true, false); }
            finally { PlanetFactory.onFactoryBuildEntity -= OnBuilt; }
            if (entity <= 0) return 0;
            storageId = factory.entityPool[entity].storageId;
            return entity;
        }

        private static Type ResolveType(string name)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(name, false);
                if (type != null) return type;
            }
            throw new MissingMemberException(name);
        }

        private static object Invoke(Type type, string method, object[] args) =>
            type.GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.Invoke(null, args)
            ?? throw new MissingMethodException(type.FullName + "." + method);

        private void Record(string name, bool ok, string detail)
        {
            lines.Add($"{(ok ? "PASS" : "FAIL")} {name} :: {detail}");
            if (ok) pass++; else fail++;
            Logger.LogInfo($"[selftest] {(ok ? "PASS" : "FAIL")} {name} :: {detail}");
        }

        private void Finish(bool ok)
        {
            stage = Stage.Done;
            WriteReport();
            Logger.LogInfo($"[selftest] finished ok={ok}");
            Application.Quit();
        }

        private void WriteReport()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                lines.Add($"SUMMARY PASS={pass} FAIL={fail}");
                File.WriteAllLines(Report, lines, new UTF8Encoding(false));
            }
            catch (Exception error) { Logger.LogError(error); }
        }
    }
}
