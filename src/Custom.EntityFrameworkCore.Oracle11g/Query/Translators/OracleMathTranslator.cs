using System.Globalization;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Microsoft.EntityFrameworkCore.Storage;

namespace Custom.EntityFrameworkCore.Oracle11g.Query.Translators;

internal sealed class OracleMathTranslator(OracleSqlBuilder sql) : IMethodCallTranslator
{
    private static readonly Dictionary<string, string> Functions = new()
    {
        [nameof(Math.Abs)] = "ABS", [nameof(Math.Ceiling)] = "CEIL", [nameof(Math.Floor)] = "FLOOR", [nameof(Math.Sqrt)] = "SQRT",
        [nameof(Math.Exp)] = "EXP", [nameof(Math.Pow)] = "POWER", [nameof(Math.Sin)] = "SIN", [nameof(Math.Cos)] = "COS",
        [nameof(Math.Tan)] = "TAN", [nameof(Math.Asin)] = "ASIN", [nameof(Math.Acos)] = "ACOS", [nameof(Math.Atan)] = "ATAN",
        [nameof(Math.Atan2)] = "ATAN2", [nameof(Math.Max)] = "GREATEST", [nameof(Math.Min)] = "LEAST", [nameof(Math.Sign)] = "SIGN",
    };

    private readonly ISqlExpressionFactory _factory = sql.Factory;

    public SqlExpression? Translate(
        SqlExpression? instance, MethodInfo method, IReadOnlyList<SqlExpression> arguments, IDiagnosticsLogger<DbLoggerCategory.Query> logger)
    {
        if (method.DeclaringType != typeof(Math))
        {
            return null;
        }

        var type = method.ReturnType;
        var mapping = ExpressionExtensions.InferTypeMapping(arguments) ?? sql.Mapping(type);
        var typed = arguments.Select(a => a.Type == arguments[0].Type ? _factory.ApplyTypeMapping(a, mapping) : _factory.ApplyDefaultTypeMapping(a))
            .ToArray();
        var resultMapping = type == arguments[0].Type ? mapping : sql.Mapping(type);

        return method.Name switch
        {
            nameof(Math.Round) => Round(type, resultMapping, arguments, typed[0]),
            nameof(Math.Truncate) => Function("TRUNC", typed[0], sql.Int(0)),
            nameof(Math.Log) when arguments.Count == 1 => Function("LN", typed[0]),
            nameof(Math.Log10) => Function("LOG", sql.Int(10), typed[0]),
            _ => Functions.TryGetValue(method.Name, out var name) ? Function(name, typed) : null,
        };

        SqlExpression Function(string name, params SqlExpression[] args) => sql.Function(name, type, resultMapping, args);
    }

    private SqlExpression? Round(Type type, RelationalTypeMapping mapping, IReadOnlyList<SqlExpression> arguments, SqlExpression value)
    {
        var digits = 0;
        var mode = MidpointRounding.ToEven;
        foreach (var argument in arguments.Skip(1))
        {
            switch (argument)
            {
                case SqlConstantExpression { Value: int constant }: digits = constant; break;
                case SqlConstantExpression { Value: MidpointRounding constant }: mode = constant; break;
                default: return null; // 位數不是固定值就不翻譯,避免猜錯
            }
        }

        // 位數一定要寫:ROUND(BINARY_DOUBLE) 不寫位數時,Oracle 會改用另一種進位規則
        if (mode == MidpointRounding.AwayFromZero)
        {
            return sql.Function("ROUND", type, mapping, value, sql.Int(digits));
        }

        if (mode != MidpointRounding.ToEven)
        {
            return null;
        }

        // C# 預設「五成雙」(2.5 → 2、3.5 → 4),Oracle 的 ROUND 是「五進一」,所以剛好一半時要另外算
        var scale = Number(Math.Pow(10, digits));
        var scaled = digits == 0 ? value : _factory.Multiply(value, scale, mapping);
        var half = _factory.Equal(
            sql.Function("ABS", type, mapping, _factory.Subtract(scaled, sql.Function("TRUNC", type, mapping, scaled, sql.Int(0)), mapping)),
            Number(0.5));
        var even = _factory.Multiply(
            sql.Function("ROUND", type, mapping, _factory.Divide(scaled, Number(2), mapping), sql.Int(0)), Number(2), mapping);
        var rounded = _factory.Case([new CaseWhenClause(half, even)], sql.Function("ROUND", type, mapping, scaled, sql.Int(0)));
        return digits == 0 ? rounded : _factory.Divide(rounded, scale, mapping);

        SqlExpression Number(double number) => _factory.Constant(Convert.ChangeType(number, type, CultureInfo.InvariantCulture), mapping);
    }
}
