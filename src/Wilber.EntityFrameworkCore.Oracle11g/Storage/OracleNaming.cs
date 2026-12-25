using System.Text;

namespace Wilber.EntityFrameworkCore.Oracle11g.Storage;

/// <summary>處理 11g 的命名限制:最長 30 bytes,參數名稱不可用保留字。</summary>
internal static class OracleNaming
{
    private const int MaxBytes = 30;
    private const int HashLength = 9; // 底線 + 8 碼雜湊

    // 由 11g 實測會出現 ORA-01745 的字
    private static readonly HashSet<string> ReservedWords = new(
        """
        ACCESS ADD ALL ALTER AND ANY AS ASC AUDIT BETWEEN BY CHAR CHECK CLUSTER COLUMN COMMENT COMPRESS CONNECT CREATE CURRENT
        DATE DECIMAL DEFAULT DELETE DESC DISTINCT DROP ELSE EXCLUSIVE EXISTS FILE FLOAT FOR FROM GRANT GROUP HAVING IDENTIFIED
        IMMEDIATE IN INCREMENT INDEX INITIAL INSERT INTEGER INTERSECT INTO IS LEVEL LIKE LOCK LONG MAXEXTENTS MINUS MLSLABEL MODE
        MODIFY NOAUDIT NOCOMPRESS NOT NOWAIT NULL NUMBER OF OFFLINE ON ONLINE OPTION OR ORDER PCTFREE PRIOR PRIVILEGES PUBLIC RAW
        RENAME RESOURCE REVOKE ROW ROWID ROWNUM ROWS SELECT SESSION SET SHARE SIZE SMALLINT START SUCCESSFUL SYNONYM SYSDATE TABLE
        THEN TO TRIGGER UID UNION UNIQUE UPDATE USER VALIDATE VALUES VARCHAR VARCHAR2 VIEW WHENEVER WHERE WITH
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>轉成可安全綁定的參數名稱(不含冒號);本來就安全的名稱會原樣保留。</summary>
    public static string ToParameterName(string name)
    {
        name = name.TrimStart(':');
        var isAscii = name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
        if (isAscii && name.Length is > 0 and <= MaxBytes && char.IsAsciiLetter(name[0]) && !ReservedWords.Contains(name))
        {
            return name;
        }

        var prefixed = "p_" + (isAscii ? name : string.Concat(name.Where(c => char.IsAsciiLetterOrDigit(c) || c == '_')));
        return isAscii && prefixed.Length <= MaxBytes
            ? prefixed
            : prefixed[..Math.Min(prefixed.Length, MaxBytes - HashLength)] + Hash(name);
    }

    /// <summary>超過長度的識別字(多半是查詢別名)縮短並加上雜湊,同一個名字永遠得到同一個結果。</summary>
    public static string ToIdentifier(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (name.Contains('"') || name.Contains('\0'))
        {
            throw new ArgumentException($"Oracle 識別字不可包含雙引號:{name}", nameof(name));
        }

        if (name.Sum(ByteCount) <= MaxBytes)
        {
            return name;
        }

        var builder = new StringBuilder();
        var bytes = 0;
        foreach (var c in name)
        {
            bytes += c < 128 ? 1 : 3; // 反正都要改名了,就用最寬的 UTF-8 計算,任何資料庫都放得下
            if (bytes > MaxBytes - HashLength || char.IsSurrogate(c)) break;
            builder.Append(c);
        }

        return builder.Append(Hash(name)).ToString();
    }

    // 中文在 Big5 佔 2 bytes、UTF-8 佔 3 bytes。採 2 才不會誤改 Big5 資料庫裡合法的名稱;
    // UTF-8 資料庫若因此太長,Oracle 會明確回報 ORA-00972。
    private static int ByteCount(char c) => c < 128 ? 1 : 2;

    // string.GetHashCode 每次執行都不同,這裡要固定,所以用 FNV-1a
    private static string Hash(string name)
        => "_" + Encoding.UTF8.GetBytes(name).Aggregate(2166136261u, (hash, b) => unchecked((hash ^ b) * 16777619u)).ToString("X8");
}
