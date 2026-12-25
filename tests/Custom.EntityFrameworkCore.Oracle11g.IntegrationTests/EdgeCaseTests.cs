using Custom.EntityFrameworkCore.Oracle11g.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Custom.EntityFrameworkCore.Oracle11g.IntegrationTests;

/// <summary>容易「沒報錯卻給錯資料」的情境。</summary>
[Collection(OracleCollection.Name)]
public class EdgeCaseTests(PersonFixture fixture)
{
    [OracleFact]
    public async Task YN布林欄位()
    {
        // Code 欄位的 A1 當作「是」、B2 當作「否」,模擬舊系統的 Y/N 欄位
        await using var db = new LegacyContext();
        Assert.Equal([1, 5], await db.Rows.Where(x => x.Flag == true).OrderBy(x => x.Id).Select(x => x.Id).ToListAsync());
        Assert.Equal([2], await db.Rows.Where(x => x.Flag == false).Select(x => x.Id).ToListAsync());
        var on = true;
        Assert.Equal([1, 5], await db.Rows.Where(x => x.Flag == on).OrderBy(x => x.Id).Select(x => x.Id).ToListAsync());
        Assert.Equal([false, true, null], await db.Rows.Where(x => x.Id < 4).OrderBy(x => x.Id).Select(x => !x.Flag).ToListAsync());
    }

    [OracleFact]
    public async Task 開啟自動重試時會改用緩衝讀取_所有型別仍要正確()
    {
        await using var db = new RetryContext();

        var row = (await db.People.Where(x => x.Id == 1).ToListAsync()).Single();

        var expected = PersonFixture.People[0];
        Assert.Equal((expected.Salary, expected.Key, expected.Moment, expected.Day, expected.Unsigned, expected.Note),
            (row.Salary, row.Key, row.Moment, row.Day, row.Unsigned, row.Note));
        Assert.Equal(2000m / 7, (await db.People.Where(x => x.Id == 2).Select(x => x.Salary / 7).ToListAsync()).Single(), 20);
    }

    [OracleFact]
    public async Task 超長字串參數不可失敗()
    {
        await using var db = fixture.CreateContext();
        var text = new string('長', 1999);

        Assert.Empty(await db.People.Where(x => x.Name == text).ToListAsync());
        Assert.Empty(await db.People.Where(x => x.Code == text.Substring(0, 1300)).ToListAsync());
    }

    [OracleFact]
    public async Task 字串相接()
    {
        await using var db = fixture.CreateContext();
        var tail = "!";

        Assert.Equal(["王小明-A1!", "Bob-B2!", "-!"],
            await db.People.Where(x => x.Id < 4).OrderBy(x => x.Id).Select(x => x.Name + "-" + x.Code + tail).ToListAsync());
        Assert.Equal([2], await db.People.Where(x => x.Name + x.Code == "BobB2").Select(x => x.Id).ToListAsync());
        Assert.Equal([3], await db.People.Where(x => x.Name + x.Code == "").Select(x => x.Id).ToListAsync());
    }

    [OracleFact]
    public async Task 預先編譯的查詢遇到空字串()
    {
        await using var db = fixture.CreateContext();
        var query = EF.CompileQuery((PersonContext c, string? name) => c.People.Where(x => x.Name == name).Select(x => x.Id));

        Assert.Equal([2], query(db, "Bob").ToList());
        Assert.Equal([3], query(db, null).ToList());
        Assert.Equal([3], query(db, "").ToList());
    }

    [OracleFact]
    public async Task 輸出值裡的空字串參數不可變成null()
    {
        await using var db = fixture.CreateContext();
        var tag = "";

        var row = (await db.People.Where(x => x.Id == 1).Select(x => new { x.Id, Tag = tag }).ToListAsync()).Single();

        Assert.Equal("", row.Tag);
    }

    [OracleFact]
    public async Task 小數轉decimal不可被四捨五入到兩位()
    {
        await using var db = fixture.CreateContext();
        Assert.Equal(-2.25m, (await db.People.Where(x => x.Id == 2).Select(x => (decimal)x.Score).ToListAsync()).Single());
        Assert.Equal(0.1m, (await db.People.Where(x => x.Id == 3).Select(x => (decimal)x.Score * 1m).ToListAsync()).Single());
        Assert.Equal([4], await db.People.Where(x => (int)x.Salary == -7).Select(x => x.Id).ToListAsync());
    }

    private class LegacyRow
    {
        public int Id { get; set; }
        public bool? Flag { get; set; }
    }

    private class LegacyContext : DbContext
    {
        public DbSet<LegacyRow> Rows => Set<LegacyRow>();

        protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseOracle11g(OracleFactAttribute.ConnectionString!);

        protected override void OnModelCreating(ModelBuilder model)
            => model.Entity<LegacyRow>(e =>
            {
                e.ToTable(PersonFixture.Table);
                e.Property(x => x.Flag).HasColumnName("Code").HasColumnType("VARCHAR2(10)").HasConversion(new BoolToStringConverter("B2", "A1"));
            });
    }

    private class RetryContext() : PersonContext(OracleFactAttribute.ConnectionString!)
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options)
            => options.UseOracle11g(OracleFactAttribute.ConnectionString!, o => o.ExecutionStrategy(d => new Retry(d)));

        private class Retry(ExecutionStrategyDependencies dependencies) : ExecutionStrategy(dependencies, 2, TimeSpan.FromSeconds(1))
        {
            protected override bool ShouldRetryOn(Exception exception) => false;
        }
    }
}
