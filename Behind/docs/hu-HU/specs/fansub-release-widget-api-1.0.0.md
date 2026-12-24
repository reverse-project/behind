# FanSub legújabb katalóguskiadás-widget API 1.0.0

Állapot: aktuális. A FanSub modul telepítése és engedélyezése esetén érhető el.

A `GET /fansub/widgets/releases` egy webhely-widget számára a legújabb,
látható, közzétett FanSub-katalóguskiadásokat adja vissza. A lista FanSub
katalóguskiadásokat, nem a Core letöltéseit tartalmazza.

## Kérés

Az útvonalhoz `FanSubTranslationManagement.Read` jogosultság szükséges. A
névtelen kérések 401, a jogosultság nélküli hitelesített kérések 403 választ
kapnak. A válasz `Cache-Control: no-store` fejlécet tartalmaz.

| Lekérdezési paraméter | Típus | Alapérték | Működés |
| --- | --- | --- | --- |
| `limit` | egész szám | 10 | Eredmények száma, 1–100 közé korlátozva |

A kiválasztott tartalomnyelvet a meglévő `X-Content-Locale` kérésfejléc adja
meg. Kiválasztott nyelv nélkül a végpont csak nyelvfüggetlen tartalmat ad vissza.

## Láthatóság és rendezés

Csak az aktív, legújabb közzétett kiadásverziók jelennek meg. A kiadás
műegységének, művének és szellemi tulajdonának szintén aktívnak és nyilvánosan
láthatónak kell lennie. A lekérdezés ugyanazokat a korhatár-korlátozásokat és
pontos tartalomnyelvi hatókört alkalmazza, mint a nyilvános FanSub-katalógus
és az olvasó végpontjai. A közzétételi, törlési, korhatár-, nyelvi és
tulajdonosi láthatósági szűrők a rendezés és a korlátozás előtt érvényesülnek.

Az eredmények a közös audit szerinti létrehozási sorrendet használják
(`IModuleCreationOrder.NewestFirst`), amely a kiadás első verziójának audit
létrehozási idején alapul. A `createdAt` értékét kötegelt audit-lekérdezés
adja, és `null`, ha hiányzik a létrehozási auditbejegyzés.

## Válasz

A sikeres kérés `items` tömböt tartalmazó objektumot ad vissza; üres katalógus
esetén a válasz `{"items":[]}`. Az egyes elemek mezői:

| Mező | Típus | Jelentés |
| --- | --- | --- |
| `id` | UUID | A közzétett kiadás azonosítója |
| `intellectualPropertyName` | szöveg | Nyilvános katalóguselem neve |
| `workName` | szöveg | Nyilvános mű neve |
| `workUnitName` | szöveg | Nyilvános fejezet, epizód vagy más egység neve |
| `locale` | szöveg | A kiadás nyelve |
| `createdAt` | dátum-idő vagy null | Az első verzió audit szerinti létrehozási ideje |
| `href` | szöveg | Biztonságos hash-útvonal a jogosultságot ellenőrző FanSub-olvasóhoz |

A `href` formátuma `#/fansub/reader/{id}`. A válasz nem tesz közzé kézbesítési
URL-eket; az olvasó és a kézbesítési végpontjai külön ellenőrzik a
fordítás-olvasási jogosultságot és a közzétételt. A JSON-séma:
[`fansub-release-widget-api-1.0.0.schema.json`](../../schemas/fansub-release-widget-api-1.0.0.schema.json).
