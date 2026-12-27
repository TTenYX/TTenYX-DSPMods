using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;

namespace DarkFogTarget.Live;

// Never shipped. No production assembly reference, UI writes or calls to the mod's helpers.
[BepInPlugin("com.ttenyx.darkfogtarget.live", "DarkFogTarget.Live", "0.1.0")]
[BepInDependency("com.ttenyx.darkfogtarget", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class LiveProbe : BaseUnityPlugin
{
    private const int Seed = 20261213;
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly string[] Shots = { "forecast-zh", "forecast-en", "incoming-zh", "incoming-en" };
    private string request, root, evidence, savePath, report;
    private int pid, passes, menuFrames, phase = -1, phaseFrame, shotFrame;
    private float phaseTime, deadline;
    private bool owned, finished, waitingForPng;
    private GameDesc world;
    private PlanetData planet;
    private EnemyDFHiveSystem hive;
    private static int blockedSaves;

    private static string Normal(string path) => Path.GetFullPath(path).TrimEnd('\\', '/');
    private static bool Same(string a, string b) => string.Equals(Normal(a), Normal(b), StringComparison.OrdinalIgnoreCase);
    private static string Hash(string path)
    {
        using var file = File.OpenRead(path);
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
    }

    private void Awake()
    {
        // A misplaced DLL must never take over an ordinary game, even if a stale marker exists.
        request = Environment.GetEnvironmentVariable("DARKFOGTARGET_RUN");
        if (!Guid.TryParseExact(request, "N", out var id) || request != id.ToString("N")) return;
        root = Path.Combine(@"X:\DarkFogTarget-Isolated", request);
        string game = Path.Combine(root, "game");
        string plugins = Path.Combine(root, "TEST", "BepInEx", "plugins");
        using var self = Process.GetCurrentProcess();
        pid = self.Id;
        if (!Same(Application.dataPath, Path.Combine(game, "DSPGAME_Data")) || !Same(Directory.GetCurrentDirectory(), game) ||
            !Same(Paths.PluginPath, plugins) || !Same(Info.Location, Path.Combine(plugins, "DarkFogTarget.Live", "DarkFogTarget.Live.dll")) ||
            File.ReadAllText(Path.Combine(root, "RUN_TESTS")).Trim() != request + ":" + pid) return;
        evidence = Path.Combine(root, "evidence");
        report = Path.Combine(evidence, "selftest.log");
        savePath = Path.Combine(root, "documents", "Dyson Sphere Program", "Save");
        owned = true;
        deadline = Time.realtimeSinceStartup + 195f;
        try
        {
            File.WriteAllText(report, $"request={request}\npid={pid}\nmode=isolated-combat\n", Utf8);
            // Do not allow the disposable world to be serialized, including on error or exit.
            new Harmony(Info.Metadata.GUID).Patch(AccessTools.Method(typeof(GameSave), nameof(GameSave.SaveCurrentGame)),
                prefix: new HarmonyMethod(typeof(LiveProbe), nameof(RejectSave)));
            GameSave.dontSaveToLastExit = true;
            State("BOOT");
        }
        catch (Exception error) { Finish(error); }
    }

    private static bool RejectSave() { blockedSaves++; return false; }
    private void State(string state) => File.WriteAllText(Path.Combine(evidence, "state.txt"), $"request={request}\nstate={state}\n", Utf8);
    private void Log(string line) => File.AppendAllText(report, line + "\n", Utf8);
    private static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }
    private void Pass(string label, string detail)
    {
        Log("PASS " + label + " :: " + detail);
        passes++;
    }

    private void VerifyMenu()
    {
        string docs = Path.Combine(root, "documents");
        Require(Same(GameConfig.overrideDocumentFolder, docs) && Same(GameConfig.gameSaveFolder, savePath) &&
                Same(GameConfig.gameDocumentFolder, Path.GetDirectoryName(savePath)) && !HasSave(), "private documents/save root mismatch");
        Require(GameConfig.gameVersion.Build == 29659 && Localization.isZHCN, "unexpected build or initial language");
        string assembly = Path.Combine(Paths.ManagedPath, "Assembly-CSharp.dll");
        Require(Same(assembly, Path.Combine(Application.dataPath, "Managed", "Assembly-CSharp.dll")), "wrong Managed path");
        Require(Chainloader.PluginInfos.TryGetValue("com.ttenyx.darkfogtarget", out var main) && main.Instance != null &&
                main.Metadata.Version.ToString() == "0.1.0" && Same(main.Location, Path.Combine(Paths.PluginPath, "TTenYX-DarkFogTarget", "DarkFogTarget.dll")),
                "requested DarkFogTarget plugin is not loaded from this private profile");
        string mainHash = Hash(main.Location), probeHash = Hash(Info.Location), gameHash = Hash(assembly);
        string build = main.Instance.GetType().Assembly.ManifestModule.ModuleVersionId.ToString("N").Substring(0, 8);
        Log($"build={GameConfig.gameVersion.ToFullString()}\nmain_build={build}\nmain_sha256={mainHash}\nself_sha256={probeHash}\nAssembly-CSharp SHA256={gameHash}\nsave_folder={Normal(GameConfig.gameSaveFolder)}");
        Require(mainHash == Environment.GetEnvironmentVariable("DARKFOGTARGET_MAIN") && probeHash == Environment.GetEnvironmentVariable("DARKFOGTARGET_PROBE") &&
                gameHash == Environment.GetEnvironmentVariable("DARKFOGTARGET_GAME"), "DLL hash mismatch");
        Pass("isolation", $"private paths, empty save folder, DarkFogTarget build={build}");
    }

    private bool HasSave() => Directory.GetFiles(savePath, "*.dsv", SearchOption.AllDirectories).Length != 0 ||
                              Directory.GetFiles(savePath, "*.moddsv", SearchOption.AllDirectories).Length != 0;

    private void Update()
    {
        if (!owned) return;
        GameSave.dontSaveToLastExit = true;
        if (finished) return;
        try
        {
            Require(Time.realtimeSinceStartup < deadline, $"timeout phase={phase} menuFrames={menuFrames}");
            Require(!GameMain.errored && blockedSaves == 0 && string.IsNullOrEmpty(DSPGame.LoadFile), "game error, save attempt or file load");
            if (phase < 0)
            {
                Require(!GameMain.isRunning || DSPGame.IsMenuDemo, "unexpected world before test");
                if (!VFPreload.dbDone || UIRoot.instance?.uiMainMenu?.active != true || UIMessageBox.TopMessage() != null ||
                    (DSPGame.Game != null && !DSPGame.MenuDemoLoaded) || ++menuFrames < 20) return;
                VerifyMenu();
                world = new GameDesc();
                world.SetForNewGame(UniverseGen.algoVersion, Seed, 32, 1, 1f);
                world.isSandboxMode = true;
                world.isPeaceMode = false;
                world.achievementEnable = false;
                world.goalLevel = EGoalLevel.Off;
                world.combatSettings.initialGrowth = 2f;
                State("NEW_COMBAT");
                phase = 0;
                DSPGame.StartGameSkipPrologue(world);
                return;
            }
            if (!GameMain.isRunning || DSPGame.IsMenuDemo || GameMain.data?.localLoadedPlanetFactory == null ||
                GameMain.mainPlayer?.factory == null || GameMain.gameTick < 2 || UIRoot.instance?.uiGame?.active != true) return;
            Require(ReferenceEquals(GameMain.data.gameDesc, world) && world.isSandboxMode && world.isCombatMode &&
                    world.galaxySeed == Seed && Same(GameConfig.gameSaveFolder, savePath), "not the in-memory combat fixture");
            if (GameMain.isPaused || GameMain.isFullscreenPaused || UIMessageBox.TopMessage() != null) return;
            if (hive == null)
            {
                var local = GameMain.localPlanet;
                if (local == null || local.type == EPlanetType.Gas || local.star != GameMain.localStar) return;
                var candidate = GameMain.data.spaceSector.dfHives[local.star.index];
                if (candidate == null || !candidate.realized || candidate.isEmpty || !candidate.isAlive ||
                    candidate.pbuilders[1].instId <= 0 || candidate.builders.buffer[candidate.pbuilders[1].instBuilderId].state < 3) return;
                Require(candidate.evolve.maxThreat > 0 && candidate.evolve.waveTicks == 0 && GameMain.history.dfTruceTimer <= 0 &&
                        GameMain.history.combatSettings.aggressiveLevel == EAggressiveLevel.Normal, "invalid initial hive state");
                hive = candidate;
                planet = local;
                // Short player-defined name. No planet in the new system has a powered factory;
                // native assault selection should fall back to the player's current solid planet.
                planet.overrideName = "Lyra II";
                planet.galaxy.NotifyAstroNameChange(planet.astroId);
                hive.evolve.threat = hive.evolve.maxThreat / 2;
                Pass("combat", $"seed={Seed} hive={hive.hiveAstroId} target={planet.astroId} name={planet.displayName} tick={GameMain.gameTick}");
                NextShot();
                return;
            }
            if (waitingForPng)
            {
                var png = new FileInfo(Path.Combine(evidence, Shots[phase] + ".png"));
                if (Time.frameCount - shotFrame < 6 || !png.Exists || png.Length < 10240) return;
                waitingForPng = false;
                if (++phase == Shots.Length)
                {
                    Require(!HasSave() && blockedSaves == 0, "fixture save or attempted save detected");
                    Pass("unsaved", "no save request or private save files");
                    Finish(null);
                    return;
                }
                if (phase == 2)
                {
                    // Supply only the inputs. The game's next ordinary DecisionAI tick must
                    // select the planet and issue the real orders; never call its decision or
                    // dispatch routines, change an order, set waveTicks, or write a UI field.
                    var form = hive.forms[0];
                    while (!form.TestUnitCountEnoughInForm(5)) Require(form.AddUnit() > 0, "no available lancer port");
                    hive.evolve.threat = hive.evolve.maxThreat;
                    Log($"fixture=threat-full tick={GameMain.gameTick} ports={form.UnitCountWithTag(1)}");
                }
                NextShot();
                return;
            }
            Observe();
        }
        catch (Exception error) { Finish(error); }
    }

    private void NextShot()
    {
        State(Shots[phase]);
        Localization.CurrentLanguageLCID = (phase & 1) == 0 ? 2052 : 1033;
        phaseFrame = Time.frameCount;
        phaseTime = Time.realtimeSinceStartup;
    }

    private int CountOrders()
    {
        int count = 0;
        for (int i = 1; i < hive.units.cursor; i++)
        {
            ref readonly var unit = ref hive.units.buffer[i];
            if (unit.id != i || unit.enemyId <= 0 || unit.assaults.count <= 0 || unit.behavior < EEnemyBehavior.SeekTarget) continue;
            ref readonly var enemy = ref hive.sector.enemyPool[unit.enemyId];
            if (enemy.id != unit.enemyId || enemy.unitId != i || enemy.originAstroId != hive.hiveAstroId || !enemy.isAssaultingUnit) continue;
            Require(unit.assaults.targetAstroId == planet.astroId, $"native order {i} targets {unit.assaults.targetAstroId}, expected {planet.astroId}");
            count++;
        }
        return count;
    }

    private void Observe()
    {
        float elapsed = Time.realtimeSinceStartup - phaseTime;
        if (Time.frameCount - phaseFrame < 24 || elapsed < (phase == 0 ? 3f : 0.75f)) return;
        bool incoming = phase >= 2, chinese = (phase & 1) == 0;
        int orders = CountOrders();
        if (incoming && (orders == 0 || hive.evolve.waveTicks <= 0 || !hive.hasIncomingAssaultingUnit))
        {
            Require(elapsed < 12f, $"no native dispatch; threat={hive.evolve.threat}/{hive.evolve.maxThreat} wave={hive.evolve.waveTicks} orders={orders}");
            return;
        }
        Require(incoming || (orders == 0 && hive.evolve.waveTicks == 0 && !hive.hasIncomingAssaultingUnit), "premature wave");
        var monitor = UIRoot.instance.uiGame.dfMonitor;
        UIDarkFogMonitorEntry row = null;
        foreach (var item in monitor.contentRect.GetComponentsInChildren<UIDarkFogMonitorEntry>())
            if (item.active && item.targetHive == hive && item.targetBase == null && item.monitor == monitor) row = item;
        string title = incoming ? (chinese ? "来袭：" : "Incoming: ") : (chinese ? "预计：" : "Forecast: ");
        string expected = title + planet.displayName;
        var text = row?.locationText;
        if (text == null || text.text != expected || !text.isActiveAndEnabled || text.canvasRenderer.cull ||
            !monitor.active || (text.canvasRenderer.GetMesh()?.vertexCount ?? 0) == 0)
        {
            Require(elapsed < 10f, $"missing native row: expected={expected}, actual={text?.text}, monitor={monitor.active}, orders={orders}");
            return;
        }
        var rect = text.rectTransform;
        var point = UIRoot.instance.overlayCanvas.worldCamera.WorldToScreenPoint(rect.TransformPoint(rect.rect.center));
        var color = (Color32)text.color;
        int vertices = text.canvasRenderer.GetMesh().vertexCount;
        string detail = $"tick={GameMain.gameTick} hive={hive.hiveAstroId} planet={planet.astroId} orders={orders} wave={hive.evolve.waveTicks} " +
                        $"lcid={Localization.CurrentLanguageLCID} location=[{text.text}] threat=[{row.threatValueText.text}] " +
                        $"screen={Screen.width}x{Screen.height} xy={point} width={rect.rect.width}/{text.preferredWidth} vertices={vertices} rgb={color.r},{color.g},{color.b}";
        Require((chinese ? Localization.isZHCN : Localization.isENUS) && text.fontSize == 12 && color.a > 0 &&
                text.preferredWidth <= rect.rect.width + 1 && rect.rect.width <= 155 && text.canvasRenderer.GetInheritedAlpha() > 0.5f &&
                point.x > 0 && point.x < Screen.width && point.y > 0 && point.y < Screen.height &&
                !string.IsNullOrWhiteSpace(row.threatValueText.text) && !string.IsNullOrWhiteSpace(row.idText.text), detail);
        Pass(Shots[phase], detail);
        shotFrame = Time.frameCount;
        waitingForPng = true;
        ScreenCapture.CaptureScreenshot(Path.Combine(evidence, Shots[phase] + ".png"));
    }

    private void Finish(Exception error)
    {
        if (finished || !owned) return;
        finished = true;
        GameSave.dontSaveToLastExit = true;
        try
        {
            string outcome = error == null ? "PASS" : "FAIL";
            if (error != null) Log("FAIL probe :: phase=" + phase + " " + error.ToString().Replace('\r', ' ').Replace('\n', ' '));
            Log($"outcome={outcome}\nlive_pass={passes}\nSUMMARY PASS={passes} FAIL={(error == null ? 0 : 1)}");
            State(outcome);
            Logger.LogInfo($"DarkFogTarget.Live request={request} pid={pid} outcome={outcome}");
        }
        finally { Application.Quit(); }
    }
}
