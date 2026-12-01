using Microsoft.EntityFrameworkCore;

namespace ChickenCorner.Data;

public class ChickenCornerDb(DbContextOptions<ChickenCornerDb> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<OrderStatusHistory> OrderStatusHistory => Set<OrderStatusHistory>();
    public DbSet<LoyaltyTransaction> LoyaltyTransactions => Set<LoyaltyTransaction>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Customer>().HasIndex(c => c.Email).IsUnique();
        b.Entity<Order>().HasMany(o => o.Items).WithOne().HasForeignKey(i => i.OrderId);
        b.Entity<Order>().HasMany(o => o.History).WithOne().HasForeignKey(h => h.OrderId);
        b.Entity<Order>().HasIndex(o => o.CustomerId);
        b.Entity<Order>().Property(o => o.Subtotal).HasPrecision(10, 2);
        b.Entity<Order>().Property(o => o.Tax).HasPrecision(10, 2);
        b.Entity<Order>().Property(o => o.Total).HasPrecision(10, 2);
        b.Entity<OrderItem>().Property(o => o.UnitPrice).HasPrecision(10, 2);
    }
}
