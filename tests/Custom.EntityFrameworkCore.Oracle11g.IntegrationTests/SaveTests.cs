using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace Custom.EntityFrameworkCore.Oracle11g.IntegrationTests;

public class SaveOrder
{
    public int Id { get; set; }
    public string? No { get; set; }
    public string? Memo { get; set; }
    public decimal Total { get; set; }
    public bool Paid { get; set; }
    public int Version { get; set; }
    public string Status { get; set; } = null!; // 不給值才會用到資料庫預設值
    public List<SaveLine> Lines { get; set; } = [];
}

public class SaveLine
{
    public long Id { get; set; }
    public int OrderId { get; set; }
    public SaveOrder Order { get; set; } = null!;
    public string Product { get; set; } = "";
    public int Qty { get; set; }
}

/// <summary>由資料庫的 trigger 編號,而且 trigger 還會改其他欄位。</summary>
public class SaveTrigger
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public DateTime? Created { get; set; }
}

/// <summary>沒有自動編號,主鍵是 CHAR。</summary>
public class SaveCode
{
    public string Code { get; set; } = "";
    public string? Name { get; set; }
}

public class SaveOnlyId
{
    public int Id { get; set; }
}

public class SaveContext : DbContext
{
    public DbSet<SaveOrder> Orders => Set<SaveOrder>();
    public DbSet<SaveLine> Lines => Set<SaveLine>();
    public DbSet<SaveTrigger> Triggers => Set<SaveTrigger>();
    public DbSet<SaveCode> Codes => Set<SaveCode>();
    public DbSet<SaveOnlyId> OnlyIds => Set<SaveOnlyId>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseOracle11g(OracleFactAttribute.ConnectionString!);

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<SaveOrder>(e =>
        {
            e.ToTable("EF11G_S_ORDER");
            e.Property(x => x.Id).UseSequence("EF11G_S_ORDER_SEQ");
            e.Property(x => x.No).HasMaxLength(20);
            e.Property(x => x.Memo).HasColumnType("NCLOB");
            e.Property(x => x.Version).IsConcurrencyToken();
            e.Property(x => x.Status).HasMaxLength(10).HasDefaultValue("新單");
        });
        model.Entity<SaveLine>(e =>
        {
            e.ToTable("EF11G_S_LINE"); // 沒指定編號方式:自動使用 SEQ_EF11G_S_LINE
            e.Property(x => x.Product).HasMaxLength(20);
        });
        model.Entity<SaveTrigger>(e =>
        {
            e.ToTable("EF11G_S_TRG");
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.Name).HasMaxLength(20);
            e.Property(x => x.Created).HasColumnType("DATE").ValueGeneratedOnAdd();
        });
        model.Entity<SaveCode>(e =>
        {
            e.ToTable("EF11G_S_CODE").HasKey(x => x.Code);
            e.Property(x => x.Code).HasColumnType("CHAR(6)");
            e.Property(x => x.Name).HasColumnType("VARCHAR2(20)").IsConcurrencyToken();
        });
        model.Entity<SaveOnlyId>(e => e.ToTable("EF11G_S_ONLYID"));
    }
}

/// <summary>資料表由 provider 自己建立(步驟 6),只有 trigger 用原生 SQL 模擬「資料庫本來就有」。</summary>
public sealed class SaveFixture : IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        if (OracleFactAttribute.ConnectionString is null) return;

        await DropAsync();
        await using var db = new SaveContext();
        await db.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
        await TestDatabase.ExecAsync(
            "CREATE SEQUENCE EF11G_S_TRG_SEQ START WITH 501",
            """
            CREATE OR REPLACE TRIGGER EF11G_S_TRG_BI BEFORE INSERT ON EF11G_S_TRG FOR EACH ROW
            BEGIN
              SELECT EF11G_S_TRG_SEQ.NEXTVAL INTO :NEW."Id" FROM DUAL;
              :NEW."Created" := DATE '2026-01-02';
            END;
            """.Replace("\r", ""));
    }

    public Task DisposeAsync() => OracleFactAttribute.ConnectionString is null ? Task.CompletedTask : DropAsync();

    private static async Task DropAsync()
    {
        await TestDatabase.DropAsync("TABLE", "EF11G_S_LINE", "EF11G_S_ORDER", "EF11G_S_TRG", "EF11G_S_CODE", "EF11G_S_ONLYID");
        await TestDatabase.DropAsync("SEQUENCE", "EF11G_S_ORDER_SEQ", "SEQ_EF11G_S_LINE", "SEQ_EF11G_S_ONLYID", "EF11G_S_TRG_SEQ");
    }
}

