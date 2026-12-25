using Microsoft.EntityFrameworkCore;

namespace Custom.EntityFrameworkCore.Oracle11g.IntegrationTests;

[Collection(OracleCollection.Name)]
public class PagingAndFunctionTests(PersonFixture fixture) : CompareTestBase(fixture)
{
    [OracleFact]
    public async Task 分頁()
    {
        for (var page = 0; page < 4; page++)
        {
            var skip = page * 2;
            await SameAsync(q => q.OrderByDescending(x => x.Age).ThenBy(x => x.Id).Skip(skip).Take(2));
        }

        int size = 3, zero = 0, negative = -10;
        await SameAsync(q => q.OrderBy(x => x.Id).Take(size));
        await SameAsync(q => q.OrderBy(x => x.Id).Take(zero));
        await SameAsync(q => q.OrderBy(x => x.Id).Skip(size));
        await SameAsync(q => q.OrderBy(x => x.Id).Skip(negative).Take(2));
        await SameAsync(q => q.OrderBy(x => x.Salary).Skip(1).Take(3).Select(x => new { x.Name, Total = x.Salary * 2, Old = x.Age > 20 }));
        // 分頁之後再加條件、再分頁、再排序
        await SameAsync(q => q.OrderBy(x => x.Id).Take(4).Where(x => x.Active).OrderByDescending(x => x.Id).Select(x => x.Id));
        await SameAsync(q => q.OrderBy(x => x.Id).Skip(1).Take(3).OrderByDescending(x => x.Id).Take(1).Select(x => x.Id));
        await SameAsync(q => q.Select(x => x.Code).Distinct().OrderBy(x => x).Skip(1).Take(2));
        await SameAsync(q => q.Where(x => q.OrderBy(y => y.Id).Skip(1).Take(2).Select(y => y.Id).Contains(x.Id)).OrderBy(x => x.Id).Select(x => x.Id));
    }

    [OracleFact]
    public async Task 取單筆()
    {
        await using var db = Fixture.CreateContext();
        var people = db.People;
        Assert.Equal(1, (await people.OrderBy(x => x.Id).FirstAsync()).Id);
        Assert.Equal(5, (await people.OrderBy(x => x.Id).LastAsync()).Id);
        Assert.Null(await people.FirstOrDefaultAsync(x => x.Id == 99));
        Assert.Equal("Bob", (await people.SingleAsync(x => x.Id == 2)).Name);
        await Assert.ThrowsAsync<InvalidOperationException>(() => people.SingleAsync());
        Assert.Equal(3, (await people.FindAsync(3))!.Id);
        Assert.Equal(2, (await people.OrderBy(x => x.Id).ElementAtAsync(1)).Id);
        Assert.Equal(3, await people.OrderBy(x => x.Id).Skip(1).Take(3).CountAsync());
        Assert.True(await people.OrderBy(x => x.Id).Skip(4).AnyAsync());
        Assert.False(await people.OrderBy(x => x.Id).Skip(5).AnyAsync());
    }

    [OracleFact]
    public async Task 超長的輸出欄位名稱也能分頁()
        => await SameAsync(q => q.OrderBy(x => x.Id).Skip(1).Take(2)
            .Select(x => new { ThisPropertyNameIsMuchLongerThanThirtyA = x.Id + 1, ThisPropertyNameIsMuchLongerThanThirtyB = x.Id + 2 }));

    [OracleFact]
    public async Task 字串搜尋()
    {
        foreach (var text in new[] { "b", "Bob", "小", "'", "\\", "%", "_", "\\n", "b's", "xyz" })
        {
            await FilterAsync(x => x.Name != null && x.Name.Contains(text));
            await FilterAsync(x => x.Name != null && x.Name.StartsWith(text));
            await FilterAsync(x => x.Name != null && x.Name.EndsWith(text));
            await FilterAsync(x => x.Name != null && !x.Name.Contains(text));
            await FilterAsync(x => x.Code != null && x.Code.Contains(text));
            await FilterAsync(x => x.Note != null && x.Note.Contains(text));
            await FilterAsync(x => x.Name != null && x.Name.Contains(EF.Constant(text)));
            await FilterAsync(x => x.Name != null && x.Name.StartsWith(EF.Constant(text)));
        }

        await FilterAsync(x => x.Code != null && x.Code.StartsWith("A"));
        await FilterAsync(x => x.Name != null && x.Name.Contains('明'));
        // 沒輸入關鍵字時要查得到全部
        var empty = "";
        await FilterAsync(x => x.Name != null && x.Name.Contains(empty));
        await FilterAsync(x => x.Name != null && x.Name.StartsWith(""));
        await using var db = Fixture.CreateContext();
        Assert.Equal(1, await db.People.CountAsync(x => EF.Functions.Like(x.Name!, "%小%")));
    }

