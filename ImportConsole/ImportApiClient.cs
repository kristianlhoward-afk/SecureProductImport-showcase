using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using ProductData;

namespace ImportConsole;

// Resultatet av ett importanrop. StopAll = avbryt resten av importen (fel token, anropsgräns, nätverksfel).
public record ImportResult(bool Success, int StatusCode, int? ProductId, string Message, bool StopAll);

// Skickar en godkänd produkt till import-API:et i webbshoppen.
// Säkerhetskritisk klass: hemligheter från User Secrets, bara HTTPS, inga omdirigeringar.
public class ImportApiClient
{
    private readonly HttpClient _http;
    private readonly Uri _endpoint;

    public ImportApiClient()   //Hemligheterna läses ur User Secrets: adressen, Basic Auth och token.
                               //Required(...) avbryter med ett felmeddelande om någon saknas (fail closed).
    {
        var config = new ConfigurationBuilder().AddUserSecrets<ImportApiClient>().Build();

        string Required(string key) =>
            config[key] ?? throw new InvalidOperationException($"{key} saknas i User Secrets");

        _endpoint = new Uri(Required("ImportApi:Url"));
        if (_endpoint.Scheme != Uri.UriSchemeHttps)   //måste börja med https:// annars startar inte klienten, så att token aldrig skickas i klartext.
            throw new InvalidOperationException("API-adressen måste börja med https://");  

        // Inga automatiska omdirigeringar: egna rubriker som X-Api-Token följer annars med
        // till den nya adressen – token får bara skickas till vår egen server (fynd 4).
        _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) 
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes(
            $"{Required("ImportApi:BasicAuthUser")}:{Required("ImportApi:BasicAuthPassword")}"));
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", basic);
        _http.DefaultRequestHeaders.Add("X-Api-Token", Required("ImportApi:Token"));
    }

    public async Task<ImportResult> SendAsync(ImportProduct p)
    {
        // Samma fältnamn som API:et förväntar sig (JSON-kontraktet)
        var body = new
        {
            model = p.Model,
            price_incl_vat = p.PriceInclVat,
            quantity = p.Quantity,
            name = new { sv = p.NameSv, en = p.NameEn },
            description = new { sv = p.DescriptionSv, en = p.DescriptionEn },
            meta_description = new { sv = p.MetaDescriptionSv, en = p.MetaDescriptionEn }
        };

        try
        {
            using var response = await _http.PostAsJsonAsync(_endpoint, body);
            var text = await response.Content.ReadAsStringAsync();
            int code = (int)response.StatusCode;

            switch (code)
            {
                case 201:
                    using (var doc = JsonDocument.Parse(text))
                    {
                        int? id = doc.RootElement.TryGetProperty("product_id", out var pid) ? pid.GetInt32() : null;
                        return new ImportResult(true, code, id, "Importerad", false);
                    }
                case 400: return new ImportResult(false, code, null, $"Avvisad av API:et (400): {text}", false);
                case 409: return new ImportResult(false, code, null, "Modellnumret finns redan i butiken (409)", false);
                case 401: return new ImportResult(false, code, null, "Fel inloggning eller token (401) – kontrollera User Secrets", true);
                case 429: return new ImportResult(false, code, null, "För många anrop (429) – vänta en minut och försök igen", true);
                case 413: return new ImportResult(false, code, null, "Produkten är för stor (413)", false);
                default: return new ImportResult(false, code, null, $"Oväntat svar ({code})", code >= 500 || code is 301 or 302);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new ImportResult(false, 0, null, $"Nätverksfel: {ex.Message}", true);
        }
    }
}