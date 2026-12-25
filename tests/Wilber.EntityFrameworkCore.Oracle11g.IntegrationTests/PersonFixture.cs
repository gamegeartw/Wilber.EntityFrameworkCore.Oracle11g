using System.Data;
using Microsoft.EntityFrameworkCore;
using Oracle.ManagedDataAccess.Client;

namespace Wilber.EntityFrameworkCore.Oracle11g.IntegrationTests;

public enum Kind { Normal = 0, Special = 7 }

public class Person
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public string? Code { get; set; }
    public string? Grade { get; set; }
    public int? Age { get; set; }
    public decimal Salary { get; set; }
    public double Score { get; set; }
    public bool Active { get; set; }
    public bool? Vip { get; set; }
    public DateTime Born { get; set; }
    public DateTime Created { get; set; }
    public DateTimeOffset Moment { get; set; }
    public DateOnly Day { get; set; }
    public TimeSpan Duration { get; set; }
    public Guid Key { get; set; }
    public Kind Kind { get; set; }
    public string? Note { get; set; }
    public byte[]? Photo { get; set; }
    public long Big { get; set; }
    public uint Unsigned { get; set; }
}

public class PersonContext(string connectionString) : DbContext
{
    public DbSet<Person> People => Set<Person>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseOracle11g(connectionString);

    protected override void OnModelCreating(ModelBuilder model)
        => model.Entity<Person>(e =>
        {
            e.ToTable(PersonFixture.Table);
            e.Property(x => x.Name).HasMaxLength(50);
            e.Property(x => x.Code).HasColumnType("VARCHAR2(10)");
            e.Property(x => x.Grade).HasColumnType("CHAR(5)");
            e.Property(x => x.Born).HasColumnType("DATE");
            e.Property(x => x.Note).HasColumnType("NCLOB");
        });
}

public sealed class PersonFixture : IAsyncLifetime
{
    public const string Table = "EF11G_PERSON";

    public static readonly List<Person> People =
    [
        New(1, "王小明", "A1", 30, 100.50m, 1.5, true, true, Kind.Normal, new string('長', 30000), [1, 2, 3]),
        New(2, "Bob", "B2", null, 2000m, -2.25, false, null, Kind.Special, null, null),
        New(3, null, null, 17, 0m, 0.1, true, false, Kind.Special, "short", []),
        New(4, "bob's \\n", "C3", 41, -7.77m, 1e10, false, true, Kind.Normal, "x", [255]),
        New(5, "許功蓋", "A1", 7, 99999999.99m, 3, true, null, Kind.Normal, null, null),
    ];

    public PersonContext CreateContext() => new(OracleFactAttribute.ConnectionString!);

    private static Person New(int id, string? name, string? code, int? age, decimal salary, double score, bool active, bool? vip,
        Kind kind, string? note, byte[]? photo)
        => new()
        {
            Id = id, Name = name, Code = code, Grade = code?.PadRight(5), Age = age, Salary = salary, Score = score, Active = active,
            Vip = vip, Kind = kind, Note = note,
            // Oracle 會把長度 0 的 BLOB 參數存成 NULL
            Photo = photo is { Length: 0 } ? null : photo,
            Born = new DateTime(1990, 1, id, 13, 14, 15),
            Created = new DateTime(2026, 12, id, 1, 2, 3).AddTicks(1234567),
            Moment = new DateTimeOffset(2026, 12, id, 1, 2, 3, TimeSpan.FromHours(8)).AddTicks(7654321),
            Day = new DateOnly(2026, id, 28),
            Duration = new TimeSpan(id, 2, 3, 4).Add(TimeSpan.FromTicks(1234567)),
            Key = new Guid($"0a1b2c3d-4e5f-6071-8293-a4b5c6d7e8f{id}"),
            Big = long.MaxValue - id,
            Unsigned = uint.MaxValue - (uint)id,
        };

