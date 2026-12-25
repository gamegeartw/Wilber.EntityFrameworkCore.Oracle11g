# Wilber.EntityFrameworkCore.Oracle11g

[![CI](https://github.com/gamegeartw/Wilber.EntityFrameworkCore.Oracle11g/actions/workflows/ci.yml/badge.svg)](https://github.com/gamegeartw/Wilber.EntityFrameworkCore.Oracle11g/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/vpre/Wilber.EntityFrameworkCore.Oracle11g?logo=nuget&label=NuGet)](https://www.nuget.org/packages/Wilber.EntityFrameworkCore.Oracle11g)
[![license](https://img.shields.io/badge/license-MIT-blue)](https://github.com/gamegeartw/Wilber.EntityFrameworkCore.Oracle11g/blob/master/LICENSE)
[![.NET](https://img.shields.io/badge/.NET-10-512bd4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![EF Core](https://img.shields.io/badge/EF%20Core-10-512bd4)](https://learn.microsoft.com/ef/core/)
[![Oracle](https://img.shields.io/badge/Oracle-11g%20%7C%2018c%20%7C%2021c-c74634)](#tested-versions)
[![ODP.NET Core](https://img.shields.io/badge/ODP.NET%20Core-3.21-c74634)](https://www.nuget.org/packages/Oracle.ManagedDataAccess.Core/3.21.241)
[![tested with](https://img.shields.io/badge/tested%20with-xUnit-5e2b97)](#tested-versions)
[![status](https://img.shields.io/badge/status-preview-orange)](#wilberentityframeworkcoreoracle11g)
[![docs](https://img.shields.io/badge/docs-EN%20%7C%20正體中文-ff5722)](#wilberentityframeworkcoreoracle11g)

**English** | [正體中文](https://github.com/gamegeartw/Wilber.EntityFrameworkCore.Oracle11g/blob/master/README.zh-TW.md)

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