    [OracleFact]
    public async Task 字串處理()
    {
        await SameAsync(q => q.Where(x => x.Name != null && x.Code != null).OrderBy(x => x.Id).Select(x => new
        {
            Upper = x.Name!.ToUpper(), Lower = x.Name.ToLower(), x.Name.Length, Sub = x.Name.Substring(1), Sub2 = x.Name.Substring(0, 2),
            Rep = x.Name.Replace("b", "XX"), Rep2 = x.Code!.Replace("A", ""), Idx = x.Name.IndexOf("b"), Idx2 = x.Name.IndexOf("b", 1),
            Trim = ("  " + x.Name + " \t").Trim(), Left = ("  " + x.Name).TrimStart(), Right = (x.Name + "  ").TrimEnd(),
            Text = "No." + x.Id, All = x.Name + x.Code + x.Id.ToString(),
        }));
        var full = "\u3000";
        await SameAsync(q => q.Where(x => x.Id == 1).Select(x => (full + x.Name + full).Trim()));
        await FilterAsync(x => x.Name != null && x.Name.ToUpper() == "BOB");
        await FilterAsync(x => string.IsNullOrWhiteSpace(x.Name));
        await FilterAsync(x => !string.IsNullOrWhiteSpace(x.Name));
        await FilterAsync(x => x.Id.ToString() == "3");
        await FilterAsync(x => string.Compare(x.Code, "B") > 0 && x.Code != null);

        var blank = "  ";
        await using var db = Fixture.CreateContext();
        Assert.Equal([1], await db.People.Where(x => x.Id == 1 && (blank + blank).Trim() == "").Select(x => x.Id).ToListAsync());
        Assert.Equal([1], await db.People.Where(x => x.Id == 1 && x.Code!.Replace("A1", "").Length == 0).Select(x => x.Id).ToListAsync());
        Assert.Equal([1], await db.People.Where(x => x.Id == 1 && x.Code!.Replace("A1", "") == "").Select(x => x.Id).ToListAsync());
    }

    [OracleFact]
    public async Task 日期()
    {
        await SameAsync(q => q.OrderBy(x => x.Id).Select(x => new
        {
            x.Created.Year, x.Created.Month, x.Created.Day, x.Created.Hour, x.Created.Minute, x.Created.Second, x.Created.Millisecond,
            x.Created.DayOfYear, x.Created.DayOfWeek, x.Created.Date,
            BornYear = x.Born.Year, BornHour = x.Born.Hour, BornMs = x.Born.Millisecond, BornDate = x.Born.Date,
            OffsetHour = x.Moment.Hour, OffsetDay = x.Moment.Day, DayYear = x.Day.Year, DayMonth = x.Day.Month,
        }));
        await SameAsync(q => q.OrderBy(x => x.Id).Select(x => new
        {
            D = x.Created.AddDays(1.5), H = x.Created.AddHours(-30), M = x.Created.AddMinutes(90), S = x.Created.AddSeconds(x.Id),
            Mo = x.Created.AddMonths(2), Y = x.Created.AddYears(-1), BornD = x.Born.AddDays(-40), BornMo = x.Born.AddMonths(1),
            DayD = x.Day.AddDays(3), DayMo = x.Day.AddMonths(1), DayY = x.Day.AddYears(2), OffsetMo = x.Moment.AddMonths(3),
        }));
        // 月底:1/31 加一個月是 2/28(不是 3/3);2/28 加一個月是 3/28(不是 3/31)
        var endOfJanuary = new DateTime(2026, 1, 31, 8, 0, 0);
        var endOfFebruary = new DateTime(2026, 2, 28, 8, 0, 0);
        var leapDay = new DateTime(2024, 2, 29, 8, 0, 0);
        await SameAsync(q => q.Where(x => x.Id == 1).Select(x => new
        {
            A = endOfJanuary.AddMonths(x.Id), B = endOfFebruary.AddMonths(x.Id), C = leapDay.AddYears(x.Id), D = endOfJanuary.AddMonths(-x.Id),
        }));
        var day = new DateTime(2026, 12, 3);
        await FilterAsync(x => x.Created.Date == day);
        await FilterAsync(x => x.Created >= day && x.Created < day.AddDays(1));
        await FilterAsync(x => x.Created.DayOfWeek == DayOfWeek.Friday);
        await FilterAsync(x => x.Born.Month == 1 && x.Born.Day > 2);
    }

