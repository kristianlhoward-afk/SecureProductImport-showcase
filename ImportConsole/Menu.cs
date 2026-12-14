using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ProductData;

namespace ImportConsole;

public class Menu
{
    public void Start()
    {
        while (true)
        {
            Console.Clear();
            Console.WriteLine("=== Import till webbshoppen ===");
            Console.WriteLine("1. Lista nya");  //Visa alla produkter som väntar på granskning
            Console.WriteLine("2. Visa produkt"); //Visa produkt (använder id i listan från val 1)
            Console.WriteLine("3. Godkänn");
            Console.WriteLine("4. Avvisa");
            Console.WriteLine("5. Ångra godkännande eller avvisning");
            Console.WriteLine("6. Importera godkända till butiken");   //laddar upp produkten till webbshoppen
            
            Console.WriteLine("0. Exit");
            Console.Write("Val: ");

            var choice = Console.ReadLine();

            switch (choice)
            {
                case "1":
                    Console.Clear();
                    ListNewProducts();
                    break;
              
                              
                                case "2":
                                    Console.Clear();
                                    ShowProduct();
                                    break;
                case "3":
                    Console.Clear();
                    ApproveProduct();
                    break;
                case "4":
                    Console.Clear();
                    RejectProduct();
                    break;



                case "5":
                    Console.Clear();
                    UndoApprovalOrRejection();
                    break;

                case "6":
                    Console.Clear();
                    ImportApprovedProducts();
                    break;

                case "0":
                    return;                 // avslutar menyn (och därmed programmet)
                default:
                    Console.WriteLine("Ogiltigt val.");
                    break;
            }

            // Paus så att resultatet hinner läsas innan menyn ritas om
            Console.WriteLine("\nTryck på valfri tangent för att fortsätta...");
            Console.ReadKey();
        }
    }

    private void ListNewProducts()
    {
        using var db = new ImportDbContext();

        var newProducts = db.Products
            .Where(p => p.Status == ProductStatus.New)
            .OrderBy(p => p.Id)
            .ToList();

        if (newProducts.Count == 0)
        {
            Console.WriteLine("Inga nya produkter att granska.");
            return;
        }

        Console.WriteLine($"{"Id",-5}{"Modell",-25}{"Namn",-50}{"Lev. pris",12}");
        foreach (var p in newProducts)
        {
            Console.WriteLine($"{p.Id,-5}{Truncate(p.Model, 24),-25}{Truncate(p.NameSv, 49),-50}{p.SupplierPrice,12}");
        }
        Console.WriteLine($"\n{newProducts.Count} produkter väntar på granskning.");
    }

    // Shortens text so the columns stay aligned
    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text.Substring(0, max - 1) + "…";

    // Choice 2: show all fields of one product
    private void ShowProduct()
    {
        ListNewProducts();          // visa vad som finns att välja
        Console.WriteLine();

        var id = ReadId();
        if (id == null) return;

        using var db = new ImportDbContext();
        var p = db.Products.Find(id.Value);

        if (p == null)
        {
            Console.WriteLine($"Ingen produkt med id {id}.");
            return;
        }

        Console.WriteLine($"Id:                 {p.Id}");
        Console.WriteLine($"Status:             {p.Status}");
        Console.WriteLine($"Modell:             {p.Model}");
        Console.WriteLine($"Lev. pris:        {p.SupplierPrice}");
        Console.WriteLine($"Pris inkl. moms:    {(p.PriceInclVat > 0 ? p.PriceInclVat.ToString("0.00") + " kr" : "(ej satt)")}");
        Console.WriteLine();
        Console.WriteLine($"Namn (sv):          {p.NameSv}");
        Console.WriteLine($"Namn (en):          {p.NameEn}");
        Console.WriteLine($"Meta (sv):          {p.MetaDescriptionSv}");
        Console.WriteLine($"Meta (en):          {p.MetaDescriptionEn}");
        Console.WriteLine();
        Console.WriteLine("Beskrivning (sv):");
        Console.WriteLine(p.DescriptionSv);
        Console.WriteLine();
        Console.WriteLine($"Hämtad:             {p.CreatedAt:yyyy-MM-dd HH:mm}");
        // Godkänd eller avvisad beroende på status (Imported/Error har också godkänts först)
        var reviewText = p.Status switch
        {
            ProductStatus.Rejected => "Avvisad",
            ProductStatus.Approved or ProductStatus.Imported or ProductStatus.Error => "Godkänd",
            _ => "Granskad"
        };
        Console.WriteLine($"{reviewText + ":",-20}{(p.ReviewedAt.HasValue ? $"{p.ReviewedAt:yyyy-MM-dd HH:mm} av {p.ReviewedBy}" : "(ej granskad)")}");
        if (p.ImportedAt.HasValue)
            Console.WriteLine($"Importerad:         {p.ImportedAt:yyyy-MM-dd HH:mm} (OpenCart-id {p.OpenCartProductId})");
        if (!string.IsNullOrEmpty(p.LastError))
            Console.WriteLine($"Senaste fel:        {p.LastError}");
    }


