# Operator HTTP-végrehajtó

Az `operator.http.request` 1.1.0 verziójú képesség kizárólag kimenő integráció. `Operator.Write` jogosultságot igényel, mellékhatása lehet, ezért automatikus újrapróbálása nem biztonságos. Bemenete a `url`, a nagybetűs `method`, az opcionális UTF-8 `body` (GET és HEAD esetén nem adható meg) és törzs esetén az opcionális `contentType` médiatípus. Kimenete a numerikus `status`, a szöveglistákból álló `headers` objektum és a válasz karakterkészletével (ennek hiányában UTF-8-cal) dekódolt szöveges `body`. A nem sikeres állapotkódokat, köztük az átirányításokat is visszaadja; átirányítást nem követ.

Opcionális bemenet a `requestHeaders` (szövegértékű Operator-objektum) és az `authorization` (`OperatorSecretReference`).

Nincs szükség célok konfigurálására. A HTTP- és HTTPS-kérések a hoszt minden elérhető hálózati címét elérhetik, beleértve a loopbacket, a belső szolgáltatásokat és a felhő metaadat-végpontjait. Az `Operator.Write` jogosultságot csak megbízható felhasználók kapják meg, és a hálózati hozzáférést szükség szerint az alkalmazáson kívül kell korlátozni. A korábbi `Destinations` beállítás már nem korlátozza a kéréseket, ezért távolítsa el. Az `operator.json` opcionális `Operator:Http` szakasza az erőforráskorlátokat tartalmazza:

```json
{
  "Operator": {
    "Http": {
      "TimeoutMilliseconds": 30000,
      "MaximumResponseBytes": 1048576,
      "MaximumRequestBytes": 1048576,
      "MaximumResponseHeadersKilobytes": 32,
      "MaximumRequestHeaders": 32,
      "MaximumRequestHeaderBytes": 16384,
      "MaximumRequestHeaderValueBytes": 4096,
      "MaximumAuthorizationBytes": 4096
    }
  }
}
```

A metódus GET, HEAD, POST, PUT, PATCH vagy DELETE lehet. Az értékek csak nyomtatható ASCII karakterek, a fejlécnevek ASCII betűk, számok és kötőjelek lehetnek. CR/LF, vezérlőkarakter, kis- és nagybetűben eltérő ismétlődő név, valamint minden `Content-*` fejléc tiltott. A fenntartott fejlécek: Host, Authorization, Proxy-Authorization, Proxy-Connection, Cookie/Cookie2, Connection, Transfer-Encoding, TE, Trailer, Upgrade, Expect és Keep-Alive. Tartalomfejléc helyett a `contentType` használható. A darabszám, az érték bájtmérete és a név/érték összesített bájtmérete külön korlátozható. A közönséges fejlécek nem titoktárolók.

A darabszám- és összméretkorlát a megadott tartalomtípust és feloldott Authorization fejlécet is tartalmazza; az autorizáció értékének külön bájtkorlátja van. Az átvitel által generált Host és Content-Length fejlécek nem vezérelhetők a hívó által.

Autorizációhoz HTTPS és a teljes Authorization értéket tartalmazó Operator titkos érték szükséges, például `Bearer <token>` vagy `Basic <kódolt-hitelesítés>`. Hiányzó titok, hibás UTF-8, vezérlőkarakter, nem ASCII, hiányos vagy túlméretes érték esetén nincs kérésküldés. A titok tartalma nem kerül bemenetbe, kimenetbe vagy diagnosztikába. Ha a választörzs vagy megtartott fejléc közvetlenül visszaadja az autorizáció értékét vagy paraméterét, a végrehajtó kimenet nélkül hibázik; átalakított vagy kódolt visszhang általánosan nem felismerhető. A gráfot futtató felhasználó bármely HTTPS-célra elküldheti a titkot; csak megbízható felhasználóknak adjon hozzáférést, és a telemetria ne rögzítsen HTTP-fejléceket.

A proxy, a sütik, az alapértelmezett hitelesítő adatok, az átirányítás és az automatikus kibontás tiltott. Ügyféltanúsítvány nem támogatott. Csak a content-type, content-length, cache-control, etag, last-modified és date válaszfejlécek érhetők el; a Set-Cookie, Location és más fejlécek nem. A méretkorlát a kapott bájtokra, illetve a kérés UTF-8 bájtjaira vonatkozik, nem a dekódolt szöveg hosszára. Az időkorlát a titokfeloldást, DNS-feloldást, kapcsolatot, választ és a törzs olvasását is lefedi. A konfigurációs és átviteli hibák nem tartalmaznak érzékeny adatot; a hívó megszakítása továbbterjed.

Az URL, a törzs és a visszaadott adatok Operator-értékek, nem titoktárolók: hitelesítő adatot ne adjunk meg bennük. A cél megkapja a megadott adatokat; a válasz törzse és engedélyezett fejlécei bizalmas adatokat is tartalmazhatnak, amelyek a jogosult munkafolyamat és annak tárolása vagy telemetriája számára láthatók. A telemetriát úgy kell beállítani, hogy ne rögzítsen érzékeny URL-eket. A képesség az önkényes tartalmat nem vizsgálja és nem takarja ki.

## Hosztintegráció

A webes hoszt regisztrálja a végrehajtót, a védett titoktárolót és az `Operator:Http` beállításokat. A végrehajtó minden híváskor az aktuális korlátokat olvassa. Érvénytelen beállítás vagy konfigurációkötési hiba esetén a képesség nem jelenik meg.

Külső hálózati hozzáférés nélküli ellenőrzéshez futtassa az `OperatorHttpTests` teszteket. Ezek hamis kezelőket és loopback szervert használnak.