    public async Task InitializeAsync()
    {
        if (OracleFactAttribute.ConnectionString is null) return;

        await using var conn = new OracleConnection(OracleFactAttribute.ConnectionString);
        await conn.OpenAsync();
        await DropAsync(conn);
        await ExecAsync(conn, $"""
            CREATE TABLE {Table} (
              "Id" NUMBER(10) PRIMARY KEY, "Name" NVARCHAR2(50), "Code" VARCHAR2(10), "Grade" CHAR(5), "Age" NUMBER(10),
              "Salary" NUMBER(18,2) NOT NULL, "Score" BINARY_DOUBLE NOT NULL, "Active" NUMBER(1) NOT NULL, "Vip" NUMBER(1),
              "Born" DATE NOT NULL, "Created" TIMESTAMP(7) NOT NULL, "Moment" TIMESTAMP(7) WITH TIME ZONE NOT NULL,
              "Day" DATE NOT NULL, "Duration" INTERVAL DAY(8) TO SECOND(7) NOT NULL, "Key" RAW(16) NOT NULL,
              "Kind" NUMBER(10) NOT NULL, "Note" NCLOB, "Photo" BLOB, "Big" NUMBER(19) NOT NULL, "Unsigned" NUMBER(10) NOT NULL)
            """);

        // 故意用純 ADO.NET 寫入,避免「寫錯又讀錯」剛好互相抵銷
        foreach (var p in People)
        {
            await ExecAsync(conn,
                $"INSERT INTO {Table} VALUES (:1,:2,:3,:4,:5,:6,:7,:8,:9,:10,:11,:12,:13,:14,:15,:16,:17,:18,:19,:20)",
                P(OracleDbType.Int32, p.Id), P(OracleDbType.NVarchar2, p.Name), P(OracleDbType.Varchar2, p.Code),
                P(OracleDbType.Char, p.Grade), P(OracleDbType.Int32, p.Age), P(OracleDbType.Decimal, p.Salary),
                P(OracleDbType.BinaryDouble, p.Score), P(OracleDbType.Int16, p.Active ? 1 : 0),
                P(OracleDbType.Int16, p.Vip is null ? null : p.Vip.Value ? 1 : 0), P(OracleDbType.Date, p.Born),
                P(OracleDbType.TimeStamp, p.Created), P(OracleDbType.TimeStampTZ, p.Moment),
                P(OracleDbType.Date, p.Day.ToDateTime(TimeOnly.MinValue)), P(OracleDbType.IntervalDS, p.Duration),
                P(OracleDbType.Raw, p.Key.ToByteArray()), P(OracleDbType.Int32, (int)p.Kind), P(OracleDbType.NClob, p.Note),
                P(OracleDbType.Blob, p.Photo), P(OracleDbType.Int64, p.Big), P(OracleDbType.Int64, (long)p.Unsigned));
        }
    }

    public async Task DisposeAsync()
    {
        if (OracleFactAttribute.ConnectionString is null) return;

        await using var conn = new OracleConnection(OracleFactAttribute.ConnectionString);
        await conn.OpenAsync();
        await DropAsync(conn);
    }

    private static OracleParameter P(OracleDbType type, object? value)
        => new() { OracleDbType = type, Value = value ?? DBNull.Value, Direction = ParameterDirection.Input };

    private static async Task DropAsync(OracleConnection conn)
    {
        try { await ExecAsync(conn, $"DROP TABLE {Table} PURGE"); }
        catch (OracleException ex) when (ex.Number == 942) { } // 資料表不存在
    }

    private static async Task ExecAsync(OracleConnection conn, string sql, params OracleParameter[] parameters)
    {
        await using var cmd = new OracleCommand(sql, conn);
        cmd.Parameters.AddRange(parameters);
        await cmd.ExecuteNonQueryAsync();
    }
}

/// <summary>所有整合測試共用同一張表,不可同時建立。</summary>
[CollectionDefinition(Name)]
public class OracleCollection : ICollectionFixture<PersonFixture>
{
    public const string Name = "Oracle 11g";
}
