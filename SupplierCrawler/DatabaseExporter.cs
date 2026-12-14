using ProductData;

// Sparar crawlerns färdiga produkter i LocalDB ("väntrummet") med status Ny.
static class DatabaseExporter
{
    public static void Save(List<ImportProduct> products)
    {
        using var db = new ImportDbContext();
        db.Database.EnsureCreated();   // skapar databasen och tabellen första gången

        // Redan sparade modeller hoppas över – en granskad produkt skrivs aldrig över.
        // Skiftlägesokänsligt, som SQL Servers standardsortering (annars krock med unika indexet).
        var befintliga = db.Products.Select(p => p.Model)
                           .ToHashSet(StringComparer.OrdinalIgnoreCase);

        int nya = 0, fannsRedan = 0;
        foreach (var p in products)
        {
            if (!befintliga.Add(p.Model)) { fannsRedan++; continue; }
            db.Products.Add(p);
            nya++;
        }
        db.SaveChanges();
        Console.WriteLine($"LocalDB: {nya} nya produkter sparade, {fannsRedan} fanns redan.");
    }
}