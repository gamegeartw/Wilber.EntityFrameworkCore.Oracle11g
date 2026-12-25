using System.Data.Common;
using Custom.EntityFrameworkCore.Oracle11g.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;

// 依 EF Core 慣例放在這個命名空間,使用端不必多寫 using
namespace Microsoft.EntityFrameworkCore;

/// <summary>讓 DbContext 使用 Oracle 11g。</summary>
public static class Oracle11gDbContextOptionsExtensions
{
    /// <summary>用連線字串連到 Oracle 11g。</summary>
    /// <remarks>
    ///     整數主鍵沒指定編號方式時,會使用名為 SEQ_資料表 的 sequence。
    ///     資料庫已經有 trigger 會編號時,主鍵一定要寫 <c>ValueGeneratedOnAdd()</c>;要指定 sequence 則用 <c>UseSequence</c>。
    /// </remarks>
    public static DbContextOptionsBuilder UseOracle11g(
        this DbContextOptionsBuilder optionsBuilder,
        string connectionString,
        Action<Oracle11gDbContextOptionsBuilder>? oracleOptionsAction = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return Use(optionsBuilder, e => e.WithConnectionString(connectionString), oracleOptionsAction);
    }

    /// <summary>用現成的連線物件連到 Oracle 11g,連線由呼叫端負責關閉。</summary>
    public static DbContextOptionsBuilder UseOracle11g(
        this DbContextOptionsBuilder optionsBuilder,
        DbConnection connection,
        Action<Oracle11gDbContextOptionsBuilder>? oracleOptionsAction = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return Use(optionsBuilder, e => e.WithConnection(connection), oracleOptionsAction);
    }

    /// <inheritdoc cref="UseOracle11g(DbContextOptionsBuilder, string, Action{Oracle11gDbContextOptionsBuilder}?)" />
    public static DbContextOptionsBuilder<TContext> UseOracle11g<TContext>(
        this DbContextOptionsBuilder<TContext> optionsBuilder,
        string connectionString,
        Action<Oracle11gDbContextOptionsBuilder>? oracleOptionsAction = null)
        where TContext : DbContext
        => (DbContextOptionsBuilder<TContext>)UseOracle11g((DbContextOptionsBuilder)optionsBuilder, connectionString, oracleOptionsAction);

    /// <inheritdoc cref="UseOracle11g(DbContextOptionsBuilder, DbConnection, Action{Oracle11gDbContextOptionsBuilder}?)" />
    public static DbContextOptionsBuilder<TContext> UseOracle11g<TContext>(
        this DbContextOptionsBuilder<TContext> optionsBuilder,
        DbConnection connection,
        Action<Oracle11gDbContextOptionsBuilder>? oracleOptionsAction = null)
        where TContext : DbContext
        => (DbContextOptionsBuilder<TContext>)UseOracle11g((DbContextOptionsBuilder)optionsBuilder, connection, oracleOptionsAction);

    private static DbContextOptionsBuilder Use(
        DbContextOptionsBuilder optionsBuilder,
        Func<Oracle11gOptionsExtension, RelationalOptionsExtension> configure,
        Action<Oracle11gDbContextOptionsBuilder>? oracleOptionsAction)
    {
        var extension = configure(optionsBuilder.Options.FindExtension<Oracle11gOptionsExtension>() ?? new Oracle11gOptionsExtension());
        ((IDbContextOptionsBuilderInfrastructure)optionsBuilder).AddOrUpdateExtension((Oracle11gOptionsExtension)extension);
        oracleOptionsAction?.Invoke(new Oracle11gDbContextOptionsBuilder(optionsBuilder));
        return optionsBuilder;
    }
}
