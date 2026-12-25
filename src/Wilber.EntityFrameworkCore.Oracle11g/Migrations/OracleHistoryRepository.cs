using Wilber.EntityFrameworkCore.Oracle11g.Storage;
using Wilber.EntityFrameworkCore.Oracle11g.Unsupported;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Wilber.EntityFrameworkCore.Oracle11g.Migrations;

/// <summary>記錄哪些遷移已經執行過。</summary>
internal sealed class OracleHistoryRepository(HistoryRepositoryDependencies dependencies) : HistoryRepository(dependencies)
{
    private string TableCountSql
    {
        get
        {
            var condition = $"TABLE_NAME = '{Quote(OracleNaming.ToIdentifier(TableName))}'";
            return TableSchema is null
                ? $"SELECT COUNT(*) FROM USER_TABLES WHERE {condition}"
                : $"SELECT COUNT(*) FROM ALL_TABLES WHERE OWNER = '{Quote(TableSchema)}' AND {condition}";
        }
    }

    protected override string ExistsSql => TableCountSql;

    protected override bool InterpretExistsResult(object? value) => Convert.ToInt64(value) > 0;

    public override string GetCreateIfNotExistsScript()
        // 第一行刻意留空:dotnet ef -o 會在檔案開頭加上隱藏字元(BOM),SQL*Plus 會因此看不懂第一行
        => $"""

            DECLARE
              n NUMBER;
            BEGIN
              {TableCountSql.Replace("COUNT(*)", "COUNT(*) INTO n")};
              IF n = 0 THEN
                EXECUTE IMMEDIATE '{Quote(GetCreateCommands().Single().CommandText.Trim())}';
              END IF;
            END;
            /

            """.Replace("\r\n", "\n");

    // Oracle 每執行一句 DDL 就會自動提交,資料鎖會跟著放開;能跨 DDL 的 DBMS_LOCK 又需要 DBA 另外授權。
    // 因此不上鎖:兩邊同時遷移時,後到的一方會因為物件已存在而明確失敗。
    public override LockReleaseBehavior LockReleaseBehavior => LockReleaseBehavior.Explicit;

    public override IMigrationsDatabaseLock AcquireDatabaseLock() => new NoLock(this);

    public override Task<IMigrationsDatabaseLock> AcquireDatabaseLockAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(AcquireDatabaseLock());

    public override string GetBeginIfNotExistsScript(string migrationId) => throw NotSupported.IdempotentScript();

    public override string GetBeginIfExistsScript(string migrationId) => throw NotSupported.IdempotentScript();

    public override string GetEndIfScript() => throw NotSupported.IdempotentScript();

    private static string Quote(string text) => text.Replace("'", "''");

    private sealed class NoLock(IHistoryRepository historyRepository) : IMigrationsDatabaseLock
    {
        IHistoryRepository IMigrationsDatabaseLock.HistoryRepository => historyRepository;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
