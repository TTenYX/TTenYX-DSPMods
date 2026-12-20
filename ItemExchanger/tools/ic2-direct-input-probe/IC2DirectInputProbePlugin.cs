using System;
using System.Collections;
using System.IO;
using System.Reflection;
using BepInEx;
using UnityEngine;

namespace ItemExchanger.IC2DirectInputProbe;

/// <summary>
/// Test-only bridge to invoke IcarusII's script input path without synthetic
/// mouse/keyboard/clipboard input. Reads a command from input.txt and calls
/// the public SubmitChatFromScript API added to IcarusII.
/// </summary>
[BepInPlugin("TTenYX.E2E.IcarusII.DirectInputProbe", "IC2 Direct Input Probe", "0.1.0")]
public sealed class IC2DirectInputProbePlugin : BaseUnityPlugin
{
    private string _dir, _result;

    private IEnumerator Start()
    {
        _dir = Path.Combine(Paths.PluginPath, "IcarusII.DirectInputProbe");
        _result = Path.Combine(_dir, "result.txt");
        string inputPath = Path.Combine(_dir, "input.txt");
        while (!File.Exists(inputPath) || GameMain.data == null || UIRoot.instance == null || UIRoot.instance.uiGame == null || !UIRoot.instance.uiGame.active)
            yield return null;
        string command = File.ReadAllText(inputPath, System.Text.Encoding.UTF8).Trim();
        if (string.IsNullOrEmpty(command)) { File.WriteAllText(_result, "ERROR empty input"); yield break; }

        Type pluginType = null;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.GetName().Name == "IcarusII") { pluginType = assembly.GetType("IcarusII.Plugin", false); break; }
        }
        if (pluginType == null) { File.WriteAllText(_result, "ERROR IcarusII.Plugin type not found"); yield break; }

        object instance = null;
        for (int attempt = 0; attempt < 1200; attempt++)
        {
            PropertyInfo instanceProp = pluginType.GetProperty("Instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            instance = instanceProp?.GetValue(null, null);
            if (instance != null) break;
            yield return null;
        }
        if (instance == null) { File.WriteAllText(_result, "ERROR IcarusII.Instance unavailable"); yield break; }

        // Wait until sidecar client is Ready.
        FieldInfo clientField = pluginType.GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic);
        bool ready = false;
        for (int attempt = 0; attempt < 1200; attempt++)
        {
            object client = clientField?.GetValue(instance);
            PropertyInfo stateProp = client?.GetType().GetProperty("State", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (stateProp != null && stateProp.GetValue(client, null)?.ToString() == "Ready") { ready = true; break; }
            yield return null;
        }
        if (!ready) { File.WriteAllText(_result, "ERROR IcarusII sidecar not Ready"); yield break; }

        object chat = pluginType.GetField("_chat", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(instance);
        if (chat == null) { File.WriteAllText(_result, "ERROR IcarusII._chat unavailable"); yield break; }
        FieldInfo uiInitField = pluginType.GetField("_uiInitialized", BindingFlags.Instance | BindingFlags.NonPublic);
        for (int attempt = 0; attempt < 1200; attempt++)
        {
            if (uiInitField != null && (bool)uiInitField.GetValue(instance)) break;
            yield return null;
        }
        if (uiInitField == null || !(bool)uiInitField.GetValue(instance))
        {
            File.WriteAllText(_result, "ERROR IcarusII UI not initialized");
            yield break;
        }
        MethodInfo setOpen = chat.GetType().GetMethod("SetOpen", BindingFlags.Instance | BindingFlags.Public);
        if (setOpen == null) { File.WriteAllText(_result, "ERROR ChatWindow.SetOpen unavailable"); yield break; }
        // Open the chat through its own method (no R key, no mouse, no clipboard).
        setOpen.Invoke(chat, new object[] { true });
        yield return null;
        yield return null;
        PropertyInfo isOpenProp = chat.GetType().GetProperty("IsOpen", BindingFlags.Instance | BindingFlags.Public);
        if (isOpenProp == null || !(bool)isOpenProp.GetValue(chat, null))
        {
            File.WriteAllText(_result, "ERROR ChatWindow did not open via SetOpen");
            yield break;
        }
        MethodInfo submit = pluginType.GetMethod("SubmitChatFromScript", BindingFlags.Static | BindingFlags.Public);
        bool ok = false;
        for (int attempt = 0; attempt < 60 && !ok; attempt++)
        {
            ok = submit != null && (bool)submit.Invoke(null, new object[] { command });
            if (!ok) yield return null;
        }
        File.WriteAllText(_result, (ok ? "SUBMITTED: " : "FAILED: ") + command);
        Logger.LogInfo("IC2DirectInputProbe: " + (ok ? "submitted " : "failed ") + command);
        File.WriteAllText(Path.Combine(_dir, "ready.txt"), "ready");
        string request = Path.Combine(_dir, "request.txt");
        string ack = Path.Combine(_dir, "ack.txt");
        string lastId = string.Empty;
        while (true)
        {
            yield return null;
            if (!File.Exists(request)) continue;
            string raw;
            try { raw = File.ReadAllText(request, System.Text.Encoding.UTF8); }
            catch (IOException) { continue; }
            int split = raw.IndexOf('\n');
            if (split <= 0) continue;
            string id = raw.Substring(0, split).Trim();
            if (string.IsNullOrEmpty(id) || id == lastId) continue;
            string text = raw.Substring(split + 1);
            if (!(bool)isOpenProp.GetValue(chat, null))
            {
                setOpen.Invoke(chat, new object[] { true });
                yield return null;
            }
            bool submitted = SubmitChat(submit, text);
            lastId = id;
            File.WriteAllText(ack, id + "\n" + (submitted ? "OK" : "FAIL"));
            Logger.LogInfo("IC2DirectInputProbe: request " + id + " " + (submitted ? "submitted" : "failed") + " " + text);
        }
    }

    private static bool SubmitChat(MethodInfo submit, string text)
    {
        return submit != null && (bool)submit.Invoke(null, new object[] { text });
    }
}
