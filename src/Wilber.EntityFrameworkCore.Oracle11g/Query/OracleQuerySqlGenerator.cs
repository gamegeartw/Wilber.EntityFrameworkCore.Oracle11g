using System.Linq.Expressions;
using Wilber.EntityFrameworkCore.Oracle11g.Unsupported;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Microsoft.EntityFrameworkCore.Storage;

namespace Wilber.EntityFrameworkCore.Oracle11g.Query;

internal sealed class OracleQuerySqlGeneratorFactory(QuerySqlGeneratorDependencies dependencies) : IQuerySqlGeneratorFactory
{
    public QuerySqlGenerator Create() => new OracleQuerySqlGenerator(dependencies);
}

/// <summary>把 EF Core 的查詢樹寫成 11g 看得懂的 SQL。</summary>
internal sealed class OracleQuerySqlGenerator(QuerySqlGeneratorDependencies dependencies) : QuerySqlGenerator(dependencies)
{
    private bool _insideSelect;

    // Oracle 的資料表別名前面不能寫 AS
    protected override string AliasSeparator => " ";

    protected override void GeneratePseudoFromClause() => Sql.AppendLine().Append("FROM DUAL");

    /// <summary>
    ///     11g 沒有 OFFSET / FETCH,分頁要用 ROWNUM。ROWNUM 在排序之前就編好號,所以必須先排序、再包一層取筆數;
    ///     要跳過前幾筆時,還要再包一層,因為 ROWNUM 大於某個數的條件永遠不會成立。
    /// </summary>
    protected override Expression VisitSelect(SelectExpression select)
    {
        var isOutermost = !_insideSelect;
        _insideSelect = true;
        var isPaged = select.Limit is not null || select.Offset is not null;

        // 11g 的子查詢只看得到「上一層」的欄位;再往內包一層就會 ORA-00904,先擋下來並說明原因
        if (!isOutermost && (isPaged || select.Alias is not null) && OracleOuterReferenceFinder.HasOuterReference(select))
        {
            throw NotSupported.NestedCorrelation();
        }

        if (!isPaged)
        {
            if (!isOutermost && TryGenerateDistinctCount(select)) return select;
            return base.VisitSelect(select);
        }

        IDisposable? indent = null;
        if (select.Alias is not null)
        {
            Sql.AppendLine("(");
            indent = Sql.Indent();
        }

        var columns = PagedColumnNames(select);
        if (select.Offset is null)
        {
            Sql.Append("SELECT ").Append(string.Join(", ", columns)).AppendLine().AppendLine("FROM (");
            GeneratePageSource(select, columns);
            Sql.AppendLine(")").Append("WHERE ROWNUM <= ");
            Parenthesized(select.Limit!);
        }
        else
        {
            const string row = "\"ROW$\"";
            Sql.Append("SELECT ").Append(string.Join(", ", columns)).AppendLine().AppendLine("FROM (");
            using (Sql.Indent())
            {
                Sql.Append("SELECT ").Append(string.Join(", ", columns)).Append(", ROWNUM ").AppendLine(row).AppendLine("FROM (");
                GeneratePageSource(select, columns);
                Sql.Append(")");
                if (select.Limit is not null)
                {
                    Sql.AppendLine().Append("WHERE ROWNUM <= ");
                    GenerateOffset(select.Offset);
                    Sql.Append(" + ");
                    Parenthesized(select.Limit);
                }

                Sql.AppendLine();
            }

            Sql.AppendLine(")").Append("WHERE ").Append(row).Append(" > ");
            GenerateOffset(select.Offset);
            // 只有最外層需要保證順序;IN (...) 裡的子查詢寫 ORDER BY 會出現 ORA-00907
            if (isOutermost)
            {
                Sql.AppendLine().Append("ORDER BY ").Append(row);
            }
        }

        if (select.Alias is not null)
        {
            indent!.Dispose();
            Sql.AppendLine().Append(") ").Append(Dependencies.SqlGenerationHelper.DelimitIdentifier(select.Alias));
        }

        return select;
    }

