using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using UnityEngine;

namespace SorterReverser.Tests;

[BepInPlugin("com.ttenyx.sorterreverser.selftest", "SorterReverser.SelfTest", "0.1.0")]
[BepInDependency(Plugin.Guid, BepInDependency.DependencyFlags.HardDependency)]
[BepInProcess("DSPGAME.exe")]
public sealed class SelfTestPlugin : BaseUnityPlugin
{
    private const string Prefix = "SORTER_REVERSER_TEST_";
    private static readonly Encoding Utf8 = new UTF8Encoding(false);
    private string? directory;
    private string? request;
    private List<string>? lines;
    private LiveFixture? fixture;
    private bool finished;
    private bool testProfile;
    private bool fixtureSave;
    private int detachedPass;

    private void Awake()
    {
        string? location = Path.GetDirectoryName(Info.Location);
        if (location is null || !string.Equals(Path.GetFileName(Normal(location)), "SorterReverser.SelfTest",
                StringComparison.OrdinalIgnoreCase))
            return;
        directory = location;
        // Isolated runs pass a request through the environment. The TEST profile
        // self-test uses only the RUN_TESTS marker in this plugin directory.
        string? token = Environment.GetEnvironmentVariable("SORTER_REVERSER_TEST_REQUEST");
        if (token is null)
        {
            string marker = Path.Combine(location, "RUN_TESTS");
            if (File.Exists(marker))
            {
                string value = File.ReadAllText(marker, Utf8).Trim();
                if (value.Length == 32) token = value;
            }
            testProfile = true;
        }        string? profile = Environment.GetEnvironmentVariable(Prefix + "PROFILE");
        if (token == null || !Guid.TryParseExact(token, "N", out var uuid) || token != uuid.ToString("N") ||
            (!testProfile && (string.IsNullOrEmpty(profile) || !Path.IsPathRooted(profile) ||
             !string.Equals(Path.GetFileName(Normal(profile)), "TEST", StringComparison.OrdinalIgnoreCase) ||
             !SamePath(Paths.PluginPath, Path.Combine(profile, "BepInEx", "plugins")))))
        {
            Logger.LogInfo("Self-test idle: no matching isolated TEST request.");
            enabled = false;
            return;
        }
        request = token;
        if (testProfile)
        {
            string fixture = Path.Combine(location, "RUN_FIXTURE_SAVE");
            fixtureSave = File.Exists(fixture) && File.ReadAllText(fixture, Utf8).Trim() == token;
        }
    }

    private void Update()
    {
        if (finished || directory is null || request is null || GameConfig.gameVersion.Build == 0) return;
        if (testProfile) GameSave.dontSaveToLastExit = true; // survives DSPGame.StartGame resets
        try
        {
            string marker = Path.Combine(directory, "RUN_TESTS");
            var info = new FileInfo(marker);
            if (!info.Exists || info.Length > 40 || File.ReadAllText(marker, Utf8).Trim() != request)
            {
                if (fixture is not null) Finish("BLOCKED", "The owned test marker changed.");
                return;
            }
            if (lines == null)
            {
                lines = new List<string> { $"request={request}", $"utc={DateTime.UtcNow:O}",
                    $"build={GameConfig.gameVersion.ToFullString()}" };
                using (Process process = Process.GetCurrentProcess()) lines.Add($"pid={process.Id}");
                try { if (testProfile) VerifyTestProfile(lines); else VerifyIsolation(lines); }
                catch (Exception e) { Finish("BLOCKED", e.ToString()); return; }
                WriteState("RUNNING");
                if (!NativeCases.Run(RecordDetached)) { Finish("FAIL", "Detached runtime cases failed."); return; }
                if (detachedPass <= 0) { Finish("FAIL", "Detached runtime cases reported no assertions."); return; }
                fixture = new LiveFixture(lines.Add, request, fixtureSave);
            }
            if (fixture is not null && fixture.Step())
            {
                if (fixture.Passed <= 0) { Finish("FAIL", "Live fixture reported no assertions."); return; }
                Finish("PASS", null);
            }
        }
        catch (Exception e)
        {
            try { Finish("FAIL", e.ToString()); }
            catch (Exception writeError) { Logger.LogError(writeError); }
            finished = true;
            Logger.LogError(e);
        }
    }