    [OracleFact]
    public async Task 現在時間要和本機時間一致()
    {
        await using var db = Fixture.CreateContext();

        var row = await db.People.Where(x => x.Id == 1)
            .Select(x => new { x.Id, DateTime.Now, DateTime.UtcNow, DateTime.Today, Offset = DateTimeOffset.Now }).FirstAsync();

        Assert.True((DateTime.Now - row.Now).Duration() < TimeSpan.FromMinutes(2), $"Now={row.Now:O}");
        Assert.True((DateTime.UtcNow - row.UtcNow).Duration() < TimeSpan.FromMinutes(2), $"UtcNow={row.UtcNow:O}");
        Assert.Equal(DateTime.Today, row.Today);
        Assert.True((DateTimeOffset.Now - row.Offset).Duration() < TimeSpan.FromMinutes(2), $"Offset={row.Offset:O}");
        Assert.Equal(5, await db.People.CountAsync(x => x.Born < DateTime.Now));
    }

    [OracleFact]
    public async Task 數學()
    {
        await SameAsync(q => q.OrderBy(x => x.Id).Select(x => new
        {
            Abs = Math.Abs(x.Salary), Up = Math.Ceiling(x.Salary), Down = Math.Floor(x.Salary), Cut = Math.Truncate(x.Salary),
            AbsInt = Math.Abs(-x.Id), Sign = Math.Sign(x.Salary), Max = Math.Max(x.Id, 3), Min = Math.Min(x.Salary, 50m),
            R0 = Math.Round(x.Salary), R1 = Math.Round(x.Salary, 1), Away = Math.Round(x.Salary, 1, MidpointRounding.AwayFromZero),
            UpDouble = Math.Ceiling(x.Score), Sqrt = Math.Sqrt(x.Id * x.Id), Pow = Math.Round(Math.Pow(x.Id, 2)), RoundDouble = Math.Round(x.Score, 1),
        }));
        // 四捨六入五成雙:C# 的 Math.Round(2.5) 是 2,Oracle 的 ROUND 是 3
        await SameAsync(q => q.OrderBy(x => x.Id).Select(x => new
        {
            Half = Math.Round(x.Id + 0.5m), Neg = Math.Round(-x.Id - 0.5m), Cents = Math.Round(x.Id * 0.125m, 2),
            Away = Math.Round(x.Id + 0.5m, MidpointRounding.AwayFromZero), HalfDouble = Math.Round(x.Id + 0.5),
            AwayDouble = Math.Round(x.Id + 0.5, MidpointRounding.AwayFromZero),
        }));
    }

    [OracleFact]
    public async Task 超過1000筆的清單()
    {
        var ids = Enumerable.Range(3, 2500).ToList();
        await FilterAsync(x => ids.Contains(x.Id));
        await FilterAsync(x => !ids.Contains(x.Id));
        await FilterAsync(x => x.Active && !ids.Contains(x.Id) || x.Id == 5);
        await FilterAsync(x => EF.Constant(ids).Contains(x.Id));
        int?[] ages = [1, 2, 3, 4, 5, 6, 30, null];
        await FilterAsync(x => ages.Contains(x.Age));
        await FilterAsync(x => !ages.Contains(x.Age));
        List<string?> names = [.. Enumerable.Range(1, 1500).Select(i => "N" + i), "Bob", null];
        await FilterAsync(x => names.Contains(x.Name));
        await FilterAsync(x => !names.Contains(x.Name));
    }
}
