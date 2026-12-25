using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Wilber.EntityFrameworkCore.Oracle11g.IntegrationTests;

public class MigrationContext : DbContext
{
    protected override void OnConfiguring(DbContextOptionsBuilder options)
        => options.UseOracle11g(OracleFactAttribute.ConnectionString!, o => o.MigrationsHistoryTable("EF11G_M_HISTORY"));
}

[DbContext(typeof(MigrationContext)), Migration("20260101000000_First")]
public class FirstMigration : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.CreateSequence("EF11G_M_SEQ", startValue: 100);
        migration.CreateTable("EF11G_M_DEPT", t => new { Id = t.Column<int>("NUMBER(10)"), Name = t.Column<string>("NVARCHAR2(20)", nullable: true) },
            constraints: t => t.PrimaryKey("PK_EF11G_M_DEPT", x => x.Id));
        migration.CreateTable("EF11G_M_EMP",
            t => new
            {
                Id = t.Column<int>("NUMBER(10)").Annotation("Oracle11g:SequenceName", "EF11G_M_SEQ").Annotation("Oracle11g:SequenceTrigger", "EF11G_M_EMP_BI"),
                DeptId = t.Column<int>("NUMBER(10)", nullable: true),
                Name = t.Column<string>("NVARCHAR2(20)", nullable: true, comment: "員工's 姓名"),
                Active = t.Column<bool>("NUMBER(1)", defaultValue: true),
                Upper = t.Column<string>("NVARCHAR2(20)", nullable: true, computedColumnSql: "UPPER(\"Name\")"),
            },
            constraints: t =>
            {
                t.PrimaryKey("PK_EF11G_M_EMP", x => x.Id);
                t.CheckConstraint("CK_EF11G_M_EMP", "\"Active\" IN (0, 1)");
                t.ForeignKey("FK_EF11G_M_EMP_這是一個非常非常非常長的名字", x => x.DeptId, "EF11G_M_DEPT", "Id", onDelete: ReferentialAction.SetNull);
            },
            comment: "員工");
        migration.CreateIndex("IX_EF11G_M_EMP_DeptId", "EF11G_M_EMP", "DeptId");
        migration.InsertData("EF11G_M_DEPT", ["Id", "Name"], ["NUMBER(10)", "NVARCHAR2(20)"], new object?[,] { { 1, "資訊's" }, { 2, null } });
        migration.Sql("INSERT INTO EF11G_M_EMP (\"DeptId\", \"Name\") VALUES (1, 'amy');");
        migration.Sql("BEGIN\r\n  INSERT INTO EF11G_M_EMP (\"DeptId\", \"Name\") VALUES (2, 'bob');\r\nEND;\r\n/\r\n");
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.DropTable("EF11G_M_EMP");
        migration.DropTable("EF11G_M_DEPT");
        migration.DropSequence("EF11G_M_SEQ");
    }
}

[DbContext(typeof(MigrationContext)), Migration("20260102000000_Second")]
public class SecondMigration : Migration
{
    protected override void Up(MigrationBuilder migration)
    {
        migration.AddColumn<int>("Level", "EF11G_M_EMP", "NUMBER(10)", nullable: true);
        // 可空改成必填:先把既有的 null 補成預設值
        migration.AlterColumn<int>("Level", "EF11G_M_EMP", "NUMBER(10)", nullable: false, defaultValue: 3,
            oldClrType: typeof(int), oldType: "NUMBER(10)", oldNullable: true);
        migration.AlterColumn<string>("Name", "EF11G_M_DEPT", "NVARCHAR2(40)", nullable: true, oldClrType: typeof(string), oldType: "NVARCHAR2(20)", oldNullable: true);
        migration.UpdateData("EF11G_M_DEPT", ["Id"], ["NUMBER(10)"], [2], ["Name"], ["NVARCHAR2(40)"], ["總務"], null);
        migration.RenameColumn("Name", "EF11G_M_DEPT", "Title");
        migration.RenameIndex("IX_EF11G_M_EMP_DeptId", "IX_EF11G_M_EMP_D", "EF11G_M_EMP");
        migration.RenameTable("EF11G_M_DEPT", newName: "EF11G_M_DEPT2");
        migration.AlterSequence("EF11G_M_SEQ", incrementBy: 5);
    }

