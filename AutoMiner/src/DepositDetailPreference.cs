using System;
using System.IO;
using System.Text;

namespace AutoMiner;

// One local display preference, independent of BepInEx configuration and saves.
internal sealed class DepositDetailPreference
{
    private const string FileName = "TTenYX.AutoMiner.details.txt";
    private const string OpenValue = "expanded", ClosedValue = "collapsed";
    private readonly string path;
    private bool warned;

    internal DepositDetailPreference(string path = null)
    {
        try
        {
            this.path = path ?? Path.Combine(BepInEx.Paths.ConfigPath, FileName);
            using var reader = new StreamReader(this.path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var buffer = new char[32];
            var count = reader.ReadBlock(buffer, 0, buffer.Length);
            var value = count < buffer.Length ? new string(buffer, 0, count).Trim() : "";
            if (value == OpenValue) Expanded = true;
            else if (value != ClosedValue) Warn("unrecognized value; using the collapsed layout");
        }
        catch (FileNotFoundException) { } // First open: collapsed, with no disk write.
        catch (DirectoryNotFoundException) { }
        catch (Exception ex) when (FileError(ex)) { Warn(ex.Message); }
    }

    internal bool Expanded { get; private set; }

    internal void SetExpanded(bool expanded)
    {
        if (Expanded == expanded) return;
        Expanded = expanded; // A disk failure must not block the click.
        if (path == null) return;
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var ownsTemp = false;
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsTemp = true;
                var bytes = Encoding.ASCII.GetBytes(expanded ? OpenValue : ClosedValue);
                file.Write(bytes, 0, bytes.Length);
            }
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
            ownsTemp = false;
        }
        catch (Exception ex) when (FileError(ex)) { Warn(ex.Message); }
        finally
        {
            if (ownsTemp)
                try { File.Delete(temp); }
                catch (Exception ex) when (FileError(ex)) { Warn(ex.Message); }
        }
    }

    private void Warn(string reason)
    {
        if (warned) return;
        warned = true;
        AutoMinerPlugin.Warn($"Deposit detail preference '{path}': {reason}.");
    }

    private static bool FileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException;
}