    /// <summary>
    ///     「取第一筆的某個欄位」若照一般分頁包兩層,就看不到外層欄位。改用只需一層的寫法:
    ///     有排序時用 MAX(...) KEEP (DENSE_RANK FIRST ORDER BY ...),沒排序時直接用 ROWNUM。
    /// </summary>
    protected override Expression VisitScalarSubquery(ScalarSubqueryExpression scalarSubquery)
    {
        var select = scalarSubquery.Subquery;
        if (select is not { Limit: SqlConstantExpression { Value: 1 }, Offset: null, GroupBy.Count: 0, Having: null, Projection.Count: 1 })
        {
            return base.VisitScalarSubquery(scalarSubquery);
        }

        var orderings = select.Orderings.Where(o => o.Expression is not (SqlConstantExpression or SqlParameterExpression)).ToList();
        Sql.AppendLine("(");
        using (Sql.Indent())
        {
            Sql.Append(orderings.Count > 0 ? "SELECT MAX(" : "SELECT ");
            Visit(select.Projection[0].Expression);
            for (var i = 0; i < orderings.Count; i++)
            {
                Sql.Append(i == 0 ? ") KEEP (DENSE_RANK FIRST ORDER BY " : ", ");
                Visit(orderings[i]);
            }

            if (orderings.Count > 0) Sql.Append(")");
            GenerateFrom(select);
            if (select.Predicate is not null)
            {
                Sql.AppendLine().Append("WHERE ");
                if (orderings.Count == 0) Sql.Append("(");
                Visit(select.Predicate);
                if (orderings.Count == 0) Sql.Append(")");
            }

            if (orderings.Count == 0)
            {
                Sql.AppendLine().Append(select.Predicate is null ? "WHERE ROWNUM <= 1" : "AND ROWNUM <= 1");
            }
        }

        Sql.Append(")");
        return scalarSubquery;
    }

    /// <summary>
    ///     「去重複後計數」原本是 COUNT(*) 外包 SELECT DISTINCT,內層看不到外層欄位;改成一層的 COUNT(DISTINCT ...)。
    ///     COUNT(DISTINCT) 不算 null,但 C# 會把 null 算一種,所以另外加回來。
    /// </summary>
    private bool TryGenerateDistinctCount(SelectExpression select)
    {
        if (select is not
            {
                Alias: null, IsDistinct: false, Predicate: null, GroupBy.Count: 0, Having: null,
                Projection: [{ Expression: SqlFunctionExpression { Name: "COUNT", Arguments: [SqlFragmentExpression { Sql: "*" }] } }],
                Tables: [SelectExpression { IsDistinct: true, Limit: null, Offset: null, GroupBy.Count: 0, Having: null, Projection: [var item] } inner],
            }
            || !OracleOuterReferenceFinder.HasOuterReference(inner))
        {
            return false;
        }

        Sql.Append("SELECT COUNT(DISTINCT ");
        Visit(item.Expression);
        Sql.Append(") + COUNT(DISTINCT CASE WHEN ");
        Parenthesized(item.Expression);
        Sql.Append(" IS NULL THEN 1 END)");
        GenerateFrom(inner);
        if (inner.Predicate is not null)
        {
            Sql.AppendLine().Append("WHERE ");
            Visit(inner.Predicate);
        }

        return true;
    }

    protected override Expression VisitUnion(UnionExpression union) => base.VisitUnion(CheckCorrelation(union));

    protected override Expression VisitExcept(ExceptExpression except) => base.VisitExcept(CheckCorrelation(except));

    protected override Expression VisitIntersect(IntersectExpression intersect) => base.VisitIntersect(CheckCorrelation(intersect));

    private static T CheckCorrelation<T>(T set) where T : SetOperationBase
        => OracleOuterReferenceFinder.HasOuterReference(set) ? throw NotSupported.NestedCorrelation() : set;

    // Oracle 的差集叫 MINUS,不是 EXCEPT
    protected override void GenerateSetOperation(SetOperationBase setOperation)
    {
        if (setOperation is not ExceptExpression)
        {
            base.GenerateSetOperation(setOperation);
            return;
        }

        GenerateSetOperationOperand(setOperation, setOperation.Source1);
        Sql.AppendLine().AppendLine("MINUS");
        GenerateSetOperationOperand(setOperation, setOperation.Source2);
    }

    // C# 的 Skip(負數) 等於不跳過
    private void GenerateOffset(SqlExpression offset)
    {
        Sql.Append("GREATEST(");
        Visit(offset);
        Sql.Append(", 0)");
    }

    private string[] PagedColumnNames(SelectExpression select)
    {
        var used = new HashSet<string>();
        var names = select.Projection.Select((p, i) =>
        {
            var name = p.Alias == "" ? "c" + i : p.Alias;
            while (!used.Add(name)) name += "_" + i;
            return Dependencies.SqlGenerationHelper.DelimitIdentifier(name);
        }).ToArray();
        return names.Length == 0 ? ["\"c\""] : names;
    }