[Collection(OracleCollection.Name)]
public class SaveTests(PersonFixture people) : IClassFixture<SaveFixture>
{
    [OracleFact]
    public async Task 新增_主鍵與外鍵會自動填好()
    {
        await using var db = new SaveContext();
        var orders = Enumerable.Range(1, 3).Select(i => new SaveOrder
        {
            No = "單" + i, Total = i * 1.25m, Paid = i == 2, Lines = [new() { Product = "筆", Qty = i }, new() { Product = "紙", Qty = 10 + i }],
        }).ToList();
        db.AddRange(orders);

        Assert.Equal(9, await db.SaveChangesAsync());

        Assert.All(orders, o => Assert.True(o.Id > 0));
        Assert.Equal(3, orders.Select(o => o.Id).Distinct().Count());
        Assert.All(orders, o => Assert.All(o.Lines, l => Assert.True(l.Id > 0 && l.OrderId == o.Id)));
        // 資料庫的預設值也要讀回來
        Assert.All(orders, o => Assert.Equal("新單", o.Status));

        await using var check = new SaveContext();
        var ids = orders.Select(o => o.Id).ToList();
        var saved = await check.Orders.Include(o => o.Lines).Where(o => ids.Contains(o.Id)).OrderBy(o => o.Id).ToListAsync();
        foreach (var (order, copy) in orders.OrderBy(o => o.Id).Zip(saved))
        {
            Assert.Equal((order.No, order.Total, order.Paid), (copy.No, copy.Total, copy.Paid));
            Assert.Equal(order.Lines.Select(l => (l.Id, l.Product, l.Qty)).Order(), copy.Lines.Select(l => (l.Id, l.Product, l.Qty)).Order());
        }
    }

    [OracleFact]
    public async Task 新增_trigger編號與改過的欄位要讀回來()
    {
        await using var db = new SaveContext();
        var items = new[] { new SaveTrigger { Name = "甲" }, new SaveTrigger { Name = "乙" } };
        db.AddRange(items);

        await db.SaveChangesAsync();

        Assert.All(items, x => Assert.True(x.Id > 500));
        Assert.All(items, x => Assert.Equal(new DateTime(2026, 1, 2), x.Created));
        Assert.Equal("甲", await TestDatabase.ScalarAsync($"SELECT \"Name\" FROM EF11G_S_TRG WHERE \"Id\" = {items[0].Id}"));
    }

    [OracleFact]
    public async Task 新增_自己指定的主鍵不可被sequence蓋掉()
    {
        await using var db = new SaveContext();
        db.AddRange(new SaveOrder { Id = 900001, No = "自訂" }, new SaveOnlyId(), new SaveOnlyId());

        await db.SaveChangesAsync();

        Assert.Equal("自訂", (await new SaveContext().Orders.SingleAsync(o => o.Id == 900001)).No);
        Assert.Equal(2, db.ChangeTracker.Entries<SaveOnlyId>().Select(e => e.Entity.Id).Where(id => id > 0).Distinct().Count());
    }

