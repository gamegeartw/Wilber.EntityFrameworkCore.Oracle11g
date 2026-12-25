using Custom.EntityFrameworkCore.Oracle11g.Design;
using Custom.EntityFrameworkCore.Oracle11g.Unsupported;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Scaffolding;
using Microsoft.EntityFrameworkCore.Scaffolding.Metadata;
using Microsoft.Extensions.DependencyInjection;

[assembly: DesignTimeProviderServices("Custom.EntityFrameworkCore.Oracle11g.Design.OracleDesignTimeServices")]

namespace Custom.EntityFrameworkCore.Oracle11g.Design;

/// <summary>讓 <c>dotnet ef</c> 指令找得到這個 provider。</summary>
public class OracleDesignTimeServices : IDesignTimeServices
{
    /// <inheritdoc />
    public void ConfigureDesignTimeServices(IServiceCollection services)
    {
        services.AddEntityFrameworkOracle11g();
        new EntityFrameworkRelationalDesignServicesBuilder(services)
            .TryAdd<IDatabaseModelFactory, OracleDatabaseModelFactory>()
            .TryAddCoreServices();
    }
}

internal sealed class OracleDatabaseModelFactory : DatabaseModelFactory
{
    public override DatabaseModel Create(string connectionString, DatabaseModelFactoryOptions options) => throw NotSupported.Scaffolding();

    public override DatabaseModel Create(DbConnection connection, DatabaseModelFactoryOptions options) => throw NotSupported.Scaffolding();
}
