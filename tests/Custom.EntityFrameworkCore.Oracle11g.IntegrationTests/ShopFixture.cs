using Microsoft.EntityFrameworkCore;
using Oracle.ManagedDataAccess.Client;

namespace Custom.EntityFrameworkCore.Oracle11g.IntegrationTests;

public class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? City { get; set; }
    public List<Order> Orders { get; set; } = [];
}

public class Order
{
    public int Id { get; set; }
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public string? No { get; set; }
    public DateTime Date { get; set; }
    public bool Paid { get; set; }
    public List<Line> Lines { get; set; } = [];
}

public class Line
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public string Product { get; set; } = "";
    public int Qty { get; set; }
    public decimal Price { get; set; }
}

public class ShopContext : DbContext
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<Line> Lines => Set<Line>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseOracle11g(OracleFactAttribute.ConnectionString!);

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Customer>(e =>
        {
            e.ToTable("EF11G_CUSTOMER");
            e.Property(x => x.Name).HasMaxLength(50);
            e.Property(x => x.City).HasColumnType("VARCHAR2(30)");
        });
        model.Entity<Order>(e =>
        {
            e.ToTable("EF11G_ORDER");
            e.Property(x => x.No).HasMaxLength(20);
            e.Property(x => x.Date).HasColumnType("DATE");
        });
        model.Entity<Line>(e =>
        {
            e.ToTable("EF11G_LINE");
            e.Property(x => x.Product).HasMaxLength(50);
        });
    }
}

public sealed class ShopFixture : IAsyncLifetime
{
    private static readonly string[] Tables = ["EF11G_LINE", "EF11G_ORDER", "EF11G_CUSTOMER"];

    public List<Customer> Customers { get; } = [];
    public List<Order> Orders { get; } = [];
    public List<Line> Lines { get; } = [];

    public ShopFixture()
    {
        // 客戶 4 沒有訂單;訂單 7 沒有客戶也沒有明細
        (string Name, string? City)[] customers = [("王小明", "台北"), ("Bob", "高雄"), ("許功蓋", null), ("無訂單", "台北")];
        foreach (var (name, city) in customers) Customers.Add(new Customer { Id = Customers.Count + 1, Name = name, City = city });

        (int? Customer, string? No, int Day, bool Paid)[] orders =
            [(1, "A1", 5, true), (1, "A2", 9, false), (1, null, 7, true), (2, "B1", 5, false), (2, "B2", 1, false), (3, "C1", 3, true), (null, "X", 8, true)];
        foreach (var (customerId, no, day, paid) in orders)
        {
            var customer = Customers.SingleOrDefault(c => c.Id == customerId);
            var order = new Order
            {
                Id = Orders.Count + 1, CustomerId = customerId, Customer = customer, No = no, Date = new DateTime(2026, 1, day), Paid = paid,
            };
            Orders.Add(order);
            customer?.Orders.Add(order);
        }

        (int Order, string Product, int Qty, decimal Price)[] lines =
            [(1, "筆", 2, 10m), (1, "紙", 1, 99.5m), (2, "筆", 5, 10m), (3, "尺", 1, 20m), (4, "筆", 3, 9m), (5, "紙", 7, 90m), (5, "尺", 1, 0.5m), (6, "筆", 1, 10m)];
        foreach (var (orderId, product, qty, price) in lines)
        {
            var order = Orders[orderId - 1];
            var line = new Line { Id = Lines.Count + 1, OrderId = orderId, Order = order, Product = product, Qty = qty, Price = price };
            Lines.Add(line);
            order.Lines.Add(line);
        }
    }

    public async Task InitializeAsync()
    {
        if (OracleFactAttribute.ConnectionString is null) return;

        await using var conn = await OpenAsync();
        await DropAsync(conn);
        await ExecAsync(conn, "CREATE TABLE EF11G_CUSTOMER (\"Id\" NUMBER(10) PRIMARY KEY, \"Name\" NVARCHAR2(50) NOT NULL, \"City\" VARCHAR2(30))");
        await ExecAsync(conn, """
            CREATE TABLE EF11G_ORDER ("Id" NUMBER(10) PRIMARY KEY, "CustomerId" NUMBER(10) REFERENCES EF11G_CUSTOMER, "No" NVARCHAR2(20),
              "Date" DATE NOT NULL, "Paid" NUMBER(1) NOT NULL)
            """);
        await ExecAsync(conn, """
            CREATE TABLE EF11G_LINE ("Id" NUMBER(10) PRIMARY KEY, "OrderId" NUMBER(10) NOT NULL REFERENCES EF11G_ORDER,
              "Product" NVARCHAR2(50) NOT NULL, "Qty" NUMBER(10) NOT NULL, "Price" NUMBER(18,2) NOT NULL)
            """);
        foreach (var c in Customers) await ExecAsync(conn, "INSERT INTO EF11G_CUSTOMER VALUES (:1, :2, :3)", c.Id, c.Name, c.City);
        foreach (var o in Orders) await ExecAsync(conn, "INSERT INTO EF11G_ORDER VALUES (:1, :2, :3, :4, :5)", o.Id, o.CustomerId, o.No, o.Date, o.Paid ? 1 : 0);
        foreach (var l in Lines) await ExecAsync(conn, "INSERT INTO EF11G_LINE VALUES (:1, :2, :3, :4, :5)", l.Id, l.OrderId, l.Product, l.Qty, l.Price);
    }

    public async Task DisposeAsync()
    {
        if (OracleFactAttribute.ConnectionString is null) return;

        await using var conn = await OpenAsync();
        await DropAsync(conn);
    }

    private static async Task<OracleConnection> OpenAsync()
    {
        var conn = new OracleConnection(OracleFactAttribute.ConnectionString);
        await conn.OpenAsync();
        return conn;
    }

    private static async Task DropAsync(OracleConnection conn)
    {
        foreach (var table in Tables)
        {
            try { await ExecAsync(conn, $"DROP TABLE {table} PURGE"); }
            catch (OracleException ex) when (ex.Number == 942) { } // 資料表不存在
        }
    }

    private static async Task ExecAsync(OracleConnection conn, string sql, params object?[] values)
    {
        await using var cmd = new OracleCommand(sql, conn);
        foreach (var value in values)
        {
            cmd.Parameters.Add(new OracleParameter { Value = value ?? DBNull.Value });
        }

        await cmd.ExecuteNonQueryAsync();
    }
}
