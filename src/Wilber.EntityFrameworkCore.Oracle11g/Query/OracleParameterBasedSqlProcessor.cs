using System.Collections;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Microsoft.EntityFrameworkCore.Storage;

namespace Wilber.EntityFrameworkCore.Oracle11g.Query;

internal sealed class OracleParameterBasedSqlProcessorFactory(RelationalParameterBasedSqlProcessorDependencies dependencies)
    : IRelationalParameterBasedSqlProcessorFactory
{
    public RelationalParameterBasedSqlProcessor Create(RelationalParameterBasedSqlProcessorParameters parameters)
        => new OracleParameterBasedSqlProcessor(dependencies, parameters);
}

internal sealed class OracleParameterBasedSqlProcessor(
    RelationalParameterBasedSqlProcessorDependencies dependencies,
    RelationalParameterBasedSqlProcessorParameters parameters)
    : RelationalParameterBasedSqlProcessor(dependencies, parameters)
{
    public override Expression Process(Expression queryExpression, ParametersCacheDecorator parametersDecorator)
    {
        var expression = base.Process(queryExpression, parametersDecorator);
        expression = new OracleBooleanConverter(Dependencies.SqlExpressionFactory).Visit(expression);
        return new OracleCharacterSetNormalizer(Dependencies.TypeMappingSource.FindMapping(typeof(string))!).Visit(expression);
    }

    protected override Expression ProcessSqlNullability(Expression queryExpression, ParametersCacheDecorator decorator)
        => new OracleSqlNullabilityProcessor(Dependencies, Parameters).Process(queryExpression, decorator);
}

internal sealed class OracleSqlNullabilityProcessor(
    RelationalParameterBasedSqlProcessorDependencies dependencies,
    RelationalParameterBasedSqlProcessorParameters parameters)
    : SqlNullabilityProcessor(dependencies, parameters)
{
    private bool _listHasNull;

    protected override SqlExpression VisitIn(InExpression inExpression, bool allowOptimizedExpansion, out bool nullable)
    {
        // EF Core 會用清單的最後一個值補滿固定數量的參數;最後一個值若是 null,就變成 NOT IN (..., NULL),一筆都查不到。
        // 清單含 null 時不要補。
        var outer = _listHasNull;
        _listHasNull = inExpression.ValuesParameter is { } list
            && ParametersDecorator.GetAndDisableCaching()[list.Name] is IEnumerable values
            && values.Cast<object?>().Contains(null);
        try
        {
            return base.VisitIn(inExpression, allowOptimizedExpansion, out nullable);
        }
        finally
        {
            _listHasNull = outer;
        }
    }

    protected override int CalculateParameterBucketSize(int count, RelationalTypeMapping elementTypeMapping)
        => _listHasNull ? 1 : base.CalculateParameterBucketSize(count, elementTypeMapping);

    protected override SqlExpression VisitSqlBinary(SqlBinaryExpression binary, bool allowOptimizedExpansion, out bool nullable)
    {
        if (binary.OperatorType != ExpressionType.Add || binary.Type != typeof(string))
        {
            return base.VisitSqlBinary(binary, allowOptimizedExpansion, out nullable);
        }

        // Oracle 相接時會自動略過 NULL,只有兩邊都是 NULL 結果才是 NULL。
        // 用 CONCAT 而不是 ||,因為 EF Core 會把「(a || b) IS NULL」誤拆成「a IS NULL OR b IS NULL」。
        var left = Visit(binary.Left, out var leftNullable);
        var right = Visit(binary.Right, out var rightNullable);
        nullable = leftNullable && rightNullable;
        return new SqlFunctionExpression("CONCAT", [left, right], nullable: true, [false, false], typeof(string), binary.TypeMapping);
    }
}
