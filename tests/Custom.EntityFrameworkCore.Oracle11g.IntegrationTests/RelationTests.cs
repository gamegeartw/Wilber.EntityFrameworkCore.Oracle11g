using Microsoft.EntityFrameworkCore;

namespace Custom.EntityFrameworkCore.Oracle11g.IntegrationTests;

[Collection(OracleCollection.Name)]
public class RelationTests(ShopFixture shop) : IClassFixture<ShopFixture>
{
    private async Task SameAsync<T>(Func<IQueryable<Customer>, IQueryable<Order>, IQueryable<Line>, IQueryable<T>> query)
    {
        var expected = query(shop.Customers.AsQueryable(), shop.Orders.AsQueryable(), shop.Lines.AsQueryable()).ToList();
        await using var db = new ShopContext();
        var actual = await query(db.Customers, db.Orders, db.Lines).ToListAsync();
        CompareTestBase.AssertSame(expected, actual);
    }

    [OracleFact]
    public async Task Include()
    {
        foreach (var split in new[] { false, true })
        {
            await using var db = new ShopContext();
            var query = db.Customers.Include(c => c.Orders.OrderBy(o => o.Id)).ThenInclude(o => o.Lines.OrderBy(l => l.Id)).OrderBy(c => c.Id);

            CompareTestBase.AssertSame(shop.Customers, await (split ? query.AsSplitQuery() : query.AsSingleQuery()).ToListAsync());
            // 分頁加 Include
            CompareTestBase.AssertSame(shop.Customers.Skip(1).Take(2).ToList(),
                await (split ? query.Skip(1).Take(2).AsSplitQuery() : query.Skip(1).Take(2)).ToListAsync());
        }
    }

    [OracleFact]
    public async Task Include篩選後的子資料()
    {
        await using var db = new ShopContext();

        var customers = await db.Customers.AsNoTracking().OrderBy(c => c.Id)
            .Include(c => c.Orders.Where(o => o.Paid).OrderByDescending(o => o.Date).Take(1)).ToListAsync();

        Assert.Equal([[1 + 2], [], [6], []], customers.Select(c => c.Orders.Select(o => o.Id).ToArray()).ToArray());
    }

    [OracleFact]
    public async Task 導覽屬性()
    {
        await SameAsync((c, o, l) => o.OrderBy(x => x.Id).Select(x => new { x.Id, Name = x.Customer == null ? null : x.Customer.Name }));
        await SameAsync((c, o, l) => o.Where(x => x.Customer != null && x.Customer.City == "台北").OrderBy(x => x.Id).Select(x => x.Id));
        await SameAsync((c, o, l) => l.Where(x => x.Order.Customer!.Name == "Bob").OrderBy(x => x.Id).Select(x => new { x.Id, x.Order.No }));
        await SameAsync((c, o, l) => c.OrderBy(x => x.Id).Select(x => new
        {
            x.Name, Count = x.Orders.Count, Paid = x.Orders.Count(y => y.Paid), Any = x.Orders.Any(y => !y.Paid), All = x.Orders.All(y => y.Paid),
            Total = x.Orders.SelectMany(y => y.Lines).Sum(z => z.Qty * z.Price), Last = x.Orders.Max(y => (DateTime?)y.Date),
        }));
        await SameAsync((c, o, l) => c.Where(x => x.Orders.Any(y => y.Lines.Any(z => z.Product == "紙"))).OrderBy(x => x.Id).Select(x => x.Id));
        await SameAsync((c, o, l) => c.Where(x => !x.Orders.Any()).Select(x => x.Id));
        await SameAsync((c, o, l) => c.OrderByDescending(x => x.Orders.Count).ThenBy(x => x.Id).Select(x => x.Id).Take(2));
    }

    [OracleFact]
    public async Task 輸出巢狀清單()
        => await SameAsync((c, o, l) => c.OrderBy(x => x.Id).Select(x => new
        {
            x.Name, Orders = x.Orders.OrderByDescending(y => y.Date).Select(y => new { y.No, Lines = y.Lines.OrderBy(z => z.Id).Select(z => z.Product).ToList() }).ToList(),
        }));

