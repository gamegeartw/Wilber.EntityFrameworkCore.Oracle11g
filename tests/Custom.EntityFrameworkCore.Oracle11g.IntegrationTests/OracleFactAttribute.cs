namespace Custom.EntityFrameworkCore.Oracle11g.IntegrationTests;

/// <summary>需要真正的 11g;沒設定連線字串時會標示為「略過」,不會假裝通過。</summary>
public sealed class OracleFactAttribute : FactAttribute
{
    public const string Variable = "ORACLE11G_TEST_CONN";

    public static string? ConnectionString => Environment.GetEnvironmentVariable(Variable);

    public OracleFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            Skip = $"未設定環境變數 {Variable}(只能指向測試資料庫,測試會建立與刪除資料表)。";
        }
    }
}
