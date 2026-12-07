using SorterReverser.Core;

int pass = 0, fail = 0;
Run("T04 exact non-default slots; neighboring edges unchanged; reversal is an involution", () =>
{
    var t = new TestTable();
    var original = t.Copy();
    var state = new TestState();
    Eq(CommitStatus.Reversed, ReversalTransaction.Run(Plan(t), state).Status);
    Eq(0x29000003, t.Read(17)); // S:1 <- B:9, not B:4
    Eq(0x00000001, t.Read(3 * 16 + 9) & 0xFFFFFF);
    Eq(0x01000001, t.Read(3 * 16 + 9)); // B:9 -> S:1
    Eq(0x07000002, t.Read(16)); // S:0 -> A:7
    Eq(0x20000001, t.Read(2 * 16 + 7)); // A:7 <- S:0
    foreach (int i in Enumerable.Range(0, t.Length).Except(new[] { 16, 17, 39, 57 }))
        Eq(original[i], t.Read(i));
    Eq(CommitStatus.Reversed, ReversalTransaction.Run(Plan(t), new TestState()).Status);
    Require(original.SequenceEqual(t.Copy()), "second swap did not restore the entire graph");
});
Run("T10 rejects missing, virtual, corrupt, reversed and out-of-bounds edges", () =>
{
    foreach (int bad in new[] { 0, -0x27000002, unchecked((int)0xA7000002), 0x27000022, 0x07000002, 0x77000002 })
    {
        var t = new TestTable();
        t.Write(17, bad);
        int writes = t.Writes;
        Require(!ConnectionPlan.TryCreate(t, 1, out _, out _), $"accepted 0x{bad:X8}");
        Eq(writes, t.Writes);
    }
});
Run("T10 rejects same entity with two slots", () =>
{
    var t = new TestTable();
    t.Write(16, 0x09000002);
    Require(!ConnectionPlan.TryCreate(t, 1, out _, out var error), "same endpoint accepted");
    Eq(GraphError.SameEndpoint, error);
});
Run("T10 refuses either reciprocal slot occupied by another sorter", () =>
{
    foreach (int i in new[] { 39, 57 })
    {
        var t = new TestTable();
        t.Write(i, 4);
        Require(!ConnectionPlan.TryCreate(t, 1, out _, out var error), "foreign slot accepted");
        Eq(i == 39 ? GraphError.PickBacklink : GraphError.InsertBacklink, error);
    }
});
Run("T04/T10 keeps signed offsets and segment boundaries, rejects a changed sample", () =>
{
    Require(VanillaRules.TryKeepBeltSample(20, 12, 5, 80, -2, out int a), "negative offset rejected");
    Eq(23, a);
    Require(VanillaRules.TryKeepBeltSample(20, 12, 5, 80, 6, out int b), "last sample of the original segment rejected");
    Eq(31, b);
    Require(!VanillaRules.TryKeepBeltSample(20, 12, 5, 80, 7, out _), "accepted the first sample of the next segment");
    Require(!VanillaRules.TryKeepBeltSample(0, 10, 5, 10, 0, out _), "tail clamp accepted");
    Require(!VanillaRules.TryKeepBeltSample(0, 9, 4, 9, 0, out _), "too-short path accepted");
    Require(!VanillaRules.TryKeepBeltSample(int.MaxValue, 22, 1, int.MaxValue, 0, out _), "overflow accepted");
});
Run("T06/T07 four zero cargo fields, correct normal and bidirectional safety phases", () =>
{
    Require(VanillaRules.AtSafePoint(false, true, 0, 0, 0, 0, 0), "normal Picking=0 rejected");
    Require(!VanillaRules.AtSafePoint(false, true, 1, 0, 0, 0, 0), "normal Picking timer ignored");
    Require(!VanillaRules.AtSafePoint(false, false, 0, 0, 0, 0, 0), "normal Returning was accepted");
    Require(VanillaRules.AtSafePoint(true, false, 100, 0, 0, 0, 0), "empty bidirectional Sending rejected");
    foreach (bool bidirectional in new[] { false, true })
        for (int index = 0; index < 4; index++)
        {
            var cargo = new int[4];
            cargo[index] = 1;
            Require(!VanillaRules.AtSafePoint(bidirectional, true, 0, cargo[0], cargo[1], cargo[2], cargo[3]), $"cargo field {index} ignored");
        }
});
Run("T10 stale graph or model before commit has no writes", () =>
{
    var t = new TestTable();
    var p = Plan(t);
    t.Write(3 * 16 + 4, 99);
    int writes = t.Writes;
    Eq(CommitStatus.Stale, ReversalTransaction.Run(p, new TestState()).Status);
    Eq(writes, t.Writes);
    Eq(CommitStatus.Stale, ReversalTransaction.Run(Plan(t), new TestState { State = 9 }).Status);
    Eq(writes, t.Writes);
});
foreach (string mode in new[] { "throw-before", "throw-after", "silent" })
    for (int ordinal = 1; ordinal <= 8; ordinal++)
    {
        int fault = ordinal;
        Run($"T11 {mode} write {fault}/8", () =>
        {
            var t = new TestTable { Fault = fault, Mode = mode };
            var original = t.Copy();
            Eq(CommitStatus.RolledBack, ReversalTransaction.Run(Plan(t), new TestState()).Status);
            Require(original.SequenceEqual(t.Copy()), "rollback did not restore raw graph");
        });
    }
