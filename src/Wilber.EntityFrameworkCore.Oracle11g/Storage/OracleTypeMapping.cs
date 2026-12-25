using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Storage.Json;
using Oracle.ManagedDataAccess.Client;

namespace Wilber.EntityFrameworkCore.Oracle11g.Storage;

/// <summary>說明一種 C# 型別如何送給 Oracle、寫成常數,以及如何讀回。</summary>
internal sealed record OracleTypeBehavior(
    OracleDbType DbType,
    Func<object, string> Literal,
    Func<object, object>? ToParameterValue = null,
    Func<object, OracleDbType>? DbTypeForValue = null,
    MethodInfo? ReadMethod = null,
    Func<Expression, Expression>? AfterRead = null);

internal sealed class OracleTypeMapping : RelationalTypeMapping
{
    private readonly OracleTypeBehavior _behavior;

    public OracleTypeMapping(
        string storeType,
        Type clrType,
        OracleTypeBehavior behavior,
        JsonValueReaderWriter? json = null,
        bool unicode = false,
        int? size = null,
        bool fixedLength = false,
        int? precision = null,
        int? scale = null)
        : this(
            new RelationalTypeMappingParameters(
                new CoreTypeMappingParameters(clrType, jsonValueReaderWriter: json),
                storeType, StoreTypePostfix.None, dbType: null, unicode, size, fixedLength, precision, scale),
            behavior)
    {
    }

    private OracleTypeMapping(RelationalTypeMappingParameters parameters, OracleTypeBehavior behavior)
        : base(parameters)
        => _behavior = behavior;

    protected override RelationalTypeMapping Clone(RelationalTypeMappingParameters parameters) => new OracleTypeMapping(parameters, _behavior);

    // 驅動一收到不認得的型別(bool、Guid、DateOnly…)就會拋錯,所以要先轉換再指定,不能沿用基底的做法
    public override DbParameter CreateParameter(
        DbCommand command, string name, object? value, bool? nullable = null, ParameterDirection direction = ParameterDirection.Input)
    {
        var parameter = (OracleParameter)command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Direction = direction;
        parameter.OracleDbType = _behavior.DbType;
        if (nullable.HasValue)
        {
            parameter.IsNullable = nullable.Value;
        }

        if (direction.HasFlag(ParameterDirection.Input))
        {
            value = NormalizeEnum(value);
            value = Converter is null ? value : Converter.ConvertToProvider(value);
            if (value is null or DBNull)
            {
                parameter.Value = DBNull.Value;
            }
            else
            {
                parameter.OracleDbType = _behavior.DbTypeForValue?.Invoke(value) ?? _behavior.DbType;
                parameter.Value = _behavior.ToParameterValue?.Invoke(value) ?? value;
            }
        }

        return parameter;
    }

    // C# 編譯器有時會把列舉換成整數(或反過來),先轉回欄位宣告的型別
    private object? NormalizeEnum(object? value)
    {
        if (value is null)
        {
            return null;
        }

        var clrType = Nullable.GetUnderlyingType(ClrType) ?? ClrType;
        return clrType.IsEnum && !value.GetType().IsEnum && value is IConvertible and not string ? Enum.ToObject(clrType, value)
            : value.GetType().IsEnum && !clrType.IsEnum && clrType.IsPrimitive ? Convert.ChangeType(value, clrType, CultureInfo.InvariantCulture)
            : value;
    }

    protected override string GenerateNonNullSqlLiteral(object value) => _behavior.Literal(value);

    public override MethodInfo GetDataReaderMethod() => _behavior.ReadMethod ?? base.GetDataReaderMethod();

    public override Expression CustomizeDataReaderExpression(Expression expression)
        => _behavior.AfterRead?.Invoke(expression) ?? expression;
}
