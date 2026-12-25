using Microsoft.EntityFrameworkCore;

namespace Wilber.EntityFrameworkCore.Oracle11g.UnitTests;

/// <summary>不連資料庫,只檢查產生的 SQL。</summary>
public class SqlGenerationTests
{
    private static string Sql(Func<IQueryable<Item>, IQueryable> query)
    {
        using var db = new ItemContext();
        return query(db.Items).ToQueryString();
    }

    [Fact]
    public void 資料表別名不可使用AS_結尾不可有分號()
    {
        var sql = Sql(q => q.Select(x => x.Id));

        Assert.Contains("FROM \"ITEMS\" \"i\"", sql);
        Assert.DoesNotContain(";", sql);
    }

    [Fact]
    public void 布林欄位當條件要寫成等於1()
        => Assert.Contains("WHERE \"i\".\"Active\" = 1", Sql(q => q.Where(x => x.Active)));

    [Fact]
    public void 條件當成輸出值要包成CASE()
        => Assert.Contains("CASE", Sql(q => q.Select(x => new { Old = x.Qty > 5 })));

    [Fact]
    public void 整數相除要去掉小數()
        => Assert.Contains("TRUNC(\"i\".\"Qty\" / 2)", Sql(q => q.Where(x => x.Qty / 2 == 3)));

    [Fact]
    public void 取餘數要用MOD()
        => Assert.Contains("MOD(\"i\".\"Qty\", 2)", Sql(q => q.Where(x => x.Qty % 2 == 1)));

    [Fact]
    public void 可為空的欄位排序_空值位置要跟CSharp一樣()
    {
        Assert.Contains("\"Name\" NULLS FIRST", Sql(q => q.OrderBy(x => x.Name)));
        Assert.Contains("\"Name\" DESC NULLS LAST", Sql(q => q.OrderByDescending(x => x.Name)));
        Assert.DoesNotContain("NULLS", Sql(q => q.OrderBy(x => x.Id)));
    }

    [Fact]
    public void 跟空字串比較要當成NULL()
    {
        Assert.Contains("\"Name\" IS NULL", Sql(q => q.Where(x => x.Name == "")));
        Assert.Contains("\"Name\" IS NOT NULL", Sql(q => q.Where(x => x.Name != "")));

        var empty = "";
        Assert.Contains("\"Name\" IS NULL", Sql(q => q.Where(x => x.Name == empty)));
    }

    [Fact]
    public void 參數名稱撞到Oracle保留字要改名()
    {
        var size = 3;

        var sql = Sql(q => q.Where(x => x.Qty == size));

        Assert.Contains(":p_size", sql);
    }

    [Fact]
    public void 分頁要用ROWNUM()
    {
        var take = Sql(q => q.OrderBy(x => x.Id).Take(3));
        var page = Sql(q => q.OrderBy(x => x.Id).Skip(5).Take(3));

        Assert.Contains("ROWNUM <= ", take);
        Assert.Contains("ROWNUM <= ", page);
        Assert.DoesNotContain("FETCH", take + page);
        Assert.DoesNotContain("OFFSET", take + page);
    }

    [Fact]
    public void 開頭比對要用LIKE_才有機會用到索引()
        => Assert.Contains("LIKE '50\\%%' ESCAPE", Sql(q => q.Where(x => x.Code!.StartsWith("50%"))).Replace("N'", "'"));

    [Fact]
    public void 超過1000筆的清單要拆開()
    {
        var ids = Enumerable.Range(1, 2500).ToArray();

        var sql = Sql(q => q.Where(x => EF.Constant(ids).Contains(x.Id)));

        Assert.Equal(3, sql.Split("\"Id\" IN (").Length - 1);
        Assert.Contains(" OR ", sql);
    }

    [Theory]
    [InlineData("Name", "NVARCHAR2(2000)")]
    [InlineData("Title", "NVARCHAR2(50)")]
    [InlineData("Code", "VARCHAR2(10)")]
    [InlineData("Memo", "NCLOB")]
    [InlineData("Id", "NUMBER(10)")]
    [InlineData("Active", "NUMBER(1)")]
    [InlineData("Price", "NUMBER(18,2)")]
    [InlineData("Rate", "NUMBER(9,4)")]
    [InlineData("Key", "RAW(16)")]
    [InlineData("Data", "BLOB")]
    [InlineData("At", "TIMESTAMP(7)")]
    [InlineData("On", "DATE")]
    public void 型別對應(string property, string expected)
    {
        using var db = new ItemContext();

        Assert.Equal(expected, db.Model.FindEntityType(typeof(Item))!.FindProperty(property)!.GetColumnType());
    }

    public class Item
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public string? Title { get; set; }
        public string? Code { get; set; }
        public string? Memo { get; set; }
        public int Qty { get; set; }
        public bool Active { get; set; }
        public decimal Price { get; set; }
        public decimal Rate { get; set; }
        public Guid Key { get; set; }
        public byte[]? Data { get; set; }
        public DateTime At { get; set; }
        public DateTime On { get; set; }
    }

    private class ItemContext : DbContext
    {
        public DbSet<Item> Items => Set<Item>();

        protected override void OnConfiguring(DbContextOptionsBuilder options)
            => options.UseOracle11g("User Id=x;Password=x;Data Source=localhost/x");

        protected override void OnModelCreating(ModelBuilder model)
            => model.Entity<Item>(e =>
            {
                e.ToTable("ITEMS");
                e.Property(x => x.Title).HasMaxLength(50);
                e.Property(x => x.Code).HasColumnType("VARCHAR2(10)");
                e.Property(x => x.Memo).HasMaxLength(5000);
                e.Property(x => x.Rate).HasPrecision(9, 4);
                e.Property(x => x.On).HasColumnType("DATE");
            });
    }
}
