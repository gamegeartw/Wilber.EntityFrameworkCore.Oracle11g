using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Internal;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Wilber.EntityFrameworkCore.Oracle11g.Migrations;

/// <summary>
///     EF Core 會自己在最後加上「記錄這個遷移已執行」的指令,不經過 OracleMigrationsSqlGenerator。
///     匯出腳本時要替它補上 /,否則 SQL*Plus 會略過這一句,下次遷移就會重複執行。
/// </summary>
internal sealed class OracleMigrator(
    IMigrationsAssembly migrationsAssembly,
    IHistoryRepository historyRepository,
    IDatabaseCreator databaseCreator,
    IMigrationsSqlGenerator migrationsSqlGenerator,
    IRawSqlCommandBuilder rawSqlCommandBuilder,
    IMigrationCommandExecutor migrationCommandExecutor,
    IRelationalConnection connection,
    ISqlGenerationHelper sqlGenerationHelper,
    ICurrentDbContext currentContext,
    IModelRuntimeInitializer modelRuntimeInitializer,
    IDiagnosticsLogger<DbLoggerCategory.Migrations> logger,
    IRelationalCommandDiagnosticsLogger commandLogger,
    IDatabaseProvider databaseProvider,
    IMigrationsModelDiffer migrationsModelDiffer,
    IDesignTimeModel designTimeModel,
    IDbContextOptions contextOptions,
    IExecutionStrategy executionStrategy)
    : Migrator(
        migrationsAssembly, historyRepository, databaseCreator, migrationsSqlGenerator, rawSqlCommandBuilder, migrationCommandExecutor,
        connection, sqlGenerationHelper, currentContext, modelRuntimeInitializer, logger, commandLogger, databaseProvider,
        migrationsModelDiffer, designTimeModel, contextOptions, executionStrategy)
{
    private readonly IMigrationsSqlGenerator _generator = migrationsSqlGenerator;

    protected override IReadOnlyList<MigrationCommand> GenerateUpSql(Migration migration, MigrationsSqlGenerationOptions options)
        => TerminateHistoryCommand(base.GenerateUpSql(migration, options), options);

    protected override IReadOnlyList<MigrationCommand> GenerateDownSql(
        Migration migration, Migration? previousMigration, MigrationsSqlGenerationOptions options)
        => TerminateHistoryCommand(base.GenerateDownSql(migration, previousMigration, options), options);

    private IReadOnlyList<MigrationCommand> TerminateHistoryCommand(IReadOnlyList<MigrationCommand> commands, MigrationsSqlGenerationOptions options)
    {
        if (!options.HasFlag(MigrationsSqlGenerationOptions.Script)) return commands;

        var history = commands[^1];
        var operation = new SqlOperation { Sql = history.CommandText, SuppressTransaction = history.TransactionSuppressed };
        return [.. commands.Take(commands.Count - 1), .. _generator.Generate([operation], model: null, options)];
    }
}
