# Wilber.EntityFrameworkCore.Oracle11g

**English** first, [繁體中文](#繁體中文) below.

An unofficial Entity Framework Core 10 provider written for **Oracle 11g (11.2)**, so .NET 10 apps can keep using older Oracle databases.

> **Preview. Not recommended for production yet.** Not yet verified: existing real-world schemas, concurrent load, and performance on large data sets.

## Why

Oracle's official EF Core 10 package requires the 23.x driver, which only supports Oracle 19c and later. This provider uses the 3.21.x driver, which can still connect to 11g, and generates only SQL that 11g understands. If all your databases are 19c or later, use the official package instead.

## Install

```shell
dotnet add package Wilber.EntityFrameworkCore.Oracle11g --prerelease
```

Requires `net10.0`. Remove `Oracle.EntityFrameworkCore` first: the two packages need different driver versions and cannot be used in the same app.

## Quick start

```csharp
services.AddDbContext<MyDbContext>(o => o.UseOracle11g(connectionString));
```

No compatibility setting is needed. When moving from the official package, change `UseOracle` to `UseOracle11g` and remove `UseOracleSQLCompatibility(...)`.

## Tested versions

| Oracle version | 54 integration tests (2026-12-25) |
|---|---|
| 11.2.0.2 (XE), 11.2.0.4 | Passed |
| 18c (XE 18.4), 21c (XE 21.3) | Passed |
| 19c | Not tested directly; expected to work, since 18c and 21c pass |

## Features

- LINQ queries: filtering, paging (`ROWNUM`), joins, `Include`, `GroupBy`, set operations, subqueries, and `Contains` with more than 1,000 values
- String, date and math functions
- `SaveChanges`, transactions, concurrency tokens, `ExecuteUpdate` and `ExecuteDelete`
- Migrations, including `dotnet ef migrations add`, `database update` and `migrations script`

**Not supported:** scaffolding from an existing database, stored procedure mapping for saves, queries that need `APPLY`, and idempotent migration scripts.

## Primary keys

11g has no identity columns, so integer keys use sequences:

```csharp
// 1. Default: uses a sequence named SEQ_<table>
// 2. Use a specific sequence, no trigger needed
e.Property(x => x.Id).UseSequence("ORDER_SEQ");
// 3. An existing trigger already assigns the key: this line is required
e.Property(x => x.Id).ValueGeneratedOnAdd();
// 4. Let migrations create both the sequence and the trigger
e.Property(x => x.Id).UseSequenceTrigger("ORDER_SEQ", "ORDER_BI");
```

## Things to know

- Oracle treats an empty string as `NULL`, so a required text column cannot store `""`.
- Specify the type for `VARCHAR2`, `CHAR` and `DATE` columns, for example `HasColumnType("VARCHAR2(50)")`. Otherwise indexes may not be used, or `CHAR` values may not match.
- Column names are case-sensitive. Map existing upper-case columns with `HasColumnName("NAME")`.
- Oracle commits after every DDL statement, so a failed migration is **not** rolled back. Review the script and back up first, and never run migrations from two machines at once.
- Over a VPN, firewall or Docker, set `OracleConfiguration.DisableOOB = true;` before the first connection so that command timeouts work.
- The integration tests create and drop `EF11G_*` objects. Run them against a test database only.

## License

[MIT](https://github.com/gamegeartw/Wilber.EntityFrameworkCore.Oracle11g/blob/master/LICENSE). `OracleBooleanConverter.cs` is adapted from EF Core (MIT); see [THIRD-PARTY-NOTICES.md](https://github.com/gamegeartw/Wilber.EntityFrameworkCore.Oracle11g/blob/master/THIRD-PARTY-NOTICES.md). The `Oracle.ManagedDataAccess.Core` dependency is Oracle software under Oracle's own free-use terms, not MIT.

This is a personal project. It is **not affiliated with, endorsed by, or supported by Oracle**. Oracle is a registered trademark of Oracle and/or its affiliates.

---

# 繁體中文

專為 **Oracle 11g** 撰寫的 EF Core 10 provider,讓 .NET 10 專案可以繼續使用舊的 Oracle 資料庫。

## 為什麼需要它

官方的 EF Core 10 套件需要 23.x 驅動,而 23.x 只支援 Oracle 19c 以上,連不到 11g。
本專案改用仍支援 11g 的 3.21.x 驅動,並且只產生 11g 看得懂的 SQL。如果你的資料庫都是 19c 以上,建議直接使用官方套件。

> 預覽版,請先不要用在正式系統。
>
> 還沒驗證:既有系統的真正資料表、多人同時使用、大量資料時的速度。

## 快速開始

```csharp
services.AddDbContext<MyDbContext>(o => o.UseOracle11g(connectionString));
```

## 支援的 Oracle 版本

**不用設定相容性**,所有版本寫法都一樣。從官方套件搬過來時,把 `UseOracle` 改成 `UseOracle11g`,並刪掉 `UseOracleSQLCompatibility(...)`。

| 版本 | 54 個整合測試(2026-12-25) |
|---|---|
| 11.2.0.2(XE)、11.2.0.4 | 通過 |
| 18c(XE 18.4)、21c(XE 21.3) | 通過 |
| 19c | 還沒直接測;前後版本都通過,預期可用 |

一律產生 11g 的語法,所以用不到新版功能(`OFFSET/FETCH`、identity 欄位、超過 30 bytes 的名稱)。不能和官方的 EF Core 10 套件裝在同一個程式,因為兩者需要的驅動版本不同。

## 目前可以用

- 篩選、排序、選欄位、彙總(`Count`、`Sum`、`Average`、`Max`、`Min`、`Any`、`All`)、`Distinct`、`FromSql`
- 關聯:`Include`、`ThenInclude`、`AsSplitQuery`、導覽屬性、`Join`、`LeftJoin`、子查詢
- 分組與集合:`GroupBy`、`Union`、`Concat`、`Except`、`Intersect`
- 每組取前幾筆,例如每位客戶最新的一筆訂單
- 分頁:`Skip`、`Take`、`First`、`Single`、`Last`、`Find`(用 `ROWNUM`)
- 清單 `Contains`,超過 1000 筆會自動拆開
- 字串:`Contains`、`StartsWith`、`EndsWith`、`ToUpper`、`ToLower`、`Trim`、`Substring`、`Replace`、`IndexOf`、`Length`、相接
- 日期:年月日時分秒、`Date`、`DayOfWeek`、`AddDays` / `AddMonths` 等、`DateTime.Now` / `UtcNow` / `Today`
- 數學:`Math.Round`、`Abs`、`Ceiling`、`Floor`、`Truncate`、`Max`、`Min`、`Pow`、`Sqrt` 等
- 存檔:`SaveChangesAsync`、交易、並行檢查(`IsConcurrencyToken`)、`ExecuteUpdateAsync`、`ExecuteDeleteAsync`
- 遷移:`dotnet ef migrations add`、`dotnet ef database update`、`dotnet ef migrations script`、`Migrate()`
- 數字、中文字串、日期時間、`Guid`、布林(含 Y/N 欄位)、列舉、CLOB / BLOB

## 還不能用

- 從資料庫反向產生程式碼(`dotnet ef dbcontext scaffold`)
- 對應到預存程序的存檔(請用 `ExecuteSqlAsync` 呼叫)
- CLOB 欄位用 `==` 比較(ORA-00932;可以用 `Contains`)
- 小數、日期在查詢裡轉成文字(會直接報錯)
- 需要 `APPLY` 的查詢,以及隔了兩層才用到外層資料表的子查詢:11g 做不到,會直接報錯並說明怎麼改
- EF Core 10 本身的限制(SQLite 也一樣):`GroupBy` 的鍵有 null 時,不能直接 `ToList()` 整組資料;`GroupBy(...).Select(g => g.First())` 之後不能再排序

## 主鍵怎麼編號

11g 沒有自動編號欄位,要靠 sequence。整數主鍵有四種寫法:

```csharp
// 1. 什麼都不寫:新增時使用名為 SEQ_資料表 的 sequence
// 2. 指定 sequence,不需要 trigger
e.Property(x => x.Id).UseSequence("ORDER_SEQ");
// 3. 資料庫已經有 trigger 會編號:一定要寫這行,否則會變成第 1 種
e.Property(x => x.Id).ValueGeneratedOnAdd();
// 4. 要遷移幫忙建立 sequence 和 trigger
e.Property(x => x.Id).UseSequenceTrigger("ORDER_SEQ", "ORDER_BI");
```

號碼在 `SaveChanges` 之後才會填入。若資料表已有資料,請用 `modelBuilder.HasSequence("ORDER_SEQ").StartsAt(1001)` 避開既有號碼。

## 遷移要知道

- **做到一半失敗不會自動還原**:Oracle 每執行一句 DDL 就自動提交。執行前先用 `dotnet ef migrations script` 看過內容,並備份資料。
- **不要同時從兩台機器執行**:沒有上鎖,後到的一方會因為物件已存在而失敗。
- 腳本給 SQL*Plus 執行時,前面加上 `SET DEFINE OFF` 和 `WHENEVER SQLERROR EXIT`。開頭若出現一行 `SP2-0042`,是檔案開頭的隱藏字元造成的,可以忽略。不支援 `--idempotent`。
- 名稱最長 30 bytes,太長會自動縮短並加上代碼。
- 不會建立或刪除資料庫與使用者。

## 使用前要知道

- **必填的文字欄位不能存空字串**:C# 的 `""` 在 Oracle 就是 NULL,會出現 ORA-01400。
- **整批修改時,新值要用到別張表,請先 `Select`**:例如 `.Select(l => new { l, l.Order.No }).ExecuteUpdateAsync(...)`。這是 EF Core 本身的限制。
- **空字串就是 NULL**:Oracle 沒有空字串,所以 `x.Name == ""` 會找到 NULL 的資料,`x.Name != ""` 不包含 NULL。
- **VARCHAR2 欄位請寫明型別**:`HasColumnType("VARCHAR2(50)")`。沒寫會當成 `NVARCHAR2`,結果正確,但可能用不到索引。
- **CHAR、DATE 欄位也要寫明型別**:`CHAR` 沒寫會因為尾端空白而查不到資料。`DATE` 的參數只精確到秒。
- **欄位名稱有分大小寫**:既有資料表多半是大寫,請用 `HasColumnName("NAME")` 對應。
- **`Math.Round` 和 C# 一樣是「五成雙」**(2.5 → 2)。要一般的四捨五入,請寫 `MidpointRounding.AwayFromZero`。
- **`DateTime.Now` 用連線端的時區**,時間本身來自資料庫主機的時鐘。
- **查詢逾時可能停不下來**:驅動預設的停止訊號會被 Docker 擋掉,VPN、防火牆也可能擋。請在程式啟動、第一次連線之前加上 `OracleConfiguration.DisableOOB = true;`。
- **Guid** 以 `RAW(16)` 儲存,位元組順序與 `Guid.ToByteArray()` 相同。

## 安裝

```zsh
dotnet add package Wilber.EntityFrameworkCore.Oracle11g --prerelease
```

專案必須是 `net10.0`,並移除 `Oracle.EntityFrameworkCore`。其他相依套件會從 nuget.org 下載。

## 測試

```zsh
dotnet test   # 沒設定連線時,整合測試會顯示「略過」
```

整合測試需要 `ORACLE11G_TEST_CONN` 連線字串。**只能指向測試資料庫**,帳號要能建立 table、sequence、trigger。

測試會在該帳號底下建立下列物件,**開始前和結束後都會刪除同名的物件(不進資源回收筒)**,請先確認沒有撞名。中途中斷可能會留下部分物件,重跑時會先清掉。

- 查詢:`EF11G_PERSON`、`EF11G_CUSTOMER`、`EF11G_ORDER`、`EF11G_LINE`
- 存檔:`EF11G_S_ORDER`、`EF11G_S_LINE`、`EF11G_S_TRG`、`EF11G_S_CODE`、`EF11G_S_ONLYID`
- 遷移:`EF11G_M_DEPT`、`EF11G_M_DEPT2`、`EF11G_M_EMP`、`EF11G_M_HISTORY`
- sequence:`EF11G_S_ORDER_SEQ`、`EF11G_S_TRG_SEQ`、`SEQ_EF11G_S_LINE`、`SEQ_EF11G_S_ONLYID`、`EF11G_M_SEQ`
- trigger:`EF11G_S_TRG_BI`、`EF11G_M_EMP_BI`

## 連線檢查工具

`tools/Oracle11gCheck` 只執行 `SELECT`,不會修改任何資料,可以先確認你的資料庫能不能用:

```zsh
dotnet run --project tools/Oracle11gCheck
```

## 授權

本專案採用 [MIT 授權](https://github.com/gamegeartw/Wilber.EntityFrameworkCore.Oracle11g/blob/master/LICENSE)。`OracleBooleanConverter.cs` 改寫自 EF Core(MIT),聲明見 [THIRD-PARTY-NOTICES.md](https://github.com/gamegeartw/Wilber.EntityFrameworkCore.Oracle11g/blob/master/THIRD-PARTY-NOTICES.md)。

相依的 `Oracle.ManagedDataAccess.Core` 是 Oracle 的軟體,**不屬於 MIT 授權**,適用 Oracle 自己的免費散布條款。

## 聲明

這是個人作品,**與 Oracle 公司無關,也未經其認可或支援**。Oracle 是 Oracle 公司及其關係企業的註冊商標,這裡只用來說明相容的資料庫。
