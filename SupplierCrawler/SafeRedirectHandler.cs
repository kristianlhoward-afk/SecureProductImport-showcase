using System.Net;
//Klass för att bara släppa igenom anrop till tillåten värd över HTTPS, även vid omdirigeringar.
//DelegatingHandler ärver förmågan att granska och ändra anrop innan de skickas vidare, och granska svaren när de kommer tillbaka
class SafeRedirectHandler : DelegatingHandler
{
    private readonly string _allowedHost;  // den enda tillåtna värden, "supplier.example.com"
    private const int MaxRedirects = 5;   // max högst 5 omdirigeringar i rad (skyddar mot omdirigeringsloopar)

    //Konstruktorn:
    public SafeRedirectHandler(HttpMessageHandler inner, string allowedHost) : base(inner)// inner är nästa länk i kedjan, alltså HttpClientHandler,
                                                                                          // som sköter nätverket, cookies och certifikatvalideringen. base(inner) kopplar ihop vakten med den
                                                                                          //allowedHost sparas så att vakten vet vilken värd som är tillåten
    {
        _allowedHost = allowedHost;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) //SendAsync = själva vakten
    {
        CheckAllowed(request.RequestUri!);                       // kontrollerar första anropet
        var response = await base.SendAsync(request, ct);   //Om adressen inte är https://supplier.example.com stoppas anropet direkt.
                                                            //Annars skickas det vidare i kedjan med base.SendAsync

        for (int i = 0; i < MaxRedirects && IsRedirect(response.StatusCode); i++) //Loopar så länge svaret är en omdirigering
                                                                                  // men högst MaxRedirects (5)
        {
            //Läser ut vart servern vill skicka vid omdirigering
            var location = response.Headers.Location;   //response är svaret från servern. .Headers är svarets rubriker.
                                                        // .Location är värdet i rubriken Location
            if (location == null) break;
            if (!location.IsAbsoluteUri)
                location = new Uri(request.RequestUri!, location);   // relativ adress (t.ex. /my-account/)
                                                                     // görs om till hel adress med domänen från förra anropet

            CheckAllowed(location);  // varje omdirigering kontrolleras innan den följs. 
            response.Dispose();  //gamla svaret behövs inte längre och städas bort


            //Bygger ett nytt anrop till målet och kopierar över rubrikerna från förra anropet
            var next = new HttpRequestMessage(HttpMethod.Get, location);  // HttpMethod.Get: vill hämta sidan
                                                                          // location: adressen som det omdirigerades till
            foreach (var h in request.Headers)                   // Gå igenom varje rubrik i förra anropet.
                if (!h.Key.Equals("Cookie", StringComparison.OrdinalIgnoreCase)) 
                    next.Headers.TryAddWithoutValidation(h.Key, h.Value); // h.Key är rubrikens namn och h.Value dess värde

            //Det nya anropet skickas, och loopen kontrollerar om även det svaret är en omdirigering.
            request = next;
            response = await base.SendAsync(request, ct);
        }
        return response; //Det slutliga svaret returneras
    }




    private void CheckAllowed(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttps ||
            !uri.Host.Equals(_allowedHost, StringComparison.OrdinalIgnoreCase))
            throw new HttpRequestException($"Stoppat anrop till otillåten adress: {uri}");
    }

    private static bool IsRedirect(HttpStatusCode code) =>
        code is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
             or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;
}
