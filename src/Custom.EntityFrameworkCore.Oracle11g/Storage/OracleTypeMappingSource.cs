using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Storage.Json;
using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;

namespace Custom.EntityFrameworkCore.Oracle11g.Storage;

/// <summary>決定 C# 型別與 Oracle 11g 欄位型別的對應。</summary>
internal sealed class OracleTypeMappingSource(
    TypeMappingSourceDependencies dependencies,
    RelationalTypeMappingSourceDependencies relationalDependencies)
    : RelationalTypeMappingSource(dependencies, relationalDependencies)
{
    private const int MaxNVarchar2Chars = 2000; // NVARCHAR2 上限 4000 bytes,每字 2 bytes
    private const int MaxVarchar2Bytes = 4000;
    private const int MaxRawBytes = 2000;
    private const int KeyChars = 450;

    private static readonly MethodInfo GetDecimal = Reader(nameof(OracleDataReader.GetDecimal));

    private static readonly Dictionary<Type, OracleTypeMapping> Integers = new()
    {
        [typeof(int)] = Integer<int>("NUMBER(10)", OracleDbType.Int32, JsonInt32ReaderWriter.Instance),
        [typeof(long)] = Integer<long>("NUMBER(19)", OracleDbType.Int64, JsonInt64ReaderWriter.Instance),
        [typeof(short)] = Integer<short>("NUMBER(5)", OracleDbType.Int16, JsonInt16ReaderWriter.Instance),
        [typeof(byte)] = Integer<byte>("NUMBER(3)", OracleDbType.Int16, JsonByteReaderWriter.Instance, v => Convert.ToInt16(v)),
        // 驅動無法直接讀成以下型別,先讀 decimal 再轉
        [typeof(sbyte)] = Integer<sbyte>("NUMBER(3)", OracleDbType.Int16, JsonSByteReaderWriter.Instance, v => Convert.ToInt16(v), true),
        [typeof(ushort)] = Integer<ushort>("NUMBER(5)", OracleDbType.Int32, JsonUInt16ReaderWriter.Instance, v => Convert.ToInt32(v), true),
        [typeof(uint)] = Integer<uint>("NUMBER(10)", OracleDbType.Int64, JsonUInt32ReaderWriter.Instance, v => Convert.ToInt64(v), true),
        [typeof(ulong)] = Integer<ulong>("NUMBER(20)", OracleDbType.Decimal, JsonUInt64ReaderWriter.Instance, v => Convert.ToDecimal(v), true),
    };

    private static readonly OracleTypeBehavior Bool = new(
        OracleDbType.Int16, v => Convert.ToBoolean(v) ? "1" : "0", v => (short)((bool)v ? 1 : 0));

    // 100/3 這類超過 28 位有效數字的結果,GetDecimal 會失敗,所以先讀 OracleDecimal
    private static readonly OracleTypeBehavior Decimal = new(
        OracleDbType.Decimal,
        v => Convert.ToDecimal(v).ToString(CultureInfo.InvariantCulture),
        ReadMethod: Reader(nameof(OracleDataReader.GetOracleDecimal)),
        AfterRead: e => Expression.Call(((Func<OracleDecimal, decimal>)ToDecimal).Method, e));

    private static readonly OracleTypeBehavior BinaryDouble = new(OracleDbType.BinaryDouble, v => DoubleLiteral(Convert.ToDouble(v), "D", "BINARY_DOUBLE"));
    private static readonly OracleTypeBehavior NumberDouble = new(OracleDbType.Double, BinaryDouble.Literal);
    private static readonly OracleTypeBehavior BinaryFloat = new(OracleDbType.BinaryFloat, v => FloatLiteral(Convert.ToSingle(v)));
    private static readonly OracleTypeBehavior NumberFloat = new(OracleDbType.Single, BinaryFloat.Literal);

    private static readonly OracleTypeBehavior Date = new(
        OracleDbType.Date, v => $"TO_DATE('{Format(v, "yyyy-MM-dd HH:mm:ss")}', 'YYYY-MM-DD HH24:MI:SS')");

    private static readonly OracleTypeBehavior Timestamp = new(
        OracleDbType.TimeStamp, v => $"TIMESTAMP '{Format(v, "yyyy-MM-dd HH:mm:ss.fffffff")}'");

    private static readonly OracleTypeBehavior TimestampTz = new(
        OracleDbType.TimeStampTZ, v => $"TIMESTAMP '{Format(v, "yyyy-MM-dd HH:mm:ss.fffffff zzz")}'",
        ReadMethod: Reader(nameof(OracleDataReader.GetDateTimeOffset)));

    private static readonly OracleTypeBehavior DateOnlyAsDate = new(
        OracleDbType.Date, v => $"TO_DATE('{Format(v, "yyyy-MM-dd")}', 'YYYY-MM-DD')",
        v => ((DateOnly)v).ToDateTime(TimeOnly.MinValue),
        ReadMethod: Reader(nameof(OracleDataReader.GetDateTime)),
        AfterRead: e => Expression.Call(((Func<DateTime, DateOnly>)DateOnly.FromDateTime).Method, e));

    private static readonly OracleTypeBehavior Interval = new(OracleDbType.IntervalDS, v => IntervalLiteral((TimeSpan)v));

    // 位元組順序與 Guid.ToByteArray() 相同
    private static readonly OracleTypeBehavior GuidAsRaw = new(
        OracleDbType.Raw, v => HexLiteral(((Guid)v).ToByteArray()), v => ((Guid)v).ToByteArray(),
        ReadMethod: RelationalTypeMapping.GetDataReaderMethod(typeof(byte[])),
        AfterRead: e => Expression.New(typeof(Guid).GetConstructor([typeof(byte[])])!, e));

    private static readonly OracleTypeBehavior Raw = new(OracleDbType.Raw, v => HexLiteral((byte[])v));
    private static readonly OracleTypeBehavior Blob = new(OracleDbType.Blob, Raw.Literal);

    private static readonly OracleTypeBehavior NVarchar2 = new(
        OracleDbType.NVarchar2, UnicodeLiteral,
        DbTypeForValue: v => ((string)v).Length > MaxNVarchar2Chars ? OracleDbType.NClob : OracleDbType.NVarchar2);

    private static readonly OracleTypeBehavior Varchar2 = new(
        OracleDbType.Varchar2, UnicodeAwareLiteral,
        DbTypeForValue: v => Encoding.UTF8.GetByteCount((string)v) > MaxVarchar2Bytes ? OracleDbType.Clob : OracleDbType.Varchar2);

    // CHAR 欄位一定要用 CHAR 參數,Oracle 才會忽略尾端空白
    private static readonly OracleTypeBehavior Char = new(OracleDbType.Char, UnicodeAwareLiteral);
    private static readonly OracleTypeBehavior NChar = new(OracleDbType.NChar, FixedUnicodeLiteral);
    private static readonly OracleTypeBehavior Clob = new(OracleDbType.Clob, UnicodeAwareLiteral);
    private static readonly OracleTypeBehavior NClob = new(OracleDbType.NClob, UnicodeLiteral);

    protected override RelationalTypeMapping? FindMapping(in RelationalTypeMappingInfo info) => base.FindMapping(info) ?? FindOracleMapping(info);

    private static OracleTypeMapping? FindOracleMapping(in RelationalTypeMappingInfo info)
    {
        var storeType = info.StoreTypeName;
        var kind = (info.StoreTypeNameBase ?? storeType)?.Trim().ToUpperInvariant();
        var clrType = info.ClrType ?? DefaultClrType(kind, storeType);
        if (clrType is null)
        {
            return null;
        }

        if (Integers.TryGetValue(clrType, out var integer))
        {
            return storeType is null ? integer : (OracleTypeMapping)integer.WithStoreTypeAndSize(storeType, null);
        }

        if (clrType == typeof(string)) return StringMapping(info, storeType, kind);
        if (clrType == typeof(bool)) return new(storeType ?? "NUMBER(1)", clrType, Bool, JsonBoolReaderWriter.Instance);
        if (clrType == typeof(decimal)) return DecimalMapping(info, storeType);

        if (clrType == typeof(double))
            return new(storeType ?? "BINARY_DOUBLE", clrType, kind is null or "BINARY_DOUBLE" ? BinaryDouble : NumberDouble, JsonDoubleReaderWriter.Instance);

        if (clrType == typeof(float))
            return new(storeType ?? "BINARY_FLOAT", clrType, kind is null or "BINARY_FLOAT" ? BinaryFloat : NumberFloat, JsonFloatReaderWriter.Instance);

        if (clrType == typeof(DateTime))
            return new(storeType ?? "TIMESTAMP(7)", clrType, kind == "DATE" ? Date : Timestamp, JsonDateTimeReaderWriter.Instance);

        if (clrType == typeof(DateTimeOffset))
            return new(storeType ?? "TIMESTAMP(7) WITH TIME ZONE", clrType, TimestampTz, JsonDateTimeOffsetReaderWriter.Instance);

        if (clrType == typeof(DateOnly)) return new(storeType ?? "DATE", clrType, DateOnlyAsDate, JsonDateOnlyReaderWriter.Instance);

        if (clrType == typeof(TimeSpan))
            return new(storeType ?? "INTERVAL DAY(8) TO SECOND(7)", clrType, Interval, JsonTimeSpanReaderWriter.Instance);

        if (clrType == typeof(Guid)) return new(storeType ?? "RAW(16)", clrType, GuidAsRaw, JsonGuidReaderWriter.Instance, size: 16);

        if (clrType == typeof(byte[]) && info.ElementTypeMapping is null)
        {
            var useRaw = kind is null ? info.Size is <= MaxRawBytes || info.IsKeyOrIndex : kind == "RAW";
            var size = info.Size ?? (useRaw && kind is null ? MaxRawBytes : null);
            return new(storeType ?? (useRaw ? $"RAW({size})" : "BLOB"), clrType, useRaw ? Raw : Blob, JsonByteArrayReaderWriter.Instance, size: size);
        }

        return null;
    }

    private static OracleTypeMapping? StringMapping(in RelationalTypeMappingInfo info, string? storeType, string? kind)
    {
        var size = info.Size;
        if (kind is null)
        {
            var unicode = info.IsUnicode != false;
            var max = unicode ? MaxNVarchar2Chars : MaxVarchar2Bytes;
            size ??= info.IsKeyOrIndex ? KeyChars : max;
            var isLob = size > max || size < 0;
            kind = (isLob, info.IsFixedLength == true, unicode) switch
            {
                (true, _, true) => "NCLOB",
                (true, _, false) => "CLOB",
                (_, true, true) => "NCHAR",
                (_, true, false) => "CHAR",
                (_, _, true) => "NVARCHAR2",
                _ => "VARCHAR2",
            };
            // VARCHAR2 預設以 byte 計長度,加上 CHAR 才會是「幾個字」
            storeType = isLob ? kind : unicode ? $"{kind}({size})" : $"{kind}({size} CHAR)";
        }

        return kind switch
        {
            "NVARCHAR2" => Create(NVarchar2, true),
            "NCHAR" => Create(NChar, true, true),
            "NCLOB" => Create(NClob, true),
            "VARCHAR2" or "VARCHAR" or "LONG" or "ROWID" or "UROWID" => Create(Varchar2, false),
            "CHAR" => Create(Char, false, true),
            "CLOB" => Create(Clob, false),
            _ => null,
        };

        OracleTypeMapping Create(OracleTypeBehavior behavior, bool unicode, bool fixedLength = false)
            => new(storeType!, typeof(string), behavior, JsonStringReaderWriter.Instance, unicode, size, fixedLength);
    }

    private static OracleTypeMapping DecimalMapping(in RelationalTypeMappingInfo info, string? storeType)
    {
        var precision = info.Precision ?? (storeType is null ? 18 : null);
        var scale = info.Scale ?? (storeType is null ? 2 : null);
        return new(storeType ?? $"NUMBER({precision},{scale})", typeof(decimal), Decimal, JsonDecimalReaderWriter.Instance,
            precision: precision, scale: scale);
    }

    private static Type? DefaultClrType(string? kind, string? storeType)
        => kind switch
        {
            null => null,
            "NUMBER" or "DECIMAL" or "NUMERIC" or "INTEGER" or "INT" or "SMALLINT" or "FLOAT" => typeof(decimal),
            "BINARY_DOUBLE" => typeof(double),
            "BINARY_FLOAT" => typeof(float),
            "NVARCHAR2" or "NCHAR" or "NCLOB" or "VARCHAR2" or "VARCHAR" or "CHAR" or "CLOB" or "LONG" or "ROWID" or "UROWID" => typeof(string),
            "RAW" or "BLOB" => typeof(byte[]),
            "DATE" => typeof(DateTime),
            _ when kind.StartsWith("INTERVAL DAY", StringComparison.Ordinal) => typeof(TimeSpan),
            _ when kind.StartsWith("TIMESTAMP", StringComparison.Ordinal)
                => storeType!.Contains("WITH TIME ZONE", StringComparison.OrdinalIgnoreCase) ? typeof(DateTimeOffset) : typeof(DateTime),
            _ => null,
        };

    private static OracleTypeMapping Integer<T>(
        string storeType, OracleDbType dbType, JsonValueReaderWriter json, Func<object, object>? toParameter = null, bool readAsDecimal = false)
        => new(storeType, typeof(T),
            new OracleTypeBehavior(
                dbType, v => Convert.ToString(v, CultureInfo.InvariantCulture)!, toParameter,
                ReadMethod: readAsDecimal ? GetDecimal : null,
                AfterRead: readAsDecimal ? e => Expression.ConvertChecked(e, typeof(T)) : null),
            json);

    private static MethodInfo Reader(string name) => typeof(OracleDataReader).GetMethod(name, [typeof(int)])!;

    private static decimal ToDecimal(OracleDecimal value) => value.IsInt ? value.Value : OracleDecimal.SetPrecision(value, 28).Value;

    private static string Format(object value, string format) => ((IFormattable)value).ToString(format, CultureInfo.InvariantCulture);

    private static string DoubleLiteral(double value, string suffix, string type)
        => double.IsNaN(value) ? $"{type}_NAN"
            : double.IsInfinity(value) ? (value < 0 ? "-" : "") + $"{type}_INFINITY"
            : value.ToString("R", CultureInfo.InvariantCulture) + suffix;

    private static string FloatLiteral(float value)
        => float.IsFinite(value) ? value.ToString("R", CultureInfo.InvariantCulture) + "F" : DoubleLiteral(value, "F", "BINARY_FLOAT");

    private static string IntervalLiteral(TimeSpan value)
        => $"INTERVAL '{(value < TimeSpan.Zero ? "-" : "")}{value.ToString(@"d\ hh\:mm\:ss\.fffffff", CultureInfo.InvariantCulture)}' DAY(8) TO SECOND(7)";

    private static string HexLiteral(byte[] value) => $"HEXTORAW('{Convert.ToHexString(value)}')";

    private static string UnicodeLiteral(object value)
    {
        var text = (string)value;
        return IsAscii(text) ? $"N'{Quote(text)}'" : UniStr(text);
    }

    private static string UnicodeAwareLiteral(object value)
    {
        var text = (string)value;
        return IsAscii(text) ? $"'{Quote(text)}'" : $"TO_CHAR({UniStr(text)})";
    }

    private static string FixedUnicodeLiteral(object value) => $"CAST({UnicodeLiteral(value)} AS NCHAR({Math.Max(1, ((string)value).Length)}))";

    // 用 UNISTR 寫中文,就不受資料庫編碼(例如 Big5)影響
    private static string UniStr(string text)
    {
        var builder = new StringBuilder("UNISTR('");
        foreach (var c in text)
        {
            _ = c switch
            {
                '\'' => builder.Append("''"),
                '\\' => builder.Append(@"\\"),
                < (char)128 => builder.Append(c),
                _ => builder.Append('\\').Append(((int)c).ToString("X4")),
            };
        }

        return builder.Append("')").ToString();
    }

    private static bool IsAscii(string text) => text.All(char.IsAscii);

    private static string Quote(string text) => text.Replace("'", "''");
}
