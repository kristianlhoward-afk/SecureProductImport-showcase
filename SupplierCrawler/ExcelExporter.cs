using ClosedXML.Excel;
using System.Net;
using System.Text.RegularExpressions;
using ProductData;

class ExcelExporter
{
    public static string FormatBrand(string brand)
    {
        if (string.IsNullOrEmpty(brand)) return "";
        var upper = brand.ToUpper();
        if (upper == "HP" || upper == "OKI") return upper;
        return char.ToUpper(brand[0]) + brand.Substring(1).ToLower();
    }

    public static string GetProductType(Product p)
    {
        var nameUpper = p.Name.ToUpper();
        var brandUpper = p.Brand.ToUpper();

        if (Regex.IsMatch(nameUpper, @"\bWT\d*")) //finns mönstret (WT) någonstans i namnet?
                                                  //kontrollerar om produktnamnet innehåller WT (= Waste Toner)),
                                                  //till exempel "Brother WT-220CL
            return "avfallsbehållare";
        if (Regex.IsMatch(nameUpper, @"\bDR[-\d]"))
            return "trumma";
        if (Regex.IsMatch(nameUpper, @"\bEP-T\b"))
            return "bläckpatron";
        if (Regex.IsMatch(nameUpper, @"\bEP\b"))
            return "bläck";
        if (Regex.IsMatch(nameUpper, @"\b(LC|BCI|PG|PGI|CLI|LX|DL|KD)\d*[-\d]") ||
             Regex.IsMatch(nameUpper, @"\bH-\d+"))
            return "bläckpatron";
        if (Regex.IsMatch(nameUpper, @"\b(TN|CRG|TK)\d*[-\d]"))
            return "toner";
        if (brandUpper is "OKI" or "SAMSUNG" or "XEROX")
            return "toner";
        if (brandUpper == "HP" && !Regex.IsMatch(nameUpper, @"\bH-\d+"))
            return "toner";
        if (brandUpper == "LEXMARK" && !Regex.IsMatch(nameUpper, @"\bLX\d+"))
            return "toner";
        if (brandUpper == "CANON" && !Regex.IsMatch(nameUpper, @"\b(BCI|PG|PGI|CLI)\d+"))
            return "toner";
        // Epson: bläckpatroner med T-nummer, t.ex. T0611, T406XL, T2991
        if (brandUpper == "EPSON" && Regex.IsMatch(nameUpper, @"\bT\d{3,4}"))  //\bT\d{3,4} fångar T i början tex T0611, T406XL och T2991,
            return "bläckpatron";
        return "";
    }
    
    
    // Hjälpmetod: Kortar en text till max antal tecken (meta-beskrivningen får vara högst 160 i API:et)
    static string Kort(string s, int max) =>
        s.Length <= max ? s : s.Substring(0, max - 1).TrimEnd() + "…";


