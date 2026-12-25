using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Microsoft.EntityFrameworkCore.Storage;

namespace Wilber.EntityFrameworkCore.Oracle11g.Query.Translators;

internal sealed class OracleStringTranslator(OracleSqlBuilder sql) : IMethodCallTranslator, IMemberTranslator
{
    private const string AsciiWhiteSpace = " \t\n\v\f\r";
    private const string UnicodeWhiteSpace = AsciiWhiteSpace + "\u0085\u00A0\u3000"; // 含中文全形空白

    private readonly ISqlExpressionFactory _factory = sql.Factory;

    public SqlExpression? Translate(
        SqlExpression? instance, MemberInfo member, Type returnType, IDiagnosticsLogger<DbLoggerCategory.Query> logger)
    {
        if (instance is null || member.DeclaringType != typeof(string) || member.Name != nameof(string.Length))
        {
            return null;
        }

        var length = sql.Function("LENGTH", typeof(int), null, instance);

        // 運算後變成空字串時,Oracle 會得到 NULL,長度要算 0;單純的欄位則維持 null
        return instance is ColumnExpression ? length : _factory.Coalesce(length, sql.Int(0));
    }

    public SqlExpression? Translate(
        SqlExpression? instance, MethodInfo method, IReadOnlyList<SqlExpression> arguments, IDiagnosticsLogger<DbLoggerCategory.Query> logger)
    {
        if (method.Name == nameof(ToString) && arguments.Count == 0 && instance is not null)
        {
            return ToText(instance);
        }

        if (method.DeclaringType != typeof(string))
        {
            return null;
        }

        if (instance is null)
        {
            return method.Name == nameof(string.IsNullOrWhiteSpace) ? _factory.IsNull(Trim(Typed(arguments[0]))) : null;
        }

        // char 常數當成一個字的字串;StringComparison 等其他參數不支援
        var texts = new List<SqlExpression>();
        foreach (var argument in arguments)
        {
            var converted = argument is SqlConstantExpression { Value: char c } ? _factory.Constant(c.ToString()) : argument;
            if (converted.Type != typeof(string) && converted.Type != typeof(int))
            {
                return null;
            }

            texts.Add(converted);
        }

        var mapping = PlainMapping(ExpressionExtensions.InferTypeMapping([instance, .. texts.Where(t => t.Type == typeof(string))]));
        instance = instance.TypeMapping is null ? _factory.ApplyTypeMapping(instance, mapping) : instance;
        for (var i = 0; i < texts.Count; i++)
        {
            texts[i] = texts[i].Type == typeof(string)
                ? _factory.ApplyTypeMapping(texts[i], mapping)
                : _factory.ApplyDefaultTypeMapping(texts[i]);
        }

        var argumentTypes = string.Join(",", texts.Select(t => t.Type == typeof(string) ? "s" : "i"));
        return (method.Name, argumentTypes) switch
        {
            (nameof(string.Contains), "s") => Like(instance, "%", texts[0], "%", mapping),
            (nameof(string.StartsWith), "s") => Like(instance, "", texts[0], "%", mapping),
            (nameof(string.EndsWith), "s") => Like(instance, "%", texts[0], "", mapping),
            (nameof(string.ToUpper) or nameof(string.ToUpperInvariant), "") => sql.Function("UPPER", typeof(string), mapping, instance),
            (nameof(string.ToLower) or nameof(string.ToLowerInvariant), "") => sql.Function("LOWER", typeof(string), mapping, instance),
            (nameof(string.Trim), "") => Trim(instance),
            (nameof(string.TrimStart), "") => TrimSide("LTRIM", instance),
            (nameof(string.TrimEnd), "") => TrimSide("RTRIM", instance),
            (nameof(string.Substring), "i") =>
                sql.FunctionMayReturnNull("SUBSTR", typeof(string), mapping, instance, _factory.Add(texts[0], sql.Int(1))),
            (nameof(string.Substring), "i,i") =>
                sql.FunctionMayReturnNull("SUBSTR", typeof(string), mapping, instance, _factory.Add(texts[0], sql.Int(1)), texts[1]),
            (nameof(string.Replace), "s,s") => sql.FunctionMayReturnNull("REPLACE", typeof(string), mapping, instance, texts[0], texts[1]),
            (nameof(string.IndexOf), "s") => IndexOf(instance, texts[0], sql.Int(0)),
            (nameof(string.IndexOf), "s,i") => IndexOf(instance, texts[0], texts[1]),
            _ => null,
        };
    }

    private SqlExpression Like(SqlExpression instance, string prefix, SqlExpression text, string suffix, RelationalTypeMapping mapping)
    {
        SqlExpression pattern;
        if (text is SqlConstantExpression { Value: string value })
        {
            pattern = _factory.Constant(prefix + value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + suffix, mapping);
        }
        else
        {
            pattern = text;
            foreach (var special in new[] { "\\", "%", "_" })
            {
                pattern = sql.FunctionMayReturnNull(
                    "REPLACE", typeof(string), mapping, pattern, _factory.Constant(special, mapping), _factory.Constant("\\" + special, mapping));
            }

            if (prefix != "") pattern = _factory.Add(_factory.Constant(prefix, mapping), pattern, mapping);
            if (suffix != "") pattern = _factory.Add(pattern, _factory.Constant(suffix, mapping), mapping);
        }

        return _factory.Like(instance, pattern, _factory.Constant("\\", mapping));
    }

    private SqlExpression IndexOf(SqlExpression instance, SqlExpression text, SqlExpression start)
        => _factory.Case(
            // C# 找空字串會回傳起始位置
            [new CaseWhenClause(_factory.IsNull(text), start)],
            _factory.Subtract(sql.Function("INSTR", typeof(int), null, instance, text, _factory.Add(start, sql.Int(1))), sql.Int(1)));

    private SqlExpression Typed(SqlExpression expression) => _factory.ApplyDefaultTypeMapping(expression);

    private SqlExpression Trim(SqlExpression instance) => TrimSide("LTRIM", TrimSide("RTRIM", instance));

    private SqlExpression TrimSide(string function, SqlExpression instance)
    {
        var mapping = PlainMapping(instance.TypeMapping);
        // VARCHAR2 的資料庫編碼可能存不下特殊空白,會被換成問號而誤刪資料,所以只處理一般空白
        var whiteSpace = mapping.IsUnicode ? UnicodeWhiteSpace : AsciiWhiteSpace;
        return sql.FunctionMayReturnNull(function, typeof(string), mapping, instance, _factory.Constant(whiteSpace, mapping));
    }

    private SqlExpression? ToText(SqlExpression instance)
    {
        if (instance.Type == typeof(string))
        {
            return instance;
        }

        // 只處理整數;小數與日期的文字格式和 C# 不同,交給 EF Core 在 C# 端處理或報錯
        return Type.GetTypeCode(instance.Type) is >= TypeCode.SByte and <= TypeCode.UInt64
            && !instance.Type.IsEnum && instance.TypeMapping?.Converter is null
            ? _factory.Convert(instance, typeof(string), sql.Mapping(typeof(string), "NVARCHAR2(40)"))
            : null;
    }

    /// <summary>CHAR 會補空白、LOB 不能當一般參數,運算時一律改用可變長度字串。</summary>
    private RelationalTypeMapping PlainMapping(RelationalTypeMapping? mapping)
        => mapping is null || mapping.Converter is not null ? sql.Mapping(typeof(string))
            : mapping.IsUnicode ? sql.Mapping(typeof(string), "NVARCHAR2(2000)")
            : sql.Mapping(typeof(string), "VARCHAR2(4000)");
}
