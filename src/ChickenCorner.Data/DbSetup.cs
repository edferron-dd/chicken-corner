using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ChickenCorner.Data;

public static class DbSetup
{
    public static IServiceCollection AddChickenCornerDb(this IServiceCollection services, IConfiguration config)
    {
        var cs = config.GetConnectionString("Default")
                 ?? "Host=localhost;Database=chickencorner;Username=postgres;Password=postgres";
        return services.AddDbContext<ChickenCornerDb>(o => o.UseNpgsql(cs));
    }

    /// <summary>Creates the schema if needed; retries while the database is still coming up.
    /// Tolerates races between services starting at the same time.</summary>
    public static async Task EnsureDbAsync(IServiceProvider sp)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var scope = sp.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ChickenCornerDb>().Database.EnsureCreatedAsync();
                return;
            }
            catch when (attempt < 12)
            {
                await Task.Delay(TimeSpan.FromSeconds(5));
            }
        }
    }
}