foreach (int fault in new[] { 1, 2, 3, 4, 5 })
    Run($"T11 target, pose, cargo policy or final validation fault {fault}/5", () =>
    {
        var t = new TestTable();
        var original = t.Copy();
        var state = new TestState { Fault = fault };
        Eq(CommitStatus.RolledBack, ReversalTransaction.Run(Plan(t), state).Status);
        Eq(0, state.State);
        Require(original.SequenceEqual(t.Copy()), "rollback did not restore raw graph");
    });
Run("T11 refuses to restore over a later third-party slot change", () =>
{
    var t = new TestTable { Fault = 6, Mode = "foreign" };
    Eq(CommitStatus.RollbackFailed, ReversalTransaction.Run(Plan(t), new TestState()).Status);
    Eq(0x01000004, t.Read(57));
});
Run("T11 distinguishes failure to restore derived state", () =>
{
    var t = new TestTable();
    Eq(CommitStatus.RollbackFailed, ReversalTransaction.Run(Plan(t), new TestState { Fault = 1, RestoreFails = true }).Status);
});
Run("T18 the save and commit gates exclude each other and quarantine only a failed world", () =>
{
    var gate = new CommitGate();
    object world = new object();
    Require(gate.BeginSave(world) && gate.BeginSave(world), "normal nested saves did not register");
    Require(!gate.BeginCommit(), "commit overlapped a save");
    gate.EndSave();
    Require(!gate.BeginCommit(), "nested save was not counted");
    gate.EndSave();
    Require(gate.BeginCommit() && !gate.BeginCommit() && !gate.BeginSave(world), "save or reentrant commit was allowed");
    gate.EndCommit();
    Require(gate.BeginSave(world), "ordinary commit caused persistent save rejection");
    gate.EndSave();
    Require(gate.BeginCommit(), "second commit rejected");
    gate.EndCommit(world);
    Require(!gate.BeginSave(world) && gate.BeginSave(new object()), "bad rollback quarantined the wrong world");
    gate.EndSave();
});
Run("T00 empty Assembly.Location falls back to the managed folder and fails closed", () =>
{
    string root = Path.Combine(Path.GetTempPath(), "sorter-reverser-path-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        string managed = Path.Combine(root, "Assembly-CSharp.dll");
        Eq(null, AssemblyPaths.Choose("", root));
        Eq(null, AssemblyPaths.Choose(Path.Combine(root, "missing.dll"), null));
        File.WriteAllBytes(managed, Array.Empty<byte>());
        Eq(managed, AssemblyPaths.Choose("", root));
        Eq(managed, AssemblyPaths.Choose(Path.Combine(root, "missing.dll"), root));
        Eq(managed, AssemblyPaths.Choose(managed, Path.Combine(root, "elsewhere")));
    }
    finally { Directory.Delete(root, true); }
});
Run("T40 the reverse pill sits after a short title and stays inside the panel", () =>
{
    var p = PanelLayout.ReverseButton(anchorLeft: -145f, windowWidth: 290f, titleRight: -60f);
    Eq(false, p.IconOnly);
    Eq(54f, p.Width);
    Eq(-50f, p.Left);
    Eq(false, p.Clamped);
});

