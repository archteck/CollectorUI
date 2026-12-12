using Microsoft.EntityFrameworkCore;

namespace CollectorUI.Data;

public class AppDbContext : DbContext
{
    public DbSet<NamespaceSelection> NamespaceSelections => Set<NamespaceSelection>();
    public DbSet<AppSetting> AppSettings => Set<AppSetting>();
    public DbSet<SolutionReport> SolutionReports => Set<SolutionReport>();
    public DbSet<CoverageRun> CoverageRuns => Set<CoverageRun>();

    private static string GetDatabasePath()
    {
        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var appDir = Path.Combine(baseDir, "CollectorUI");
        Directory.CreateDirectory(appDir);
        var dbPath = Path.Combine(appDir, "collectorui.sqlite");
        return dbPath;
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (!optionsBuilder.IsConfigured)
        {
            var dbPath = GetDatabasePath();
            optionsBuilder.UseSqlite($"Data Source={dbPath}");
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<NamespaceSelection>()
            .HasIndex(x => new { x.SolutionPath, x.ProjectPath, x.Namespace })
            .IsUnique(false);

        modelBuilder.Entity<AppSetting>()
            .HasIndex(x => x.Key)
            .IsUnique();

        modelBuilder.Entity<SolutionReport>()
            .HasIndex(x => x.SolutionPath)
            .IsUnique();

        modelBuilder.Entity<CoverageRun>()
            .HasIndex(x => new { x.SolutionPath, x.ProjectPath, x.GeneratedAt });
    }

    public static void EnsureCreated()
    {
        using var ctx = new AppDbContext();
        // Apply pending migrations (creates DB if it doesn't exist)
        ctx.Database.Migrate();
    }
}