    private void GeneratePageSource(SelectExpression select, string[] columns)
    {
        using (Sql.Indent())
        {
            Sql.Append(select.IsDistinct ? "SELECT DISTINCT " : "SELECT ");
            for (var i = 0; i < columns.Length; i++)
            {
                if (i > 0) Sql.Append(", ");
                if (select.Projection.Count == 0) Sql.Append("1");
                else Visit(select.Projection[i].Expression);
                Sql.Append(" ").Append(columns[i]);
            }

            GenerateFrom(select);
            if (select.Predicate is not null)
            {
                Sql.AppendLine().Append("WHERE ");
                Visit(select.Predicate);
            }

            for (var i = 0; i < select.GroupBy.Count; i++)
            {
                if (i == 0) Sql.AppendLine();
                Sql.Append(i == 0 ? "GROUP BY " : ", ");
                Visit(select.GroupBy[i]);
            }

            if (select.Having is not null)
            {
                Sql.AppendLine().Append("HAVING ");
                Visit(select.Having);
            }

            GenerateOrderings(select);
            Sql.AppendLine();
        }
    }

    /// <summary>IN 清單最多 1000 筆(ORA-01795),超過就拆成好幾段。</summary>
    protected override void GenerateIn(InExpression inExpression, bool negated)
    {
        const int max = 1000;
        if (inExpression.Values is not { Count: > max } values)
        {
            base.GenerateIn(inExpression, negated);
            return;
        }

        Sql.Append("(");
        for (var i = 0; i < values.Count; i += max)
        {
            if (i > 0) Sql.Append(negated ? " AND " : " OR ");
            base.GenerateIn(inExpression.Update(inExpression.Item, [.. values.Skip(i).Take(max)]), negated);
        }

        Sql.Append(")");
    }

    protected override Expression VisitCrossApply(CrossApplyExpression crossApplyExpression) => throw NotSupported.Apply();

    protected override Expression VisitOuterApply(OuterApplyExpression outerApplyExpression) => throw NotSupported.Apply();

    protected override Expression VisitDelete(DeleteExpression deleteExpression)
    {
        _insideSelect = true;
        return base.VisitDelete(deleteExpression);
    }

    /// <summary>11g 沒有 UPDATE ... FROM;用到別張表時改用 MERGE,先算好新值,再依 ROWID 對回原本那一筆。</summary>
    protected override Expression VisitUpdate(UpdateExpression update)
    {
        _insideSelect = true;
        if (update.SelectExpression is not
            {
                Tables.Count: > 1, Offset: null, Limit: null, Having: null, Orderings: [], GroupBy: [], Projection: [], IsDistinct: false,
            } select)
        {
            return base.VisitUpdate(update);
        }

        Sql.Append("MERGE INTO ").Append(Dependencies.SqlGenerationHelper.DelimitIdentifier(update.Table.Name, update.Table.Schema)).AppendLine(" \"M$\"");
        Sql.AppendLine("USING (");
        using (Sql.Indent())
        {
            Sql.Append("SELECT ").Append(Dependencies.SqlGenerationHelper.DelimitIdentifier(update.Table.Alias)).Append(".ROWID \"R$\"");
            for (var i = 0; i < update.ColumnValueSetters.Count; i++)
            {
                Sql.Append(", ");
                Visit(update.ColumnValueSetters[i].Value);
                Sql.Append($" \"V${i}\"");
            }

            GenerateFrom(select);
            if (select.Predicate is not null)
            {
                Sql.AppendLine().Append("WHERE ");
                Visit(select.Predicate);
            }
        }

        Sql.AppendLine().AppendLine(") \"S$\"").AppendLine("ON (\"M$\".ROWID = \"S$\".\"R$\")").Append("WHEN MATCHED THEN UPDATE SET ");
        Sql.Append(string.Join(", ", update.ColumnValueSetters.Select((setter, i) =>
            $"\"M$\".{Dependencies.SqlGenerationHelper.DelimitIdentifier(setter.Column.Name)} = \"S$\".\"V${i}\"")));
        return update;
    }

    protected override Expression VisitOrdering(OrderingExpression ordering)
    {
        var isConstant = ordering.Expression is SqlConstantExpression or SqlParameterExpression;
        if (isConstant)
        {
            Sql.Append("(SELECT 1 FROM DUAL)");
        }
        else
        {
            Visit(ordering.Expression);
        }

        if (!ordering.IsAscending)
        {
            Sql.Append(" DESC");
        }

        // C# 把 null 當最小值,Oracle 卻當最大值;不寫清楚順序就會不同
        if (!isConstant && ordering.Expression is not ColumnExpression { IsNullable: false })
        {
            Sql.Append(ordering.IsAscending ? " NULLS FIRST" : " NULLS LAST");
        }

        return ordering;
    }

