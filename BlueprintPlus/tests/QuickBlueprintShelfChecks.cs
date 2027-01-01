using System.Text;
using Shelf = BlueprintPlus.Features.QuickBlueprintShelf;

internal static class QuickBlueprintShelfChecks
{
    private const int LegacySlots = 20, ExtendedSlots = 50, MaximumSlots = 100, MaxPathBytes = 4096;
    private const int MaxExtendedBlockBytes = 204909, MaxLayoutBlockBytes = 409811;

    internal static void Run(Action<string, bool, string> check)
    {
        void Test(string name, bool ok) => check("quick blueprints: " + name, ok, "");
        try
        {
            Shelf.Reset();
            int revision = Shelf.Revision;
            Test("new game starts with two rows of five empty slots and two display rows", Empty());
            Test("shelf dimensions are independently bounded, with at most one hundred slots",
                Shelf.DefaultRows == 2 && Shelf.DefaultColumns == 5 && Shelf.DefaultDisplayRows == 2 &&
                Shelf.MaxRows == 10 && Shelf.MaxColumns == 10 && Shelf.MaxSlots == MaximumSlots);
            Test("bad indices, invalid capacities and no-ops do not dirty the UI",
                !Shelf.Resize(1) && !Shelf.Resize(21) && !Shelf.Resize(10) && !Shelf.Resize(6) && !Shelf.Resize(18) &&
                !Shelf.Resize(55) && !Shelf.Resize(int.MinValue) && !Shelf.Resize(int.MaxValue) &&
                !Shelf.Set(-1, "a.txt") && !Shelf.Set(10, "b.txt") && !Shelf.Set(0, null) &&
                !Shelf.Swap(0, 0) && !Shelf.Swap(-1, 0) && !Shelf.Swap(0, 10) &&
                Shelf.Get(-1) == null && Shelf.Get(MaximumSlots) == null && Shelf.Revision == revision);
            Test("bind, move to empty, replace and remove only the requested shortcut",
                Shelf.Set(0, "a.txt") && Shelf.Swap(0, 4) && Shelf.Get(0) == null && Shelf.Get(4) == "a.txt" &&
                Shelf.Set(4, "b.txt") && Shelf.Get(4) == "b.txt" && Shelf.Set(4, null) && Empty() &&
                Shelf.Revision == revision + 4);

            revision = Shelf.Revision;
            int[] badSettings = { int.MinValue, -1, 0, 11, 255, int.MaxValue };
            Test("invalid layout values and unchanged settings do not mutate or dirty the shelf",
                badSettings.All(value => !Shelf.Configure(value, 5, 2) && !Shelf.Configure(2, value, 2) &&
                    !Shelf.Configure(2, 5, value)) && !Shelf.Configure(2, 5, 2) && Empty() && Shelf.Revision == revision);
            Test("the minimum layout has exactly one writable slot",
                Shelf.Configure(1, 1, 1) && Shelf.Layout == (1, 1, 1) && Shelf.Capacity == 1 &&
                !Shelf.Resize(1) && Shelf.Set(0, "only.txt") && Shelf.Get(0) == "only.txt" && !Shelf.Swap(0, 1) &&
                !Shelf.Set(1, "outside.txt") && Shelf.Revision == revision + 2);
            Shelf.Reset();
            var blank100 = new string[MaximumSlots];
            Test("a change in columns alone requires QBS3 even with no bindings",
                Shelf.Configure(2, 4, 2) && Shelf.Capacity == 8 && Save().SequenceEqual(BlockV3(2, 4, 2, blank100)));
            Shelf.Configure(1, 5, 2);
            revision = Shelf.Revision;
            Test("display rows may exceed total rows and independently require QBS3 without creating slots",
                Shelf.Configure(1, 5, 10) && Shelf.Layout == (1, 5, 10) && Shelf.Capacity == 5 && !Shelf.Set(5, "outside.txt") &&
                Shelf.Revision == revision + 1 && Save().SequenceEqual(BlockV3(1, 5, 10, blank100)));
            Shelf.Reset();

            Shelf.Resize(LegacySlots);
            string[] legacyNames = Enumerable.Range(0, LegacySlots).Select(i => $"目录 {i}/同名.txt").ToArray();
            for (int i = 0; i < legacyNames.Length; i++) Shelf.Set(i, legacyNames[i]);
            Test("two occupied slots exchange without overwriting either file reference",
                Shelf.Swap(0, 19) && Shelf.Get(0) == legacyNames[19] && Shelf.Get(19) == legacyNames[0] && Shelf.Swap(19, 0));
            revision = Shelf.Revision;
            Test("shrinking hides slots without making them writable",
                Shelf.Resize(5) && Shelf.Get(5) == null && !Shelf.Swap(1, 5) && !Shelf.Set(19, null) &&
                !Shelf.Set(5, "overwrite.txt") && Shelf.Get(1) == legacyNames[1] && Shelf.Revision == revision + 1);
            byte[] saveA = Save();
            Test("snapshot excludes paths outside the library and is deterministic",
                !Encoding.UTF8.GetString(saveA).Contains(Path.GetTempPath()) && Save().SequenceEqual(saveA) &&
                Shelf.Revision == revision + 1);
            Test("a shrunk shelf with only legacy slots stays byte-compatible with QBS1",
                saveA.SequenceEqual(Block(1, 5, legacyNames)));
            Shelf.Set(1, "new.txt");
            Shelf.Resize(10);
            byte[] saveAs = Save();
            Shelf.Set(0, "unsaved.txt");
            revision = Shelf.Revision;
            Load(saveA);
            Test("rollback restores capacity and drops unsaved edits in one revision",
                Shelf.Revision == revision + 1 && Shelf.Layout == (1, 5, 2) && Shelf.Capacity == 5 &&
                Shelf.Get(0) == legacyNames[0] && Shelf.Get(1) == legacyNames[1]);
            Test("all twenty bindings return after expanding a saved one-row shelf",
                Shelf.Resize(LegacySlots) && legacyNames.SequenceEqual(Enumerable.Range(0, LegacySlots).Select(Shelf.Get)));
            Load(saveAs);
            Test("save-as inherits bindings, then evolves independently",
                Shelf.Capacity == 10 && Shelf.Get(1) == "new.txt" && Shelf.Get(7) == legacyNames[7] && Save().SequenceEqual(saveAs));

            bool legacyRows = true;
            for (int cap = 2; cap <= LegacySlots; ++cap)
            {
                Load(Block(1, (byte)cap, legacyNames));
                byte expected = (byte)(cap <= 5 ? 5 : cap <= 10 ? 10 : cap <= 15 ? 15 : 20);
                legacyRows &= Shelf.Layout == (expected / 5, 5, 2) && Shelf.Capacity == expected &&
                    Save().SequenceEqual(Block(1, expected, legacyNames)) &&
                    legacyNames.Take(expected).SequenceEqual(Enumerable.Range(0, expected).Select(Shelf.Get)) && Shelf.Get(expected) == null;
                if (expected != LegacySlots) Shelf.Resize(LegacySlots);
                legacyRows &= legacyNames.SequenceEqual(Enumerable.Range(0, LegacySlots).Select(Shelf.Get));
            }
            Test("every old partial-row capacity rounds up and retains all twenty original indices", legacyRows);

            Load(saveA);
            Shelf.Set(2, null);
            revision = Shelf.Revision;
            Test("right-click uses the first visible gap and does not expand prematurely",
                Shelf.AddNext("first.txt", out int first) == Shelf.AddResult.Added && first == 2 && Shelf.Capacity == 5 &&
                Shelf.Get(2) == "first.txt" && Shelf.Get(3) == legacyNames[3] && Shelf.Revision == revision + 1);
            Shelf.Resize(10);
            Shelf.Set(7, null);
            Shelf.Resize(5);
            revision = Shelf.Revision;
            Test("a full row expands exactly once and fills a gap without replacing hidden bindings",
                Shelf.AddNext("second.txt", out int second) == Shelf.AddResult.ExpandedAndAdded && second == 7 && Shelf.Capacity == 10 &&
                Shelf.Get(5) == legacyNames[5] && Shelf.Get(6) == legacyNames[6] && Shelf.Get(7) == "second.txt" &&
                Shelf.Get(8) == legacyNames[8] && Shelf.Get(10) == null && Shelf.Revision == revision + 1);
            Load(saveA);
            revision = Shelf.Revision;
            Test("an occupied hidden row is revealed without losing any shortcut or skipping a row",
                Shelf.AddNext("no-overwrite.txt", out int blocked) == Shelf.AddResult.ExpandedButFull && blocked == -1 &&
                Shelf.Capacity == 10 && legacyNames.Take(10).SequenceEqual(Enumerable.Range(0, 10).Select(Shelf.Get)) &&
                Shelf.Revision == revision + 1);
            Shelf.Resize(LegacySlots);
            revision = Shelf.Revision;
            Test("four full legacy rows expand by exactly one row and keep all twenty original bindings",
                Shelf.AddNext("fifth-row.txt", out int firstExtended) == Shelf.AddResult.ExpandedAndAdded && firstExtended == LegacySlots &&
                Shelf.Capacity == 25 && Shelf.Get(firstExtended) == "fifth-row.txt" && Shelf.Get(firstExtended + 1) == null &&
                legacyNames.SequenceEqual(Enumerable.Range(0, LegacySlots).Select(Shelf.Get)) && Shelf.Revision == revision + 1);
            var firstTwenty = new string[ExtendedSlots];
            legacyNames.CopyTo(firstTwenty, 0);
            Test("a visible fifth row requires QBS2 even when all extra bindings are empty",
                Shelf.Set(LegacySlots, null) && Save().SequenceEqual(Block(2, 25, firstTwenty)));
            Test("shrinking with no extra bindings recovers the exact QBS1 format",
                Shelf.Resize(LegacySlots) && Save().SequenceEqual(Block(1, LegacySlots, legacyNames)));

            revision = Shelf.Revision;
            Test("capacity accepts fifty slots and refuses the next row or indices beyond slot fifty",
                Shelf.Resize(ExtendedSlots) && Shelf.Capacity == ExtendedSlots && !Shelf.Resize(55) &&
                !Shelf.Set(ExtendedSlots, "outside.txt") && !Shelf.Swap(49, 50) && Shelf.Get(ExtendedSlots) == null &&
                Shelf.Revision == revision + 1);
            string[] allNames = legacyNames.Concat(Enumerable.Range(LegacySlots, ExtendedSlots - LegacySlots)
                .Select(i => $"目录 {i}/同名.txt")).ToArray();
            for (int i = LegacySlots; i < ExtendedSlots - 1; i++) Shelf.Set(i, allNames[i]);
            revision = Shelf.Revision;
            Test("slot fifty remains usable as the last visible gap",
                Shelf.AddNext(allNames[^1], out int last) == Shelf.AddResult.Added && last == ExtendedSlots - 1 &&
                Shelf.Get(last) == allNames[last] && Shelf.Capacity == ExtendedSlots && Shelf.Revision == revision + 1);
            revision = Shelf.Revision;
            Test("full ten rows and invalid paths cannot expand, overwrite, or dirty the shelf",
                Shelf.AddNext("full.txt", out int full) == Shelf.AddResult.Full && full == -1 &&
                Shelf.AddNext("../outside.txt", out int invalid) == Shelf.AddResult.Invalid && invalid == -1 &&
                Shelf.Capacity == ExtendedSlots && allNames.SequenceEqual(Enumerable.Range(0, ExtendedSlots).Select(Shelf.Get)) &&
                Shelf.Revision == revision);
            byte[] save50 = Save();
            Test("ten rows export exactly fifty entries in the QBS2 wire format",
                save50.SequenceEqual(Block(2, ExtendedSlots, allNames)));

            revision = Shelf.Revision;
            Test("shrinking from ten rows hides and protects high slots",
                Shelf.Resize(5) && Shelf.Get(LegacySlots) == null && Shelf.Get(49) == null &&
                !Shelf.Set(49, null) && !Shelf.Swap(0, 49) && Shelf.Revision == revision + 1);
            byte[] shrunk50 = Save();
            Test("hidden high slots force QBS2 and remain at their original indices on disk",
                shrunk50.SequenceEqual(Block(2, 5, allNames)));
            Load(saveA);
            Test("loading QBS1 clears high slots from the previous save and preserves the original twenty",
                Shelf.Capacity == 5 && Shelf.Resize(ExtendedSlots) &&
                legacyNames.SequenceEqual(Enumerable.Range(0, LegacySlots).Select(Shelf.Get)) &&
                Enumerable.Range(LegacySlots, ExtendedSlots - LegacySlots).All(i => Shelf.Get(i) == null));
            revision = Shelf.Revision;
            Load(shrunk50);
            Test("QBS2 readback restores one-row visibility and all fifty bindings on expansion",
                Shelf.Revision == revision + 1 && Shelf.Layout == (1, 5, 2) && Shelf.Capacity == 5 &&
                Shelf.Get(49) == null && Save().SequenceEqual(shrunk50) && Shelf.Resize(ExtendedSlots) &&
                allNames.SequenceEqual(Enumerable.Range(0, ExtendedSlots).Select(Shelf.Get)));
            bool extendedRows = true;
            for (byte cap = 5; cap <= ExtendedSlots; cap += 5)
            {
                byte[] oldSave = Block(2, cap, allNames);
                Load(oldSave);
                extendedRows &= Shelf.Layout == (cap / 5, 5, 2) && Shelf.Capacity == cap &&
                    allNames.Take(cap).SequenceEqual(Enumerable.Range(0, cap).Select(Shelf.Get)) && Save().SequenceEqual(oldSave);
            }
            Test("every QBS2 whole-row capacity retains its layout and writes back byte-for-byte", extendedRows);
            var withSlot51 = new string[MaximumSlots];
            allNames.CopyTo(withSlot51, 0);
            withSlot51[50] = "first-new-slot.txt";
            Test("one hidden entry at slot 51 requires QBS3 and clearing it recovers QBS2",
                Shelf.Configure(10, 10, 2) && Shelf.Set(50, withSlot51[50]) && Shelf.Configure(1, 5, 2) &&
                Shelf.Get(50) == null && Save().SequenceEqual(BlockV3(1, 5, 2, withSlot51)) &&
                Shelf.Configure(10, 10, 2) && Shelf.Set(50, null) && Shelf.Configure(1, 5, 2) && Save().SequenceEqual(shrunk50));

            Shelf.Reset();
            revision = Shelf.Revision;
            Test("capacity reaches one hundred slots in a ten-column layout and rejects larger or partial rows",
                Shelf.Configure(10, 10, 3) && Shelf.Capacity == MaximumSlots && !Shelf.Resize(110) && !Shelf.Resize(99) &&
                !Shelf.Set(MaximumSlots, "outside.txt") && !Shelf.Swap(99, 100) && Shelf.Get(MaximumSlots) == null &&
                Shelf.Revision == revision + 1);
            string[] allHundred = Enumerable.Range(0, MaximumSlots).Select(i => $"目录 {i}/同名.txt").ToArray();
            for (int i = 0; i < MaximumSlots - 1; ++i) Shelf.Set(i, allHundred[i]);
            revision = Shelf.Revision;
            Test("right-click fills slot one hundred as the last gap, even beyond the display rows",
                Shelf.AddNext(allHundred[^1], out int last100) == Shelf.AddResult.Added && last100 == 99 &&
                Shelf.Get(99) == allHundred[99] && Shelf.Layout == (10, 10, 3) && Shelf.Revision == revision + 1);
            revision = Shelf.Revision;
            Test("a full hundred-slot layout neither expands nor overwrites",
                Shelf.AddNext("full.txt", out int full100) == Shelf.AddResult.Full && full100 == -1 &&
                Shelf.Revision == revision && allHundred.SequenceEqual(Enumerable.Range(0, MaximumSlots).Select(Shelf.Get)));
            byte[] save100 = Save();
            Test("QBS3 writes the three layout bytes, one hundred ordered entries and an exact checksum",
                save100.SequenceEqual(BlockV3(10, 10, 3, allHundred)));
            revision = Shelf.Revision;
            Test("shrinking only the columns keeps the original index prefix and protects hidden bindings",
                Shelf.Configure(10, 6, 3) && Shelf.Layout == (10, 6, 3) && Shelf.Capacity == 60 &&
                allHundred.Take(60).SequenceEqual(Enumerable.Range(0, 60).Select(Shelf.Get)) &&
                Shelf.Get(60) == null && Shelf.Get(99) == null && !Shelf.Set(99, null) && !Shelf.Swap(0, 99) &&
                Shelf.Revision == revision + 1);
            Shelf.Configure(2, 3, 7);
            byte[] shrunk100 = Save();
            Test("QBS3 saves all hidden entries even when both dimensions shrink",
                Shelf.Layout == (2, 3, 7) && Shelf.Capacity == 6 && Shelf.Get(6) == null &&
                shrunk100.SequenceEqual(BlockV3(2, 3, 7, allHundred)));
            revision = Shelf.Revision;
            Load(shrunk50);
            Test("a legacy import replaces custom layout and clears QBS3-only bindings",
                Shelf.Layout == (1, 5, 2) && Shelf.Revision == revision + 1 && Save().SequenceEqual(shrunk50) &&
                Shelf.Configure(10, 10, 3) && allNames.SequenceEqual(Enumerable.Range(0, ExtendedSlots).Select(Shelf.Get)) &&
                Enumerable.Range(ExtendedSlots, MaximumSlots - ExtendedSlots).All(i => Shelf.Get(i) == null));
            Shelf.Set(0, "unsaved.txt");
            revision = Shelf.Revision;
            Load(shrunk100);
            Test("QBS3 replaces old slots and restores all three layout values in one revision",
                Shelf.Revision == revision + 1 && Shelf.Layout == (2, 3, 7) && Shelf.Capacity == 6 &&
                allHundred.Take(6).SequenceEqual(Enumerable.Range(0, 6).Select(Shelf.Get)) && Shelf.Get(99) == null &&
                Save().SequenceEqual(shrunk100) && Shelf.Configure(10, 10, 3) &&
                allHundred.SequenceEqual(Enumerable.Range(0, MaximumSlots).Select(Shelf.Get)));

            Shelf.Configure(3, 4, 1);
            revision = Shelf.Revision;
            Test("a different row and column split changes layout even when total capacity stays equal",
                Shelf.Configure(4, 3, 1) && Shelf.Layout == (4, 3, 1) && Shelf.Capacity == 12 &&
                allHundred.Take(12).SequenceEqual(Enumerable.Range(0, 12).Select(Shelf.Get)) && Shelf.Revision == revision + 1);
            revision = Shelf.Revision;
            Test("Resize uses the current columns and changes only total rows",
                !Shelf.Resize(5) && !Shelf.Resize(33) && !Shelf.Resize(12) && Shelf.Resize(9) &&
                Shelf.Layout == (3, 3, 1) && Shelf.Capacity == 9 && Shelf.Get(11) == null && Shelf.Revision == revision + 1 &&
                Shelf.Resize(12) && Shelf.Get(11) == allHundred[11]);
            Shelf.Set(4, null);
            Shelf.Set(7, null);
            revision = Shelf.Revision;
            Test("with three columns right-click uses the first gap across all active rows, not just the first display row",
                Shelf.AddNext("first-three.txt", out int gap) == Shelf.AddResult.Added && gap == 4 &&
                Shelf.Get(7) == null && Shelf.Layout == (4, 3, 1) && Shelf.Revision == revision + 1);
            Shelf.Resize(6);
            revision = Shelf.Revision;
            Test("with three columns right-click adds only one row and fills the first gap in it without changing display rows",
                Shelf.AddNext("next-three.txt", out int next) == Shelf.AddResult.ExpandedAndAdded && next == 7 &&
                Shelf.Layout == (3, 3, 1) && Shelf.Capacity == 9 && Shelf.Get(6) == allHundred[6] &&
                Shelf.Get(7) == "next-three.txt" && Shelf.Get(8) == allHundred[8] && Shelf.Get(9) == null && Shelf.Revision == revision + 1);
            Shelf.Resize(12);
            Shelf.Set(10, null);
            Shelf.Resize(6);
            revision = Shelf.Revision;
            Test("an occupied hidden row cannot be skipped to fill a later gap",
                Shelf.AddNext("no-skip.txt", out int skipped) == Shelf.AddResult.ExpandedButFull && skipped == -1 &&
                Shelf.Layout == (3, 3, 1) && Shelf.Get(7) == "next-three.txt" && Shelf.Revision == revision + 1 &&
                Shelf.Resize(12) && Shelf.Get(10) == null);
            Load(shrunk100);
            Shelf.Configure(10, 3, 1);
            revision = Shelf.Revision;
            Test("auto-expand stops at ten rows even with fewer than one hundred slots",
                Shelf.AddNext("full.txt", out int full30) == Shelf.AddResult.Full && full30 == -1 &&
                Shelf.Layout == (10, 3, 1) && Shelf.Capacity == 30 && Shelf.Revision == revision);
            Shelf.Reset();
            Test("new game or missing block resets the custom layout and clears all hidden bindings",
                Shelf.Revision == revision + 1 && Empty() && Shelf.Configure(10, 10, 2) &&
                Enumerable.Range(0, MaximumSlots).All(i => Shelf.Get(i) == null));

            string root = Path.Combine(Path.GetTempPath(), "bp-test-library");
            string file = Path.Combine(root, "目录 三", "missing.TXT");
            Test("game slash paths, mixed separators and missing originals round-trip",
                Shelf.TryRelative(root.Replace('\\', '/') + "/", file.Replace('\\', '/'), out string rel) && rel == "目录 三/missing.TXT" &&
                Shelf.TryFullPath(root, @"目录 三\missing.TXT", out string result) && result == file &&
                Shelf.Set(0, @"目录 三\missing.TXT") && Shelf.Get(0) == rel && !Shelf.Set(0, rel));
            Test("a sibling sharing the root name, the root itself and parent escapes are not children",
                !Shelf.TryRelative(root, root + "-backup/evil.txt", out _) && !Shelf.TryRelative(root, root, out _) &&
                !Shelf.TryRelative(root, Path.Combine(root, "..", "evil.txt"), out _) && !Shelf.TryRelative(root, "evil.txt", out _) &&
                !Shelf.TryFullPath("", "evil.txt", out _) && !Shelf.TryFullPath("relative", "evil.txt", out _) &&
                !Shelf.TryFullPath(AppContext.BaseDirectory, "BlueprintPlus.Tests.dll/evil.txt", out _));
            string[] unsafePaths = { "", ".", "../a.txt", "x/../a.txt", @"x\..\a.txt", "./a.txt", "x//a.txt", "x/.. /a.txt",
                "/a.txt", @"\a.txt", @"C:\a.txt", @"C:a.txt", @"\\server\share\a.txt", @"\\?\C:\a.txt", "a.txt:b.txt",
                "sub/CON.txt", "nul .txt", "COM1.txt", "lpt².txt", "a\0.txt", "a\n.txt", "a*.txt", "a.txt.exe", "a.txt ",
                "\ud800.txt", new string('x', 256) + ".txt", string.Concat(Enumerable.Repeat("蓝图/", 600)) + "a.txt" };
            revision = Shelf.Revision;
            Test("unsafe paths cannot enter storage or resolve, and keep the prior slot intact",
                unsafePaths.All(p => !Shelf.Set(0, p) && !Shelf.TryFullPath(root, p, out string absolute) && absolute == null) &&
                Shelf.Get(0) == "目录 三/missing.TXT" && Shelf.Revision == revision);
            if (OperatingSystem.IsWindows())
            {
                string users = Directory.GetParent(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))?.FullName;
                string junction = users == null ? null : Path.Combine(users, "All Users");
                if (Directory.Exists(junction) && File.GetAttributes(junction).HasFlag(FileAttributes.ReparsePoint))
                    Test("a junction below the root cannot redirect either path conversion",
                        !Shelf.TryRelative(users, Path.Combine(junction, "a.txt"), out _) &&
                        !Shelf.TryFullPath(users, "All Users/a.txt", out _));
            }

            int warnings = 0;
            string lastWarning = null;
            Shelf.ImportWarning = reason => { warnings++; lastWarning = reason; };
            bool RejectAll(IEnumerable<byte[]> blocks)
            {
                bool safe = true;
                foreach (byte[] bad in blocks)
                {
                    Load(shrunk100);
                    int priorRevision = Shelf.Revision, priorWarnings = warnings;
                    Load(bad);
                    safe &= Empty() && Shelf.Revision == priorRevision + 1 && warnings == priorWarnings + 1 &&
                        Shelf.Configure(10, 10, 2) && Enumerable.Range(0, MaximumSlots).All(i => Shelf.Get(i) == null);
                }
                return safe;
            }
            byte[] changed = (byte[])saveA.Clone();
            changed[^1] ^= 1;
            byte[][] badBlocks = { Array.Empty<byte>(), saveA[..^1], changed, saveA.Append((byte)0).ToArray(),
                Fixture("../outside.txt"), Fixture(@"C:\outside.txt"), Fixture("a.txt", 1), Fixture("a.txt", 21),
                Fixture("a.txt", 50), Fixture("a.txt", version: 4), Block(1, 5, allNames),
                Fixture("a.txt", length: ushort.MaxValue), Fixture("a.txt", invalidUtf8: true) };
            Test("corrupt, truncated or unsafe legacy blocks reset atomically and warn once per import",
                RejectAll(badBlocks) && warnings == badBlocks.Length);
            Load(Fixture("missing.txt"));
            Test("a valid v1 fixture with a missing original follows a bad block normally",
                Shelf.Layout == (1, 5, 2) && Shelf.Capacity == 5 && Shelf.Get(0) == "missing.txt" && warnings == badBlocks.Length);

            changed = (byte[])save50.Clone();
            changed[^1] ^= 1;
            string[] unsafeHigh = (string[])allNames.Clone();
            unsafeHigh[^1] = "../outside.txt";
            byte[][] badExtendedBlocks = { save50[..^1], changed, save50.Append((byte)0).ToArray(),
                Block(2, 25, legacyNames), Block(2, 50, unsafeHigh),
                Fixture("a.txt", version: 2, length: MaxPathBytes + 1), Fixture("a.txt", version: 2, invalidUtf8: true) };
            Test("bad QBS2 payloads, including unsafe slot fifty, clear visible and hidden slots with one warning",
                RejectAll(badExtendedBlocks));
            byte[] badCapacities = { 0, 2, 4, 6, 21, 49, 51, 55, 255 };
            Test("QBS2 rejects non-row and out-of-range capacities even with a valid checksum",
                RejectAll(badCapacities.Select(cap => Block(2, cap, allNames))));

            string maxPath = string.Concat(Enumerable.Repeat(new string('x', 255) + "/", 15)) + "x/" + new string('y', 250) + ".txt";
            byte[] maxBlock = Block(2, ExtendedSlots, Enumerable.Repeat(maxPath, ExtendedSlots).ToArray());
            Test("a block one byte over the QBS2 limit is rejected before decoding",
                RejectAll(new[] { maxBlock.Append((byte)0).ToArray() }) && lastWarning == "block too large");
            int validWarnings = warnings;
            Load(maxBlock);
            Test("QBS2 accepts the maximum 4096-byte path and 204909-byte block without a warning",
                maxBlock.Length == MaxExtendedBlockBytes && Shelf.Capacity == ExtendedSlots && Shelf.Get(49) == maxPath &&
                Save().SequenceEqual(maxBlock) && warnings == validWarnings);

            byte[] badDimensions = { 0, 11, 255 };
            Test("QBS3 rejects out-of-range values for any of the three independent dimensions",
                RejectAll(badDimensions.SelectMany(n => new[]
                {
                    BlockV3(n, 3, 7, allHundred), BlockV3(2, n, 7, allHundred), BlockV3(2, 3, n, allHundred)
                })));
            changed = (byte[])shrunk100.Clone();
            changed[^1] ^= 1;
            string[] unsafeLast = (string[])allHundred.Clone();
            unsafeLast[^1] = "../outside.txt";
            byte[][] badLayoutBlocks = { shrunk100[..6], shrunk100[..^1], changed, shrunk100.Append((byte)0).ToArray(),
                BlockV3(2, 3, 7, allNames), BlockV3(2, 3, 7, unsafeLast),
                BlockV3(2, 3, 7, allHundred, length: MaxPathBytes + 1), BlockV3(2, 3, 7, allHundred, invalidUtf8: true) };
            Test("truncated, corrupt and unsafe QBS3 blocks reset all state and warn once",
                RejectAll(badLayoutBlocks));
            byte[] maxLayoutBlock = BlockV3(10, 10, 10, Enumerable.Repeat(maxPath, MaximumSlots).ToArray());
            Test("QBS3 rejects an over-limit block before decoding",
                RejectAll(new[] { maxLayoutBlock.Append((byte)0).ToArray() }) && lastWarning == "block too large");
            validWarnings = warnings;
            Load(maxLayoutBlock);
            Test("QBS3 accepts all one hundred 4096-byte paths up to the 409811-byte limit",
                maxLayoutBlock.Length == MaxLayoutBlockBytes && Shelf.Layout == (10, 10, 10) && Shelf.Capacity == MaximumSlots &&
                Shelf.Get(99) == maxPath && Save().SequenceEqual(maxLayoutBlock) && warnings == validWarnings);

            Load(shrunk100);
            Shelf.BeforeSave();
            Load(saveA);
            byte[] otherThread = Task.Run(() => { Shelf.BeforeSave(); return Save(); }).GetAwaiter().GetResult();
            Test("overlapping save threads freeze layout, hidden slots and wire version before vanilla export",
                otherThread.SequenceEqual(saveA) && Save().SequenceEqual(shrunk100) && Save().SequenceEqual(saveA));
            Shelf.BeforeSave(); // vanilla save fails: no export callback
            Load(shrunk100);
            Shelf.BeforeSave();
            Test("a skipped export cannot leak a failed snapshot into the next save", Save().SequenceEqual(shrunk100));
        }
        catch (Exception e) { check("quick blueprints checks", false, e.ToString()); }
        finally { Shelf.ImportWarning = null; Shelf.Reset(); }
    }

    private static bool Empty() => Shelf.Layout == (2, 5, 2) && Shelf.Capacity == 10 &&
        Enumerable.Range(0, 10).All(i => Shelf.Get(i) == null);

    private static byte[] Save()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        Shelf.Export(writer);
        return stream.ToArray();
    }

    private static void Load(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes, false));
        Shelf.Import(reader);
    }

    private static byte[] Fixture(string path, byte capacity = 5, int version = 1, ushort? length = null, bool invalidUtf8 = false)
    {
        var paths = new string[version == 2 ? ExtendedSlots : LegacySlots];
        paths[0] = path;
        return Block(version, capacity, paths, length, invalidUtf8);
    }

    private static byte[] Block(int version, byte capacity, IReadOnlyList<string> paths, ushort? length = null, bool invalidUtf8 = false) =>
        BuildBlock(version, new[] { capacity }, paths, length, invalidUtf8);

    private static byte[] BlockV3(byte rows, byte columns, byte displayRows, IReadOnlyList<string> paths,
        ushort? length = null, bool invalidUtf8 = false) => BuildBlock(3, new[] { rows, columns, displayRows }, paths, length, invalidUtf8);

    // Author all formats independently of the model, including valid CRCs over malformed data.
    private static byte[] BuildBlock(int version, byte[] layout, IReadOnlyList<string> paths, ushort? length, bool invalidUtf8)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Encoding.ASCII.GetBytes("QBS" + version));
        writer.Write(layout);
        for (int i = 0; i < paths.Count; i++)
        {
            byte[] data = paths[i] == null ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(paths[i]);
            if (i == 0 && invalidUtf8) data[0] = 0xff;
            writer.Write(i == 0 && length.HasValue ? length.Value : (ushort)data.Length);
            writer.Write(data);
        }
        uint crc = uint.MaxValue;
        foreach (byte value in stream.GetBuffer().AsSpan(0, (int)stream.Length))
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320u : 0u);
        }
        writer.Write(~crc);
        return stream.ToArray();
    }
}
