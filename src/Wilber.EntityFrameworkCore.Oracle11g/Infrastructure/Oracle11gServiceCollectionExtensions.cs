using System.ComponentModel;
using Wilber.EntityFrameworkCore.Oracle11g.Infrastructure;
using Wilber.EntityFrameworkCore.Oracle11g.Metadata;
using Wilber.EntityFrameworkCore.Oracle11g.Migrations;
using Wilber.EntityFrameworkCore.Oracle11g.Query;
using Wilber.EntityFrameworkCore.Oracle11g.Query.Translators;
using Wilber.EntityFrameworkCore.Oracle11g.Storage;
using Wilber.EntityFrameworkCore.Oracle11g.Update;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Update;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>註冊 Oracle 11g provider 的服務。</summary>
public static class Oracle11gServiceCollectionExtensions
{
    /// <summary>註冊 provider 需要的服務;一般情況用 UseOracle11g 即可,不必自己呼叫。</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static IServiceCollection AddEntityFrameworkOracle11g(this IServiceCollection services)
    {
        new EntityFrameworkRelationalServicesBuilder(services)
            .TryAdd<LoggingDefinitions, OracleLoggingDefinitions>()
            .TryAdd<IDatabaseProvider, DatabaseProvider<Oracle11gOptionsExtension>>()
            .TryAdd<IProviderConventionSetBuilder, OracleConventionSetBuilder>()
            .TryAdd<IRelationalTypeMappingSource, OracleTypeMappingSource>()
            .TryAdd<ISqlGenerationHelper, OracleSqlGenerationHelper>()
            .TryAdd<IRelationalConnection, OracleRelationalConnection>()
            .TryAdd<IRelationalCommandBuilderFactory, OracleCommandBuilderFactory>()
            .TryAdd<IRelationalDatabaseCreator, OracleDatabaseCreator>()
            .TryAdd<IQueryTranslationPostprocessorFactory, OracleQueryTranslationPostprocessorFactory>()
            .TryAdd<IMethodCallTranslatorProvider, OracleMethodCallTranslatorProvider>()
            .TryAdd<IMemberTranslatorProvider, OracleMemberTranslatorProvider>()
            .TryAdd<IQuerySqlGeneratorFactory, OracleQuerySqlGeneratorFactory>()
            .TryAdd<IRelationalParameterBasedSqlProcessorFactory, OracleParameterBasedSqlProcessorFactory>()
            .TryAdd<IUpdateSqlGenerator, OracleUpdateSqlGenerator>()
            .TryAdd<IModificationCommandBatchFactory, OracleModificationCommandBatchFactory>()
            .TryAdd<IRelationalTransactionFactory, OracleTransactionFactory>()
            .TryAdd<IRelationalAnnotationProvider, OracleAnnotationProvider>()
            .TryAdd<IMigrationsSqlGenerator, OracleMigrationsSqlGenerator>()
            .TryAdd<IHistoryRepository, OracleHistoryRepository>()
            .TryAdd<IMigrator, OracleMigrator>()
            .TryAddCoreServices();
        return services;
    }
}

internal sealed class OracleLoggingDefinitions : RelationalLoggingDefinitions;
