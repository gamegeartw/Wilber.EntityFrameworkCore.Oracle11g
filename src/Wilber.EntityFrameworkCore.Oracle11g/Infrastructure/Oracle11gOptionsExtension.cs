using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Wilber.EntityFrameworkCore.Oracle11g.Infrastructure;

/// <summary>Oracle 11g 的細部設定(逾時、重試等,由 EF Core 共用設定提供)。</summary>
public class Oracle11gDbContextOptionsBuilder(DbContextOptionsBuilder optionsBuilder)
    : RelationalDbContextOptionsBuilder<Oracle11gDbContextOptionsBuilder, Oracle11gOptionsExtension>(optionsBuilder);

/// <summary>存放 provider 設定,並向 EF Core 註冊服務。</summary>
public class Oracle11gOptionsExtension : RelationalOptionsExtension
{
    private DbContextOptionsExtensionInfo? _info;

    /// <summary>建立空的設定。</summary>
    public Oracle11gOptionsExtension()
    {
    }

    /// <summary>複製既有設定。</summary>
    protected Oracle11gOptionsExtension(Oracle11gOptionsExtension copyFrom)
        : base(copyFrom)
    {
    }

    /// <inheritdoc />
    public override DbContextOptionsExtensionInfo Info => _info ??= new ExtensionInfo(this);

    /// <inheritdoc />
    protected override RelationalOptionsExtension Clone() => new Oracle11gOptionsExtension(this);

    /// <inheritdoc />
    public override void ApplyServices(IServiceCollection services) => services.AddEntityFrameworkOracle11g();

    private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : RelationalExtensionInfo(extension)
    {
        public override bool IsDatabaseProvider => true;

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) => debugInfo["Oracle11g"] = "1";
    }
}
