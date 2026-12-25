using System.Data;
using System.Runtime.InteropServices;
using Oracle.ManagedDataAccess.Client;

// 用法:
//   ORACLE_CONN="User Id=...;Password=...;Data Source=主機:1521/服務名" dotnet run -f net10.0 [-- --write]
// 預設只讀(可對正式機執行);加 --write 才會建立測試物件,只能用在測試 DB。
var connectionString = Environment.GetEnvironmentVariable("ORACLE_CONN");
if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine("請先設定環境變數 ORACLE_CONN。");
    return 2;
}

var write = args.Contains("--write");
var failed = 0;
Console.WriteLine($"執行環境:{RuntimeInformation.FrameworkDescription},模式:{(write ? "讀寫" : "只讀")}");

await using var conn = new OracleConnection(connectionString);

if (!await CheckAsync("登入", async () =>
    {
        await conn.OpenAsync();
        return $"伺服器版本 {conn.ServerVersion}";
    }))
{
    return 1;
}

await CheckAsync("SELECT dual", async () => Expect(1m, await ScalarAsync("SELECT 1 FROM dual")));
await CheckAsync("繫結參數與中文", async () =>
    Expect("中文測試", await ScalarAsync("SELECT :p FROM dual", new OracleParameter("p", OracleDbType.NVarchar2) { Value = "中文測試" })));
await CheckAsync("日期", async () =>
    Expect(new DateTime(2026, 12, 25, 13, 14, 15), await ScalarAsync("SELECT TO_DATE('2026-12-25 13:14:15','YYYY-MM-DD HH24:MI:SS') FROM dual")));
await CheckAsync("時區時間", async () => (await ScalarAsync("SELECT SYSTIMESTAMP FROM dual"))!.ToString()!);
await CheckAsync("ROWNUM 分頁", async () =>
    Expect(5m, await ScalarAsync("SELECT COUNT(*) FROM (SELECT t.*, ROWNUM r FROM (SELECT LEVEL n FROM dual CONNECT BY LEVEL <= 20 ORDER BY n) t WHERE ROWNUM <= 15) WHERE r > 10")));

if (write)
{
    await WriteChecksAsync();
}

Console.WriteLine(failed == 0 ? "結果:全部通過" : $"結果:{failed} 項失敗");
return failed == 0 ? 0 : 1;

async Task WriteChecksAsync()
{
    const string table = "SPIKE_T";
    const string proc = "SPIKE_P";
    try
    {
        await CheckAsync("建表", async () =>
        {
            await ExecAsync($"CREATE TABLE {table} (ID NUMBER(10) PRIMARY KEY, NAME NVARCHAR2(50), D DATE, C CLOB, B BLOB)");
            return "OK";
        });
        await CheckAsync("寫入再讀回(中文、CLOB、BLOB)", async () =>
        {
            var clob = string.Concat(Enumerable.Repeat("大字串", 20000));
            var blob = new byte[100_000];
            new Random(1).NextBytes(blob);
            var date = new DateTime(2026, 12, 25, 1, 2, 3);
            await ExecAsync($"INSERT INTO {table} VALUES (1, :n, :d, :c, :b)",
                new OracleParameter("n", OracleDbType.NVarchar2) { Value = "王小明" },
                new OracleParameter("d", OracleDbType.Date) { Value = date },
                new OracleParameter("c", OracleDbType.Clob) { Value = clob },
                new OracleParameter("b", OracleDbType.Blob) { Value = blob });
            await using var cmd = new OracleCommand($"SELECT NAME, D, C, B FROM {table} WHERE ID = 1", conn);
            await using var reader = await cmd.ExecuteReaderAsync();
            if (!await reader.ReadAsync()) throw new InvalidOperationException("讀不到剛寫入的資料");
            Expect("王小明", reader.GetString(0));
            Expect(date, reader.GetDateTime(1));
            if (reader.GetString(2) != clob) throw new InvalidOperationException("CLOB 內容不同");
            if (!((byte[])reader.GetValue(3)).AsSpan().SequenceEqual(blob)) throw new InvalidOperationException("BLOB 內容不同");
            return "OK";
        });
        await CheckAsync("交易回復", async () =>
        {
            await using (var tx = conn.BeginTransaction())
            {
                await ExecAsync($"INSERT INTO {table} (ID) VALUES (2)");
                await tx.RollbackAsync();
            }
            return Expect(0m, await ScalarAsync($"SELECT COUNT(*) FROM {table} WHERE ID = 2"));
        });
        await CheckAsync("交易提交", async () =>
        {
            await using (var tx = conn.BeginTransaction())
            {
                await ExecAsync($"INSERT INTO {table} (ID) VALUES (3)");
                await tx.CommitAsync();
            }
            return Expect(1m, await ScalarAsync($"SELECT COUNT(*) FROM {table} WHERE ID = 3"));
        });
        await CheckAsync("RETURNING 取回 ID", async () =>
        {
            var id = new OracleParameter("id", OracleDbType.Int32, ParameterDirection.Output);
            await ExecAsync($"INSERT INTO {table} (ID) VALUES (4) RETURNING ID INTO :id", id);
            return Expect("4", id.Value.ToString());
        });
        await CheckAsync("預存程序與 REF CURSOR", async () =>
        {
            await ExecAsync($"CREATE PROCEDURE {proc}(a IN NUMBER, b OUT NUMBER, c OUT SYS_REFCURSOR) AS BEGIN b := a * 2; OPEN c FOR SELECT a + 1 X FROM dual; END;");
            await using var cmd = new OracleCommand(proc, conn) { CommandType = CommandType.StoredProcedure };
            cmd.Parameters.Add("a", OracleDbType.Int32).Value = 21;
            var output = cmd.Parameters.Add("b", OracleDbType.Int32, ParameterDirection.Output);
            cmd.Parameters.Add("c", OracleDbType.RefCursor, ParameterDirection.Output);
            await using var reader = await cmd.ExecuteReaderAsync();
            if (!await reader.ReadAsync()) throw new InvalidOperationException("REF CURSOR 沒有資料");
            Expect(22m, reader.GetDecimal(0));
            return Expect("42", output.Value.ToString());
        });
    }
    finally
    {
        // 只清掉自己建的測試物件;沒建成功就會找不到,可以忽略
        foreach (var sql in new[] { $"DROP PROCEDURE {proc}", $"DROP TABLE {table} PURGE" })
        {
            try { await ExecAsync(sql); }
            catch (OracleException ex) when (ex.Number is 942 or 4043) { }
        }
    }
}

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
        Console.WriteLine($"[失敗] {name}:{ex.GetType().Name} {ex.Message}");
        for (var inner = ex.InnerException; inner != null; inner = inner.InnerException)
            Console.WriteLine($"       原因:{inner.GetType().Name} {inner.Message}");
        return false;
    }
}

async Task<object?> ScalarAsync(string sql, params OracleParameter[] parameters)
{
    await using var cmd = new OracleCommand(sql, conn) { BindByName = true };
    cmd.Parameters.AddRange(parameters);
    return await cmd.ExecuteScalarAsync();
}

async Task ExecAsync(string sql, params OracleParameter[] parameters)
{
    await using var cmd = new OracleCommand(sql, conn) { BindByName = true };
    cmd.Parameters.AddRange(parameters);
    await cmd.ExecuteNonQueryAsync();
}

static string Expect(object expected, object? actual) =>
    Equals(expected, actual) ? $"{actual}" : throw new InvalidOperationException($"預期 {expected},實際 {actual}");