Run("T41 a long title falls back to an icon tag without leaving the panel", () =>
{
    var p = PanelLayout.ReverseButton(-145f, 290f, titleRight: 90f);
    Eq(true, p.IconOnly);
    Eq(26f, p.Width);
    Eq(true, p.Clamped);
    Eq(73f, p.Left);
    Require(p.Left + p.Width <= -145f + 290f - 46f + 0.001f, "icon tag crossed the close-button reserve");
});

Run("T42 a missing title pins the tag to the right edge and a short panel still clamps", () =>
{
    var none = PanelLayout.ReverseButton(-145f, 290f, float.NaN);
    Eq(true, none.Clamped);
    Eq(45f, none.Left);
    var tiny = PanelLayout.ReverseButton(-100f, 120f, titleRight: -60f);
    Eq(true, tiny.IconOnly);
    Eq(true, tiny.Clamped);
    Eq(-52f, tiny.Left);
});

Console.WriteLine($"SUMMARY PASS={pass} FAIL={fail}");
return fail == 0 ? 0 : 1;

void Run(string name, Action test)
{
    try { test(); pass++; Console.WriteLine($"PASS {name}"); }
    catch (Exception ex) { fail++; Console.Error.WriteLine($"FAIL {name}: {ex.Message}"); }
}
static ConnectionPlan Plan(TestTable t)
    => ConnectionPlan.TryCreate(t, 1, out var plan, out var error) && plan is not null ? plan : throw new Exception($"Plan: {error}");
static void Eq<T>(T expected, T actual) => Require(EqualityComparer<T>.Default.Equals(expected, actual), $"expected {expected}; got {actual}");
static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

sealed class TestTable : IConnectionTable
{
    private readonly int[] cells = new int[5 * 16];
    public int Fault { get; init; }
    public string? Mode { get; init; }
    public int Writes { get; private set; }
    public int Length => cells.Length;

    public TestTable()
    {
        cells[17] = 0x27000002;
        cells[39] = 0x01000001;
        cells[16] = 0x09000003;
        cells[57] = 0x20000001;
        cells[52] = 0x20000004;
        cells[64] = 0x04000003;
    }

    public int[] Copy() => (int[])cells.Clone();
    public int Read(int index) => cells[index];
    public void Write(int index, int value)
    {
        ++Writes;
        if (Writes == Fault)
        {
            if (Mode == "throw-before") throw new InvalidOperationException("before storage");
            if (Mode == "silent") return;
            if (Mode == "foreign") { cells[index] = 0x01000004; throw new InvalidOperationException("foreign change"); }
            cells[index] = value;
            throw new InvalidOperationException("after storage");
        }
        cells[index] = value;
    }
}

sealed class TestState : IReversalState
{
    public int State { get; set; }
    public int Fault { get; init; }
    public bool RestoreFails { get; init; }
    public bool MatchesBefore() => State == 0;
    public void ApplyTargets() { State = 1; if (Fault == 1) throw new InvalidOperationException("target stage"); }
    public void ApplyPose() { State = 2; if (Fault == 2) throw new InvalidOperationException("pose stage"); }
    public void ApplyCargoPolicy() { State = 3; if (Fault == 3) throw new InvalidOperationException("cargo policy stage"); }
    public bool MatchesAfter() => Fault == 4 ? throw new InvalidOperationException("final readback") : Fault != 5 && State == 3;
    public bool TryRestore() { if (RestoreFails) return false; State = 0; return true; }
}
