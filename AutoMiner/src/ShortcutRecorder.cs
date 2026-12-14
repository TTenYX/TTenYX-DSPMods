using System;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AutoMiner;

// Settings owns the recorder. The focus marker gates native keyboard input;
// AutoMiner consumes the capture frame independently of the game's focus flag.
internal sealed class ShortcutRecorder
{
    private readonly GameObject focus;
    private readonly ConfigEntry<KeyboardShortcut>[] entries;
    private ConfigEntry<KeyboardShortcut> recording;
    private KeyboardShortcut? next;
    private int started;

    internal bool Active => recording != null;
    internal string Message { get; private set; }
    internal string Display => next.HasValue ? AutoMinerPlugin.FormatKey(next.Value) : L("按新快捷键…", "Press a shortcut…");
    internal bool IsRecording(ConfigEntry<KeyboardShortcut> entry) => recording == entry;

    internal ShortcutRecorder(GameObject focus, params ConfigEntry<KeyboardShortcut>[] entries)
    {
        this.focus = focus;
        this.entries = entries;
    }

    internal void Begin(ConfigEntry<KeyboardShortcut> entry)
    {
        Cancel();
        var events = EventSystem.current;
        if (events == null) { Message = L("无法录入：游戏输入未就绪。", "Cannot record: game input is not ready."); return; }
        recording = entry;
        started = Time.frameCount;
        events.SetSelectedGameObject(focus);
    }

    internal void Cancel()
    {
        recording = null;
        next = null;
        Message = null;
        var events = EventSystem.current;
        if (events != null && events.currentSelectedGameObject == focus)
            events.SetSelectedGameObject(null);
    }

    internal void Set(ConfigEntry<KeyboardShortcut> entry, KeyboardShortcut shortcut)
    {
        Cancel();
        TryApply(entry, shortcut);
    }

    internal bool Poll(bool allowed)
    {
        if (!Active) return false;
        var events = EventSystem.current;
        if (!allowed || events == null)
        {
            Cancel();
            return true;
        }
        if (Time.frameCount == started) return true;
        if (events.currentSelectedGameObject != focus)
        {
            // The EventSystem can clear selection on a middle click before LateUpdate.
            // Restore only an empty selection and only for a mouse press we can record.
            if (events.currentSelectedGameObject == null && ShortcutInput.CaptureKey(false, ShortcutInput.Pressed) != KeyCode.None)
                events.SetSelectedGameObject(focus);
            else
            {
                Cancel();
                return true;
            }
        }
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            VFInput.UseEscape();
            Cancel();
            return true;
        }
        if (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1))
        {
            Cancel();
            return true;
        }
        if (next is KeyboardShortcut waiting)
        {
            // Save on release of the primary key; modifiers were captured on press.
            if (!ShortcutInput.IsHeld(waiting.MainKey))
            {
                if (TryApply(recording, waiting)) Cancel();
                else next = null;
            }
            return true;
        }
        var key = ShortcutInput.CaptureKey(Input.anyKeyDown, ShortcutInput.Pressed);
        if (key != KeyCode.None)
        {
            next = ShortcutInput.FromPress(key, ShortcutInput.IsHeld);
            Message = null;
        }
        return true;
    }

    private bool TryApply(ConfigEntry<KeyboardShortcut> entry, KeyboardShortcut chord)
    {
        foreach (var other in entries)
        {
            if (other == entry || !ShortcutInput.SameChord(other.Value, chord)) continue;
            Message = L("该组合已分配给 AutoMiner 的另一项操作。", "That shortcut is already used by another AutoMiner action.");
            return false;
        }
        entry.Value = chord;
        return true;
    }

    private static string L(string zh, string en) => AutoMinerPlugin.Local(zh, en);
}
