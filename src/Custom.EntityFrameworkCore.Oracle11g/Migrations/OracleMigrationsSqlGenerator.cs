using System.Text;
using System.Text.RegularExpressions;
using Custom.EntityFrameworkCore.Oracle11g.Metadata;
using Custom.EntityFrameworkCore.Oracle11g.Unsupported;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Update;

namespace Custom.EntityFrameworkCore.Oracle11g.Migrations;

/// <summary>把遷移動作寫成 11g 的 DDL。11g 做不到的動作一律清楚報錯。</summary>
internal sealed partial class OracleMigrationsSqlGenerator(MigrationsSqlGeneratorDependencies dependencies) : MigrationsSqlGenerator(dependencies)
{
    [GeneratedRegex(@"^(\s|--[^\n]*(\n|$)|/\*.*?\*/)*(BEGIN|DECLARE|CREATE\s+(OR\s+REPLACE\s+)?(TRIGGER|PROCEDURE|FUNCTION|PACKAGE|TYPE)|<<)\b?",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex PlSqlStart();

    [GeneratedRegex(@"\n[ \t]*/\s*$")]
    private static partial Regex TrailingSlash();

    private string Name(string name, string? schema = null) => Dependencies.SqlGenerationHelper.DelimitIdentifier(name, schema);

    private void Run(MigrationCommandListBuilder builder, string sql)
    {
        builder.AppendLine(sql);
        EndStatement(builder);
    }

    // 匯出成 .sql 檔時,SQL*Plus 要看到單獨一行的 / 才會執行
    protected override void EndStatement(MigrationCommandListBuilder builder, bool suppressTransaction = false)
    {
        if (Options.HasFlag(MigrationsSqlGenerationOptions.Script)) builder.AppendLine("/");
        base.EndStatement(builder, suppressTransaction);
    }

    /// <summary>一般 SQL 結尾不能有分號,PL/SQL 則一定要有;結尾的 / 只有 SQL*Plus 認得。</summary>
    protected override void Generate(SqlOperation operation, IModel? model, MigrationCommandListBuilder builder)
    {
        var sql = TrailingSlash().Replace("\n" + operation.Sql.TrimEnd(), "").Trim();
        sql = PlSqlStart().IsMatch(sql) ? sql.Replace("\r\n", "\n") : sql.TrimEnd(';', ' ', '\r', '\n', '\t');
        if (sql.Length == 0) return;

        builder.AppendLine(sql);
        EndStatement(builder, operation.SuppressTransaction);
    }

    protected override void Generate(CreateTableOperation operation, IModel? model, MigrationCommandListBuilder builder, bool terminate = true)
    {
        base.Generate(operation, model, builder, terminate);
        if (!terminate) return;

        if (operation.Comment is not null) TableComment(operation.Name, operation.Schema, operation.Comment, builder);
        foreach (var column in operation.Columns)
        {
            AfterColumn(column, operation.Name, operation.Schema, builder);
        }
    }

    protected override void Generate(AlterTableOperation operation, IModel? model, MigrationCommandListBuilder builder)
    {
        if (operation.Comment != operation.OldTable.Comment) TableComment(operation.Name, operation.Schema, operation.Comment, builder);
    }

    protected override void Generate(AddColumnOperation operation, IModel? model, MigrationCommandListBuilder builder, bool terminate = true)
    {
        base.Generate(operation, model, builder, terminate);
        if (terminate) AfterColumn(operation, operation.Table, operation.Schema, builder);
    }

    private void AfterColumn(ColumnOperation column, string table, string? schema, MigrationCommandListBuilder builder)
    {
        var name = ((AddColumnOperation)column).Name;
        if (column.Comment is not null) ColumnComment(table, schema, name, column.Comment, builder);
        if (column.Text(OracleAnnotations.SequenceTrigger) is not null) CreateTrigger(column, table, schema, name, builder);
    }

    protected override void Generate(AlterColumnOperation operation, IModel? model, MigrationCommandListBuilder builder)
    {
        var old = operation.OldColumn;
        if (operation.ComputedColumnSql != old.ComputedColumnSql) throw NotSupported.AlterComputedColumn(operation.Table, operation.Name);

        var table = Name(operation.Table, operation.Schema);
        var column = Name(operation.Name);
        var type = operation.ColumnType ?? GetColumnType(operation.Schema, operation.Table, operation.Name, operation, model);
        var change = new StringBuilder();
        if (type != old.ColumnType) change.Append(' ').Append(type);

        var defaultSql = DefaultSql(operation, type);
        if (defaultSql != DefaultSql(old, old.ColumnType)) change.Append(" DEFAULT ").Append(defaultSql ?? "NULL");

        if (operation.IsNullable != old.IsNullable)
        {
            // 改成必填前,先把既有的 null 補成預設值,否則 Oracle 會拒絕(ORA-02296)
            if (!operation.IsNullable && defaultSql is not null)
            {
                Run(builder, $"UPDATE {table} SET {column} = {defaultSql} WHERE {column} IS NULL");
            }

            // 沒有改變時不能重複寫,否則會出現 ORA-01442 / ORA-01451
            change.Append(operation.IsNullable ? " NULL" : " NOT NULL");
        }

        if (change.Length > 0) Run(builder, $"ALTER TABLE {table} MODIFY ({column}{change})");
        if (operation.Comment != old.Comment) ColumnComment(operation.Table, operation.Schema, operation.Name, operation.Comment, builder);

        var trigger = operation.Text(OracleAnnotations.SequenceTrigger);
        var oldTrigger = old.Text(OracleAnnotations.SequenceTrigger);
        if (oldTrigger is not null && oldTrigger != trigger) Run(builder, $"DROP TRIGGER {Name(oldTrigger, operation.Schema)}");
        if (trigger is not null
            && (trigger != oldTrigger || operation.Text(OracleAnnotations.SequenceName) != old.Text(OracleAnnotations.SequenceName)))
        {
            CreateTrigger(operation, operation.Table, operation.Schema, operation.Name, builder);
        }
    }

    private void CreateTrigger(ColumnOperation column, string table, string? schema, string name, MigrationCommandListBuilder builder)
    {
        var sequence = Name(column.Text(OracleAnnotations.SequenceName)!, column.Text(OracleAnnotations.SequenceSchema));
        // 自己指定了主鍵就不覆蓋。換行固定用 \n,舊版 PL/SQL 看不懂 \r\n
        Run(builder,
            $"CREATE OR REPLACE TRIGGER {Name(column.Text(OracleAnnotations.SequenceTrigger)!, schema)}\n"
            + $"BEFORE INSERT ON {Name(table, schema)} FOR EACH ROW\nWHEN (NEW.{Name(name)} IS NULL)\n"
            + $"BEGIN\n  SELECT {sequence}.NEXTVAL INTO :NEW.{Name(name)} FROM DUAL;\nEND;");
    }

    private void TableComment(string table, string? schema, string? comment, MigrationCommandListBuilder builder)
        => Run(builder, $"COMMENT ON TABLE {Name(table, schema)} IS '{comment?.Replace("'", "''")}'");

    private void ColumnComment(string table, string? schema, string column, string? comment, MigrationCommandListBuilder builder)
        => Run(builder, $"COMMENT ON COLUMN {Name(table, schema)}.{Name(column)} IS '{comment?.Replace("'", "''")}'");

    protected override void ColumnDefinition(
        string? schema, string table, string name, ColumnOperation operation, IModel? model, MigrationCommandListBuilder builder)
    {
        if (operation.IsRowVersion) throw NotSupported.RowVersion(table, name);
        if (operation.Collation is not null) throw NotSupported.Collation(table, name);

        var type = operation.ColumnType ?? GetColumnType(schema, table, name, operation, model);
        builder.Append(Name(name)).Append(" ").Append(type);
        if (operation.ComputedColumnSql is not null)
        {
            if (operation.IsStored == true) throw NotSupported.StoredComputedColumn(table, name);
            builder.Append(" GENERATED ALWAYS AS (").Append(operation.ComputedColumnSql).Append(") VIRTUAL");
            return;
        }

        // Oracle 規定 DEFAULT 要寫在 NOT NULL 前面
        if (DefaultSql(operation, type) is { } defaultSql) builder.Append(" DEFAULT ").Append(defaultSql);
        builder.Append(operation.IsNullable ? " NULL" : " NOT NULL");
    }

    private string? DefaultSql(ColumnOperation column, string? type)
    {
        if (column.DefaultValueSql is not null) return column.DefaultValueSql;
        if (column.DefaultValue is not { } value) return null;
        return ((type is null ? null : Dependencies.TypeMappingSource.FindMapping(value.GetType(), type))
            ?? Dependencies.TypeMappingSource.GetMappingForValue(value)).GenerateSqlLiteral(value);
    }

    protected override void Generate(CreateIndexOperation operation, IModel? model, MigrationCommandListBuilder builder, bool terminate = true)
    {
        if (operation.Filter is not null) throw NotSupported.FilteredIndex(operation.Name);

        builder.Append(operation.IsUnique ? "CREATE UNIQUE INDEX " : "CREATE INDEX ").Append(Name(operation.Name, operation.Schema))
            .Append(" ON ").Append(Name(operation.Table, operation.Schema)).Append(" (");
        GenerateIndexColumnList(operation, model, builder);
        builder.AppendLine(")");
        if (terminate) EndStatement(builder);
    }

    protected override void Generate(DropIndexOperation operation, IModel? model, MigrationCommandListBuilder builder, bool terminate = true)
        => Run(builder, $"DROP INDEX {Name(operation.Name, operation.Schema)}");

    protected override void Generate(RenameIndexOperation operation, IModel? model, MigrationCommandListBuilder builder)
        => Run(builder, $"ALTER INDEX {Name(operation.Name, operation.Schema)} RENAME TO {Name(operation.NewName)}");

    protected override void Generate(RenameColumnOperation operation, IModel? model, MigrationCommandListBuilder builder)
        => Run(builder, $"ALTER TABLE {Name(operation.Table, operation.Schema)} RENAME COLUMN {Name(operation.Name)} TO {Name(operation.NewName)}");

    protected override void Generate(RenameTableOperation operation, IModel? model, MigrationCommandListBuilder builder)
    {
        if (operation.NewSchema != operation.Schema) throw NotSupported.ChangeSchema(operation.Name);
        if (operation.NewName is not null && operation.NewName != operation.Name)
        {
            Run(builder, $"ALTER TABLE {Name(operation.Name, operation.Schema)} RENAME TO {Name(operation.NewName)}");
        }
    }

    protected override void Generate(RenameSequenceOperation operation, IModel? model, MigrationCommandListBuilder builder)
    {
        // RENAME 只能改自己帳號底下的物件
        if (operation.NewSchema != operation.Schema || operation.Schema is not null) throw NotSupported.ChangeSchema(operation.Name);
        if (operation.NewName is not null && operation.NewName != operation.Name)
        {
            Run(builder, $"RENAME {Name(operation.Name)} TO {Name(operation.NewName)}");
        }
    }

    protected override void Generate(CreateSequenceOperation operation, IModel? model, MigrationCommandListBuilder builder)
    {
        builder.Append("CREATE SEQUENCE ").Append(Name(operation.Name, operation.Schema)).Append($" START WITH {operation.StartValue}");
        SequenceOptions(operation, model, builder);
        builder.AppendLine();
        EndStatement(builder);
    }

    protected override void Generate(RestartSequenceOperation operation, IModel? model, MigrationCommandListBuilder builder)
        => throw NotSupported.RestartSequence(operation.Name);

    protected override void SequenceOptions(
        string? schema, string name, SequenceOperation operation, IModel? model, MigrationCommandListBuilder builder, bool forAlter)
        => builder.Append($" INCREMENT BY {operation.IncrementBy}")
            .Append(operation.MinValue is { } min ? $" MINVALUE {min}" : forAlter ? " NOMINVALUE" : "")
            .Append(operation.MaxValue is { } max ? $" MAXVALUE {max}" : forAlter ? " NOMAXVALUE" : "")
            .Append(operation.IsCyclic ? " CYCLE" : " NOCYCLE");

    // Oracle 的 schema 就是使用者帳號,由 DBA 管理
    protected override void Generate(EnsureSchemaOperation operation, IModel? model, MigrationCommandListBuilder builder)
    {
    }

    protected override void Generate(DropSchemaOperation operation, IModel? model, MigrationCommandListBuilder builder)
        => throw NotSupported.DatabaseLifetime();

    protected override void ForeignKeyConstraint(AddForeignKeyOperation operation, IModel? model, MigrationCommandListBuilder builder)
    {
        if (operation.OnUpdate is not (ReferentialAction.NoAction or ReferentialAction.Restrict)
            || operation.OnDelete == ReferentialAction.SetDefault)
        {
            throw NotSupported.ForeignKeyAction(operation.Name);
        }

        // Oracle 沒有 RESTRICT 這個字,不寫就是「還有子資料時不准刪」
        base.ForeignKeyConstraint(
            new AddForeignKeyOperation
            {
                Name = operation.Name, Schema = operation.Schema, Table = operation.Table, Columns = operation.Columns,
                PrincipalSchema = operation.PrincipalSchema, PrincipalTable = operation.PrincipalTable, PrincipalColumns = operation.PrincipalColumns,
                OnDelete = operation.OnDelete == ReferentialAction.Restrict ? ReferentialAction.NoAction : operation.OnDelete,
            },
            model, builder);
    }

    // 一次只能執行一句,所以每筆資料各自成為一個指令
    protected override void Generate(InsertDataOperation operation, IModel? model, MigrationCommandListBuilder builder, bool terminate = true)
        => RunEach(GenerateModificationCommands(operation, model), (sql, command) => SqlGenerator.AppendInsertOperation(sql, command, 0, out _), builder);

    protected override void Generate(UpdateDataOperation operation, IModel? model, MigrationCommandListBuilder builder)
        => RunEach(GenerateModificationCommands(operation, model), (sql, command) => SqlGenerator.AppendUpdateOperation(sql, command, 0, out _), builder);

    protected override void Generate(DeleteDataOperation operation, IModel? model, MigrationCommandListBuilder builder)
        => RunEach(GenerateModificationCommands(operation, model), (sql, command) => SqlGenerator.AppendDeleteOperation(sql, command, 0, out _), builder);

    private void RunEach(
        IEnumerable<IReadOnlyModificationCommand> commands, Action<StringBuilder, IReadOnlyModificationCommand> append, MigrationCommandListBuilder builder)
    {
        foreach (var command in commands)
        {
            var sql = new StringBuilder();
            append(sql, command);
            Run(builder, sql.ToString().TrimEnd());
        }
    }
}
