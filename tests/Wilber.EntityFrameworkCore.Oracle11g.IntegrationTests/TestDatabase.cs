using Oracle.ManagedDataAccess.Client;

namespace Wilber.EntityFrameworkCore.Oracle11g.IntegrationTests;

/// <summary>直接用驅動操作測試資料庫,不經過要測的 provider。</summary>
internal static class TestDatabase
{
    public static async Task ExecAsync(params string[] statements)
    {
        await using var conn = await OpenAsync();
        foreach (var sql in statements)
        {
            await using var cmd = new OracleCommand(sql, conn);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    public static async Task<string?> ScalarAsync(string sql)
    {
        await using var conn = await OpenAsync();
        await using var cmd = new OracleCommand(sql, conn);
        return Convert.ToString(await cmd.ExecuteScalarAsync());
    }

    /// <summary>刪除測試物件;本來就不存在時略過。</summary>
    public static async Task DropAsync(string kind, params string[] names)
    {
        foreach (var name in names)
        {
            try { await ExecAsync($"DROP {kind} \"{name}\"" + (kind == "TABLE" ? " CASCADE CONSTRAINTS PURGE" : "")); }
            catch (OracleException ex) when (ex.Number is 942 or 2289) { }
        }
    }

    private static async Task<OracleConnection> OpenAsync()
    {
        var conn = new OracleConnection(OracleFactAttribute.ConnectionString);
        await conn.OpenAsync();
        return conn;
    }
}
