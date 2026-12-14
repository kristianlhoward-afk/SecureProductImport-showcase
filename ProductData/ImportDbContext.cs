using Microsoft.EntityFrameworkCore;

namespace ProductData;

public class ImportDbContext : DbContext
{
    public DbSet<ImportProduct> Products => Set<ImportProduct>();

    protected override void OnConfiguring(DbContextOptionsBuilder options)
    {
        // LocalDB med Windows-inloggning: inget databaslösenord att skydda,
        // och databasen nås bara lokalt av den inloggade användaren.
        if (!options.IsConfigured)
        {
            options.UseSqlServer(
                @"Server=(localdb)\MSSQLLocalDB;Database=SecureProductImport;Trusted_Connection=True;");
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Ett modellnummer får bara finnas en gång (samma regel som API:ets 409)
        modelBuilder.Entity<ImportProduct>().HasIndex(p => p.Model).IsUnique();

        // Status sparas som text ("Ny", "Godkand" ...) – läsbart i databasen
        modelBuilder.Entity<ImportProduct>().Property(p => p.Status)
            .HasConversion<string>().HasMaxLength(20);
    }
}