using Azesp.DbOps;
using Azesp.DbOps.Abstractions;
using Azesp.DbOps.Tests;

static void Assert(bool condition, string message)
{
    if (!condition) throw new Exception($"Assertion failed: {message}");
}

static InMemoryConnection OpenConnection()
{
    var db = new InMemoryDatabase();
    var conn = new InMemoryConnection(db);
    conn.Open();
    return conn;
}

// ── Positive: deploy two ordered scripts ──────────────────────────────────────
{
    var runner = new MigrationRunner();
    using var conn = OpenConnection();
    var scripts = new[]
    {
        new MigrationScript("001-create-catalog", 1, "CREATE TABLE catalog (id TEXT PRIMARY KEY)"),
        new MigrationScript("002-seed-catalog",   2, "INSERT INTO catalog (id) VALUES ('a')")
    };
    var report = runner.Deploy(scripts, conn);
    Assert(report.Success, "deploy two scripts must succeed");
    Assert(report.AppliedCount == 2, "both scripts applied");
    Assert(report.SkippedCount == 0, "nothing skipped on fresh db");
    Assert(!report.ReadOnly, "deploy is not read-only");
    Console.WriteLine("PASS: positive two-script deploy");
}

// ── Positive: idempotent repeat ───────────────────────────────────────────────
{
    var runner = new MigrationRunner();
    var db = new InMemoryDatabase();
    using var conn = new InMemoryConnection(db);
    conn.Open();
    var scripts = new[]
    {
        new MigrationScript("001-init", 1, "CREATE TABLE t (x TEXT)")
    };
    runner.Deploy(scripts, conn);
    var second = runner.Deploy(scripts, conn);
    Assert(second.Success, "second deploy must succeed");
    Assert(second.SkippedCount == 1, "already-applied script must be skipped");
    Assert(second.AppliedCount == 0, "no new scripts applied on repeat");
    Console.WriteLine("PASS: idempotent repeat");
}

// ── Negative: checksum drift ──────────────────────────────────────────────────
{
    var runner = new MigrationRunner();
    var db = new InMemoryDatabase();
    using var conn = new InMemoryConnection(db);
    conn.Open();
    var original = new MigrationScript("001-init", 1, "CREATE TABLE t (x TEXT)");
    runner.Deploy(new[] { original }, conn);
    var modified = new MigrationScript("001-init", 1, "CREATE TABLE t (x TEXT, y TEXT)");
    var report = runner.Deploy(new[] { modified }, conn);
    Assert(!report.Success, "checksum drift must fail");
    Assert(report.Scripts.Any(s => s.Status == ScriptStatus.ChecksumMismatch), "must report checksum mismatch");
    Console.WriteLine("PASS: checksum drift detected");
}

// ── Negative: script execution failure rolls back ─────────────────────────────
{
    var runner = new MigrationRunner();
    var db = new InMemoryDatabase();
    db.FailNextScript = false; // We'll set failure through the in-memory mechanism
    using var conn = new InMemoryConnection(db);
    conn.Open();

    // Run a good script first
    runner.Deploy(new[] { new MigrationScript("001-ok", 1, "CREATE TABLE ok (x TEXT)") }, conn);

    // Now inject a failure on the next script execution
    db.FailNextScript = true;
    var scripts = new[]
    {
        new MigrationScript("002-fail", 2, "CREATE TABLE fail (x TEXT)")
    };
    var report = runner.Deploy(scripts, conn);
    Assert(!report.Success, "failed script must report failure");
    Assert(report.Scripts.Any(s => s.Status == ScriptStatus.Failed), "must have failed script result");
    Assert(!report.Scripts.Any(s => s.Status == ScriptStatus.Applied), "failed script must not be recorded as applied");
    Console.WriteLine("PASS: script failure halts deployment");
}

// ── Positive: plan is read-only ───────────────────────────────────────────────
{
    var runner = new MigrationRunner();
    using var conn = OpenConnection();
    var scripts = new[]
    {
        new MigrationScript("001-plan", 1, "CREATE TABLE planned (x TEXT)")
    };
    var plan = runner.Plan(scripts, conn);
    Assert(plan.ReadOnly, "plan must be read-only");
    Assert(plan.Success, "plan of valid scripts must succeed");
    Assert(plan.Scripts.All(s => s.Status == ScriptStatus.Planned), "all scripts planned, none applied");
    Console.WriteLine("PASS: plan is read-only and reports planned status");
}

// ── Negative: duplicate script IDs rejected ───────────────────────────────────
{
    var runner = new MigrationRunner();
    using var conn = OpenConnection();
    var scripts = new[]
    {
        new MigrationScript("001-dup", 1, "CREATE TABLE a (x TEXT)"),
        new MigrationScript("001-dup", 2, "CREATE TABLE b (x TEXT)")
    };
    bool threw = false;
    try { runner.Deploy(scripts, conn); }
    catch (ArgumentException) { threw = true; }
    Assert(threw, "duplicate IDs must throw ArgumentException");
    Console.WriteLine("PASS: duplicate IDs rejected");
}

// ── Positive: JSON report serialization round-trip ───────────────────────────
{
    var runner = new MigrationRunner();
    using var conn = OpenConnection();
    var scripts = new[]
    {
        new MigrationScript("001-serial", 1, "CREATE TABLE s (id TEXT)")
    };
    var report = runner.Deploy(scripts, conn);
    var json = ReportSerializer.Serialize(report);
    Assert(!string.IsNullOrEmpty(json), "serialized report must not be empty");
    Assert(json.Contains("\"success\""), "JSON must contain success field");
    Assert(!json.Contains("Password"), "JSON must not contain sensitive credential keywords");
    var restored = ReportSerializer.Deserialize(json);
    Assert(restored.Success == report.Success, "round-trip success field matches");
    Assert(restored.AppliedCount == report.AppliedCount, "round-trip applied count matches");
    Console.WriteLine("PASS: JSON report round-trip");
}

// ── Positive: credential redaction in error message ───────────────────────────
{
    // The runner internally redacts connection credentials from error messages.
    // We verify no raw credential tokens appear in a failed-script result.
    var runner = new MigrationRunner();
    var db = new InMemoryDatabase();
    db.FailNextScript = true;
    using var conn = new InMemoryConnection(db);
    conn.Open();
    var scripts = new[] { new MigrationScript("001-cred", 1, "CREATE TABLE x (y TEXT)") };
    var report = runner.Deploy(scripts, conn);
    var failed = report.Scripts.FirstOrDefault(s => s.Status == ScriptStatus.Failed);
    Assert(failed != null, "must have a failed script");
    Assert(failed!.ErrorMessage?.Contains("Password=") != true, "error message must not contain raw Password=");
    Console.WriteLine("PASS: credential redaction in error message");
}

Console.WriteLine();
Console.WriteLine("All Azesp.DbOps.Tests assertions passed.");
