using Microsoft.EntityFrameworkCore;
using Oracle.ManagedDataAccess.Client;

namespace Custom.EntityFrameworkCore.Oracle11g.IntegrationTests;

/// <summary>同一個查詢分別跑 11g 與 C# 記憶體,結果(含順序)必須完全相同。</summary>
[Collection(OracleCollection.Name)]
public class SingleTableQueryTests(PersonFixture fixture) : CompareTestBase(fixture)
{
    [OracleFact]
    public Task 所有型別都能原樣讀回() => SameAsync(q => q.OrderBy(x => x.Id));

    [OracleFact]
    public async Task 追蹤查詢也能用()
    {
        await using var db = Fixture.CreateContext();
        Assert.Equal(5, (await db.People.ToListAsync()).Count);
        Assert.Equal(5, db.ChangeTracker.Entries().Count());
    }

    [OracleFact]
    public async Task 每種型別都能當查詢參數()
    {
        foreach (var p in PersonFixture.People)
        {
            await FilterAsync(x => x.Id == p.Id);
            await FilterAsync(x => x.Name == p.Name);
            await FilterAsync(x => x.Code == p.Code);
            await FilterAsync(x => x.Grade == p.Grade);
            await FilterAsync(x => x.Age == p.Age);
            await FilterAsync(x => x.Salary == p.Salary);
            await FilterAsync(x => x.Score == p.Score);
            await FilterAsync(x => x.Active == p.Active);
            await FilterAsync(x => x.Vip == p.Vip);
            await FilterAsync(x => x.Born == p.Born);
            await FilterAsync(x => x.Created == p.Created);
            await FilterAsync(x => x.Moment == p.Moment);
            await FilterAsync(x => x.Day == p.Day);
            await FilterAsync(x => x.Duration == p.Duration);
            await FilterAsync(x => x.Key == p.Key);
            await FilterAsync(x => x.Kind == p.Kind);
            await FilterAsync(x => x.Big == p.Big);
            await FilterAsync(x => x.Unsigned == p.Unsigned);
        }
    }

    [OracleFact]
    public async Task 每種型別都能當常數()
    {
        await FilterAsync(x => x.Name == "王小明");
        await FilterAsync(x => x.Name == "bob's \\n");
        await FilterAsync(x => x.Name == "許功蓋");
        await FilterAsync(x => x.Code == "A1");
        await FilterAsync(x => x.Salary == 100.50m);
        await FilterAsync(x => x.Salary < -1.5m);
        await FilterAsync(x => x.Score == 0.1);
        await FilterAsync(x => x.Score > 1e9);
        await FilterAsync(x => x.Kind == Kind.Special);
        await FilterAsync(x => x.Big > 9223372036854775803L);
        await FilterAsync(x => EF.Constant(new DateTime(1990, 1, 3, 13, 14, 15)) == x.Born);
        await FilterAsync(x => EF.Constant(new DateTime(2026, 12, 2, 1, 2, 3).AddTicks(1234567)) == x.Created);
        await FilterAsync(x => EF.Constant(new Guid("0a1b2c3d-4e5f-6071-8293-a4b5c6d7e8f4")) == x.Key);
        await FilterAsync(x => EF.Constant(new DateOnly(2026, 2, 28)) == x.Day);
        await FilterAsync(x => EF.Constant(new TimeSpan(2, 2, 3, 4).Add(TimeSpan.FromTicks(1234567))) == x.Duration);
        await FilterAsync(x => EF.Constant(new DateTimeOffset(2026, 12, 2, 1, 2, 3, TimeSpan.FromHours(8)).AddTicks(7654321)) == x.Moment);
    }

    [OracleFact]
    public async Task 布林條件()
    {
        await FilterAsync(x => x.Active);
        await FilterAsync(x => !x.Active);
        await FilterAsync(x => x.Active && x.Age > 10 || !x.Active && x.Age == null);
        await FilterAsync(x => !(x.Active && x.Age > 10));
        await FilterAsync(x => x.Vip == true);
        await FilterAsync(x => x.Vip != true);
        await FilterAsync(x => x.Active == (x.Salary > 50));
        await FilterAsync(x => x.Active ^ (x.Salary > 50));
        await FilterAsync(x => true);
        var flag = false;
        await FilterAsync(x => flag || x.Id == 2);
        await FilterAsync(x => x.Active == flag);
        await SameAsync(q => q.OrderBy(x => x.Id).Select(x => new { x.Id, A = !x.Active, B = x.Age > 20, C = !x.Vip, D = x.Name == null }));
        await SameAsync(q => q.OrderBy(x => x.Active).ThenBy(x => x.Age > 20).ThenBy(x => x.Id).Select(x => x.Id));
    }

    [OracleFact]
    public async Task 空值比較與排序()
    {
        await FilterAsync(x => x.Name == null);
        await FilterAsync(x => x.Name != "Bob");
        await FilterAsync(x => x.Age != 30);
        await FilterAsync(x => !(x.Name == "Bob"));
        string? none = null;
        await FilterAsync(x => x.Name == none);
        await FilterAsync(x => x.Name != none);
        await SameAsync(q => q.OrderBy(x => x.Age).Select(x => x.Id));
        await SameAsync(q => q.OrderByDescending(x => x.Age).Select(x => x.Id));
        await SameAsync(q => q.OrderByDescending(x => x.Vip).ThenByDescending(x => x.Id).Select(x => x.Id));
    }

