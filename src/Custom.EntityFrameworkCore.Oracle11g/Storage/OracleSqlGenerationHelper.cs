using System.Text;
using Microsoft.EntityFrameworkCore.Storage;

namespace Custom.EntityFrameworkCore.Oracle11g.Storage;

internal sealed class OracleSqlGenerationHelper(RelationalSqlGenerationHelperDependencies dependencies)
    : RelationalSqlGenerationHelper(dependencies)
{
    // 透過驅動執行單一 SQL 時,結尾有分號會出現 ORA-00911
    public override string StatementTerminator => "";

    // 匯出腳本用:Oracle 不需要(也沒有)開始交易的指令,單獨一行的 / 讓 SQL*Plus 執行上一句
    public override string StartTransactionStatement => "";

    public override string CommitTransactionStatement => "COMMIT\n/";

    public override string GenerateParameterName(string name) => OracleNaming.ToParameterName(name);

    public override void GenerateParameterName(StringBuilder builder, string name) => builder.Append(GenerateParameterName(name));

    public override string GenerateParameterNamePlaceholder(string name) => ":" + OracleNaming.ToParameterName(name);

    public override void GenerateParameterNamePlaceholder(StringBuilder builder, string name)
        => builder.Append(GenerateParameterNamePlaceholder(name));

    public override string DelimitIdentifier(string identifier) => $"\"{OracleNaming.ToIdentifier(identifier)}\"";

    public override void DelimitIdentifier(StringBuilder builder, string identifier) => builder.Append(DelimitIdentifier(identifier));
}
