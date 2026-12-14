namespace AutoMiner;

// User intent is independent of the native canvas being temporarily hidden and
// of the current view being suitable for construction.
internal struct PanelIntent
{
    internal enum Closed { None, Settings, Main }
    internal bool Main { get; private set; }
    internal bool Settings { get; private set; }
    internal bool Pinned { get; private set; }

    internal bool ToggleMainShortcut()
    {
        if (Pinned) return false;
        if (Main) CloseMain();
        else Main = true;
        return true;
    }

    internal void CloseMain() => (Main, Settings, Pinned) = (false, false, false);
    internal void OpenSettings() { if (Main) Settings = true; }
    internal void CloseSettings() => Settings = false;
    internal void TogglePin() { if (Main) Pinned = !Pinned; }

    internal Closed Escape()
    {
        if (!Main) return Closed.None;
        if (Settings)
        {
            CloseSettings();
            return Closed.Settings;
        }
        if (Pinned) return Closed.None;
        CloseMain();
        return Closed.Main;
    }
}
