# FanSub piszkozatoldal-előnézeti URL API 1.0.0

Állapot: aktuális. A FanSub telepítése és engedélyezése esetén érhető el.

A
`GET /fansub/manage/releases/{releaseId}/pages/{pageId}/preview-url?releaseVersion={version}`
végpont hitelesítést és `FanSubTranslationManagement.Write` jogosultságot
igényel. A kiadásnak a kért verziójú, aktuális és aktív piszkozatnak kell
lennie; az oldalnak és a képének ehhez a kiadáshoz kell tartoznia. Sikeres
esetben a válasz `200 application/json`, és egy adott oldalra érvényes
`imageUrl` értéket, valamint annak `expiresAt` lejárati idejét tartalmazza.
A válasz alakját
[a séma](../../schemas/fansub-draft-preview-api-1.0.0.schema.json) határozza
meg.

Az URL védett, birtoklással hozzáférést biztosító hivatkozás, amely a kiadástól
számított 60 másodperc után lejár. A
`GET /fansub/pages/draft-preview/{token}` megnyitásához nem kell bejelentkezni,
így a hivatkozás birtokosa annak lejártáig megtekintheti az adott oldalt. A
végpont újból ellenőrzi a piszkozat verzióját, az oldal és a kép kapcsolatát,
valamint a hatókörhöz kötött fájlt. A kiadás a piszkozat effektív
tartalomnyelvét oldja fel, beleértve az örökölt hozzárendeléseket is; ez nem
függ a kezelői kérés kiválasztott nyelvétől. Ha van hozzárendelt effektív
nyelv, a hivatkozás ezt a `contentLocale` lekérdezési paraméterben tartalmazza,
és csak ugyanezzel a nyelvvel váltható be.
A hivatkozás kiadása és a képfájl válasza
is `Cache-Control: no-store` fejlécet használ; a képfájl válaszához
`Referrer-Policy: no-referrer` is tartozik. Az érvénytelen, lejárt, megváltozott
vagy nem elérhető előnézet 404-es választ ad. A hitelesített kiadási végpont
érvénytelen kiadásverzió esetén 400, hiányzó jogosultság esetén 403 választ ad.

## Kompatibilitás

Ez egy URL-kiadó és egy rövid élettartamú képkiszolgáló végpontot ad hozzá. A
meglévő, hitelesítést igénylő piszkozatoldal-képvégpont továbbra is elérhető a
korábbi kliensek számára. Adatbázis-módosítás nem szükséges.
