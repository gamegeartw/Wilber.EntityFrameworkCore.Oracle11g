using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;

namespace Custom.EntityFrameworkCore.Oracle11g.Query.Translators;

internal sealed class OracleDateTranslator(OracleSqlBuilder sql) : IMethodCallTranslator, IMemberTranslator
{
    private readonly ISqlExpressionFactory _factory = sql.Factory;

    private static bool IsDate(Type? type) => type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(DateOnly);

    public SqlExpression? Translate(
        SqlExpression? instance, MemberInfo member, Type returnType, IDiagnosticsLogger<DbLoggerCategory.Query> logger)
    {
        if (!IsDate(member.DeclaringType))
        {
            return null;
        }

        if (instance is null)
        {
            return (member.DeclaringType!.Name, member.Name) switch
            {
                // LOCALTIMESTAMP 用的是連線端時區,和 C# 的 DateTime.Now 一致;SYSDATE 則是資料庫主機的時區
                (nameof(DateTime), nameof(DateTime.Now)) => Now("LOCALTIMESTAMP(6)", typeof(DateTime)),
                (nameof(DateTime), nameof(DateTime.UtcNow)) => Now("SYS_EXTRACT_UTC(SYSTIMESTAMP)", typeof(DateTime)),
                (nameof(DateTime), nameof(DateTime.Today)) => Now("TRUNC(LOCALTIMESTAMP)", typeof(DateTime), "DATE"),
                (nameof(DateTimeOffset), nameof(DateTimeOffset.Now)) => Now("CURRENT_TIMESTAMP(6)", typeof(DateTimeOffset)),
                _ => null,
            };
        }

        return member.Name switch
        {
            nameof(DateTime.Year) => Part(instance, "YYYY"),
            nameof(DateTime.Month) => Part(instance, "MM"),
            nameof(DateTime.Day) => Part(instance, "DD"),
            nameof(DateTime.Hour) => Part(instance, "HH24"),
            nameof(DateTime.Minute) => Part(instance, "MI"),
            nameof(DateTime.Second) => Part(instance, "SS"),
            nameof(DateTime.DayOfYear) => Part(instance, "DDD"),
            // DATE 沒有毫秒,硬取會出現 ORA-01821
            nameof(DateTime.Millisecond) => IsOracleDate(instance) ? sql.Int(0) : Part(instance, "FF3"),
            // 用儒略日計算,不受資料庫地區設定影響;星期日是 0
            nameof(DateTime.DayOfWeek) => _factory.Convert(
                _factory.Modulo(_factory.Add(Part(instance, "J"), sql.Int(1)), sql.Int(7)), typeof(DayOfWeek), sql.Mapping(typeof(DayOfWeek))),
            nameof(DateTime.Date) => Truncate(instance),
            _ => null,
        };
    }

    public SqlExpression? Translate(
        SqlExpression? instance, MethodInfo method, IReadOnlyList<SqlExpression> arguments, IDiagnosticsLogger<DbLoggerCategory.Query> logger)
    {
        if (instance is null || !IsDate(method.DeclaringType) || arguments.Count != 1)
        {
            return null;
        }

        instance = _factory.ApplyDefaultTypeMapping(instance);
        var amount = _factory.ApplyDefaultTypeMapping(arguments[0]);
        return method.Name switch
        {
            nameof(DateTime.AddYears) => AddMonths(instance, _factory.Multiply(amount, sql.Int(12))),
            nameof(DateTime.AddMonths) => AddMonths(instance, amount),
            nameof(DateTime.AddDays) => AddInterval(instance, amount, "DAY"),
            nameof(DateTime.AddHours) => AddInterval(instance, amount, "HOUR"),
            nameof(DateTime.AddMinutes) => AddInterval(instance, amount, "MINUTE"),
            nameof(DateTime.AddSeconds) => AddInterval(instance, amount, "SECOND"),
            _ => null,
        };
    }

    private SqlExpression Now(string expression, Type type, string? storeType = null)
        => _factory.Fragment(expression, type, sql.Mapping(type, storeType));

    private SqlExpression Part(SqlExpression instance, string format)
        => sql.Function("TO_NUMBER", typeof(int), null, sql.Function("TO_CHAR", typeof(string), null, instance, sql.Text(format)));

    private static bool IsOracleDate(SqlExpression expression)
        => expression.TypeMapping?.StoreType.Equals("DATE", StringComparison.OrdinalIgnoreCase) == true;

    private SqlExpression Truncate(SqlExpression instance)
        => sql.Function("TRUNC", typeof(DateTime), sql.Mapping(typeof(DateTime), "DATE"), instance);

    private SqlExpression AddInterval(SqlExpression instance, SqlExpression amount, string unit)
        => OracleSqlBuilder.Binary(
            ExpressionType.Add, instance, sql.Function("NUMTODSINTERVAL", typeof(TimeSpan), null, amount, sql.Text(unit)),
            instance.Type, instance.TypeMapping);

    /// <summary>
    ///     ADD_MONTHS 有兩個陷阱:月底會自動對齊(2/28 加一個月變 3/31),而且會丟掉小數秒。
    ///     所以先算出目標日期,再換成「差幾天」加回原值,結果才會和 C# 相同。
    /// </summary>
    private SqlExpression AddMonths(SqlExpression instance, SqlExpression months)
    {
        var date = sql.Mapping(typeof(DateTime), "DATE");
        var firstDay = sql.Function(
            "ADD_MONTHS", typeof(DateTime), date, sql.Function("TRUNC", typeof(DateTime), date, instance, sql.Text("MM")), months);
        var sameDay = OracleSqlBuilder.Binary(
            ExpressionType.Add, firstDay, _factory.Subtract(Part(instance, "DD"), sql.Int(1)), typeof(DateTime), date);
        var target = sql.Function("LEAST", typeof(DateTime), date, sameDay, sql.Function("LAST_DAY", typeof(DateTime), date, firstDay));
        var days = OracleSqlBuilder.Binary(
            ExpressionType.Subtract, target, Truncate(instance), typeof(double), sql.Mapping(typeof(double)));
        return AddInterval(instance, days, "DAY");
    }
}
