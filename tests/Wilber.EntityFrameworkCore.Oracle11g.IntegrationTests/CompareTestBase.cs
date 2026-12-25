using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Wilber.EntityFrameworkCore.Oracle11g.IntegrationTests;

/// <summary>同一個查詢分別跑 11g 與 C# 記憶體,結果(含順序)必須完全相同。</summary>
public abstract class CompareTestBase(PersonFixture fixture)
{
    protected PersonFixture Fixture { get; } = fixture;

    protected async Task SameAsync<T>(Func<IQueryable<Person>, IQueryable<T>> query)
    {
        var expected = new ConstantRemover().Run(query(PersonFixture.People.AsQueryable()));
        await using var db = Fixture.CreateContext();

        var actual = await query(db.People.AsNoTracking()).ToListAsync();

        AssertSame(expected, actual);
    }

    internal static void AssertSame<T>(List<T> expected, List<T> actual)
        => Assert.Equal(JsonSerializer.Serialize(expected, Json), JsonSerializer.Serialize(actual, Json));

    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new DecimalConverter() },
        ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>NUMBER 不保留尾零(100.50 讀回是 100.5),數值相同,所以比對時忽略。</summary>
    private sealed class DecimalConverter : System.Text.Json.Serialization.JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.GetDecimal();

        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.ToString("0.############################"));
    }

    /// <summary>EF.Constant 只能在資料庫查詢中使用;在記憶體計算時換成原本的值。</summary>
    private sealed class ConstantRemover : System.Linq.Expressions.ExpressionVisitor
    {
        public List<T> Run<T>(IQueryable<T> query) => [.. query.Provider.CreateQuery<T>(Visit(query.Expression))];

        protected override System.Linq.Expressions.Expression VisitMethodCall(System.Linq.Expressions.MethodCallExpression node)
            => node.Method.DeclaringType == typeof(EF) ? Visit(node.Arguments[0]) : base.VisitMethodCall(node);
    }

    protected Task FilterAsync(System.Linq.Expressions.Expression<Func<Person, bool>> filter)
        => SameAsync(q => q.Where(filter).OrderBy(x => x.Id).Select(x => x.Id));
}
