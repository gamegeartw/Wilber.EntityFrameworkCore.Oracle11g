namespace Custom.EntityFrameworkCore.Oracle11g.Unsupported;

/// <summary>做不到的功能一律清楚報錯,不送出 11g 看不懂或結果可能有錯的 SQL。</summary>
internal static class NotSupported
{
    public static NotSupportedException Apply()
        => new("Oracle 11g 沒有 CROSS APPLY / OUTER APPLY,這個查詢無法翻譯;請改寫成 Join,或拆成兩次查詢。");

    public static NotSupportedException NestedCorrelation()
        => new("這個子查詢隔了兩層才用到外層的資料表,Oracle 11g 看不到外層欄位,無法執行;請改寫成 Join,或拆成兩次查詢。");

    public static NotSupportedException ToText()
        => new("Oracle 把小數、日期等轉成文字的格式和 C# 不同,無法翻譯;請先查出資料,再用 C# 組成文字。");

    public static NotSupportedException StoredProcedure()
        => new("Oracle 11g provider 不支援把新增、修改、刪除對應到預存程序;請改用 ExecuteSqlAsync 呼叫。");

    public static NotSupportedException DatabaseLifetime()
        => new("Oracle 的資料庫與使用者需由 DBA 建立或刪除,provider 不提供這個功能。");

    public static NotSupportedException Scaffolding()
        => new("Oracle 11g provider 不支援從資料庫反向產生程式碼(dotnet ef dbcontext scaffold)。");

    public static NotSupportedException IdempotentScript()
        => new("Oracle 11g provider 不支援 --idempotent 腳本;請用 dotnet ef migrations script <起點> <終點> 指定範圍。");

    public static NotSupportedException AlterComputedColumn(string table, string column)
        => new($"不能直接修改計算欄位 {table}.{column};請在遷移裡先 DropColumn 再 AddColumn(原本若是一般欄位,資料會消失)。");

    public static NotSupportedException StoredComputedColumn(string table, string column)
        => new($"Oracle 11g 的計算欄位只能是虛擬的,不能實際存起來({table}.{column});請把 stored 改成 false。");

    public static NotSupportedException RowVersion(string table, string column)
        => new($"Oracle 11g 沒有 rowversion({table}.{column});請改用整數欄位加上 IsConcurrencyToken(),並在程式裡自己加一。");

    public static NotSupportedException Collation(string table, string column)
        => new($"Oracle 11g 不能為單一欄位設定定序({table}.{column})。");

    public static NotSupportedException FilteredIndex(string index)
        => new($"Oracle 11g 沒有篩選索引({index});請拿掉 HasFilter()。");

    public static NotSupportedException ForeignKeyAction(string? foreignKey)
        => new($"Oracle 11g 的外鍵只支援刪除時 Cascade 或 SetNull,不支援 ON UPDATE 或 SetDefault({foreignKey})。");

    public static NotSupportedException ChangeSchema(string name)
        => new($"Oracle 不能把 {name} 搬到別的 schema,也不能替別的帳號的 sequence 改名;請由 DBA 處理。");

    public static NotSupportedException RestartSequence(string sequence)
        => new($"Oracle 11g 不能重設 sequence 的目前號碼({sequence});請在遷移裡先 DropSequence 再 CreateSequence。");
}
