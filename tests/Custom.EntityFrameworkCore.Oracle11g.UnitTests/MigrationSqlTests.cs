using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Custom.EntityFrameworkCore.Oracle11g.UnitTests;

/// <summary>不連資料庫,檢查編號方式的判斷與產生的 DDL。</summary>
public class MigrationSqlTests
{
    private static List<string> Create(Action<ModelBuilder> configure)
    {
        using var db = new ModelContext(configure);
        var model = db.GetService<IDesignTimeModel>().Model;
        var operations = db.GetService<IMigrationsModelDiffer>().GetDifferences(null, model.GetRelationalModel());
        return [.. db.GetService<IMigrationsSqlGenerator>().Generate(operations, model).Select(c => c.CommandText.Replace("\r\n", "\n").Trim())];
    }

    private static List<string> Generate(params MigrationOperation[] operations)
    {
        using var db = new ModelContext(_ => { });
        return [.. db.GetService<IMigrationsSqlGenerator>().Generate(operations).Select(c => c.CommandText.Trim())];
    }

    [Fact]
    public void 沒指定編號方式_自動建立sequence_不建trigger()
    {
        var sql = Create(m => m.Entity<Thing>().ToTable("THING"));

        Assert.Contains(sql, x => x.StartsWith("CREATE SEQUENCE \"SEQ_THING\" START WITH 1 INCREMENT BY 1"));
        Assert.DoesNotContain(sql, x => x.Contains("TRIGGER"));
    }

    [Fact]
    public void 明確寫ValueGeneratedOnAdd_代表資料庫自己編號_不建sequence()
        => Assert.DoesNotContain(Create(m => m.Entity<Thing>().Property(x => x.Id).ValueGeneratedOnAdd()), x => x.Contains("SEQUENCE"));

    [Fact]
    public void 主鍵自己給值_不建sequence()
        => Assert.DoesNotContain(Create(m => m.Entity<Thing>().Property(x => x.Id).ValueGeneratedNever()), x => x.Contains("SEQUENCE"));

    [Fact]
    public void 要求trigger才建立trigger()
    {
        var sql = Create(m =>
        {
            m.HasSequence("S1").StartsAt(1000);
            m.Entity<Thing>().ToTable("THING").Property(x => x.Id).UseSequenceTrigger("S1", "THING_BI");
        });

        Assert.Contains("CREATE SEQUENCE \"S1\" START WITH 1000 INCREMENT BY 1 NOCYCLE", sql);
        var trigger = Assert.Single(sql, x => x.Contains("TRIGGER"));
        Assert.StartsWith("CREATE OR REPLACE TRIGGER \"THING_BI\"\nBEFORE INSERT ON \"THING\"", trigger);
        Assert.EndsWith("END;", trigger);
    }

    [Fact]
    public void 預設值要寫在NOT_NULL前面()
        => Assert.Contains("\"Name\" NVARCHAR2(10) DEFAULT N'a' NOT NULL",
            Create(m => m.Entity<Thing>().Property(x => x.Name).HasMaxLength(10).HasDefaultValue("a")).Single(x => x.StartsWith("CREATE TABLE")));

    [Theory]
    [InlineData("DELETE FROM T;", "DELETE FROM T")]
    [InlineData("DELETE FROM T\n;\n/\n", "DELETE FROM T")]
    [InlineData("BEGIN\n  NULL;\nEND;\n/", "BEGIN\n  NULL;\nEND;")]
    [InlineData("-- 說明\ncreate or replace procedure P as begin null; end;", "-- 說明\ncreate or replace procedure P as begin null; end;")]
    public void 自訂SQL_依種類處理結尾的分號(string input, string expected)
        => Assert.Equal(expected, Assert.Single(Generate(new SqlOperation { Sql = input })));

    [Fact]
    public void 做不到的動作要清楚報錯()
    {
        Assert.Throws<NotSupportedException>(() => Generate(new RestartSequenceOperation { Name = "S" }));
        Assert.Throws<NotSupportedException>(() => Generate(new DropSchemaOperation { Name = "S" }));
        Assert.Throws<NotSupportedException>(() => Generate(new CreateIndexOperation { Name = "I", Table = "T", Columns = ["C"], Filter = "C > 1" }));
        Assert.Throws<NotSupportedException>(() => Create(m => m.Entity<Thing>().Property(x => x.Version).IsRowVersion()));
    }

    private class Thing
    {
        public int Id { get; set; }
        public string Name { get; set; } = null!;
        public byte[]? Version { get; set; }
    }

    private class ModelContext(Action<ModelBuilder> configure) : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options)
            => options.UseOracle11g("User Id=x;Password=x;Data Source=localhost/x")
                .ReplaceService<IModelCacheKeyFactory, NoCache>();

        protected override void OnModelCreating(ModelBuilder model) => configure(model);
    }

    private class NoCache : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => new();
    }
}

public class MigrationScriptTests
{
    [Theory]
    [InlineData(MigrationsSqlGenerationOptions.Default)]
    [InlineData(MigrationsSqlGenerationOptions.NoTransactions)]
    public void 匯出的腳本_每一句後面都要剛好有一個斜線(MigrationsSqlGenerationOptions options)
    {
        using var db = new ScriptContext();
        var migrator = db.GetService<IMigrator>();

        foreach (var script in new[] { migrator.GenerateScript(options: options), migrator.GenerateScript("Two", "0", options) })
        {
            var parts = System.Text.RegularExpressions.Regex.Split(script.Replace("\r\n", "\n"), @"^/\n?", System.Text.RegularExpressions.RegexOptions.Multiline)
                .Select(x => x.Trim()).ToList();

            // 最後一個 / 後面不可再有內容;少一個 / 會讓兩句黏在一起,多一個則會重複執行上一句
            Assert.Equal("", parts[^1]);
            Assert.All(parts[..^1], part => Assert.Matches(@"^(CREATE|INSERT|DELETE|DROP|COMMIT|DECLARE)", part));
            Assert.All(parts[..^1].Where(x => !x.StartsWith("DECLARE")), part => Assert.DoesNotContain("\n\n", part));
            Assert.Equal(2, parts.Count(x => x.Contains("__EFMigrationsHistory") && !x.StartsWith("DECLARE")));
            Assert.Equal(options == MigrationsSqlGenerationOptions.Default ? 2 : 0, parts.Count(x => x == "COMMIT"));
        }

        // dotnet ef -o 會在檔案開頭加上 BOM,第一行必須留空,否則 SQL*Plus 看不懂第一句
        Assert.StartsWith("\n", migrator.GenerateScript(options: options));
    }

    private class ScriptContext : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseOracle11g("User Id=x;Password=x;Data Source=localhost/x");
    }

    [DbContext(typeof(ScriptContext)), Migration("20260101000000_One")]
    private class One : Migration
    {
        protected override void Up(MigrationBuilder migration) => migration.CreateTable("A", t => new { Id = t.Column<int>("NUMBER(10)") });

        protected override void Down(MigrationBuilder migration) => migration.DropTable("A");
    }

    [DbContext(typeof(ScriptContext)), Migration("20260102000000_Two")]
    private class Two : Migration
    {
        protected override void Up(MigrationBuilder migration)
            => migration.InsertData("A", ["Id"], ["NUMBER(10)"], new object[,] { { 1 }, { 2 } });

        protected override void Down(MigrationBuilder migration) => migration.DeleteData("A", ["Id"], ["NUMBER(10)"], new object[,] { { 1 }, { 2 } });
    }
}