    private void RecordDetached(string line)
    {
        if (line.StartsWith("SUMMARY PASS=", StringComparison.Ordinal))
        {
            int end = line.IndexOf(' ', 13);
            if (end > 13 && int.TryParse(line.Substring(13, end - 13), out int count)) detachedPass = count;
            lines!.Add("DETACHED " + line);
        }
        else lines!.Add(line);
    }

    private void Finish(string outcome, string? error)
    {
        if (finished) return;
        finished = true;
        try { fixture?.Dispose(); }
        catch (Exception cleanup)
        {
            outcome = "FAIL";
            error = (error is null ? "" : error + "\n") + "Fixture cleanup failed: " + cleanup;
        }
        lines ??= new List<string> { $"request={request}" };
        if (error is not null) lines.Add(outcome + " " + error);
        if (outcome == "PASS")
        {
            lines.Add($"live_pass={fixture!.Passed}");
            lines.Add($"SUMMARY PASS={detachedPass + fixture.Passed} FAIL=0");
        }
        else lines.Add($"SUMMARY PASS={detachedPass + (fixture?.Passed ?? 0)} FAIL=1");
        lines.Add("outcome=" + outcome);
        WriteAtomic(Path.Combine(directory!, $"selftest-{request}.log"), string.Join("\n", lines) + "\n");
        WriteState(outcome);
        Logger.LogInfo($"Isolated fixture request {request}: {outcome}");
    }

    private void WriteState(string state) => WriteAtomic(Path.Combine(directory!, $"state-{request}.txt"),
        $"request={request}\nstate={state}\n");

    private static void WriteAtomic(string file, string text)
    {
        string temp = file + ".tmp";
        File.WriteAllText(temp, text, Utf8);
        if (File.Exists(file)) File.Replace(temp, file, null);
        else File.Move(temp, file);
    }

    private static void VerifyTestProfile(List<string> report)
    {
        string plugins = Normal(Paths.PluginPath);
        string mainPath = typeof(Plugin).Assembly.Location;
        string thisPath = typeof(SelfTestPlugin).Assembly.Location;
        string gameLib = SorterReverser.Core.AssemblyPaths.Choose(typeof(PlanetFactory).Assembly.Location, Paths.ManagedPath) ?? "";
        string game = Normal(Path.GetDirectoryName(Normal(Application.dataPath)) ?? "");
        if (!string.Equals(Path.GetFileName(Normal(Path.GetDirectoryName(plugins) ?? "")), "BepInEx", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetFileName(Normal(Path.GetDirectoryName(Normal(Path.GetDirectoryName(plugins) ?? "")) ?? "")), "TEST",
                StringComparison.OrdinalIgnoreCase) ||
            !SamePath(Directory.GetCurrentDirectory(), game) ||
            !SamePath(Application.dataPath, Path.Combine(game, "DSPGAME_Data")) ||
            !SamePath(gameLib, Path.Combine(Application.dataPath, "Managed", "Assembly-CSharp.dll")) ||
            !SamePath(mainPath, Path.Combine(plugins, "TTenYX-SorterReverser", "SorterReverser.dll")) ||
            !SamePath(thisPath, Path.Combine(plugins, "SorterReverser.SelfTest", "SorterReverser.SelfTest.dll")))
            throw new InvalidOperationException("The self-test is not running from the TEST profile and installed game.");
        string mainHash = Hash(mainPath), selfHash = Hash(thisPath), originalHash = Hash(gameLib);
        report.Add($"main_sha256={mainHash}");
        report.Add($"self_sha256={selfHash}");
        report.Add($"Assembly-CSharp SHA256={originalHash}");
        report.Add($"data_path={Normal(Application.dataPath)}");
        report.Add($"save_folder={Normal(GameConfig.gameSaveFolder)}");
        report.Add("mode=test-profile");
        if (GameConfig.gameVersion.Build != Plugin.VerifiedGameBuild || originalHash != Plugin.VerifiedAssemblySha256 ||
            !Plugin.LiveHooksInstalled)
            throw new InvalidOperationException("The game build, original assembly or production hooks do not match.");
        // This sandbox world is disposable; never let it rewrite the player's
        // automatic exit save.
        GameSave.dontSaveToLastExit = true;
        report.Add("real_exit_save_suppressed=PASS");
    }

