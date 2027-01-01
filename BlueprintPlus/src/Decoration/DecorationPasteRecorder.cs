using System;
using System.Collections.Generic;

namespace BlueprintPlus.Decoration
{
    /// <summary>
    /// Collects the vegetation ids that a decoration paste actually planted.
    ///
    /// A decoration entry keeps objId == 0 and never creates an entity or prebuild,
    /// so the factory undo layer cannot discover planted vegetation from bpPool.
    /// Instead, every successful Plant reports its new vegetation id here.
    ///
    /// Lifecycle:
    ///   * Every BuildTool_BlueprintPaste.CreatePrebuilds call automatically opens a
    ///     fresh capture window for the duration of that call (the window is opened
    ///     again at the start of each paste, so CapturedIds always describes the most
    ///     recent paste).
    ///   * Begin()/End() let callers delimit their own transaction explicitly. Begin()
    ///     is safe before, during or after the automatic window: inside an already
    ///     capturing paste window it keeps the ids planted so far.
    ///   * RemoveVegetation and RestoreVegetation never write here; only a planting
    ///     performed by the paste path is recorded. An undo that removes vegetation
    ///     therefore cannot be mistaken for a new paste.
    /// </summary>
    public static class DecorationPasteRecorder
    {
        private static readonly List<int> Captured = new List<int>();
        private static readonly List<int> CapturedEntries = new List<int>();
        private static readonly object Gate = new object();
        private static bool _recording;
        private static bool _inPasteWindow;

        /// <summary>Starts a new capture scope; previously captured ids are dropped.</summary>
        public static void Begin()
        {
            lock (Gate)
            {
                if (_inPasteWindow && Captured.Count > 0)
                {
                    // A caller opened its own scope while an automatic paste window
                    // has already planted decorations. Keep what was captured.
                    _recording = true;
                    return;
                }
                Captured.Clear();
                CapturedEntries.Clear();
                _recording = true;
            }
        }

        /// <summary>Closes the capture scope. Already captured ids stay available until the next Begin / paste.</summary>
        public static void End()
        {
            lock (Gate) { _recording = false; }
        }

        /// <summary>Drops captured ids and stops recording until the next Begin / paste.</summary>
        public static void Clear()
        {
            lock (Gate)
            {
                Captured.Clear();
                CapturedEntries.Clear();
                _recording = false;
            }
        }

        /// <summary>Ids (a copy) of the vegetation actually planted in the most recent capture scope.</summary>
        public static IReadOnlyList<int> CapturedIds
        {
            get
            {
                lock (Gate)
                {
                    if (Captured.Count == 0) return Array.Empty<int>();
                    return Captured.ToArray();
                }
            }
        }

        public static bool IsRecording
        {
            get { lock (Gate) { return _recording; } }
        }

        /// <summary>Blueprint entry indices that actually planted during the most recent capture scope.</summary>
        public static IReadOnlyList<int> CapturedEntryIndices
        {
            get
            {
                lock (Gate)
                {
                    if (CapturedEntries.Count == 0) return Array.Empty<int>();
                    return CapturedEntries.ToArray();
                }
            }
        }

        internal static void OpenPasteWindow()
        {
            lock (Gate)
            {
                _inPasteWindow = true;
                Captured.Clear();
                CapturedEntries.Clear();
                _recording = true;
            }
        }

        internal static void ClosePasteWindow()
        {
            lock (Gate)
            {
                _inPasteWindow = false;
                _recording = false;
            }
        }

        internal static void Record(int vegetationId)
        {
            if (vegetationId <= 0) return;
            lock (Gate)
            {
                if (!_recording) return;
                if (!Captured.Contains(vegetationId)) Captured.Add(vegetationId);
            }
        }

        internal static void RecordEntry(int entryIndex)
        {
            if (entryIndex < 0) return;
            lock (Gate)
            {
                if (!_recording) return;
                if (!CapturedEntries.Contains(entryIndex)) CapturedEntries.Add(entryIndex);
            }
        }
    }
}