    [OracleFact]
    public async Task 算術()
    {
        await SameAsync(q => q.OrderBy(x => x.Id).Select(x => new
        {
            Div = x.Age / 4, Mod = x.Age % 4, Neg = -x.Id, NegNeg = -(-x.Id), Mul = x.Id * 2 + 1, Group = x.Id * (2 + x.Id),
            And = x.Id & 3, Or = x.Id | 8, Xor = x.Id ^ 5, Not = ~x.Id,
            Cut = (int)x.Salary, CutDouble = (long)x.Score, Half = (double)x.Id / 2,
        }));
        await FilterAsync(x => x.Id - (3 - x.Id) == 1);
        await FilterAsync(x => x.Id - -1 == 3);
    }

    [OracleFact]
    public async Task 除不盡的小數要讀得回來()
    {
        await using var db = Fixture.CreateContext();

        var third = (await db.People.Where(x => x.Id == 1).Select(x => x.Salary / 3).ToListAsync()).Single();

        Assert.Equal(33.5m, third);
        var seventh = (await db.People.Where(x => x.Id == 2).Select(x => x.Salary / 7).ToListAsync()).Single();
        Assert.Equal(2000m / 7, seventh, 20);
    }

    [OracleFact]
    public async Task 空字串在Oracle就是NULL()
    {
        await using var db = Fixture.CreateContext();
        var empty = "";
        var value = "Bob";

        // 先跑一般值再跑空字串,確認快取的 SQL 不會被誤用
        Assert.Equal([2], await Ids(x => x.Name == value));
        value = "";
        Assert.Equal([3], await Ids(x => x.Name == value));
        Assert.Equal([3], await Ids(x => x.Name == ""));
        Assert.Equal([1, 2, 4, 5], await Ids(x => x.Name != empty));
        Assert.Equal([3], await Ids(x => string.IsNullOrEmpty(x.Name)));
        Assert.Equal([3], await Ids(x => (x.Name ?? "") == empty));
        Assert.Equal([1, 3, 4, 5], await Ids(x => (x.Name ?? "") != "Bob"));
        var list = new List<string> { "Bob", "" };
        Assert.Equal([2, 3], await Ids(x => list.Contains(x.Name!)));
        Assert.Equal([1, 4, 5], await Ids(x => !list.Contains(x.Name!)));

        Task<List<int>> Ids(System.Linq.Expressions.Expression<Func<Person, bool>> f)
            => db.People.Where(f).OrderBy(x => x.Id).Select(x => x.Id).ToListAsync();
    }

    [OracleFact]
    public async Task CHAR欄位不補空白也查得到()
    {
        await using var db = Fixture.CreateContext();
        var grade = "A1";

        Assert.Equal([1, 5], await db.People.Where(x => x.Grade == grade).OrderBy(x => x.Id).Select(x => x.Id).ToListAsync());
        Assert.Equal([1, 5], await db.People.Where(x => x.Grade == "A1").OrderBy(x => x.Id).Select(x => x.Id).ToListAsync());
    }

    [OracleFact]
    public async Task 清單查詢()
    {
        int[] ids = [1, 3, 99];
        await FilterAsync(x => ids.Contains(x.Id));
        await FilterAsync(x => !ids.Contains(x.Id));
        string?[] names = ["Bob", "王小明", null];
        await FilterAsync(x => names.Contains(x.Name));
        await FilterAsync(x => !names.Contains(x.Name));
    }

    [OracleFact]
    public async Task 保留字與特殊名稱的變數都能當參數()
    {
        int size = 1, level = 2, number = 3, 編號 = 4, aVeryVeryLongVariableNameThatExceedsThirty = 5;
        await FilterAsync(x => x.Id == size || x.Id == level);
        await FilterAsync(x => x.Id == number || x.Id == 編號);
        await FilterAsync(x => x.Id == aVeryVeryLongVariableNameThatExceedsThirty);
        // 同一個參數用兩次,而且順序和加入順序不同
        await FilterAsync(x => x.Id > size && x.Age > level && x.Id != level && x.Age != size);
    }

    [OracleFact]
    public async Task 單一結果與彙總()
    {
        await using var db = Fixture.CreateContext();
        Assert.Equal(5, await db.People.CountAsync());
        Assert.True(await db.People.AnyAsync(x => x.Name == "Bob"));
        Assert.False(await db.People.AllAsync(x => x.Active));
        Assert.Equal(PersonFixture.People.Sum(x => x.Salary), await db.People.SumAsync(x => x.Salary));
        Assert.Equal(PersonFixture.People.Average(x => x.Salary), await db.People.AverageAsync(x => x.Salary), 10);
        Assert.Equal(41, await db.People.MaxAsync(x => x.Age));
    }

    [OracleFact]
    public async Task 手寫SQL加參數()
    {
        await using var db = Fixture.CreateContext();
        var id = 2;

        var a = await db.People.FromSql($"SELECT * FROM EF11G_PERSON WHERE \"Id\" = {id}").Where(x => x.Name == "Bob").ToListAsync();
        var b = await db.People.FromSqlRaw("SELECT * FROM EF11G_PERSON WHERE \"Id\" = :pid", new OracleParameter("pid", 2)).ToListAsync();

        Assert.Single(a);
        Assert.Single(b);
    }

    [OracleFact]
    public async Task 可以確認連線() => Assert.True(await Fixture.CreateContext().Database.CanConnectAsync());
}