    // Choice 3: approve a new product – sale price is required, name can be changed
    private void ApproveProduct()
    {
        ListNewProducts();
        Console.WriteLine();

        var id = ReadId();
        if (id == null) return;

        using var db = new ImportDbContext();
        var p = db.Products.Find(id.Value);

        if (p == null || p.Status != ProductStatus.New)
        {
            Console.WriteLine("Hittar ingen ny produkt med det id:t.");   // bara nya produkter kan godkännas
            return;
        }

        Console.WriteLine($"\nNamn:        {p.NameSv}");
        Console.WriteLine($"Lev. pris: {p.SupplierPrice}");

        // Försäljningspris inkl. moms – samma gränser som API:et (över 0, högst 10 000)
        Console.Write("Pris inkl. moms (kr): ");
        var priceInput = (Console.ReadLine() ?? "").Trim().Replace('.', ',');   // tillåt både 199,50 och 199.50
        if (!decimal.TryParse(priceInput, System.Globalization.NumberStyles.Number,
                              new System.Globalization.CultureInfo("sv-SE"), out var price)
            || price <= 0 || price > 10000)
        {
            Console.WriteLine("Ogiltigt pris – ange ett tal över 0 och högst 10 000.");
            return;
        }

        // Nytt namn (valfritt) – kontrolleras redan här, men API:et kontrollerar ändå igen
        Console.Write("Nytt svenskt namn (Enter = behåll): ");
        var newName = (Console.ReadLine() ?? "").Trim();
        if (newName != "")
        {
            if (newName.Length > 200 || newName.Contains('<') || newName.Contains('>'))
            {
                Console.WriteLine("Ogiltigt namn – högst 200 tecken och inga < eller >.");
                return;
            }
            p.NameSv = newName;
        }

        p.PriceInclVat = price;
        p.Status = ProductStatus.Approved;
        p.ReviewedAt = DateTime.Now;                // tidpunkt då produkten godkändes/avvisades 
        p.ReviewedBy = Environment.UserName;      // spårbarhet, vem som godkände (det inloggade Windows-kontot, t.ex. "anvandare")
        db.SaveChanges();

        Console.WriteLine($"\nGodkänd: {p.Model} för {price:0.00} kr inkl. moms.");
    }

    // Choice 4: reject a new product
    private void RejectProduct()
    {
        ListNewProducts();
        Console.WriteLine();

        var id = ReadId();
        if (id == null) return;

        using var db = new ImportDbContext();
        var p = db.Products.Find(id.Value);

        if (p == null || p.Status != ProductStatus.New)
        {
            Console.WriteLine("Hittar ingen ny produkt med det id:t.");
            return;
        }

        Console.Write($"Avvisa \"{p.NameSv}\"? (j/n): ");
        if ((Console.ReadLine() ?? "").Trim().ToLower() != "j")
        {
            Console.WriteLine("Avbrutet.");
            return;
        }

        p.Status = ProductStatus.Rejected;
        p.ReviewedAt = DateTime.Now;
        p.ReviewedBy = Environment.UserName;
        db.SaveChanges();

        Console.WriteLine($"Avvisad: {p.Model}");
    }

