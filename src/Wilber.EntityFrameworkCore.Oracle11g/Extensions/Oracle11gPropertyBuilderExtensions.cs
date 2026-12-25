using Wilber.EntityFrameworkCore.Oracle11g.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Microsoft.EntityFrameworkCore;

/// <summary>設定主鍵的編號方式。</summary>
public static class Oracle11gPropertyBuilderExtensions
{
    /// <summary>
    ///     新增時由程式向 sequence 取號,不需要 trigger。號碼在 SaveChanges 之後才會填入。
    ///     資料庫若已經有 trigger 會編號,請改用 <c>ValueGeneratedOnAdd()</c>。
    ///     遷移會建立這個 sequence;起始值可用 <c>modelBuilder.HasSequence(name).StartsAt(...)</c> 調整。
    /// </summary>
    public static PropertyBuilder UseSequence(this PropertyBuilder property, string name, string? schema = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return property.ValueGeneratedOnAdd()
            .HasAnnotation(OracleAnnotations.SequenceName, name)
            .HasAnnotation(OracleAnnotations.SequenceSchema, schema)
            .HasAnnotation(OracleAnnotations.SequenceTrigger, null);
    }

    /// <summary>
    ///     由資料庫的 trigger 編號,遷移會一併建立 sequence 與 trigger。
    ///     trigger 若早就存在、不需要遷移建立,改用 <c>ValueGeneratedOnAdd()</c> 即可。
    /// </summary>
    public static PropertyBuilder UseSequenceTrigger(
        this PropertyBuilder property, string sequenceName, string triggerName, string? sequenceSchema = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(triggerName);
        return property.UseSequence(sequenceName, sequenceSchema).HasAnnotation(OracleAnnotations.SequenceTrigger, triggerName);
    }

    /// <inheritdoc cref="UseSequence(PropertyBuilder, string, string?)" />
    public static PropertyBuilder<TProperty> UseSequence<TProperty>(this PropertyBuilder<TProperty> property, string name, string? schema = null)
        => (PropertyBuilder<TProperty>)UseSequence((PropertyBuilder)property, name, schema);

    /// <inheritdoc cref="UseSequenceTrigger(PropertyBuilder, string, string, string?)" />
    public static PropertyBuilder<TProperty> UseSequenceTrigger<TProperty>(
        this PropertyBuilder<TProperty> property, string sequenceName, string triggerName, string? sequenceSchema = null)
        => (PropertyBuilder<TProperty>)UseSequenceTrigger((PropertyBuilder)property, sequenceName, triggerName, sequenceSchema);
}
