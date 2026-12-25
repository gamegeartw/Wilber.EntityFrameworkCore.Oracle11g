using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;

namespace Wilber.EntityFrameworkCore.Oracle11g.Query;

internal sealed class OracleQueryTranslationPostprocessorFactory(
    QueryTranslationPostprocessorDependencies dependencies,
    RelationalQueryTranslationPostprocessorDependencies relationalDependencies)
    : IQueryTranslationPostprocessorFactory
{
    public QueryTranslationPostprocessor Create(QueryCompilationContext context)
        => new OracleQueryTranslationPostprocessor(dependencies, relationalDependencies, (RelationalQueryCompilationContext)context);
}

internal sealed class OracleQueryTranslationPostprocessor(
    QueryTranslationPostprocessorDependencies dependencies,
    RelationalQueryTranslationPostprocessorDependencies relationalDependencies,
    RelationalQueryCompilationContext context)
    : RelationalQueryTranslationPostprocessor(dependencies, relationalDependencies, context)
{
    public override Expression Process(Expression query)
        => new EmptyStringConverter(RelationalQueryCompilationContext).Visit(base.Process(query));

    /// <summary>
    ///     Oracle 的空字串就是 NULL,所以把 SQL 裡的 '' 換成 NULL,EF Core 才會產生正確的 IS NULL / IS NOT NULL。
    ///     參數要等執行時才知道是不是空字串,因此另外登記一個「空字串換成 null」的參數;
    ///     原本的參數保留不動,因為 C# 端的輸出可能還會用到它。
    /// </summary>
    private sealed class EmptyStringConverter(RelationalQueryCompilationContext context) : ExpressionVisitor
    {
        protected override Expression VisitExtension(Expression node)
        {
            switch (node)
            {
                case ShapedQueryExpression shaped:
                    var shaper = new ParameterProjectionReader((SelectExpression)shaped.QueryExpression).Visit(shaped.ShaperExpression);
                    return shaped.UpdateShaperExpression(shaper).UpdateQueryExpression(Visit(shaped.QueryExpression));

                case SqlConstantExpression { Value: "", TypeMapping: { Converter: null } mapping } constant:
                    return new SqlConstantExpression(null, constant.Type, mapping);

                case SqlParameterExpression parameter
                    when parameter.Type == typeof(string) && parameter.TypeMapping?.Converter is null
                    || typeof(IEnumerable<string>).IsAssignableFrom(parameter.Type)
                    && parameter.TypeMapping?.ElementTypeMapping?.Converter is null:
                {
                    // EF Core 用 Name 查參數值,所以 Name 與 InvariantName 必須相同
                    var name = parameter.InvariantName + "_orNull";
                    context.RegisterRuntimeParameter(
                        name,
                        Expression.Lambda(
                            Expression.Call(
                                ((Func<QueryContext, string, object?>)EmptyToNull).Method,
                                QueryCompilationContext.QueryContextParameter,
                                Expression.Constant(parameter.InvariantName)),
                            QueryCompilationContext.QueryContextParameter));
                    return new SqlParameterExpression(
                        name, name, parameter.Type, nullable: true, parameter.TranslationMode, parameter.TypeMapping);
                }

                default:
                    return base.VisitExtension(node);
            }
        }
    }

    /// <summary>
    ///     直接輸出字串參數(例如 Select(x => new { x.Id, Tag = tag }))時,空字串繞經 Oracle 會變成 null,
    ///     所以改成直接取 C# 端的原始值。
    /// </summary>
    private sealed class ParameterProjectionReader(SelectExpression select) : ExpressionVisitor
    {
        protected override Expression VisitExtension(Expression node)
            => node is ProjectionBindingExpression binding
                && (binding.Index ?? (select.GetProjection(binding) as ConstantExpression)?.Value) is int index
                && select.Projection[index].Expression is SqlParameterExpression { TypeMapping.Converter: null } parameter
                && parameter.Type == typeof(string)
                    ? Expression.Convert(
                        Expression.Call(
                            ((Func<QueryContext, string, object?>)OriginalValue).Method,
                            QueryCompilationContext.QueryContextParameter,
                            Expression.Constant(parameter.InvariantName)),
                        node.Type)
                    : base.VisitExtension(node);
    }

    private static object? OriginalValue(QueryContext context, string name) => context.Parameters[name];

    private static object? EmptyToNull(QueryContext context, string name)
        => context.Parameters[name] switch
        {
            "" => null,
            IEnumerable<string?> list when list.Contains("") => list.Select(x => x == "" ? null : x).ToList(),
            var value => value,
        };
}
