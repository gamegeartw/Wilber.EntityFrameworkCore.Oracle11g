using Microsoft.EntityFrameworkCore.Query;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Microsoft.EntityFrameworkCore.Storage;

namespace Wilber.EntityFrameworkCore.Oracle11g.Query.Translators;

internal sealed class OracleMethodCallTranslatorProvider : RelationalMethodCallTranslatorProvider
{
    public OracleMethodCallTranslatorProvider(
        RelationalMethodCallTranslatorProviderDependencies dependencies, IRelationalTypeMappingSource typeMappingSource)
        : base(dependencies)
    {
        var sql = new OracleSqlBuilder(dependencies.SqlExpressionFactory, typeMappingSource);
        AddTranslators([new OracleStringTranslator(sql), new OracleDateTranslator(sql), new OracleMathTranslator(sql)]);
    }
}

internal sealed class OracleMemberTranslatorProvider : RelationalMemberTranslatorProvider
{
    public OracleMemberTranslatorProvider(
        RelationalMemberTranslatorProviderDependencies dependencies, IRelationalTypeMappingSource typeMappingSource)
        : base(dependencies)
    {
        var sql = new OracleSqlBuilder(dependencies.SqlExpressionFactory, typeMappingSource);
        AddTranslators([new OracleStringTranslator(sql), new OracleDateTranslator(sql)]);
    }
}

/// <summary>各翻譯器共用的小工具。</summary>
internal sealed class OracleSqlBuilder(ISqlExpressionFactory factory, IRelationalTypeMappingSource typeMappingSource)
{
    public ISqlExpressionFactory Factory { get; } = factory;

    public RelationalTypeMapping Mapping(Type type, string? storeType = null)
        => (storeType is null ? typeMappingSource.FindMapping(type) : typeMappingSource.FindMapping(type, storeType))!;

    /// <summary>參數是 null 時結果就是 null 的函式。</summary>
    public SqlExpression Function(string name, Type type, RelationalTypeMapping? mapping, params SqlExpression[] arguments)
        => Factory.Function(name, arguments, nullable: true, arguments.Select(_ => true), type, mapping ?? Mapping(type));

    /// <summary>參數不是 null,結果仍可能是 null 的函式(例如 TRIM 全空白的字串,Oracle 會回 NULL)。</summary>
    public SqlExpression FunctionMayReturnNull(string name, Type type, RelationalTypeMapping? mapping, params SqlExpression[] arguments)
        => Factory.Function(name, arguments, nullable: true, arguments.Select(_ => false), type, mapping ?? Mapping(type));

    public SqlExpression Int(int value) => Factory.Constant(value, Mapping(typeof(int)));

    /// <summary>不經過 Unicode 處理的固定文字,例如 TO_CHAR 的格式。</summary>
    public SqlExpression Text(string value) => Factory.Fragment($"'{value}'", typeof(string), Mapping(typeof(string)));

    /// <summary>不讓 EF Core 重新推斷型別的運算,日期加減時使用。</summary>
    public static SqlExpression Binary(
        System.Linq.Expressions.ExpressionType type, SqlExpression left, SqlExpression right, Type resultType, RelationalTypeMapping? mapping)
        => new SqlBinaryExpression(type, left, right, resultType, mapping);
}