    private static void VerifyIsolation(List<string> report)
    {
        string root = RequirePath("SORTER_REVERSER_TEST_ROOT"), game = RequirePath(Prefix + "GAME"), profile = RequirePath(Prefix + "PROFILE");
        string thisPath = typeof(SelfTestPlugin).Assembly.Location;
        string mainPath = typeof(Plugin).Assembly.Location;
        string gameLib = SorterReverser.Core.AssemblyPaths.Choose(typeof(PlanetFactory).Assembly.Location, Paths.ManagedPath) ?? "";
        string save = Path.Combine(root, GameConfig.gameName, "Save");
        if (!SamePath(Application.dataPath, Path.Combine(game, "DSPGAME_Data")) || !SamePath(Directory.GetCurrentDirectory(), game) ||
            !SamePath(gameLib, Path.Combine(Application.dataPath, "Managed", "Assembly-CSharp.dll")) ||
            !SamePath(GameConfig.overrideDocumentFolder, root) || !SamePath(GameConfig.gameSaveFolder, save) ||
            !SamePath(GameConfig.gameDocumentFolder, Path.Combine(root, GameConfig.gameName)) ||
            !SamePath(mainPath, Path.Combine(profile, "BepInEx", "plugins", "TTenYX-SorterReverser", "SorterReverser.dll")) ||
            !SamePath(thisPath, Path.Combine(profile, "BepInEx", "plugins", "SorterReverser.SelfTest", "SorterReverser.SelfTest.dll")))
            throw new InvalidOperationException("Actual game, profile or documents path is outside the bound isolated run.");
        if ((!DSPGame.IsMenuDemo && GameMain.data != null) ||
            Directory.GetFiles(save, "*.dsv", SearchOption.AllDirectories).Length != 0 ||
            Directory.GetFiles(save, "*.moddsv", SearchOption.AllDirectories).Length != 0)
            throw new InvalidOperationException("The isolated run is not starting with an empty save folder and no player world.");
        string mainHash = Hash(mainPath), selfHash = Hash(thisPath), originalHash = Hash(gameLib);
        report.Add($"main_sha256={mainHash}");
        report.Add($"self_sha256={selfHash}");
        report.Add($"Assembly-CSharp SHA256={originalHash}");
        report.Add($"data_path={Normal(Application.dataPath)}");
        report.Add($"save_folder={Normal(GameConfig.gameSaveFolder)}");
        if (GameConfig.gameVersion.Build != Plugin.VerifiedGameBuild || originalHash != Plugin.VerifiedAssemblySha256 ||
            mainHash != Environment.GetEnvironmentVariable(Prefix + "MAIN_SHA256") ||
            selfHash != Environment.GetEnvironmentVariable(Prefix + "SELF_SHA256") || !Plugin.LiveHooksInstalled)
            throw new InvalidOperationException("The bound build hashes or required production hooks do not match.");
        report.Add("isolation=PASS");
    }

    private static string RequirePath(string field)
    {
        string? value = Environment.GetEnvironmentVariable(field);
        if (string.IsNullOrEmpty(value) || !Path.IsPathRooted(value)) throw new InvalidOperationException("Missing isolated path: " + field);
        return Normal(value);
    }

    private static string Normal(string path) => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    private static bool SamePath(string a, string b) => string.Equals(Normal(a), Normal(b), StringComparison.OrdinalIgnoreCase);
    private static string Hash(string path)
    {
        using var sha = SHA256.Create();
        using var stream = File.OpenRead(path);
        return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }
}