    [OracleFact]
    public async Task 每組取前幾筆()
    {
        await SameAsync((c, o, l) => c.OrderBy(x => x.Id).Select(x => new
        {
            x.Id, Top = x.Orders.OrderByDescending(y => y.Date).Take(2).Select(y => y.Id).ToList(),
            Rest = x.Orders.OrderByDescending(y => y.Date).Skip(1).Select(y => y.Id).ToList(),
        }));
        // 每位客戶最新的一筆
        await SameAsync((c, o, l) => c.OrderBy(x => x.Id).Select(x => new
        {
            x.Id, LastNo = x.Orders.OrderByDescending(y => y.Date).Select(y => y.No).FirstOrDefault(),
            LastDate = x.Orders.OrderByDescending(y => y.Date).Select(y => (DateTime?)y.Date).FirstOrDefault(),
            FirstNo = x.Orders.OrderBy(y => y.No).Select(y => y.No).FirstOrDefault(),
        }));
        await SameAsync((c, o, l) => c.OrderBy(x => x.Id).Select(x => x.Orders.OrderByDescending(y => y.Date).FirstOrDefault()).Select(x => x == null ? null : x.No));
        await SameAsync((c, o, l) => c.Where(x => x.Orders.OrderByDescending(y => y.Date).Select(y => y.Paid).FirstOrDefault()).OrderBy(x => x.Id).Select(x => x.Id));
        await SameAsync((c, o, l) => c.Where(x => x.Orders.OrderByDescending(y => y.Date).Select(y => y.No).FirstOrDefault() == "A2").Select(x => x.Id));
        await SameAsync((c, o, l) => c.Where(x => x.Orders.Where(y => y.Id == 4).Select(y => y.No).FirstOrDefault() == "B1").Select(x => x.Id));
        await SameAsync((c, o, l) => o.Where(x => x.CustomerId != null).GroupBy(x => x.CustomerId).OrderBy(g => g.Key)
            .Select(g => g.OrderByDescending(x => x.Date).First().Id));
    }

    [OracleFact]
    public async Task 各種Join()
    {
        await SameAsync((c, o, l) => from x in c join y in o on x.Id equals y.CustomerId orderby y.Id select new { x.Name, y.No });
        await SameAsync((c, o, l) => from x in c join y in o on x.Id equals y.CustomerId into ys from y in ys.DefaultIfEmpty()
            orderby x.Id, y == null ? 0 : y.Id select new { x.Name, No = y == null ? null : y.No });
        await SameAsync((c, o, l) => from x in c from y in o where x.Id == y.CustomerId && y.Paid orderby y.Id select new { x.Id, OrderId = y.Id });
        await SameAsync((c, o, l) => (from x in c from y in l select new { C = x.Id, L = y.Id }).OrderBy(x => x.C).ThenBy(x => x.L));
        await SameAsync((c, o, l) => c.SelectMany(x => x.Orders.Where(y => y.Paid), (x, y) => new { x.Name, y.Id }).OrderBy(x => x.Id));
        await SameAsync((c, o, l) => c.LeftJoin(o, x => x.Id, y => y.CustomerId, (x, y) => new { x.Id, No = y == null ? null : y.No }).OrderBy(x => x.Id).ThenBy(x => x.No));
        await SameAsync((c, o, l) => (from x in o join y in l on new { A = x.Id, B = x.Paid } equals new { A = y.OrderId, B = true } orderby y.Id select y.Id));
    }

