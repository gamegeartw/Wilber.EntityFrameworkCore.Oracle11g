using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Microsoft.EntityFrameworkCore.Storage;

namespace Custom.EntityFrameworkCore.Oracle11g.Query;

/// <summary>
///     CASE、COALESCE、UNION 不允許 VARCHAR2 與 NVARCHAR2 混用(ORA-12704)。
///     混用時把 VARCHAR2 那邊用 TO_NCHAR 轉成 NVARCHAR2,中文也不會遺失。
/// </summary>
internal sealed class OracleCharacterSetNormalizer(RelationalTypeMapping unicodeMapping) : ExpressionVisitor
{
    protected override Expression VisitExtension(Expression node)
    {
        node = base.VisitExtension(node);
        switch (node)
        {
            case CaseExpression @case when @case.Type == typeof(string):
            {
                var results = Normalize([.. @case.WhenClauses.Select(w => w.Result), @case.ElseResult]);
                return @case.Update(
                    @case.Operand, [.. @case.WhenClauses.Select((w, i) => new CaseWhenClause(w.Test, results[i]!))], results[^1]);
            }

            case SqlFunctionExpression { Name: "COALESCE", Arguments: { } arguments } coalesce when coalesce.Type == typeof(string):
                return coalesce.Update(coalesce.Instance, Normalize([.. arguments])!);

            case SetOperationBase set:
            {
                var left = set.Source1.Projection.ToArray();
                var right = set.Source2.Projection.ToArray();
                for (var i = 0; i < left.Length; i++)
                {
                    if (left[i].Expression.Type == typeof(string) && right[i].Expression.Type == typeof(string))
                    {
                        var pair = Normalize([left[i].Expression, right[i].Expression]);
                        left[i] = left[i].Update(pair[0]!);
                        right[i] = right[i].Update(pair[1]!);
                    }
                }

                return set.Update(WithProjection(set.Source1, left), WithProjection(set.Source2, right));
            }

            default:
                return node;
        }
    }

    private SqlExpression?[] Normalize(SqlExpression?[] expressions)
    {
        var values = expressions.Where(e => e is not (null or SqlConstantExpression { Value: null })).ToList();
        if (values.All(e => IsUnicode(e!)) || !values.Any(e => IsUnicode(e!)))
        {
            return expressions;
        }

        return [.. expressions.Select(e => e is null or SqlConstantExpression { Value: null } || IsUnicode(e) ? e : ToUnicode(e))];
    }

    private SqlExpression ToUnicode(SqlExpression expression)
        => new SqlFunctionExpression("TO_NCHAR", [expression], nullable: true, [true], typeof(string), unicodeMapping);

    /// <summary>看運算結果實際的型別:只要有一個成員是 NVARCHAR2,結果就是 NVARCHAR2。</summary>
    private static bool IsUnicode(SqlExpression expression)
        => expression switch
        {
            SqlFunctionExpression { Name: "CONCAT" or "COALESCE", Arguments: { } arguments } => arguments.Any(IsUnicode),
            CaseExpression @case => @case.WhenClauses.Any(w => IsUnicode(w.Result)) || @case.ElseResult is not null && IsUnicode(@case.ElseResult),
            _ => expression.TypeMapping?.IsUnicode == true,
        };

    private static SelectExpression WithProjection(SelectExpression select, ProjectionExpression[] projection)
        => select.Update(
            select.Tables, select.Predicate, select.GroupBy, select.Having, projection, select.Orderings, select.Offset, select.Limit);
}

/// <summary>找出子查詢有沒有用到外層的資料表。EF Core 保證整個查詢的別名不重複。</summary>
internal sealed class OracleOuterReferenceFinder : ExpressionVisitor
{
    private readonly HashSet<string> _declared = [];
    private readonly HashSet<string> _used = [];

    public static bool HasOuterReference(TableExpressionBase table)
    {
        var finder = new OracleOuterReferenceFinder();
        finder.Visit(table);
        finder._used.ExceptWith(finder._declared);
        return finder._used.Count > 0;
    }

    protected override Expression VisitExtension(Expression node)
    {
        switch (node)
        {
            case ColumnExpression column: _used.Add(column.TableAlias); break;
            case TableExpressionBase { Alias: { } alias }: _declared.Add(alias); break;
        }

        return base.VisitExtension(node);
    }
}