    public static void Export(List<Product> products, string outputPath)
    {
        using var wb = new XLWorkbook();

        // ── Sheet 1: Products ─────────────────────────────────────────────────
        var ws = wb.Worksheets.Add("Products");

        // Column headers
        var headers = new Dictionary<int, string>
        {
            {1,  "Product ID"},
            {2,  "Name"},
            {3,  "Model"},
            {4,  "SKU"},
            {5,  "Description"},
            {6,  "Meta Tag Description"},
            {7,  "Meta Tag Keywords"},
            {8,  "Tags"},
            {9,  "UPC"},
            {10, "EAN"},
            {11, "JAN"},
            {12, "ISBN"},
            {13, "MPN"},
            {14, "Price"},
            {15, "Location"},
            {16, "Status"},
            {17, "Tax Class"},
            {18, "Quantity"},
            {19, "Minimum Quantity"},
            {20, "Image"},
            {21, "Subtract Stock"},
            {22, "Out Of Stock Status"},
            {23, "Requires Shipping"},
            {24, "SEO Keyword"},
            {25, "Date Available"},
            {26, "Length"},
            {27, "Width"},
            {28, "Height"},
            {29, ""},           // AC — empty/blank
            {30, "Weight"},
            {31, "Weight Class"},
            {32, "Sort Order"},
            {33, "Reward Points"},
            {34, "Manufacturer"},
            {35, "Categories"},
            {36, "Filters"},
            {37, "Stores"},
            {38, "Downloads"},
            {39, "Related Products"},
            {40, "Meta Title"}
        };

        foreach (var kvp in headers)
        {
            var cell = ws.Cell(1, kvp.Key);
            cell.Value = kvp.Value;
            if (!string.IsNullOrEmpty(kvp.Value))
            {
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#2E5A88");
                cell.Style.Font.FontColor = XLColor.White;
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            }
        }

        // Data rows
        var sortedProducts = products.OrderBy(p => p.Name).ToList();
        var forDb = new List<ImportProduct>();   // samma färdiga värden som Excel-raderna → LocalDB

        for (int r = 0; r < sortedProducts.Count; r++)
        {
            var p = sortedProducts[r];
            int row = r + 2;

            // Data from scraper
            ws.Cell(row, 1).Value = p.ArticleNumber;   // A: Product ID
            var brandCap = FormatBrand(p.Brand);
            var nameFormatted = string.IsNullOrEmpty(p.Brand)
                ? p.Name
                : Regex.Replace(p.Name, @"(?i)^" + Regex.Escape(p.Brand), brandCap);
            var prodType = GetProductType(p);
            var prodTypeLabel = string.IsNullOrEmpty(prodType) ? "Produkt" : prodType;
            var brandSuffix = string.IsNullOrEmpty(p.Brand)
                ? $" — Kompatibel {prodTypeLabel} (ej original). Fri frakt."
                : $" — Kompatibel {prodTypeLabel} (ej {brandCap} original). Fri frakt.";
            ws.Cell(row, 2).Value = nameFormatted + brandSuffix;  // B: Name
            // C: Model — e.g. BrCompLC223XLBulkM
            var brandPrefix = p.Brand.Length >= 2
                ? char.ToUpper(p.Brand[0]) + p.Brand.Substring(1, 1).ToLower()
                : p.Brand.ToUpper();
            var nameWithoutBrand = Regex.Replace(p.Name, @"(?i)^" + Regex.Escape(p.Brand) + @"\s*", "");
            var modelCode = Regex.Replace(nameWithoutBrand, @"[-\s]+", "");

            var model = string.IsNullOrEmpty(p.Brand)
             ? modelCode
             : $"{brandPrefix}Comp{modelCode}";
            ws.Cell(row, 3).Value = model;                  // C: Model


            // D (SKU) — empty for now

            // E: Description — HTML template
            var printerLines = string.IsNullOrEmpty(p.CompatiblePrinters)
                ? ""
                : string.Join("<br />\n", p.CompatiblePrinters
                    .Split(new[] { ",\n", "," }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim())
                    .Select(s => string.IsNullOrEmpty(p.Brand)
                        ? s
                        : Regex.Replace(s, @"(?i)^" + Regex.Escape(p.Brand) + @"\s*", "").Trim())
                    .Where(s => !string.IsNullOrEmpty(s))

                    .Select(s => WebUtility.HtmlEncode(s))) +"<br />";   //  HTML-kodar leverantörens skrivarnamn:
                                                                         //  tecken som har en särskild betydelse i HTML byts ut mot ofarliga ersättningskoder

        var brandCapDesc = FormatBrand(p.Brand) == "" ? "original" : FormatBrand(p.Brand);


        var nameHtml = WebUtility.HtmlEncode(nameFormatted);   // kodat produktnamn för HTML


        var description = $@"<p><strong>{nameHtml}</strong></p>
<p>Kompatibel (ej {brandCapDesc} original). Ersätter {brandCapDesc} original.</p>
<p>Passar med:<br />
{printerLines}
</p>";

            ws.Cell(row, 5).Value = description;             // E: Description

            var printersClean = string.IsNullOrEmpty(p.CompatiblePrinters)
                ? ""
                : string.Join(", ", p.CompatiblePrinters
                    .Split(new[] { ",\n", "," }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim())
                    .Select(s => string.IsNullOrEmpty(p.Brand)
                        ? s
                        : Regex.Replace(s, @"(?i)^" + Regex.Escape(p.Brand) + @"\s*", "").Trim())
                    .Where(s => !string.IsNullOrEmpty(s)));
            ws.Cell(row, 6).Value = $"Fri frakt! {nameFormatted} Passar med {printersClean}"; // F: Meta Tag Description
                                                                                              // G empty


            forDb.Add(new ImportProduct
            {
                Model = model,
                NameSv = nameFormatted + brandSuffix,
                DescriptionSv = description,       // redan HTML-kodad leverantörsdata (fynd 3)
                MetaDescriptionSv = Kort($"Fri frakt! {nameFormatted} Passar med {printersClean}", 160),
                SupplierPrice = p.Price
            });




            // H: Tags — BrotherTN2510, BrotherDCP-L2600D, ...
            var brandFull = FormatBrand(p.Brand);
            var nameTag = brandFull + Regex.Replace(p.Name, @"(?i)^" + Regex.Escape(p.Brand) + @"\s*", "").Replace(" ", "").Replace("-", "");
            var printerTags = string.IsNullOrEmpty(p.CompatiblePrinters)
                ? ""
                : string.Join(", ", p.CompatiblePrinters
                    .Split(new[] { ",\n", "," }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim())
                    .Select(s => string.IsNullOrEmpty(p.Brand)
                        ? s.Replace(" ", "")
                        : brandFull + Regex.Replace(s, @"(?i)^" + Regex.Escape(p.Brand) + @"\s*", "").Trim().Replace(" ", ""))
                    .Where(s => !string.IsNullOrEmpty(s)));
            ws.Cell(row, 8).Value = string.IsNullOrEmpty(printerTags)
                ? nameTag
                : $"{nameTag}, {printerTags}";              // H: Tags
            // I–M empty
            ws.Cell(row, 14).Value = p.Price;            // N: Price
            // O (Location) — empty
            ws.Cell(row, 16).Value = "Disabled";         // P: Status
            ws.Cell(row, 17).Value = "25% moms";         // Q: Tax Class
            ws.Cell(row, 18).Value = 1;                  // R: Quantity
            ws.Cell(row, 19).Value = 1;                  // S: Minimum Quantity
            ws.Cell(row, 20).Value = p.ImageUrl;         // T: Image
            ws.Cell(row, 21).Value = "Yes";              // U: Subtract Stock
            ws.Cell(row, 22).Value = "Out Of Stock";     // V: Out Of Stock Status
            ws.Cell(row, 23).Value = "Yes";              // W: Requires Shipping
            // X: SEO Keyword — brand_produktkod_kompatibel_typ
            var productType = prodType;
            var nameWithoutBrandSeo = string.IsNullOrEmpty(p.Brand)
                ? p.Name
                : Regex.Replace(p.Name, @"(?i)^" + Regex.Escape(p.Brand) + @"\s*", "").Trim();
            var seoKeyword = (string.IsNullOrEmpty(p.Brand) ? "" : p.Brand.ToLower() + "_")
                + nameWithoutBrandSeo.ToLower().Replace(" ", "_")
                + "_kompatibel"
                + (string.IsNullOrEmpty(productType) ? "" : "_" + productType);
            ws.Cell(row, 24).Value = seoKeyword;           // X: SEO Keyword
            ws.Cell(row, 25).Value = "2014-01-19";       // Y: Date Available
            // Z, AA, AB (Length, Width, Height) — empty
            // AC — empty/blank
            // AD, AE, AF, AG (Weight, Weight Class, Sort Order, Reward Points) — empty
            ws.Cell(row, 31).Value = "gram";              // AE: Weight Class
            ws.Cell(row, 33).Value = 0;                  // AG: Reward Points
            ws.Cell(row, 34).Value = "Webbshop";         // AH: Manufacturer
            // AI, AJ (Categories, Filters) — empty
            ws.Cell(row, 37).Value = "0";                // AK: Stores
            // AL, AM (Downloads, Related Products) — empty
            ws.Cell(row, 40).Value = nameFormatted;            // AN: Meta Title

            if (r % 2 == 1)
                ws.Row(row).Style.Fill.BackgroundColor = XLColor.FromHtml("#F2F7FC");
        }

        ws.Columns().AdjustToContents();
        ws.SheetView.FreezeRows(1);
        ws.RangeUsed()?.SetAutoFilter();

        // ── Sheet 4: Products English (copy of Products) ──────────────────────
        var ws4 = ws.CopyTo("Products English");
        ws4.SheetView.FreezeRows(1);

        // Update Name column (B) with English text
        var typeTranslations = new Dictionary<string, string>
        {
            { "toner",              "Toner" },
            { "bläckpatron",        "Ink Cartridge" },
            { "trumma",             "Drum Unit" },
            { "avfallsbehållare",   "Waste Toner" },
            { "bläck",              "Ink" },
            { "Produkt",            "Product" }
        };

        for (int r = 0; r < sortedProducts.Count; r++)
        {
            var p = sortedProducts[r];
            int row4 = r + 2;
            var brandCap4 = FormatBrand(p.Brand);
            var prodType4 = GetProductType(p);
            var prodTypeLabel4 = string.IsNullOrEmpty(prodType4) ? "Product" : (typeTranslations.ContainsKey(prodType4) ? typeTranslations[prodType4] : "Product");
            var nameFormatted4 = string.IsNullOrEmpty(p.Brand)
                ? p.Name
                : Regex.Replace(p.Name, @"(?i)^" + Regex.Escape(p.Brand), brandCap4);
            var engSuffix = string.IsNullOrEmpty(p.Brand)
                ? $" — Compatible {prodTypeLabel4} (not original). Free Delivery."
                : $" — Compatible {prodTypeLabel4} (not {brandCap4} original). Free Delivery.";
            ws4.Cell(row4, 2).Value = nameFormatted4 + engSuffix;  // B: Name (English)

            // E: Description (English)
            var printerLinesEng = string.IsNullOrEmpty(p.CompatiblePrinters)   //skrivarlistan
                ? ""
                : string.Join("<br />\n", p.CompatiblePrinters
                    .Split(new[] { ",\n", "," }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim())
                    .Select(s => string.IsNullOrEmpty(p.Brand)
                        ? s
                        : Regex.Replace(s, @"(?i)^" + Regex.Escape(p.Brand) + @"\s*", "").Trim())
                                       .Where(s => !string.IsNullOrEmpty(s))
                    .Select(s => WebUtility.HtmlEncode(s))) + "<br />";   // HTML-kodar leverantörens skrivarnamn (XSS-skydd)

    var brandCap4Desc = string.IsNullOrEmpty(p.Brand) ? "original" : brandCap4;
            var modelCode4 = string.IsNullOrEmpty(p.Brand)
                ? Regex.Replace(p.Name, @"[-\s]+", "")
                : (p.Brand.Length >= 2
                    ? char.ToUpper(p.Brand[0]) + p.Brand.Substring(1, 1).ToLower()
                    : p.Brand.ToUpper())
                  + "Comp"
                  + Regex.Replace(Regex.Replace(p.Name, @"(?i)^" + Regex.Escape(p.Brand) + @"\s*", ""), @"[-\s]+", "");


    var nameHtml4 = WebUtility.HtmlEncode(nameFormatted4);   // HTML-kodat produktnamn för beskrivningen (XSS-skydd)
    var modelHtml4 = WebUtility.HtmlEncode(modelCode4);      // modellkoden bygger också på leverantörens namn




    var descriptionEng = $@"<p><strong>{nameHtml4}</strong></p>
<p>Compatible {prodTypeLabel4} (not {brandCap4Desc} original). Replaces {brandCap4Desc} original {prodTypeLabel4}.</p>
<p>Compatible with these models:</p>
<p>
{printerLinesEng}
</p>";

            ws4.Cell(row4, 5).Value = descriptionEng;  // E: Description (English)

            // F: Meta Tag Description (English)
            var printersCleanEng = string.IsNullOrEmpty(p.CompatiblePrinters)
                ? ""
                : string.Join(", ", p.CompatiblePrinters
                    .Split(new[] { ",\n", "," }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim())
                    .Select(s => string.IsNullOrEmpty(p.Brand)
                        ? s
                        : Regex.Replace(s, @"(?i)^" + Regex.Escape(p.Brand) + @"\s*", "").Trim())
                    .Where(s => !string.IsNullOrEmpty(s)));

            ws4.Cell(row4, 6).Value = $"{nameFormatted4} Compatible with {printersCleanEng}"; // F: Meta Tag Description

            var dbProd = forDb[r];                     // samma produkt (samma sortering)
            dbProd.NameEn = nameFormatted4 + engSuffix;
            dbProd.DescriptionEn = descriptionEng;
            dbProd.MetaDescriptionEn = Kort($"{nameFormatted4} Compatible with {printersCleanEng}", 160);


            // N: Price — empty
            ws4.Cell(row4, 14).Value = "";

            // X: SEO Keyword (English)
            var nameWithoutBrandSeo4 = string.IsNullOrEmpty(p.Brand)
                ? p.Name
                : Regex.Replace(p.Name, @"(?i)^" + Regex.Escape(p.Brand) + @"\s*", "").Trim();
            var seoEng = (string.IsNullOrEmpty(p.Brand) ? "" : p.Brand.ToLower() + "_")
                + nameWithoutBrandSeo4.ToLower().Replace(" ", "_")
                + "_compatible"
                + (string.IsNullOrEmpty(prodType4) ? "" : "_" + typeTranslations[prodType4].ToLower().Replace(" ", "_"));
            ws4.Cell(row4, 24).Value = seoEng;  // X: SEO Keyword (English)

            // G: Meta Tag Keywords (English)
            ws4.Cell(row4, 7).Value = $"{nameFormatted4} Compatible with {printersCleanEng}"; // G: Meta Tag Keywords

            // AN: Meta Title (English)
            ws4.Cell(row4, 40).Value = nameFormatted4 + $" — Compatible {prodTypeLabel4} (not {brandCap4Desc} original). Free Delivery."; // AN: Meta Title
        }

        // ── Sheet 2: Compatible Printers ──────────────────────────────────────
        var ws2 = wb.Worksheets.Add("Compatible Printers");

        var h1 = ws2.Cell(1, 1);
        h1.Value = "Product ID";
        h1.Style.Font.Bold = true;
        h1.Style.Fill.BackgroundColor = XLColor.FromHtml("#2E5A88");
        h1.Style.Font.FontColor = XLColor.White;
        h1.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        var h2 = ws2.Cell(1, 2);
        h2.Value = "Name";
        h2.Style.Font.Bold = true;
        h2.Style.Fill.BackgroundColor = XLColor.FromHtml("#2E5A88");
        h2.Style.Font.FontColor = XLColor.White;
        h2.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        var h3 = ws2.Cell(1, 3);
        h3.Value = "Compatible Printers";
        h3.Style.Font.Bold = true;
        h3.Style.Fill.BackgroundColor = XLColor.FromHtml("#2E5A88");
        h3.Style.Font.FontColor = XLColor.White;
        h3.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        for (int r = 0; r < sortedProducts.Count; r++)
        {
            var p = sortedProducts[r];
            int row = r + 2;
            ws2.Cell(row, 1).Value = p.ArticleNumber;
            ws2.Cell(row, 2).Value = p.Name;
            ws2.Cell(row, 3).Value = p.CompatiblePrinters;

            if (r % 2 == 1)
                ws2.Row(row).Style.Fill.BackgroundColor = XLColor.FromHtml("#F2F7FC");
        }

        ws2.Column(3).Style.Alignment.WrapText = true;
        ws2.Columns().AdjustToContents();
        ws2.SheetView.FreezeRows(1);

        // ── Sheet 3: Categories ───────────────────────────────────────────────
        var ws3 = wb.Worksheets.Add("Categories");

        string[] catHeaders = {
            "Category ID", "Category Name", "Description", "Meta Tag Description",
            "Meta Tag Keywords", "Parent ID", "Stores", "Filters", "SEO Keyword",
            "Image", "Top", "Columns", "Sort Order", "Status", "Design", "Meta Title"
        };

        for (int c = 0; c < catHeaders.Length; c++)
        {
            var cell = ws3.Cell(1, c + 1);
            cell.Value = catHeaders[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#2E5A88");
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }

        // One row per compatible printer, product name only on first row of each product
        int catRow = 2;
        for (int r = 0; r < sortedProducts.Count; r++)
        {
            var p = sortedProducts[r];
            if (string.IsNullOrEmpty(p.CompatiblePrinters)) continue;

            var printers = p.CompatiblePrinters
                .Split(new[] { ",\n", "," }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Select(s => string.IsNullOrEmpty(p.Brand)
                    ? s
                    : Regex.Replace(s, @"(?i)^" + Regex.Escape(p.Brand) + @"\s*", "").Trim())
                .Where(s => !string.IsNullOrEmpty(s))
                .ToList();

            for (int i = 0; i < printers.Count; i++)
            {
                var printer = printers[i];
                var brandCap3 = FormatBrand(p.Brand);
                var seoKw = printer.ToLower().Replace(" ", "_")
                    + "_kompatibel"
                    + (string.IsNullOrEmpty(p.Brand) ? "" : "_" + p.Brand.ToLower());

                ws3.Cell(catRow, 2).Value = printer;           // Category Name
                ws3.Cell(catRow, 3).Value = printer;           // Description
                ws3.Cell(catRow, 4).Value = printer;           // Meta Tag Description
                ws3.Cell(catRow, 5).Value = p.Name;            // Meta Tag Keywords
                ws3.Cell(catRow, 9).Value = seoKw;             // SEO Keyword
                ws3.Cell(catRow, 7).Value = "0";               // Stores
                ws3.Cell(catRow, 11).Value = "No";              // Top
                ws3.Cell(catRow, 12).Value = 0;                 // Columns
                ws3.Cell(catRow, 13).Value = 0;                 // Sort Order
                ws3.Cell(catRow, 14).Value = "Enabled";         // Status
                ws3.Cell(catRow, 16).Value = printer;           // Meta Title

                if ((catRow % 2) == 1)
                    ws3.Row(catRow).Style.Fill.BackgroundColor = XLColor.FromHtml("#F2F7FC");

                catRow++;
            }
        }

        ws3.Columns().AdjustToContents();
        ws3.SheetView.FreezeRows(1);

        wb.SaveAs(outputPath);
        DatabaseExporter.Save(forDb);
        Console.WriteLine($"Sparade {products.Count} produkter till: {outputPath}");
    }
}
