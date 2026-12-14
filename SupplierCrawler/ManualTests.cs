using System.Net;

// Manuella säkerhetstester för åtgärderna i exjobbet.
static class ManualTests
{
    public static async Task RunAll()
    {
        Console.WriteLine("=== Test fynd 3: HTML-kodning av leverantörsdata ===");
        XssTest();

        Console.WriteLine("\n=== Test fynd 4: omdirigeringsskydd ===");
        await RedirectTest();

        ProductTypeTest();
    }

    // Fynd 3: skadlig kod i produktnamn och skrivarlista ska HTML-kodas i beskrivningen
    private static void XssTest()
    {
        var testProducts = new List<Product>
        {
            new Product
            {
                Name = "brother TEST<script>alert(1)</script>",
                Brand = "brother",
                CompatiblePrinters = "HL-1<img src=x onerror=alert(1)>,\nHL-2"
            }
        };
        var path = Path.Combine(AppContext.BaseDirectory, "xss_test.xlsx");
        ExcelExporter.Export(testProducts, path);
        Console.WriteLine($"Kontrollera kolumn E i {path}: ska innehålla &lt;script&gt; och &lt;img, inte <script> och <img.");
    }





    // Fynd 4: vakten ska bara släppa igenom anrop och omdirigeringar till tillåten värd
    private static async Task RedirectTest()
    {
        var testClient = new HttpClient(new SafeRedirectHandler(
            new HttpClientHandler { AllowAutoRedirect = false }, "httpbin.org"));

        async Task Prova(string beskrivning, string url)
        {
            try { await testClient.GetStringAsync(url); Console.WriteLine($"{beskrivning}: TILLÅTEN"); }
            catch (HttpRequestException ex) { Console.WriteLine($"{beskrivning}: {ex.Message}"); }
        }

        await Prova("1. Omdirigering inom samma värd (förväntat: tillåten)", "https://httpbin.org/redirect-to?url=/get");
        await Prova("2. Omdirigering till annan domän (förväntat: stoppad)", "https://httpbin.org/redirect-to?url=https://example.com");
        await Prova("3. Direktanrop till annan domän (förväntat: stoppat)", "https://example.com");
    }



    // Test: produkttyp för Epson T-nummer och Brother WT (avfallsbehållare)
    static void ProductTypeTest()
    {
        Console.WriteLine("\n=== Test: produkttyp ===");
        Console.WriteLine($"Epson T406XL Y   → {ExcelExporter.GetProductType(new Product { Brand = "Epson", Name = "Epson T406XL Y" })}   (förväntat: bläckpatron)");
        Console.WriteLine($"Brother WT223CL  → {ExcelExporter.GetProductType(new Product { Brand = "Brother", Name = "Brother WT223CL" })}   (förväntat: avfallsbehållare)");
        Console.WriteLine($"Brother WT-220CL → {ExcelExporter.GetProductType(new Product { Brand = "Brother", Name = "Brother WT-220CL" })}   (förväntat: avfallsbehållare)");
    }




}


