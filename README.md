# SecureProductImport

Examensarbete inom YH-utbildningen *Systemutvecklare industriell IT-säkerhet* (KYH, 2026).

Arbetet gäller en säker, automatiserad import av produkter från en B2B-leverantörs webbplats till en egen webbshop byggd på OpenCart 2.3. Det består av två delar:

1. **Säkerhetsgranskning** av en befintlig crawler utifrån OWASP Top 10 (2025), där fynden är kopplade till CWE.
2. **Hotanalys med STRIDE**, som användes för att designa en ny importkedja säker från början.

> **Anonymiserad version.** Leverantör, webbadresser och butik är utbytta mot platshållare som `supplier.example.com`. Koden går därför inte att köra mot något riktigt system. Repot visar hur lösningen är byggd och hur säkerhetsarbetet gjordes.

---

## Importkedjan

```mermaid
flowchart LR
    A[Leverantörens webbplats] -->|HTTPS, inloggning| B[SupplierCrawler<br/>C# .NET 8]
    B --> C[(LocalDB<br/>väntrum)]
    C --> D[ImportConsole<br/>granskning och godkännande]
    D -->|HTTPS + Basic Auth + X-Api-Token| E[import.php<br/>import-API]
    E --> F[(OpenCart / MariaDB)]
```

- **SupplierCrawler** hämtar produkter från leverantören och sparar dem i LocalDB med status *Ny*.
- **ImportConsole** är en konsolapp där varje produkt granskas, prissätts och godkänns eller avvisas manuellt.
- **import.php** är ett eget import-API med en enda funktion: att skapa produkter. Alla produkter läggs in **inaktiverade** och publiceras först när de aktiverats manuellt i butikens admin.

## Säkerhetsgranskning av crawlern

| # | Fynd | OWASP 2025 / CWE | Status |
|---|---|---|---|
| 1 | Hårdkodade inloggningsuppgifter till leverantören | A07 Authentication Failures · CWE-798 | ✓ Åtgärdat: flyttade till User Secrets, programmet stoppar om de saknas (fail closed) |
| 2 | Avstängd certifikatvalidering | A07 Authentication Failures · CWE-295 | ✓ Åtgärdat: .NET:s vanliga validering gäller igen, verifierat med Fiddler |
| 3 | Leverantörsdata infogades okodad i produktens HTML (lagrad XSS) | A05 Injection · CWE-79 | ✓ Åtgärdat: all leverantörsdata HTML-kodas innan den infogas |
| 4 | Omdirigeringar följdes utan kontroll | A01 Broken Access Control · CWE-601 | ✓ Åtgärdat: `SafeRedirectHandler` släpper bara igenom HTTPS till leverantörens värd |
| 5 | Tyst felhantering | A10 Mishandling of Exceptional Conditions · CWE-390 | ✗ Ej åtgärdat, redovisat som förbättringsförslag |

## Hotanalys och design

Hotanalysen med STRIDE avgjorde hur produkterna skulle föras in i butiken:

- En **direktanslutning** till databasen hade krävt att den tog emot inloggningar utifrån.
- Butikens befintliga **importmodul** kräver fullständiga administratörsrättigheter.
- I stället valdes ett **eget import-API** med minsta möjliga behörighet: det kan bara skapa inaktiverade produkter.

### Import-API:ets kontroller

Varje anrop går igenom kontrollerna i ordning och stoppas vid första fel:

| Kontroll | Svar vid fel |
|---|---|
| Bara POST tillåts | 405 |
| Anropsgräns per IP-adress, före tokenkontrollen så att ingen kan gissa token i högt tempo | 429 |
| Token i `X-Api-Token`, jämförs som SHA-256-hash med `hash_equals`; hashen ligger utanför webroten | 401 |
| Maxstorlek på anropet (64 KB) | 413 |
| Vitlistevalidering av alla fält; `<` och `>` avvisas i namn och metabeskrivning | 400 |
| Dubblettkontroll av modellnummer | 409 |
| Produkten skapas **inaktiverad** | 201 |

Dessutom:
- Felmeddelanden till klienten saknar tekniska detaljer (CWE-209). Detaljerna går till en serverlogg.
- Loggning sker med en JSON-rad per anrop, vilket skyddar mot logginjektion (CWE-117). Token loggas aldrig.
- Värden som moms, lagerstatus och synlighet sätts alltid av servern och kan inte påverkas av klienten.
- Textfält kodas med `htmlspecialchars` som ett andra skyddslager.

### Klienten (`ImportApiClient`)
- Hemligheterna (adress, Basic Auth och token) läses från User Secrets och saknas aldrig tyst.
- Klienten startar bara om adressen är `https://`, så token skickas aldrig i klartext.
- Automatiska omdirigeringar är avstängda, så att token inte följer med till en annan server.
- 401, 429, nätverksfel och 5xx avbryter hela importen.

## Testning

`api/tests/` innehåller testanrop för felaktig JSON, ogiltigt pris, XSS och SQL-injektion i modellnummer och namn. SQL-injektion stoppades i två lager: av vitlistan och av OpenCarts escape. Tabellen var intakt efteråt.

`SupplierCrawler/ManualTests.cs` testar omdirigeringsskyddet och HTML-kodningen.

## Resultat

- **Fynd i crawlern:** 4 av 5 åtgärdade.
- **Säkerhetskrav:** 7 av 8 uppfyllda, 1 delvis (loggningen sparar bara det senaste beslutet).

## Kända begränsningar

- User Secrets lagras okrypterade i användarprofilen. Nästa steg är kryptering, till exempel med Windows DPAPI eller ett valv.
- .NET 8 har inte längre support. Nästa steg är att uppgradera till .NET 10.
- Butikens plattform (OpenCart 2.3, PHP 7.4) saknar säkerhetsuppdateringar och omfattades inte av beroendeskanningen.
- Loggningen av granskningsbeslut är ofullständig.

## Teknik

C# / .NET 8 · Entity Framework Core 8 · SQL Server LocalDB · HtmlAgilityPack · ClosedXML · PHP · OpenCart 2.3 · MariaDB

## Struktur

```
SupplierCrawler/   Crawler: hämtar produkter och sparar i LocalDB
ProductData/       Gemensam datamodell och DbContext (EF Core)
ImportConsole/     Granskning, godkännande och import via API:et
api/import.php     Import-API i webbshoppen
api/tests/         Testanrop till API:et
```
