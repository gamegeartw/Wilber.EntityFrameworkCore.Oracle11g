# Wilber.EntityFrameworkCore.Oracle11g

[![CI](https://github.com/gamegeartw/Wilber.EntityFrameworkCore.Oracle11g/actions/workflows/ci.yml/badge.svg)](https://github.com/gamegeartw/Wilber.EntityFrameworkCore.Oracle11g/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/vpre/Wilber.EntityFrameworkCore.Oracle11g?logo=nuget&label=NuGet)](https://www.nuget.org/packages/Wilber.EntityFrameworkCore.Oracle11g)
[![license](https://img.shields.io/badge/license-MIT-blue)](https://github.com/gamegeartw/Wilber.EntityFrameworkCore.Oracle11g/blob/master/LICENSE)
[![.NET](https://img.shields.io/badge/.NET-10-512bd4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![EF Core](https://img.shields.io/badge/EF%20Core-10-512bd4)](https://learn.microsoft.com/ef/core/)
[![Oracle](https://img.shields.io/badge/Oracle-11g%20%7C%2018c%20%7C%2021c-c74634)](#支援的-oracle-版本)
[![ODP.NET Core](https://img.shields.io/badge/ODP.NET%20Core-3.21-c74634)](https://www.nuget.org/packages/Oracle.ManagedDataAccess.Core/3.21.241)
[![tested with](https://img.shields.io/badge/tested%20with-xUnit-5e2b97)](#支援的-oracle-版本)
[![status](https://img.shields.io/badge/status-preview-orange)](#wilberentityframeworkcoreoracle11g)
[![docs](https://img.shields.io/badge/docs-EN%20%7C%20正體中文-ff5722)](#wilberentityframeworkcoreoracle11g)

[English](https://github.com/gamegeartw/Wilber.EntityFrameworkCore.Oracle11g/blob/master/README.md) | **正體中文**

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
