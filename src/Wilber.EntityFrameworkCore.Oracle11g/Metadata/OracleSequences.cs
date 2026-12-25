using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;

namespace Wilber.EntityFrameworkCore.Oracle11g.Metadata;

internal static class OracleAnnotations
{
    public const string SequenceName = "Oracle11g:SequenceName";
    public const string SequenceSchema = "Oracle11g:SequenceSchema";
    public const string SequenceTrigger = "Oracle11g:SequenceTrigger";

    public static string? Text(this IReadOnlyAnnotatable annotatable, string name) => annotatable.FindAnnotation(name)?.Value as string;
}

internal sealed class OracleConventionSetBuilder(
    ProviderConventionSetBuilderDependencies dependencies,
    RelationalConventionSetBuilderDependencies relationalDependencies)
    : RelationalConventionSetBuilder(dependencies, relationalDependencies)
{
    public override ConventionSet CreateConventionSet()
    {
        var conventions = base.CreateConventionSet();
        conventions.ModelFinalizingConventions.Insert(0, new OracleSequenceConvention());
        return conventions;
    }
}

/// <summary>
///     11g 沒有自動編號欄位。整數主鍵若沒指定編號方式,就使用名為 SEQ_資料表 的 sequence。
///     自己寫了 ValueGeneratedOnAdd()(或 [DatabaseGenerated])則視為「資料庫有 trigger 會編號」,不使用 sequence。
/// </summary>
internal sealed class OracleSequenceConvention : IModelFinalizingConvention
{
    public void ProcessModelFinalizing(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context)
    {
        foreach (var entityType in modelBuilder.Metadata.GetEntityTypes())
        {
            if (entityType.BaseType is null && entityType.FindPrimaryKey() is { } key)
            {
                foreach (var property in key.Properties.Where(NeedsSequence))
                {
                    property.SetAnnotation(OracleAnnotations.SequenceName, "SEQ_" + (entityType.GetTableName() ?? entityType.ShortName()));
                    property.SetAnnotation(OracleAnnotations.SequenceSchema, entityType.GetSchema());
                }
            }

            foreach (var property in entityType.GetDeclaredProperties())
            {
                if (property.Text(OracleAnnotations.SequenceName) is { } name)
                {
                    modelBuilder.HasSequence(name, property.Text(OracleAnnotations.SequenceSchema));
                }
            }
        }
    }

    private static bool NeedsSequence(IConventionProperty property)
    {
        var type = property.GetValueConverter()?.ProviderClrType ?? property.GetProviderClrType() ?? property.ClrType;
        type = Nullable.GetUnderlyingType(type) ?? type;
        return property.ValueGenerated == ValueGenerated.OnAdd
            && property.GetValueGeneratedConfigurationSource() is null or ConfigurationSource.Convention
            && (type == typeof(decimal) || Type.GetTypeCode(type) is >= TypeCode.SByte and <= TypeCode.UInt64 && !type.IsEnum)
            && property.FindAnnotation(OracleAnnotations.SequenceName) is null
            && property.GetValueGeneratorFactory() is null
            && property.FindAnnotation(RelationalAnnotationNames.DefaultValue) is null
            && property.GetDefaultValueSql() is null
            && property.GetComputedColumnSql() is null;
    }
}

/// <summary>讓遷移知道哪個欄位要建立編號用的 trigger。</summary>
internal sealed class OracleAnnotationProvider(RelationalAnnotationProviderDependencies dependencies) : RelationalAnnotationProvider(dependencies)
{
    public override IEnumerable<IAnnotation> For(IColumn column, bool designTime)
    {
        var property = column.PropertyMappings.Select(m => m.Property).FirstOrDefault(p => p.Text(OracleAnnotations.SequenceTrigger) is not null);
        if (!designTime || property is null) yield break;

        foreach (var name in new[] { OracleAnnotations.SequenceName, OracleAnnotations.SequenceSchema, OracleAnnotations.SequenceTrigger })
        {
            if (property.Text(name) is { } value) yield return new Annotation(name, value);
        }
    }
}