    [OracleFact]
    public async Task 修改與刪除()
    {
        await using var db = new SaveContext();
        var order = new SaveOrder { No = "改前", Lines = [new() { Product = "A" }, new() { Product = "B" }] };
        db.Add(order);
        await db.SaveChangesAsync();

        order.No = null;
        order.Paid = true;
        order.Memo = new string('長', 40000);
        db.Remove(order.Lines[0]);
        order.Lines.Add(new() { Product = "C" });
        await db.SaveChangesAsync();

        await using var check = new SaveContext();
        var saved = await check.Orders.Include(o => o.Lines).SingleAsync(o => o.Id == order.Id);
        Assert.Equal((null, true, order.Memo), (saved.No, saved.Paid, saved.Memo));
        Assert.Equal(["B", "C"], saved.Lines.Select(l => l.Product).Order());

        check.Remove(saved);
        await check.SaveChangesAsync();
        Assert.False(await db.Orders.AnyAsync(o => o.Id == order.Id));
        Assert.False(await db.Lines.AnyAsync(l => l.OrderId == order.Id));
    }

    [OracleFact]
    public async Task 所有型別存進去再讀出來要一樣()
    {
        await using var db = people.CreateContext();
        await using var transaction = await db.Database.BeginTransactionAsync(); // 最後不提交,不影響其他測試
        var copies = PersonFixture.People.Select(p =>
        {
            var copy = (Person)db.Entry(p).CurrentValues.ToObject();
            copy.Id += 1000;
            return copy;
        }).ToList();
        db.ChangeTracker.Clear();
        db.AddRange(copies);

        await db.SaveChangesAsync();

        CompareTestBase.AssertSame(copies, await db.People.AsNoTracking().Where(p => p.Id > 1000).OrderBy(p => p.Id).ToListAsync());
    }

