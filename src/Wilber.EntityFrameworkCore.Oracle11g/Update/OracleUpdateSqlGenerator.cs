using System.Text;
using Wilber.EntityFrameworkCore.Oracle11g.Metadata;
using Wilber.EntityFrameworkCore.Oracle11g.Unsupported;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Update;

namespace Wilber.EntityFrameworkCore.Oracle11g.Update;

/// <summary>產生新增、修改、刪除的 SQL。單句形式給遷移用;區塊形式給 SaveChanges 用,可以讀回資料庫產生的值。</summary>
internal sealed class OracleUpdateSqlGenerator(UpdateSqlGeneratorDependencies dependencies) : UpdateSqlGenerator(dependencies)
{
    public static string CursorName(int position) => "cur" + position;

    /// <summary>在 PL/SQL 區塊裡加入一筆資料的動作,並用 cursor 回傳「讀回的欄位」或「影響筆數」。</summary>
    public ResultSetMapping AppendBlockOperation(StringBuilder sql, IReadOnlyModificationCommand command, int position)
    {
        if (command.StoreStoredProcedure is not null) throw NotSupported.StoredProcedure();

        var writes = command.ColumnModifications.Where(o => o.IsWrite).ToList();
        var reads = command.ColumnModifications.Where(o => o.IsRead).ToList();
        var conditions = command.ColumnModifications.Where(o => o.IsCondition).ToList();

        switch (command.EntityState)
        {
            case EntityState.Added:
                AppendInsert(sql, command, writes, reads);
                if (reads.Count == 0)
                {
                    sql.AppendLine(";");
                    return ResultSetMapping.NoResults;
                }

                break;

            case EntityState.Modified:
                AppendUpdateCommandHeader(sql, command.TableName, command.Schema, writes);
                AppendWhereClause(sql, conditions);
                break;

            case EntityState.Deleted:
                AppendDeleteCommandHeader(sql, command.TableName, command.Schema);
                AppendWhereClause(sql, conditions);
                break;

            default:
                throw new InvalidOperationException($"不支援的資料狀態:{command.EntityState}");
        }

        if (reads.Count == 0)
        {
            sql.AppendLine(";").AppendLine("n := SQL%ROWCOUNT;").AppendLine($"OPEN :{CursorName(position)} FOR SELECT n FROM DUAL;");
            return ResultSetMapping.LastInResultSet | ResultSetMapping.ResultSetWithRowsAffectedOnly;
        }

        // 用 ROWID 找回剛寫入的那一筆,trigger 改過的值也讀得到
        sql.AppendLine().AppendLine("RETURNING ROWID INTO r;")
            .Append($"OPEN :{CursorName(position)} FOR SELECT ")
            .AppendJoin(", ", reads.Select(o => SqlGenerationHelper.DelimitIdentifier(o.ColumnName)))
            .Append(" FROM ").Append(SqlGenerationHelper.DelimitIdentifier(command.TableName, command.Schema))
            .AppendLine(" WHERE ROWID = r;")
            .AppendLine("r := NULL;");
        return ResultSetMapping.LastInResultSet;
    }

    public override ResultSetMapping AppendInsertOperation(
        StringBuilder sql, IReadOnlyModificationCommand command, int commandPosition, out bool requiresTransaction)
    {
        requiresTransaction = false;
        AppendInsert(sql, command, [.. command.ColumnModifications.Where(o => o.IsWrite)], [.. command.ColumnModifications.Where(o => o.IsRead)]);
        return ResultSetMapping.NoResults;
    }

    private void AppendInsert(
        StringBuilder sql, IReadOnlyModificationCommand command, List<IColumnModification> writes, List<IColumnModification> reads)
    {
        var columns = new List<string>();
        var values = new List<string>();
        foreach (var write in writes)
        {
            var value = new StringBuilder();
            AppendUpdateColumnValue(SqlGenerationHelper, write, value, command.TableName, command.Schema);
            Add(write, value.ToString());
        }

        foreach (var read in reads)
        {
            if (read.Property?.Text(OracleAnnotations.SequenceName) is { } sequence && read.Property.Text(OracleAnnotations.SequenceTrigger) is null)
            {
                Add(read, SqlGenerationHelper.DelimitIdentifier(sequence, read.Property.Text(OracleAnnotations.SequenceSchema)) + ".NEXTVAL");
            }
        }

        // Oracle 沒有 INSERT ... DEFAULT VALUES,至少要寫一個欄位
        if (columns.Count == 0 && reads.Count > 0)
        {
            Add(reads[0], "DEFAULT");
        }

        sql.Append("INSERT INTO ").Append(SqlGenerationHelper.DelimitIdentifier(command.TableName, command.Schema))
            .Append(" (").AppendJoin(", ", columns).AppendLine(")")
            .Append("VALUES (").AppendJoin(", ", values).Append(')');

        void Add(IColumnModification column, string value)
        {
            columns.Add(SqlGenerationHelper.DelimitIdentifier(column.ColumnName));
            values.Add(value);
        }
    }

    // 11g 的 RETURNING 不會回傳結果集,單句形式不需要它
    protected override void AppendReturningClause(
        StringBuilder sql, IReadOnlyList<IColumnModification> operations, string? additionalValues = null)
    {
    }

    protected override void AppendWhereCondition(StringBuilder sql, IColumnModification column, bool useOriginalValue)
    {
        if (IsStoredAsNull(column, useOriginalValue ? column.OriginalValue : column.Value))
        {
            sql.Append(SqlGenerationHelper.DelimitIdentifier(column.ColumnName)).Append(" IS NULL");
            return;
        }

        base.AppendWhereCondition(sql, column, useOriginalValue);
    }

    /// <summary>空字串存進 Oracle 就是 NULL,用「= 空字串」永遠找不到那一筆。</summary>
    public static bool IsStoredAsNull(IColumnModification column, object? value)
    {
        value = value is null || column.TypeMapping?.Converter is not { } converter ? value : converter.ConvertToProvider(value);
        return value is null or DBNull or "" or byte[] { Length: 0 };
    }

    public override ResultSetMapping AppendStoredProcedureCall(
        StringBuilder sql, IReadOnlyModificationCommand command, int commandPosition, out bool requiresTransaction)
        => throw NotSupported.StoredProcedure();
}