    protected override void Down(MigrationBuilder migration)
    {
        migration.RenameTable("EF11G_M_DEPT2", newName: "EF11G_M_DEPT");
        migration.RenameIndex("IX_EF11G_M_EMP_D", "IX_EF11G_M_EMP_DeptId", "EF11G_M_EMP");
        migration.RenameColumn("Title", "EF11G_M_DEPT", "Name");
        migration.AlterColumn<int>("Level", "EF11G_M_EMP", "NUMBER(10)", nullable: true,
            oldClrType: typeof(int), oldType: "NUMBER(10)", oldDefaultValue: 3);
        migration.DropColumn("Level", "EF11G_M_EMP");
        migration.DeleteData("EF11G_M_DEPT", "Id", "NUMBER(10)", 2);
    }
}

[Collection(OracleCollection.Name)]
public class MigrationTests : IAsyncLifetime
{
    [OracleFact]
    public async Task 遷移升級再退回()
    {
        await using var db = new MigrationContext();

        await db.GetService<IMigrator>().MigrateAsync("First");

        // trigger 從 100 開始編號,預設值與計算欄位也有作用
        Assert.Equal("100/AMY/1", await TestDatabase.ScalarAsync("SELECT \"Id\" || '/' || \"Upper\" || '/' || \"Active\" FROM EF11G_M_EMP WHERE \"Name\" = 'amy'"));
        Assert.Equal("101", await TestDatabase.ScalarAsync("SELECT \"Id\" FROM EF11G_M_EMP WHERE \"Name\" = 'bob'"));
        Assert.Equal("資訊's", await TestDatabase.ScalarAsync("SELECT \"Name\" FROM EF11G_M_DEPT WHERE \"Id\" = 1"));
        Assert.Equal("員工's 姓名", await TestDatabase.ScalarAsync("SELECT COMMENTS FROM USER_COL_COMMENTS WHERE TABLE_NAME = 'EF11G_M_EMP' AND COLUMN_NAME = 'Name'"));
        Assert.Equal(["20260102000000_Second"], await db.Database.GetPendingMigrationsAsync());

        await db.Database.MigrateAsync();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Equal("3", await TestDatabase.ScalarAsync("SELECT MIN(\"Level\") FROM EF11G_M_EMP"));
        Assert.Equal("總務", await TestDatabase.ScalarAsync("SELECT \"Title\" FROM EF11G_M_DEPT2 WHERE \"Id\" = 2"));
        await db.Database.MigrateAsync(); // 重跑不可有任何影響

        await db.GetService<IMigrator>().MigrateAsync("First");
        Assert.Equal("1", await TestDatabase.ScalarAsync("SELECT COUNT(*) FROM EF11G_M_DEPT"));

        await db.GetService<IMigrator>().MigrateAsync(Migration.InitialDatabase);
        Assert.Equal("0", await TestDatabase.ScalarAsync("SELECT COUNT(*) FROM USER_OBJECTS WHERE OBJECT_NAME LIKE 'EF11G_M_%' AND OBJECT_NAME <> 'EF11G_M_HISTORY' AND OBJECT_TYPE <> 'INDEX'"));
        Assert.Empty(await db.Database.GetAppliedMigrationsAsync());
    }

    public Task InitializeAsync() => OracleFactAttribute.ConnectionString is null ? Task.CompletedTask : DropAsync();

    public Task DisposeAsync() => InitializeAsync();

    private static async Task DropAsync()
    {
        await TestDatabase.DropAsync("TABLE", "EF11G_M_EMP", "EF11G_M_DEPT", "EF11G_M_DEPT2", "EF11G_M_HISTORY");
        await TestDatabase.DropAsync("SEQUENCE", "EF11G_M_SEQ");
    }
}
