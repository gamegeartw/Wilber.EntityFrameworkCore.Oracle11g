using System.Data.Common;
using Wilber.EntityFrameworkCore.Oracle11g.Unsupported;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Oracle.ManagedDataAccess.Client;

namespace Wilber.EntityFrameworkCore.Oracle11g.Storage;

internal sealed class OracleRelationalConnection(RelationalConnectionDependencies dependencies) : RelationalConnection(dependencies)
{
    protected override DbConnection CreateDbConnection() => new OracleConnection(GetValidatedConnectionString());
}

internal sealed class OracleCommandBuilderFactory(RelationalCommandBuilderDependencies dependencies) : IRelationalCommandBuilderFactory
{
    public IRelationalCommandBuilder Create() => new CommandBuilder(dependencies);

    private sealed class CommandBuilder(RelationalCommandBuilderDependencies dependencies) : RelationalCommandBuilder(dependencies)
    {
        public override IRelationalCommand Build()
        {
            var command = base.Build();
            return new Command(Dependencies, command.CommandText, ((RelationalCommand)command).LogCommandText, command.Parameters);
        }
    }

    private sealed class Command(
        RelationalCommandBuilderDependencies dependencies,
        string commandText,
        string logCommandText,
        IReadOnlyList<IRelationalParameter> parameters)
        : RelationalCommand(dependencies, commandText, logCommandText, parameters)
    {
        public override DbCommand CreateDbCommand(
            RelationalCommandParameterObject parameterObject, Guid commandId, DbCommandMethod commandMethod)
        {
            var command = base.CreateDbCommand(parameterObject, commandId, commandMethod);

            // 驅動預設「照順序」對應參數;同一個參數用兩次就會對錯,必須改成照名稱
            if (command is OracleCommand oracleCommand)
            {
                oracleCommand.BindByName = true;
            }

            return command;
        }
    }
}

internal sealed class OracleDatabaseCreator(
    RelationalDatabaseCreatorDependencies dependencies,
    IRawSqlCommandBuilder rawSqlCommandBuilder)
    : RelationalDatabaseCreator(dependencies)
{
    public override bool Exists()
    {
        // 連不上就把 Oracle 的原始錯誤丟出來,不要誤報成「資料庫不存在」
        Dependencies.Connection.Open();
        Dependencies.Connection.Close();
        return true;
    }

    public override async Task<bool> ExistsAsync(CancellationToken cancellationToken = default)
    {
        await Dependencies.Connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await Dependencies.Connection.CloseAsync().ConfigureAwait(false);
        return true;
    }

    public override bool HasTables()
        => HasTables(HasTablesCommand().ExecuteScalar(CommandParameters()));

    public override async Task<bool> HasTablesAsync(CancellationToken cancellationToken = default)
        => HasTables(await HasTablesCommand().ExecuteScalarAsync(CommandParameters(), cancellationToken).ConfigureAwait(false));

    public override void Create() => throw NotSupported.DatabaseLifetime();

    public override void Delete() => throw NotSupported.DatabaseLifetime();

    private static bool HasTables(object? count) => Convert.ToInt64(count) > 0;

    private IRelationalCommand HasTablesCommand() => rawSqlCommandBuilder.Build("SELECT COUNT(*) FROM USER_TABLES");

    private RelationalCommandParameterObject CommandParameters()
        => new(Dependencies.Connection, null, null, Dependencies.CurrentContext.Context, Dependencies.CommandLogger);
}
