using System.Data;
using Azesp.DbOps.Abstractions;
using Xunit;

namespace Azesp.DbOps.Tests;

[Trait("Category", "Regression")]
public class MigrationTests
{
    private static readonly MigrationScript Create = new("schema", 1, "CREATE TABLE catalog (id TEXT PRIMARY KEY)");
    private static readonly MigrationScript Seed = new("seed", 2, "INSERT INTO catalog (id) VALUES ('a')");

    [Theory, Trait("Description", "Plan leaves a fresh database empty, deploy orders schema before seed and replay does no writes.")]
    [InlineData(JournalDialect.PostgreSql)]
    [InlineData(JournalDialect.SqlServer)]
    public void OrderedReplay(JournalDialect dialect)
    {
        var db = new InMemoryDatabase();
        using var connection = new InMemoryConnection(db);
        connection.Open();
        var runner = new MigrationRunner(dialect);
        MigrationScript[] scripts = [Seed, Create];
        var plan = runner.Plan(scripts, connection);
        Assert.True(plan.ReadOnly);
        Assert.All(plan.Scripts, s => Assert.Equal(ScriptStatus.Planned, s.Status));
        Assert.Empty(db.State.Tables);
        var result = runner.Deploy(scripts, connection);
        Assert.True(result.Success);
        Assert.Equal(2, result.AppliedCount);
        Assert.Equal(2, runner.Deploy(scripts, connection).SkippedCount);
        Assert.Equal("a", Assert.Single(db.State.Tables["catalog"]!.Rows.Cast<DataRow>())[0]);
        Assert.Equal(2, db.State.Tables["_dbops_history"]!.Rows.Count);
        Assert.Equal(2, ReportSerializer.Deserialize(ReportSerializer.Serialize(result)).AppliedCount);
        using var command = connection.CreateCommand();
        Assert.IsAssignableFrom<IDbDataParameter>(command.CreateParameter());
        using var reader = command.ExecuteReader(CommandBehavior.Default);
        Assert.True(reader.Read());
        Assert.Equal("schema", reader.GetString(0));
    }

    [Fact, Trait("Description", "Changed SQL under an applied ID halts before any pending write.")]
    public void DriftPreflight()
    {
        using var connection = new InMemoryConnection(new());
        connection.Open();
        var runner = new MigrationRunner();
        Assert.True(runner.Deploy([Create], connection).Success);
        var changed = Create with { Sql = Create.Sql + " " };
        var result = runner.Deploy([Seed with { Order = 0 }, changed], connection);
        Assert.False(result.Success);
        Assert.Contains(result.Scripts, s => s.Status == ScriptStatus.ChecksumMismatch);
        Assert.Empty(connection.Db.State.Tables["catalog"]!.Rows);
    }

    [Theory, Trait("Description", "Journal and commit failures discard schema and rows including when rollback reports failure.")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AtomicFailure(bool commit, bool rollback)
    {
        var db = new InMemoryDatabase { RejectHistory = !commit, FailRollback = rollback, FailCommit = commit };
        using var connection = new InMemoryConnection(db);
        connection.Open();
        var result = new MigrationRunner().Deploy([Create with { Sql = Create.Sql + ";" + Seed.Sql }], connection);
        Assert.False(result.Success);
        Assert.Equal(1, result.FailedCount);
        Assert.Equal(1, db.Rollbacks);
        Assert.Empty(db.State.Tables);
        Assert.DoesNotContain("marker", ReportSerializer.Serialize(result));
        Assert.Equal(rollback, result.FailureReason!.Contains("Rollback failed"));
    }

    [Fact, Trait("Description", "A failed later script preserves earlier commits and rolls back its own seed.")]
    public void FailedSeed()
    {
        using var connection = new InMemoryConnection(new());
        connection.Open();
        var result = new MigrationRunner().Deploy([Create, Seed with { Sql = Seed.Sql + ";unsupported" }], connection);
        Assert.False(result.Success);
        Assert.Empty(connection.Db.State.Tables["catalog"]!.Rows);
        Assert.Single(connection.Db.State.Tables["_dbops_history"]!.Rows);
        Assert.DoesNotContain("script-marker", ReportSerializer.Serialize(result));
    }

    [Fact, Trait("Description", "Reject ambiguous identities and sensitive metadata before execution.")]
    public void RejectInvalidScripts()
    {
        using var connection = new InMemoryConnection(new());
        var runner = new MigrationRunner();
        Assert.Throws<ArgumentException>(() => runner.Deploy([Create, Create], connection));
        Assert.Throws<ArgumentException>(() => runner.Deploy([Seed with { Id = "Password=marker" }], connection));
        Assert.Empty(connection.Db.State.Tables);
    }
}