    // Choice 5: undo an approval or rejection (Approved/Rejected → New) – only possible before import
    private void UndoApprovalOrRejection()
    {
        using var db = new ImportDbContext();

        var reviewed = db.Products
            
            .Where(p => p.Status == ProductStatus.Approved || p.Status == ProductStatus.Rejected || p.Status == ProductStatus.Error)//Error ska också kunna ångras
            .OrderBy(p => p.Id)
            .ToList();

        if (reviewed.Count == 0)
        {
            Console.WriteLine("Det finns inga godkända eller avvisade produkter att ångra.");
            return;
        }

        Console.WriteLine($"{"Id",-5}{"Status",-10}{"Pris",10}  {"Namn",-50}");
        foreach (var r in reviewed)
            Console.WriteLine($"{r.Id,-5}{r.Status,-10}{r.PriceInclVat,10:0.00}  {Truncate(r.NameSv, 49),-50}");
        Console.WriteLine();

        var id = ReadId();
        if (id == null) return;

        var p = reviewed.FirstOrDefault(x => x.Id == id.Value);
        if (p == null)
        {
            Console.WriteLine("Hittar ingen godkänd eller avvisad produkt med det id:t.");
            return;
        }

        p.Status = ProductStatus.New;    // tillbaka till väntrummet – kan granskas på nytt
        p.ReviewedAt = null;
        p.ReviewedBy = null;
        db.SaveChanges();

        Console.WriteLine($"{p.Model} är flyttad tillbaka till nya produkter. Godkänn den igen med rätt pris och namn (val 3).");
    }


    // Choice 6: send all approved products to the shop via the import API
    private void ImportApprovedProducts()
    {
        using var db = new ImportDbContext();
        var approved = db.Products
            .Where(p => p.Status == ProductStatus.Approved)
            .OrderBy(p => p.Id)
            .ToList();

        if (approved.Count == 0)
        {
            Console.WriteLine("Det finns inga godkända produkter att importera.");
            return;
        }

        Console.WriteLine($"{approved.Count} godkända produkter:");
        foreach (var a in approved)
            Console.WriteLine($"  {a.Id,-5}{a.PriceInclVat,10:0.00} kr  {Truncate(a.NameSv, 49)}");
        Console.Write("\nImportera till butiken (skapas som inaktiverade)? (j/n): ");
        if ((Console.ReadLine() ?? "").Trim().ToLower() != "j")
        {
            Console.WriteLine("Avbrutet.");
            return;
        }

        ImportApiClient client;
        try
        {
            client = new ImportApiClient();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Kan inte starta importen: {ex.Message}");
            return;
        }

        int ok = 0, failed = 0;
        foreach (var p in approved)
        {
            if (p.PriceInclVat <= 0)                              // ska inte kunna hända, men kontrollera ändå
            {
                p.Status = ProductStatus.Error;
                p.LastError = "Pris saknas";
                db.SaveChanges();
                failed++;
                continue;
            }

            var result = client.SendAsync(p).GetAwaiter().GetResult();

            if (result.Success)
            {
                p.Status = ProductStatus.Imported;
                p.ImportedAt = DateTime.Now;
                p.OpenCartProductId = result.ProductId;
                p.LastError = null;
                ok++;
                Console.WriteLine($"  OK   {p.Model} → OpenCart-id {result.ProductId}");
            }
            else
            {
                p.Status = ProductStatus.Error;
                p.LastError = Truncate(result.Message, 500);
                failed++;
                Console.WriteLine($"  FEL  {p.Model}: {result.Message}");
            }
            db.SaveChanges();                                      // spara efter varje produkt

            if (result.StopAll)
            {
                Console.WriteLine("Importen avbröts – resterande produkter är kvar som godkända.");
                break;
            }
        }

        Console.WriteLine($"\nKlart: {ok} importerade, {failed} med fel. Granska och aktivera dem i OpenCart.");
    }



    // Frågar efter ett id (används i 2,3 och 4). returnerar null om inmatningen inte är ett giltigt heltal
    private static int? ReadId()
    {
        Console.Write("Ange produktens id: ");
        if (int.TryParse(Console.ReadLine(), out var id) && id > 0)
            return id;

        Console.WriteLine("Ogiltigt id.");
        return null;
    }


   }



  