    [OracleFact]
    public async Task 分組()
    {
        await SameAsync((c, o, l) => l.GroupBy(x => x.Product).Select(g => new
        {
            g.Key, Count = g.Count(), Sum = g.Sum(x => x.Qty * x.Price), Avg = g.Average(x => x.Price * 4), Max = g.Max(x => x.Qty),
            Many = g.Count(x => x.Qty > 2), Kinds = g.Select(x => x.Price).Distinct().Count(),
        }).OrderBy(x => x.Count).ThenBy(x => x.Sum));
        await SameAsync((c, o, l) => o.GroupBy(x => x.CustomerId).Where(g => g.Count() > 1).OrderByDescending(g => g.Count()).Select(g => new { g.Key, N = g.Count() }));
        await SameAsync((c, o, l) => o.GroupBy(x => new { x.CustomerId, x.Paid }).Select(g => new { g.Key.CustomerId, g.Key.Paid, N = g.Count() }).OrderBy(x => x.CustomerId).ThenBy(x => x.Paid));
        await SameAsync((c, o, l) => o.GroupBy(x => x.Date.Year).Select(g => new { g.Key, N = g.Count() }));
        await SameAsync((c, o, l) => o.GroupBy(x => 1).Select(g => new { Min = g.Min(x => x.Date), Max = g.Max(x => x.Date), N = g.Count() }));
        await SameAsync((c, o, l) => o.GroupBy(x => x.Id > 3).Select(g => new { g.Key, N = g.Count() }).OrderBy(x => x.Key));
        await SameAsync((c, o, l) => l.GroupBy(x => x.Order.Customer!.Name).Select(g => new { g.Key, Total = g.Sum(x => x.Qty) }).OrderByDescending(x => x.Total).Skip(1).Take(2));
        await using var db = new ShopContext();
        Assert.Equal([1, 2, 3], (await db.Orders.Where(x => x.CustomerId != null).GroupBy(x => x.CustomerId).ToListAsync()).Single(g => g.Key == 1).Select(x => x.Id).Order());
    }

    [OracleFact]
    public async Task 集合運算()
    {
        await SameAsync((c, o, l) => c.Select(x => x.Id).Union(o.Select(x => x.Id)).OrderBy(x => x));
        await SameAsync((c, o, l) => c.Select(x => x.Id).Concat(o.Select(x => x.Id)).OrderBy(x => x));
        await SameAsync((c, o, l) => o.Select(x => x.Id).Except(c.Select(x => x.Id)).OrderBy(x => x));
        await SameAsync((c, o, l) => o.Select(x => x.Id).Intersect(c.Select(x => x.Id)).OrderBy(x => x));
        await SameAsync((c, o, l) => o.Select(x => x.Id).Except(c.Select(x => x.Id).Except(l.Where(x => x.Id < 3).Select(x => x.Id))).OrderBy(x => x));
        await SameAsync((c, o, l) => o.Where(x => x.Paid).Union(o.Where(x => x.Id < 3)).OrderBy(x => x.Id).Skip(1).Take(3).Select(x => x.No));
        await SameAsync((c, o, l) => o.OrderBy(x => x.Id).Take(2).Concat(o.OrderByDescending(x => x.Id).Take(2)).OrderBy(x => x.Id).Select(x => x.Id));
        // 一邊是欄位、一邊是固定值或 null
        await SameAsync((c, o, l) => c.Select(x => new { x.Id, Text = (string?)x.Name }).Concat(o.Select(x => new { x.Id, Text = (string?)null })).OrderBy(x => x.Id).ThenBy(x => x.Text));
        // NVARCHAR2 與 VARCHAR2 混合
        await SameAsync((c, o, l) => c.Where(x => x.Id == 1).Select(x => new { K = 1, Text = (string?)x.Name }).Concat(c.Where(x => x.Id == 1).Select(x => new { K = 2, Text = x.City })).OrderBy(x => x.K));
    }

    [OracleFact]
    public async Task 子查詢()
    {
        await SameAsync((c, o, l) => c.Where(x => o.Where(y => y.Paid).Select(y => y.CustomerId).Contains(x.Id)).OrderBy(x => x.Id).Select(x => x.Id));
        await SameAsync((c, o, l) => c.Where(x => !o.Select(y => y.CustomerId).Contains(x.Id)).OrderBy(x => x.Id).Select(x => x.Id));
        await SameAsync((c, o, l) => l.Where(x => x.Price > l.Average(y => y.Price)).OrderBy(x => x.Id).Select(x => x.Id));
        await SameAsync((c, o, l) => o.Where(x => x.Date == o.Where(y => y.CustomerId == x.CustomerId).Max(y => y.Date)).OrderBy(x => x.Id).Select(x => x.Id));
        await SameAsync((c, o, l) => c.OrderBy(x => x.Id).Select(x => x.City ?? x.Name));
        await SameAsync((c, o, l) => c.OrderBy(x => x.Id).Select(x => x.Id == 1 ? x.City : x.Name));
    }