    protected override Expression VisitSqlBinary(SqlBinaryExpression binary)
    {
        switch (binary.OperatorType)
        {
            // C# 整數相除會捨去小數,Oracle 不會
            case ExpressionType.Divide when IsInteger(binary.Type):
                Sql.Append("TRUNC(");
                base.VisitSqlBinary(binary);
                Sql.Append(")");
                return binary;

            case ExpressionType.Modulo:
                Function("MOD", binary);
                return binary;

            case ExpressionType.And:
                Function("BITAND", binary);
                return binary;

            // Oracle 只有 BITAND,其他位元運算用等價的算式:a|b = a+b-(a&b)、a^b = a+b-2(a&b)
            case ExpressionType.Or:
            case ExpressionType.ExclusiveOr:
                Sql.Append("(");
                Parenthesized(binary.Left);
                Sql.Append(" + ");
                Parenthesized(binary.Right);
                Sql.Append(binary.OperatorType == ExpressionType.Or ? " - " : " - 2 * ");
                Function("BITAND", binary);
                Sql.Append(")");
                return binary;

            default:
                return base.VisitSqlBinary(binary);
        }
    }

    protected override Expression VisitSqlUnary(SqlUnaryExpression unary)
    {
        switch (unary.OperatorType)
        {
            case ExpressionType.OnesComplement:
            case ExpressionType.Not when unary.Type != typeof(bool):
                Sql.Append("(-1 - ");
                Parenthesized(unary.Operand);
                Sql.Append(")");
                return unary;

            // 一律加括號,避免 -(-1) 變成 --1,也就是 SQL 註解
            case ExpressionType.Negate:
                Sql.Append("(-");
                Parenthesized(unary.Operand);
                Sql.Append(")");
                return unary;

            // C# 轉整數是捨去小數,Oracle 的 CAST 是四捨五入
            case ExpressionType.Convert when IsInteger(unary.Type) && IsFractional(unary.Operand.Type):
                Sql.Append("CAST(TRUNC(");
                Visit(unary.Operand);
                Sql.Append($") AS {unary.TypeMapping!.StoreType})");
                return unary;

            // C# 把 double 轉 decimal 時取 15 位有效數字(float 取 7 位),0.1 才會是 0.1 而不是 0.10000000000000001
            case ExpressionType.Convert when Unwrap(unary.Type) == typeof(decimal) && Unwrap(unary.Operand.Type) != typeof(decimal)
                && IsFractional(unary.Operand.Type):
                var format = Unwrap(unary.Operand.Type) == typeof(double) ? "'9.99999999999999EEEE'" : "'9.999999EEEE'";
                Sql.Append("TO_NUMBER(TO_CHAR(");
                Visit(unary.Operand);
                Sql.Append($", {format}), {format})");
                return unary;

            // CAST 成 NVARCHAR2(2000) 會佔滿長度上限,之後一相接就 ORA-01489
            case ExpressionType.Convert when unary.Type == typeof(string) && unary.Operand.Type != typeof(string):
                if (!IsInteger(unary.Operand.Type)) throw NotSupported.ToText();
                Sql.Append(unary.TypeMapping!.IsUnicode ? "TO_NCHAR(" : "TO_CHAR(");
                Visit(unary.Operand);
                Sql.Append(")");
                return unary;

            // 不指定小數位數,避免轉型時被四捨五入到預設的 2 位
            case ExpressionType.Convert when Unwrap(unary.Type) == typeof(decimal):
                Sql.Append("CAST(");
                Visit(unary.Operand);
                Sql.Append(" AS NUMBER)");
                return unary;

            default:
                return base.VisitSqlUnary(unary);
        }
    }

    protected override Expression VisitSqlConstant(SqlConstantExpression constant)
    {
        // 負數加括號,避免 x - -1 之類的寫法連成註解
        var literal = constant.TypeMapping!.GenerateSqlLiteral(constant.Value);
        Sql.Append(literal.StartsWith('-') ? $"({literal})" : literal, constant.IsSensitive);
        return constant;
    }

    private void Function(string name, SqlBinaryExpression binary)
    {
        Sql.Append(name).Append("(");
        Visit(binary.Left);
        Sql.Append(", ");
        Visit(binary.Right);
        Sql.Append(")");
    }

    private void Parenthesized(SqlExpression expression)
    {
        var simple = expression is ColumnExpression or SqlConstantExpression or SqlParameterExpression;
        if (!simple) Sql.Append("(");
        Visit(expression);
        if (!simple) Sql.Append(")");
    }

    private static Type Unwrap(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsEnum ? Enum.GetUnderlyingType(type) : type;
    }

    private static bool IsInteger(Type type)
        => Type.GetTypeCode(Unwrap(type)) is >= TypeCode.SByte and <= TypeCode.UInt64;

    private static bool IsFractional(Type type)
        => Type.GetTypeCode(Unwrap(type)) is TypeCode.Decimal or TypeCode.Double or TypeCode.Single;
}
