using System.Text;
using Microsoft.EntityFrameworkCore;
using Oracle.ManagedDataAccess.Client;

// 只讀檢查:只執行 SELECT,不會建立、修改或刪除任何東西。
Console.OutputEncoding = Encoding.UTF8;
Console.WriteLine("Oracle 11g 連線檢查(只讀,不會修改任何資料)");

var connectionString = Environment.GetEnvironmentVariable("ORACLE_CONN");
if (string.IsNullOrWhiteSpace(connectionString))
{
    connectionString = new OracleConnectionStringBuilder
    {
        DataSource = Ask("主機:連接埠/服務名(例如 10.0.0.1:1521/ORCL)"),
        UserID = Ask("帳號"),
        Password = AskPassword("密碼(輸入時不顯示)"),
        ConnectionTimeout = 30,
    }.ConnectionString;
}

// 驅動預設用特殊的網路訊號(OOB)停止查詢,經過 VPN 或防火牆可能失效,逾時就停不下來
OracleConfiguration.DisableOOB = true;

var failed = 0;
await using var db = new CheckContext(connectionString);
db.Database.SetCommandTimeout(30); // 任何一項太久就放棄,不佔用資料庫

if (await CheckAsync("登入", async () =>
    {
        await db.Database.OpenConnectionAsync();
        return "伺服器版本 " + db.Database.GetDbConnection().ServerVersion;
    }))
{
    await CheckAsync("資料庫編碼", async () => string.Join("、", await db.Database.SqlQuery<string>(
        $"SELECT PARAMETER || '=' || VALUE AS \"Value\" FROM NLS_DATABASE_PARAMETERS WHERE PARAMETER LIKE '%CHARACTERSET'").ToListAsync()));

    await CheckAsync("中文參數來回", async () =>
    {
        const string text = "中文測試:許功蓋、王小明";
        var result = (await db.Database.SqlQuery<string>($"SELECT {text} AS \"Value\" FROM DUAL").ToListAsync()).Single();
        return result == text ? result : throw new InvalidOperationException($"讀回的內容不同:{result}");
    });

    // 測試資料是查詢當下用 DUAL 產生的,不讀任何資料表,幾乎不佔資源,也能逐筆核對答案
    var items = Enumerable.Range(1, 2000)
        .Select(i => new Item { Id = i, GroupId = i % 7, Name = "品項" + i, Created = new DateTime(2020, 1, 1).AddDays(i) }).ToList();

    await CompareAsync("計數", q => q.GroupBy(x => 1).Select(g => g.Count()));
    await CompareAsync("分頁", q => q.OrderByDescending(x => x.Id).Skip(20).Take(10).Select(x => x.Name));
    await CompareAsync("字串與日期條件", q => q
        .Where(x => x.Name.StartsWith("品項1") && x.Created.Year == 2020 && x.Created > new DateTime(2020, 3, 1)).OrderBy(x => x.Id).Select(x => x.Id));
    var ids = Enumerable.Range(500, 1500).ToList();
    await CompareAsync("超過 1000 筆的清單", q => q.Where(x => ids.Contains(x.Id)).OrderBy(x => x.Id).Select(x => x.Id));
    await CompareAsync("分組", q => q.GroupBy(x => x.GroupId).OrderBy(g => g.Key).Select(g => g.Key * 1000000 + g.Sum(x => x.Id)));
    await CompareAsync("關聯", q => q.Where(x => x.Id <= 50).Join(q, x => x.Id, y => y.GroupId, (x, y) => x.Id * 10000 + y.Id).OrderBy(x => x));
    await CompareAsync("每組最新一筆", q => q.Where(x => x.Id < 7).OrderBy(x => x.Id)
        .Select(x => q.Where(y => y.GroupId == x.GroupId).OrderByDescending(y => y.Created).Select(y => y.Name).FirstOrDefault()));

    async Task CompareAsync<T>(string name, Func<IQueryable<Item>, IQueryable<T>> query) => await CheckAsync(name, async () =>
    {
        var expected = query(items.AsQueryable()).ToList();
        var actual = await query(db.Items).ToListAsync();
        return expected.SequenceEqual(actual) ? $"{actual.Count} 筆,內容正確" : throw new InvalidOperationException($"結果不同:預期 {expected.Count} 筆,實際 {actual.Count} 筆");
    });

    await CheckAsync("時間", async () =>
    {
        var now = await db.Items.Select(x => DateTime.Now).FirstAsync();
        return $"資料庫 {now:yyyy-MM-dd HH:mm:ss},本機 {DateTime.Now:yyyy-MM-dd HH:mm:ss}";
    });
}

Console.WriteLine(failed == 0 ? "結果:全部通過" : $"結果:{failed} 項失敗");
if (!Console.IsInputRedirected)
{
    Console.WriteLine("按 Enter 結束");
    Console.ReadLine();
}

return failed == 0 ? 0 : 1;

async Task<bool> CheckAsync(string name, Func<Task<string>> check)
{
    try
    {
        Console.WriteLine($"[通過] {name}:{await check()}");
        return true;
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"[失敗] {name}");
        for (var e = ex; e is not null; e = e.InnerException)
        {
            Console.WriteLine($"       {e.GetType().Name}:{e.Message}");
        }

        return false;
    }
}

static string Ask(string label)
{
    Console.Write(label + ":");
    return Console.ReadLine() ?? "";
}

static string AskPassword(string label)
{
    Console.Write(label + ":");
    var password = new StringBuilder();
    while (Console.ReadKey(intercept: true) is var key && key.Key != ConsoleKey.Enter)
    {
        if (key.Key == ConsoleKey.Backspace)
        {
            if (password.Length > 0) password.Length--;
        }
        else if (!char.IsControl(key.KeyChar))
        {
            password.Append(key.KeyChar);
        }
    }

    Console.WriteLine();
    return password.ToString();
}

internal class Item
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public string Name { get; set; } = "";
    public DateTime Created { get; set; }
}

internal class CheckContext(string connectionString) : DbContext
{
    public DbSet<Item> Items => Set<Item>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseOracle11g(connectionString);

    protected override void OnModelCreating(ModelBuilder model)
        => model.Entity<Item>(e =>
        {
            e.HasNoKey().ToSqlQuery("""
                SELECT LEVEL AS "Id", MOD(LEVEL, 7) AS "GroupId", N'品項' || TO_NCHAR(LEVEL) AS "Name", DATE '2020-01-01' + LEVEL AS "Created"
                FROM DUAL CONNECT BY LEVEL <= 2000
                """);
            e.Property(x => x.Created).HasColumnType("DATE");
        });
}