    [OracleFact]
    public async Task 混合情境()
    {
        await SameAsync((c, o, l) => c.OrderBy(x => x.Id).Select(x => new { x.Id, N = x.Orders.Select(y => y.Paid).Distinct().Count() }));
        // null 也算一種
        await SameAsync((c, o, l) => c.OrderBy(x => x.Id).Select(x => new { x.Id, N = x.Orders.Select(y => y.No).Distinct().Count() }));
        await SameAsync((c, o, l) => c.Where(x => x.Orders.Sum(y => y.Lines.Count) > 2).OrderBy(x => x.Id).Select(x => x.Name));
        await SameAsync((c, o, l) => o.Where(x => x.Customer != null).Select(x => x.Customer!.City).Distinct().OrderBy(x => x));
        // 第一張訂單的第一個品項:子查詢裡還有子查詢
        await SameAsync((c, o, l) => c.OrderBy(x => x.Id).Select(x => x.Orders.OrderBy(y => y.Date)
            .Select(y => y.Lines.OrderBy(z => z.Id).Select(z => z.Product).FirstOrDefault()).FirstOrDefault()));
        await SameAsync((c, o, l) => c.OrderBy(x => x.Id).Select(x => new { x.Id, Has = x.Orders.OrderBy(y => y.Date).Select(y => y.Id > 2).FirstOrDefault() }));
        await SameAsync((c, o, l) => l.GroupBy(x => new { x.Order.CustomerId, x.Product }).Where(g => g.Sum(x => x.Qty) > 1)
            .Select(g => new { g.Key.CustomerId, g.Key.Product, Sum = g.Sum(x => x.Qty) }).OrderByDescending(x => x.Sum).Skip(1).Take(2));
        await SameAsync((c, o, l) => c.Join(l.GroupBy(x => x.Order.CustomerId).Select(g => new { Id = g.Key, Sum = g.Sum(x => x.Qty) }),
            x => x.Id, y => y.Id, (x, y) => new { x.Name, y.Sum }).OrderBy(x => x.Sum));
        await SameAsync((c, o, l) => c.OrderBy(x => x.Id).Select(x => (x.City ?? "無") + "-" + x.Name + "-" + x.Orders.Count));
        await SameAsync((c, o, l) => c.OrderBy(x => x.Id).Select(x => x.City == x.Name ? "same" : x.City == null ? "none" : x.City));
        // 有 null 的關聯鍵不可互相配對
        await SameAsync((c, o, l) => (from a in o join b in o on a.CustomerId equals b.CustomerId where a.Id < b.Id orderby a.Id, b.Id select new { A = a.Id, B = b.Id }));
        // 沒有任何明細時,加總是 0、最大值是 null
        await SameAsync((c, o, l) => o.OrderBy(x => x.Id).Select(x => new { x.Id, Sum = x.Lines.Sum(y => y.Price), Max = x.Lines.Max(y => (decimal?)y.Price), Avg = x.Lines.Average(y => (int?)y.Qty) }));
    }

    [OracleFact]
    public async Task 十一G做不到的查詢要清楚報錯()
    {
        await using var db = new ShopContext();

        // 需要 APPLY
        var apply = await Assert.ThrowsAsync<NotSupportedException>(() => db.Customers
            .SelectMany(c => db.Orders.Where(o => o.Id > c.Id).OrderBy(o => o.Id).Take(1), (c, o) => new { c.Id, OrderId = o.Id }).ToListAsync());
        Assert.Contains("APPLY", apply.Message);

        // 外層欄位隔了兩層,11g 看不到
        var nested = await Assert.ThrowsAsync<NotSupportedException>(() => db.Customers
            .Where(c => c.Orders.OrderBy(o => o.Id).Skip(1).Any()).ToListAsync());
        Assert.Contains("兩層", nested.Message);

        var union = await Assert.ThrowsAsync<NotSupportedException>(() => db.Customers
            .Select(c => c.Orders.Select(o => o.Id).Union(db.Lines.Where(l => l.Id == c.Id).Select(l => l.Id)).Count()).ToListAsync());
        Assert.Contains("兩層", union.Message);
    }
}
