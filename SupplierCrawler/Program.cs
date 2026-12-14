using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using System.Threading;

class Program
{
    static async Task Main(string[] args)
    {

        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.InputEncoding = System.Text.Encoding.UTF8;

        Console.WriteLine("===========================================");
        Console.WriteLine(" Leverantör - Product Scraper & Exporter  ");
        Console.WriteLine("===========================================\n");

        // Kör manuella säkerhetstester i stället för crawlern om programmet startas med argumentet "test":
        //   - terminal: dotnet run -- test
        //   - Visual Studio: Properties → Debug → Open debug launch profiles UI → Command line arguments: test
        //     (sparas som "commandLineArgs": "test" i Properties\launchSettings.json)

        if (args.Length > 0 && args[0] == "test") 
            
                                                   
        {
            await ManualTests.RunAll();
            Console.ReadLine();
            return;
        }


        var config = new ConfigurationBuilder()
            .AddUserSecrets<Program>()
            .Build();

        string username = config["Supplier:Username"]
            ?? throw new InvalidOperationException("Supplier:Username saknas i User Secrets.");
        string password = config["Supplier:Password"]
            ?? throw new InvalidOperationException("Supplier:Password saknas i User Secrets.");

        string outputPath = Path.Combine(AppContext.BaseDirectory, "supplier_products.xlsx");

        var scraper = new SupplierScraper(username, password);

        bool loggedIn = await scraper.LoginAsync(username, password);
        if (!loggedIn)
        {
            Console.WriteLine("Inloggning misslyckades. Avslutar.");
            Console.ReadLine();
            return;
        }

        //var products = await scraper.ScrapeAllProductsAsync(); // ← ändra till ScrapeAllProductsAsync() för full crawl
        //ScrapeAllProductsAsync(maxProducts: 40); för test max 40 produkter

        List<Product> products;
        try
        {
            products = await scraper.ScrapeAllProductsAsync(maxProducts: 10); // test
        }
        finally
        {
            // Körs även om crawlningen kastar ett undantag så att sessionen
            // avslutas på leverantörens server (gör fångade kakor ogiltiga).
            await scraper.LogoutAsync();
        }

        if (products.Count == 0)
        {
            Console.WriteLine("\nInga produkter hittades.");
            Console.ReadLine();
            return;
        }

        ExcelExporter.Export(products, outputPath);
        Console.WriteLine("\nKlar! Tryck Enter for att avsluta.");
        Console.ReadLine();
    }
}