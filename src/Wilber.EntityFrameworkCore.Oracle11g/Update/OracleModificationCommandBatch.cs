using System.Data;
using System.Data.Common;
using Wilber.EntityFrameworkCore.Oracle11g.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Storage.Internal;
using Microsoft.EntityFrameworkCore.Update;
using Oracle.ManagedDataAccess.Client;

namespace Wilber.EntityFrameworkCore.Oracle11g.Update;

internal sealed class OracleModificationCommandBatchFactory(
    ModificationCommandBatchFactoryDependencies dependencies,
    IDbContextOptions options)
    : IModificationCommandBatchFactory
{
    // 每筆會開一個 cursor,Oracle 預設同時最多 300 個(OPEN_CURSORS),所以不能放太多
    private const int DefaultBatchSize = 50;
    private const int LargestBatchSize = 200;

    private readonly int _batchSize = Math.Min(
        options.FindExtension<Oracle11gOptionsExtension>()?.MaxBatchSize ?? DefaultBatchSize, LargestBatchSize);

    public ModificationCommandBatch Create() => new OracleModificationCommandBatch(dependencies, _batchSize);
}

/// <summary>把多筆新增、修改、刪除包成一個 PL/SQL 區塊,一次送出。</summary>
internal sealed class OracleModificationCommandBatch(ModificationCommandBatchFactoryDependencies dependencies, int maxBatchSize)
    : AffectedCountModificationCommandBatch(dependencies, maxBatchSize)
{
    private const int MaxParameters = 1000;

    public override bool TryAddCommand(IReadOnlyModificationCommand command)
        => (ModificationCommands.Count == 0
                || RelationalCommandBuilder.Parameters.Count + command.ColumnModifications.Count * 2 <= MaxParameters)
            && base.TryAddCommand(command);

    protected override void AddCommand(IReadOnlyModificationCommand command)
    {
        var position = ResultSetMappings.Count;
        ResultSetMappings.Add(((OracleUpdateSqlGenerator)UpdateSqlGenerator).AppendBlockOperation(SqlBuilder, command, position));
        AddParameters(command);
        SetRequiresTransaction(position > 0);
    }

    protected override void AddParameter(IColumnModification column)
    {
        if (column.UseCurrentValueParameter)
        {
            Add(column.ParameterName!, column.Value);
        }

        // 條件是 IS NULL 時 SQL 裡沒有這個參數,多送會出現 ORA-01036
        if (column.UseOriginalValueParameter && !OracleUpdateSqlGenerator.IsStoredAsNull(column, column.OriginalValue))
        {
            Add(column.OriginalParameterName!, column.OriginalValue);
        }

        void Add(string name, object? value)
        {
            RelationalCommandBuilder.AddParameter(
                name, Dependencies.SqlGenerationHelper.GenerateParameterName(name), column.TypeMapping!, column.IsNullable, ParameterDirection.Input);
            ParameterValues.Add(name, value);
        }
    }

    public override void Complete(bool moreBatchesExpected)
    {
        SqlBuilder.Insert(0, "DECLARE\nr UROWID;\nn NUMBER(10);\nBEGIN\n").Append("END;");
        // 舊版 Oracle 的 PL/SQL 看不懂 Windows 的換行(\r\n)
        SqlBuilder.Replace("\r\n", "\n");

        for (var i = 0; i < ResultSetMappings.Count; i++)
        {
            if (ResultSetMappings[i].HasFlag(ResultSetMapping.HasResultRow))
            {
                RelationalCommandBuilder.AddParameter(new CursorParameter(OracleUpdateSqlGenerator.CursorName(i)));
            }
        }

        base.Complete(moreBatchesExpected);
    }

    private sealed class CursorParameter(string name) : RelationalParameterBase(name)
    {
        public override void AddDbParameter(DbCommand command, IReadOnlyDictionary<string, object?>? parameterValues) => AddDbParameter(command, value: null);

        public override void AddDbParameter(DbCommand command, object? value)
            => command.Parameters.Add(new OracleParameter(InvariantName, OracleDbType.RefCursor, ParameterDirection.Output));
    }
}