    [OracleFact]
    public async Task 同時修改要報錯()
    {
        await using var first = new SaveContext();
        var order = new SaveOrder { No = "搶", Version = 1 };
        first.Add(order);
        await first.SaveChangesAsync();
        await using var second = new SaveContext();
        var same = await second.Orders.SingleAsync(o => o.Id == order.Id);

        (order.No, order.Version) = ("先存", 2);
        await first.SaveChangesAsync();
        (same.No, same.Version) = ("後存", 2);

        var error = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
        Assert.Same(same, Assert.Single(error.Entries).Entity);
        Assert.Equal("先存", (await new SaveContext().Orders.SingleAsync(o => o.Id == order.Id)).No);

        second.Remove(same);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    [OracleFact]
    public async Task CHAR主鍵_以及空字串或null的並行檢查()
    {
        await using var db = new SaveContext();
        var codes = new[] { new SaveCode { Code = "A1", Name = "" }, new SaveCode { Code = "B2", Name = null } };
        db.AddRange(codes);
        await db.SaveChangesAsync();

        // 空字串存進 Oracle 就是 NULL,不可誤判成「被別人改過」
        codes[0].Name = "x";
        codes[1].Name = "y";
        await db.SaveChangesAsync();
        codes[0].Name = null;
        await db.SaveChangesAsync();
        db.RemoveRange(codes);
        await db.SaveChangesAsync();

        Assert.Equal("0", await TestDatabase.ScalarAsync("SELECT COUNT(*) FROM EF11G_S_CODE"));
    }

    [OracleFact]
    public async Task 任何一筆失敗就全部取消()
    {
        await using var db = new SaveContext();
        db.AddRange(new SaveOrder { Id = 910001, No = "好的" }, new SaveOrder { Id = 910002, No = new string('x', 21) });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.False(await new SaveContext().Orders.AnyAsync(o => o.Id > 910000 && o.Id < 910009));
    }

    [OracleFact]
    public async Task 自己開的交易_失敗後可以繼續_也可以取消()
    {
        await using var db = new SaveContext();
        await using (var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted))
        {
            db.Add(new SaveOrder { Id = 920001, No = "一" });
            await db.SaveChangesAsync();
            db.Add(new SaveOrder { Id = 920002, No = new string('x', 21) });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();
            db.Add(new SaveOrder { Id = 920003, No = "三" });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        Assert.Equal([920001, 920003], await db.Orders.Where(o => o.Id > 920000 && o.Id < 920009).OrderBy(o => o.Id).Select(o => o.Id).ToListAsync());

        await using (await db.Database.BeginTransactionAsync())
        {
            await db.Orders.Where(o => o.Id == 920001).ExecuteDeleteAsync();
        }

        Assert.True(await db.Orders.AnyAsync(o => o.Id == 920001));
    }

    [OracleFact]
    public async Task 大量新增()
    {
        await using var db = new SaveContext();
        var order = new SaveOrder { No = "多", Lines = [.. Enumerable.Range(1, 500).Select(i => new SaveLine { Product = "P" + i, Qty = i })] };
        db.Add(order);

        Assert.Equal(501, await db.SaveChangesAsync());

        // 每一筆拿回來的主鍵都要對到自己那一筆
        var saved = await new SaveContext().Lines.Where(l => l.OrderId == order.Id).ToDictionaryAsync(l => l.Id, l => l.Qty);
        Assert.Equal(500, saved.Count);
        Assert.All(order.Lines, l => Assert.Equal(l.Qty, saved[l.Id]));
    }

    [OracleFact]
    public async Task 整批修改與刪除()
    {
        await using var db = new SaveContext();
        var orders = Enumerable.Range(1, 5).Select(i => new SaveOrder
        {
            Id = 930000 + i, No = "N" + i, Total = i, Lines = [new() { Product = i % 2 == 0 ? "偶" : "奇", Qty = i }],
        });
        db.AddRange(orders);
        await db.SaveChangesAsync();
        var mine = db.Orders.Where(o => o.Id > 930000 && o.Id < 930009);

        Assert.Equal(3, await mine.Where(o => o.Total > 2).ExecuteUpdateAsync(s => s
            .SetProperty(o => o.Total, o => o.Total * 2).SetProperty(o => o.Paid, o => o.Total > 3).SetProperty(o => o.No, (string?)null)));
        Assert.Equal([(1m, false, "N1"), (2m, false, "N2"), (6m, false, null), (8m, true, null), (10m, true, null)],
            (await mine.OrderBy(o => o.Id).Select(o => new { o.Total, o.Paid, o.No }).ToListAsync()).Select(o => (o.Total, o.Paid, o.No)));

        // 條件或新值用到別張表
        Assert.Equal(2, await mine.Where(o => o.Lines.Any(l => l.Product == "偶")).ExecuteUpdateAsync(s => s.SetProperty(o => o.No, "偶數")));
        Assert.Equal(5, await db.Lines.Where(l => l.OrderId > 930000 && l.OrderId < 930009)
            .Select(l => new { Line = l, l.Order.No }).ExecuteUpdateAsync(s => s.SetProperty(x => x.Line.Product, x => x.No ?? "無")));
        Assert.Equal(["N1", "偶數", "無", "偶數", "無"], await db.Lines.AsNoTracking().Where(l => l.OrderId > 930000 && l.OrderId < 930009).OrderBy(l => l.OrderId).Select(l => l.Product).ToListAsync());
        // 只改排序後的前兩筆
        Assert.Equal(2, await mine.OrderByDescending(o => o.Id).Take(2).ExecuteUpdateAsync(s => s.SetProperty(o => o.Version, 7)));
        Assert.Equal([930004, 930005], await mine.Where(o => o.Version == 7).OrderBy(o => o.Id).Select(o => o.Id).ToListAsync());

        Assert.Equal(2, await db.Lines.Where(l => l.Order.No == "偶數").ExecuteDeleteAsync());
        Assert.Equal(1, await mine.OrderBy(o => o.Id).Skip(1).Take(1).ExecuteDeleteAsync());
        Assert.Equal([930001, 930003, 930004, 930005], await mine.OrderBy(o => o.Id).Select(o => o.Id).ToListAsync());
    }
}
