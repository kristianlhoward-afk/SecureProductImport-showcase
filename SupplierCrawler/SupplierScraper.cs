using HtmlAgilityPack;
using System.Net;
using System.Text.RegularExpressions;

class SupplierScraper
{
    private HttpClient _http;

    private readonly string _baseUrl = "https://supplier.example.com";
    private readonly string _username;
    private readonly string _password;

    private readonly HashSet<string> _knownBrands = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "brother", "canon", "epson", "hp", "kyocera",
        "lexmark", "ricoh", "samsung", "xerox", "oki",
        "sharp", "konica", "minolta", "toshiba", "dell",
        "pantum", "fuji", "fujixerox", "gestetner"
    };

    private readonly Regex _brandPrefixRegex = new Regex(
        @"^(brother|canon|epson|hp|kyocera|lexmark|ricoh|samsung|xerox|oki|" +
        @"sharp|konica|minolta|toshiba|dell|pantum|fuji|fujixerox|gestetner)\s+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public SupplierScraper(string username, string password)
    {
        _username = username;
        _password = password;
        _http = CreateHttpClient();
    }

    private string CleanPrice(string rawPrice)
    {
        var decoded = System.Net.WebUtility.HtmlDecode(rawPrice);
        return new string(decoded.Where(c => char.IsDigit(c) || c == ',' || c == '.').ToArray()).Trim();
    }

    private string CleanName(string name, string brand)
    {
        name = Regex.Replace(name, @"^(DC|RT)\s+", "", RegexOptions.IgnoreCase);
        if (!string.IsNullOrEmpty(brand) && !name.StartsWith(brand, StringComparison.OrdinalIgnoreCase))
            name = brand.ToUpper() + " " + name;
        return name;
    }

    private HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            //ServerCertificateCustomValidationCallback = (_, _, _, _) => true,   //tas bort - .NET validerar certifikatet som standard
            AllowAutoRedirect = false,   // omdirigeringar hanteras och kontrolleras av SafeRedirectHandler 
            UseCookies = true,
            CookieContainer = new System.Net.CookieContainer()
        };


        // Vakten (SafeRedirectHandler) läggs mellan HttpClient och handlern, så att alla anrop
        // och omdirigeringar kontrolleras: endast https://supplier.example.com släpps igenom
        var client = new HttpClient(new SafeRedirectHandler(handler, "supplier.example.com")) 
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

        client.DefaultRequestHeaders.Add("User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " +
            "AppleWebKit/537.36 (KHTML, like Gecko) " +
            "Chrome/120.0.0.0 Safari/537.36");

        return client;
    }

    private void ResetHttpClient()
    {
        Console.WriteLine("  Återställer HTTP-session med nya cookies...");
        _http.Dispose();
        _http = CreateHttpClient();
    }

    public async Task<bool> LoginAsync(string username, string password)
    {
        Console.WriteLine("Logging in...");
        try
        {
            var loginPage = await _http.GetStringAsync($"{_baseUrl}/my-account/");
            var doc = new HtmlDocument();
            doc.LoadHtml(loginPage);

            var formData = new Dictionary<string, string>
            {
                ["username"] = username,
                ["password"] = password,
                ["login"] = "Log in"
                // ["rememberme"] = "forever"   // borttaget -  ger en kortare session (normalt 2 dygn i WordPress), annars (här) 14 dgr

            };

            foreach (var input in doc.DocumentNode.SelectNodes(
                "//form[contains(@class,'login')]//input[@type='hidden']")
                ?? Enumerable.Empty<HtmlNode>())
            {
                var n = input.GetAttributeValue("name", "");
                var v = input.GetAttributeValue("value", "");
                if (!string.IsNullOrEmpty(n)) formData[n] = v;
            }

            var resp = await _http.PostAsync(
                $"{_baseUrl}/my-account/",
                new FormUrlEncodedContent(formData));

            await resp.Content.ReadAsStringAsync();

            bool success = resp.RequestMessage?.RequestUri?.ToString()
                               .Contains("/my-account/", StringComparison.OrdinalIgnoreCase) == true
                        && !resp.RequestMessage.RequestUri.ToString()
                               .EndsWith("/my-account/", StringComparison.OrdinalIgnoreCase)
                        && resp.IsSuccessStatusCode;

            Console.WriteLine(success ? "Login successful." : "Login FAILED.");
            return success;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Login error: {ex.Message}");
            if (ex.InnerException != null)
                Console.WriteLine($"  Orsak: {ex.InnerException.Message}");//t.ex. certifikatfel syns tydligare
            return false;
        }
    }

    //metod för utloggning
    public async Task LogoutAsync()
    {
        Console.WriteLine("Loggar ut...");
        for (int attempt = 1; attempt <= 3; attempt++)  //lagt till omförsök 3 ggr för utloggning
        {
            try
            {
                var html = await _http.GetStringAsync($"{_baseUrl}/my-account/");  //Crawlern hämtar kontosidan
                var doc = new HtmlDocument();
                doc.LoadHtml(html);

                var logoutLink = doc.DocumentNode.SelectSingleNode(      //Letar upp utloggningslänken
                    "//a[contains(@href,'customer-logout') or contains(@href,'logout')]");
                //söker efter en länk (<a>) vars adress (href) innehåller customer-logout, logout eller abmelden
                //tar den länk leverantörens sida själv visar - innehåller rätt engångskod för utloggning

                // Läser ut adressen och anropar den:
                var href = logoutLink?.GetAttributeValue("href", "");

                if (string.IsNullOrEmpty(href))
                {
                    Console.WriteLine("  Hittade ingen utloggningslänk – sessionen kan vara kvar på servern.");
                    return;
                }

                href = WebUtility.HtmlDecode(href);
                if (!href.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    href = _baseUrl + "/" + href.TrimStart('/');   //modifierar adressen: TrimStart('/') tar bara snedstreck i början av
                                                                   //den relativa länken, innan den sätts ihop med _baseUrl.

                var resp = await _http.GetAsync(href);
                Console.WriteLine(resp.IsSuccessStatusCode ? "  Utloggad." : $"  Utloggning gav {(int)resp.StatusCode}.");
                return;  //klart – avbryt loopen så att inga fler försök görs
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  Försök {attempt}/3 misslyckades: {ex.Message}");
                if (attempt < 3)
                {
                    Console.WriteLine("  Väntar 30 sekunder...");
                    await Task.Delay(TimeSpan.FromSeconds(30));
                }
            }
        }
        Console.WriteLine("  Utloggning misslyckades – sessionen löper ut på servern inom 2 dygn.");
    }






    public async Task<List<string>> GetCategoryUrlsAsync()
    {
        var urls = new HashSet<string>();
        string[] seeds = { "/shop/", "/products/", "/" };

        foreach (var seed in seeds)
        {
            try
            {
                var html = await _http.GetStringAsync(_baseUrl + seed);
                var doc = new HtmlDocument();
                doc.LoadHtml(html);

                foreach (var a in doc.DocumentNode.SelectNodes("//a[@href]")
                                     ?? Enumerable.Empty<HtmlNode>())
                {
                    var href = a.GetAttributeValue("href", "");
                    if (string.IsNullOrWhiteSpace(href)) continue;

                    if (!href.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                        href = _baseUrl + "/" + href.TrimStart('/');

                    if (href.StartsWith(_baseUrl) &&
                        href.Contains("product-category"))
                    {
                        urls.Add(href.TrimEnd('/') + "/");
                    }
                }

                if (urls.Count > 0) break;
            }
            catch { }
        }

        if (urls.Count == 0)
        {
            Console.WriteLine("Inga kategorier hittades, crawlar /shop/ direkt.");
            urls.Add($"{_baseUrl}/shop/");
        }

        return urls.OrderBy(u => {
            var parts = u.Replace(_baseUrl + "/product-category/", "").TrimEnd('/').Split('/');
            return parts.Length > 0 ? parts[0] : u;
        }).ThenBy(u => u).ToList();
    }

    public async Task<string> ScrapeCompatiblePrintersAsync(string productUrl)
    {
        if (string.IsNullOrEmpty(productUrl)) return "";

        try
        {
            var html = await _http.GetStringAsync(productUrl);
            var doc = new HtmlDocument();
            doc.LoadHtml(html);

            var printerNodes = doc.DocumentNode.SelectNodes(
                "//div[contains(@class,'list-body')]//div[contains(@class,'list-body-div')]//p[contains(@class,'list-body-p')]");

            if (printerNodes == null || printerNodes.Count == 0)
                return "";

            var printers = printerNodes.Select(node =>
            {
                var labelNode = node.SelectSingleNode(".//label");
                if (labelNode != null) labelNode.Remove();
                return WebUtility.HtmlDecode(node.InnerText.Trim());
            })
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .ToList();

            return string.Join(",\n", printers);
        }
        catch
        {
            return "";
        }
    }

    public async Task<(List<Product> products, string? nextPage)> ScrapePage(
        string url, string category = "")
    {
        var products = new List<Product>();
        string? nextPage = null;

        var html = await _http.GetStringAsync(url);
        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        var cards = doc.DocumentNode.SelectNodes(
            "//div[contains(@class,'wd-product') and contains(@class,'product-list-item')]");

        if (cards != null)
        {
            foreach (var card in cards)
            {
                var linkNode = card.SelectSingleNode(".//a[contains(@class,'product-image-link')]");
                var imgNode = card.SelectSingleNode(".//a[contains(@class,'product-image-link')]//img");
                var nameNode = card.SelectSingleNode(
                    ".//*[contains(@class,'wd-entities-title')] | " +
                    ".//*[contains(@class,'woocommerce-loop-product__title')] | " +
                    ".//h3 | .//h2");
                var priceNode = card.SelectSingleNode(
                    ".//*[contains(@class,'woocommerce-Price-amount')]");
                var skuNode = card.SelectSingleNode(
                    ".//*[contains(@class,'wd-product-sku')]//span[last()]");

                var divClass = card.GetAttributeValue("class", "");
                var catMatches = Regex.Matches(divClass, @"product_cat-([\w-]+)");
                var allCats = catMatches.Cast<Match>()
                                           .Select(m => m.Groups[1].Value)
                                           .ToList();


                var detectedBrand = allCats.FirstOrDefault(c => _knownBrands.Contains(c)) ?? "";

                var productUrl = linkNode?.GetAttributeValue("href", "") ?? "";
                var imgUrl = imgNode?.GetAttributeValue("src", "")
                              ?? imgNode?.GetAttributeValue("data-src", "") ?? "";
                var name = WebUtility.HtmlDecode(nameNode?.InnerText.Trim() ?? "");
                var sku = skuNode?.InnerText.Trim() ?? "";
                var price = CleanPrice(priceNode?.InnerText ?? "");

                name = CleanName(name, detectedBrand);

                if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(sku))
                    continue;

                products.Add(new Product
                {
                    Name = name,
                    ArticleNumber = sku,
                    Brand = detectedBrand,
                    Price = price,
                    ImageUrl = imgUrl.Contains("placeholder") ? "" : imgUrl,
                    ProductUrl = productUrl,
                    CategoryUrl = url
                });
            }
        }

        var nextLink = doc.DocumentNode.SelectSingleNode(
            "//a[contains(@class,'next') and not(contains(@class,'wd-nav'))] | " +
            "//a[@aria-label='Next'] | //a[contains(@rel,'next')]");

        if (nextLink != null)
        {
            var href = nextLink.GetAttributeValue("href", "");
            if (!string.IsNullOrEmpty(href))
                nextPage = href.StartsWith("http")
                    ? href
                    : _baseUrl + "/" + href.TrimStart('/');
        }

        return (products, nextPage);
    }

    public async Task<List<Product>> ScrapeAllProductsAsync(int maxProducts = int.MaxValue)
    {
        var allProducts = new List<Product>();
        var categoryUrls = await GetCategoryUrlsAsync();

        Console.WriteLine($"\nHittade {categoryUrls.Count} kategorisidor.\n");

        string progressFile = Path.Combine(AppContext.BaseDirectory, "progress.txt");
        string productsFile = Path.Combine(AppContext.BaseDirectory, "supplier_products_temp.csv");

        Console.WriteLine($"Sparar filer i: {AppContext.BaseDirectory}");

        var doneUrls = new HashSet<string>();
        if (File.Exists(progressFile))
        {
            foreach (var line in File.ReadAllLines(progressFile))
                doneUrls.Add(line.Trim());
            Console.WriteLine($"Återupptar — {doneUrls.Count} kategorier redan klara.");
        }

        if (File.Exists(productsFile))
        {
            var savedLines = File.ReadAllLines(productsFile).Skip(1);
            foreach (var line in savedLines)
            {
                var cols = line.Split('\t');
                if (cols.Length >= 5)
                {
                    allProducts.Add(new Product
                    {
                        ArticleNumber = cols[0],
                        Name = cols[1],
                        Brand = cols[2],
                        Price = cols[3],
                        ImageUrl = cols[4],
                        ProductUrl = cols.Length > 5 ? cols[5] : "",
                        CompatiblePrinters = cols.Length > 6 ? cols[6] : "",
                        CategoryUrl = cols.Length > 7 ? cols[7] : ""
                    });
                }
            }
            Console.WriteLine($"Laddade {allProducts.Count} redan sparade produkter.\n");
        }
        else
        {
            File.WriteAllText(productsFile,
                "ArticleNumber\tName\tBrand\tPrice\tImageUrl\tProductUrl\tCompatiblePrinters\tCategoryUrl\n");
        }

        int consecutiveTimeouts = 0;

        foreach (var catUrl in categoryUrls)
        {
            if (doneUrls.Contains(catUrl))
            {
                Console.WriteLine($"  [hoppar över] {catUrl.TrimEnd('/').Split('/').Last()}");
                continue;
            }

            string? pageUrl = catUrl;
            int pageNum = 1;
            string catName = catUrl.TrimEnd('/').Split('/').Last();

            while (pageUrl != null)
            {
                Console.Write($"  [{catName}] sida {pageNum}...");

                List<Product> products = new();
                string? next = null;
                bool success = false;

                for (int attempt = 1; attempt <= 3; attempt++)
                {
                    try
                    {
                        (products, next) = await ScrapePage(pageUrl, catName);
                        success = true;
                        consecutiveTimeouts = 0;
                        break;
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($" Försök {attempt}/3 misslyckades: {ex.Message}");
                        if (attempt < 3)
                        {
                            Console.WriteLine($"  Väntar 15 sekunder...");
                            await Task.Delay(15000);
                        }
                    }
                }

                if (!success)
                {
                    consecutiveTimeouts++;
                    Console.WriteLine($"  Timeout {consecutiveTimeouts}");

                    if (consecutiveTimeouts >= 1)
                    {
                        Console.WriteLine("\n⚠ För många timeouts i rad!");
                        Console.WriteLine("Återställer session och väntar 15 minuter...");

                        ResetHttpClient();
                        await Task.Delay(TimeSpan.FromMinutes(15));

                        Console.WriteLine("Försöker logga in igen...");
                        bool loggedIn = await LoginAsync(_username, _password);

                        if (!loggedIn)
                        {
                            Console.WriteLine("Kunde inte logga in igen — väntar ytterligare 15 minuter...");
                            await Task.Delay(TimeSpan.FromMinutes(15));
                            ResetHttpClient();
                            loggedIn = await LoginAsync(_username, _password);

                            if (!loggedIn)
                            {
                                Console.WriteLine("Inloggning misslyckades två gånger. Avslutar.");
                                return allProducts;
                            }
                        }

                        consecutiveTimeouts = 0;
                        Console.WriteLine("Inloggning lyckades — fortsätter crawla!\n");
                    }

                    Console.WriteLine($"  Ger upp [{catName}] sida {pageNum} och går vidare.");
                    break;
                }

                int prodIndex = 0;
                foreach (var product in products)
                {
                    prodIndex++;
                    Console.Write($"\r  [{catName}] hämtar skrivare {prodIndex}/{products.Count}...");
                    product.CompatiblePrinters = await ScrapeCompatiblePrintersAsync(product.ProductUrl);
                    await Task.Delay(800);
                }
                Console.WriteLine();

                Console.WriteLine($"  [{catName}] sida {pageNum}: {products.Count} produkter.");
                allProducts.AddRange(products);

                if (allProducts.Count >= maxProducts)
                {
                    Console.WriteLine($"\n✅ Nådde gränsen {maxProducts} produkter — stoppar.");
                    pageUrl = null;
                    break;
                }

                var newLines = products.Select(p =>
                    $"{p.ArticleNumber}\t{p.Name}\t{p.Brand}\t{p.Price}\t{p.ImageUrl}\t{p.ProductUrl}\t{p.CompatiblePrinters}\t{p.CategoryUrl}");
                File.AppendAllLines(productsFile, newLines);

                pageUrl = next;
                pageNum++;
                await Task.Delay(1500);
            }

            File.AppendAllText(progressFile, catUrl + "\n");

            if (allProducts.Count >= maxProducts) break;
        }

        if (File.Exists(progressFile)) File.Delete(progressFile);
        if (File.Exists(productsFile)) File.Delete(productsFile);

        var unique = allProducts
            .GroupBy(p => p.ProductUrl)
            .Select(g => g.First())
            .ToList();

        Console.WriteLine($"\nTotalt: {unique.Count} unika produkter.");
        return unique;
    }
}
