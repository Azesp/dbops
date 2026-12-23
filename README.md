# Azesp dbops
Database validation, incremental deployment and drift detection.

## Disconnected migrations

Use an open caller-owned IDbConnection and a MigrationRunner. PostgreSQL is the default journal dialect. Select JournalDialect.SqlServer for the SQL Server journal. The caller supplies provider-compatible script SQL and nonsecret IDs and phases. Use a dedicated trusted schema. Never embed credentials in metadata. Plan only reads. Deploy preflights checksum drift for supplied IDs before any writes and executes each pending script and journal entry in one transaction. Earlier committed scripts survive a later failure. Stop after rollback or commit uncertainty and inspect the actual database before retry. File checksums do not prove live schema parity.

Run dotnet test --solution Azesp.DbOps.slnx -c Release and dotnet test --project tests/Azesp.DbOps.Tests/Azesp.DbOps.Tests.csproj -c Release --report-trx --coverlet --coverlet-output-format cobertura --results-directory ./TestResults. The synthetic provider models just the catalog and Forge fixture statements and journal. Unsupported SQL fails. No live provider certification.
