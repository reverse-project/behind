# Konfigurációs JSON és beállítások 1.0.0

Állapot: aktuális. Ez a kiadás a futásidejű ellenőrzéshez a közzétett
[1.1.0 konfigurációs szerződést](./configuration-json-1.1.0.md) bővíti.
A teljes [JSON Schema](../../schemas/configuration-1.2.0.schema.json) megőrzi
a közzétett definíciókat és lefedi az alábbi változásokat.

## Bejelentkezési e-mail sablonja

Az SMTP `Email.Templates` szótára elfogadja az `EmailSignInAlert` HTML-sablont,
amelyben a `{{RemoteIp}}` és `{{UserAgent}}` helyőrzők használhatók.
A behelyettesített értékek HTML-kódoltak. A `GET /settings/email` beépített
sablonként adja vissza a `defaultTemplates` mezőben, a `PUT /settings/email`
pedig elfogadja a nevét az `smtp.templates` szótárban. Hiányzó vagy üres
felülírás esetén a meglévő beépített értesítés marad érvényben.
A meglévő konfiguráció nem igényel migrációt. A régebbi verziók nem használják
ezt a felülírást, és a beállítási végpontjuk elutasíthatja; a beállítás előtt
a kiszolgálót és a felületet együtt frissítse.

## Értesítések és Web Push

A `backend.json` új `Backend.Notifications` szakaszának alapértékei:
`Enabled`: true, `PollIntervalSeconds`: 60, `PageSize`: 20,
`MaxPageSize`: 100. A számértékek pozitívak; a `PageSize` nem haladhatja
meg a `MaxPageSize` értékét. Az értesítési lista push-beállítások nélkül is működik.

A `Backend.Notifications.WebPush.Enabled` alapértéke false. Bekapcsolásához
base64url formátumú VAPID P-256 kulcspár (`PublicKey`, `PrivateKey`) és érvényes
`Subject` kapcsolati URI (`mailto:` vagy HTTPS) szükséges. A kulcsok és a
kapcsolati URI alapértéke üres. A privát kulcs titkos; a Beállítások maszkolja,
módosításához Configuration.Manage szükséges. A böngésző csak a nyilvános
kulcsot kapja meg. Kulcscserénél a feliratkozások megújítását is tervezni kell.

Az `AllowedHosts` alapértékei a sémában felsorolt Google FCM, Mozilla, Apple
és Windows szolgáltatások. Egyéni szolgáltatót külön engedélyezni kell.
A végpont HTTPS és nyilvános cím lehet; átirányítás, hitelesítési adatok,
helyi hálózat és metaadat-végpont nem engedélyezett.
Az `EndpointMaxLength` alapértéke 2048, `DeliveryTimeoutSeconds`: 15,
`BatchSize` és `SubscriptionBatchSize`: 100, `MaxAttempts`: 3,
`RetryDelaySeconds`: 60. A beállítások újratöltődnek. A startup generátor minden
alapértéket beleír a konténerpélda által már csatolt backend.json fájlba.

Ez bővítő változás: a hiányzó szakaszok nem kapcsolják be a Web Push funkciót.
A Core migrátor értesítési, olvasási, eszközfeliratkozási és kézbesítési táblákat
hoz létre. A meglévő tartalom és e-mail-várólisták változatlanok; az alkalmazáson
belüli értesítések a frissítés utáni új eseményekkel kezdődnek.
Lásd az [értesítési API 1.0.0](./notifications-1.0.0.md) szerződését.

## Lefedett konfiguráció

A séma a Backend (fiókok, modulok, hozzászólások, letöltések, ütemező, továbbított
fejlécek, korhatárok, auditkeretek), Frontend (webhely, oldalak, galériák,
képforgók, statikus fájlok), Security (fiókok, értesítések, JWT, varázshivatkozások,
jogosultságemelés, adatvédelem, OIDC), Database, Caching, ConnectionStrings, Email,
Serilog naplószintek, OpenTelemetry, Forum és MarkdownViewer beállításait fedi le.
A konvertált értékek JSON-alakja megmarad, a tartományi ellenőrzések továbbra is
irányadók. Egyedi további tulajdonságok támogatottak.

## Modulkapcsolók

A `backend.json` opcionális `Backend.Modules` objektumot fogad, amelyben a leírók
kisbetűs kulcsai JSON-logikai értékekhez tartoznak:

```json
{
  "Backend": {
    "Modules": {
      "contact": true,
      "quotes": true,
      "sport": true,
      "forum": false,
      "markdownviewer": true
    }
  }
}
```

A hiányzó kapcsoló, hiányzó vagy null szakasz engedélyezettet jelent. A Core
kötelező, kikapcsolási kísérlete figyelmen kívül marad. A Beállítások csak a
telepített opcionális modulokat kínálja, ismeretlen vagy Core-kulcs módosítását
elutasítja.

A kapcsolók kiszolgáló-újraindítás nélkül frissülnek. Minden modul-API
`ModuleEndpoint` metaadatot kap; a kikapcsolt kérések és frontend-fájlok a
kezelő meghívása előtt 404 és no-store választ kapnak. A false-ra újratöltött
kapcsoló megszakítja az aktív modulkérések tokenjeit. A már befejezett műveletek
nem vonódnak vissza; a megszakítás együttműködésen alapul.

A `GET /modules` válaszalakja megmarad, de kihagyja a kikapcsolt leírókat.
Útvonalaik, adminisztrációs oldalaik, stílusaik és widgetjeik nem fedezhetők fel.
A nyilvános menühivatkozások, a nyelves és beágyazott hivatkozásokkal együtt,
és az elrendezéswidgetek szűrtek. A közös jelentésbizonyíték-, tartalomnyelv-,
korhatár- és nyerstábla-belépési pontok is ellenőrzik az elérhetőséget.

A telepített katalógus és egyesített EF-modell nem változik. A táblák, fájlok,
verziók, auditnapló, jogosultságok és konfiguráció megmaradnak. Az engedélyezett
fejlesztők továbbra is elérik a modul beállításait a visszakapcsoláshoz. A mentés
frissíti az aktuális böngészőt; más nyitott böngészőkben újratöltés kell a már
megjelenített tartalom eltávolításához. A kiszolgáló a böngésző állapotától
függetlenül a konfiguráció újratöltésekor tiltja a hozzáférést.

## Teljes beállításfelderítés és módosítás

A `GET /settings` Configuration.Read jogosultságot igényel, válasza a
[beállításfelderítés 1.0.0 sémáját](../../schemas/settings-response-1.0.0.schema.json)
követi:

```json
{
  "readOnly": false,
  "files": [{
    "name": "backend.json",
    "editor": null,
    "fields": [{
      "path": "Backend:Scheduler:Enabled",
      "type": "boolean",
      "value": "true",
      "sensitive": false,
      "editable": true,
      "action": null,
      "options": null
    }]
  }]
}
```

Egy létező konfigurációs fájl minden ismert tulajdonsága szerepel, akkor is, ha
hiányzik vagy null. Az alapérték megjelenítése nem ír fájlt. Az ismeretlen,
kitöltött skalármezők elérhetők maradnak. Az e-mail, naplózás/OpenTelemetry, OIDC
és továbbított fejlécek saját szerkesztői megtartják ellenőrzéseiket és titokvédelmüket.

A mezőtípus `string`, `number`, `boolean`, `array` vagy `object`. A felderítő
válaszban az érték továbbra is szöveg; tömbök és leképezések JSON-szöveget
tartalmaznak, ellenőrzött JSON-szerkesztővel. Az opcionális választások
`{ value, label }` elemek. Az `action` null, `generate` vagy `rotate`; a művelettel
kezelt titok nem gépelhető. A tárolt tulajdonságnevek írásmódja megmarad,
ismétlődő útvonal nem keletkezik.

A `PUT /settings/{file}` Configuration.Manage jogosultságot igényel,
`{ "values": { "<kettősponttal tagolt útvonal>": <típusos JSON-érték> } }`
kérést fogad. Csak módosított értékeket ír. Ismert hiányzó mező létrehozható;
ismeretlen hiányzó mező, hibás típus, átfedő vagy csak írásmódban különböző
ismételt útvonal 400 választ kap. A teljes dokumentum ellenőrzése megelőzi a
fájlcserét. Ismeretlen meglévő tömbelemek továbbra is szerkeszthetők. Az appsettings
szerkesztő meglévő naplózás/OpenTelemetry kérésével további skalárváltozásokat is
küld, de ezekkel nem írhatja felül a saját szerkesztővel kezelt szakaszokat.

A titkok maszkoltak. A kapcsolatleképezések megőrzik a változatlan maszkolt
értéket és az üres titokcserét; elem eltávolítása vagy kifejezett null törli azt.
Üres új kapcsolatnál a korábbi tartalékviselkedés marad. Csak írásmódban eltérő
ismételt kapcsolatnevek elutasítottak. Hiányzó JWT-aláírókulcs generálása
létrehozza azt; hiányzó varázshivatkozás-titok forgatása inicializál, megőrizve a
beállított korlátokat. Az automatikus forgatás továbbra is kihagyja a nem
konfigurált hivatkozásokat.

A csak olvasható konfiguráció minden írást és titokműveletet 403-mal utasít el.
A fájl- és jogosultsági hibák korábbi állapotkódjai megmaradnak. Hibás JSON-nál
honosított hiba jelenik meg, módosítási kérés nem indul.

## Alapértékek, kompatibilitás és átállás

A Core-alapértékek a konfigurációs rekordokból származnak, a modulalapértékeket
a séma adja (Forum moderáció: `Post`, dokumentációcím: `Documentation`,
alapértelmezett dokumentum: `README.md`). Az indító generátor modulkapcsolókat
és az alapértelmezett tömörítendő MIME-típuslistát is kiírja.
A `Frontend.StaticFiles.CompressedMimeTypes` most lecseréli az alaplistát,
nem hozzáfűz; kifejezett üres tömb minden típus tömörítését kikapcsolja.
Hiányzó listánál az alapértékek megmaradnak. A korábbi implicit hozzáfűzésre
támaszkodó telepítések sorolják fel az összes kívánt MIME-típust.

A konfiguráció módosítása önmagában nem igényel adatbázis-migrációt.
Az MCP engedélyezése előtt futtassa a szolgáltatásfelhasználói migrációkat.
Régi fájlokból minden új kulcs hiányozhat.
A backend és frontend együtt telepítendő: régi kliensek nem tartalmaznak
tömb-/leképezésszerkesztőt. Az induláskor olvasott adatbázis-, gyorsítótár-,
tanúsítvány-, OIDC- és telemetriabeállítások dokumentált újraindításigénye
megmarad; a modulkapcsolók nem igényelnek újraindítást.

A regressziós tesztek hiányzó alapértékeket, típusellenőrzést, gyűjteményírást,
titokmegőrzést, inicializálást, minden tényleges modulvégpontot és fájlt,
megszakítást, nyilvános menü-/elrendezésszűrést és az adatbázismodell megőrzését
ellenőrzik.

## MCP és szolgáltatásfelhasználók

Az új `Backend.Accounts.ServiceUser` és `Backend.Mcp.Enabled` kapcsolók alapértéke false. A MaxRequestBytes és MaxResponseBytes pozitív egész, alapértékük 1048576. Az AllowedOrigins karakterlánctömb alapértéke üres. A kapcsolók újraindítás nélkül érvényesülnek. A szolgáltatásfelhasználó saját, a létrehozótól független User altípus, EF árnyékkulccsal és saját hozzáféréssel. A Felhasználó-adminisztráció oldal jogosultságellenőrzéssel és írásvédelemmel kezeli a hitelesítő adatokat és hozzáférést; a Beállítások oldalon maradnak a konfigurációs kapcsolók. Részletes szerződés: [MCP és szolgáltatásfelhasználók](./mcp-service-users-1.0.0.md). Engedélyezés előtt az új felhasználói migrációkat futtatni kell; minden korábbi konfigurációs mező változatlan.

## Futásidő és kompatibilitás

A Common beágyazza a közzétett sémákat; a `JsonSchemas` megőrzi a lefordított
ellenőrzőket, felhasználói URL-ről nem tölt le sémát. A `ConfigurationSchema`
a teljes tervezett dokumentumot az eredeti írási zároláson belül, bármely bájt
lecserélése előtt ellenőrzi. Az induló konfiguráció generálása is ellenőrzött.
Az általános Beállítások, e-mail, naplózás/OpenTelemetry, OIDC, titokgenerálás és
automatikus mágikuslink-forgatás ugyanazt az írót használja. Sémahiba esetén
a beállítási API 400 választ és értékmentes naplóüzenetet ad; a belső író
`ConfigurationSchemaException` kivételt dob. Elutasításkor a fájl változatlan.

A konfigurációs tulajdonságnevek ellenőrzése nem kisbetűérzékeny, a tárolt
dokumentum és a szótárkulcsok módosítása nélkül. A hiányzó mezők megőrzik
alapértékeiket. Az opcionális rekordok és értékek a meglévő kötés szerint null
értéket is elfogadnak. A további mezők megmaradnak a konfigurációs rendszer és
modulbővítések kompatibilitásához. Ahol nincs szigorúbb korlátozás megadva, a számok
JSON-számok maradnak, negatív és tört értékekkel is, az általános Beállítások
szerkesztőjének megfelelően. A futásidejű alapértékek és korlátozások maradnak.
A tartományellenőrzés, nyelvfelderítés, jogosultságok, csak olvasható állapot,
titokmaszkolás és külön szerkesztőellenőrzések továbbra is érvényesek.

A séma az ismert rekordok alakját ellenőrzi; nem állítja, hogy minden szöveg
használható URI, titok, telepített nyelv, cron-kifejezés vagy szolgáltató.
Ezeket a meglévő konverterek és alkalmazásellenőrzők vizsgálják.
A sémán kívüli egyedi modulszakaszok bővíthetők; új ismert rekordhoz ugyanabban
a módosításban séma és lefedettségi teszt szükséges.

## Az auditkeresés erőforráskorlátai

A `backend.json` `Backend` szakasza két opcionális numerikus mezővel bővül:

| Tulajdonság | Alapérték | Jelentés |
| --- | --- | --- |
| `AuditSearchMaxEntries` | 10000 | A címkekeresés során átvizsgálható auditbejegyzések legnagyobb száma. |
| `AuditSearchMaxCandidates` | 10000 | A kért címkekeresési laphoz tárolható jelöltablak legnagyobb mérete. |

A rendszer minden keresésnél a konfigurációból olvassa az értékeket, futásidőben
legalább 1-re igazítva őket. A beolvasási keretet túllépő keresés vagy a jelöltkereten
túli lap kérése HTTP 400 választ ad hiányos sikeres eredmény helyett. A séma mindkét kerethez 32 bites előjeles egész számot fogad el.
Ha az érték futásidőben nem alakítható egész számmá, az alapérték érvényesül.

Ez kiegészítő konfigurációváltozás: a mezőket elhagyó fájlok az alapértékeket kapják,
a meglévő telepítések fájljait nem kell migrálni. Az induló generálás mindkét alapértéket
tartalmazza. Az 1.0.0 dokumentumok és sémák változatlanok; a futásidejű ellenőrzés
az 1.2.0 sémát használja. A korábban nagyobb audithalmazokat kereső telepítéseknél
szűkíteni kell a keresést, vagy tudatosan növelni kell a konfigurált kereteket.
A korlátozott keresés biztonsági javítás.

## A galéria képpontkerete

A `Frontend:Galleries:MaxDecodedPixels` mező előjeles Int64-ellenőrzése és mentés előtti normalizálása az [1.0.2 konfigurációból](./configuration-json-1.0.2.md) változatlanul érvényes. Hiányzó vagy nem pozitív értéknél továbbra is az alapértelmezés érvényesül.

## Megbízható proxyk

A `backend.json` opcionális `Backend:ForwardedHeaders` szakaszának mezői: `Enabled` (alapérték: false), `KnownForwarders` (alapérték: üres szövegtömb) és `ForwardLimit` (pozitív egész, alapérték: 1). Migráció nem szükséges. A beállítások a `GET` és `PUT /settings/forwarded-headers` végponton érhetők el, az `enabled`, `knownForwarders` és `forwardLimit` JSON-mezőkkel. A módosítások a konfiguráció újratöltésekor lépnek életbe.

## Fiókcsaládok

A `security.json` fájlban a `Security.Accounts.Subaccounts` alapértéke igaz. Kikapcsolásával a család kezelése és a fiókváltás letiltható. A `Security.Accounts.LinkUnlink` alapértéke hamis. A meghíváshoz, jóváhagyáshoz és leválasztáshoz mindkettőt engedélyezni kell. A meglévő fájlokból az Accounts objektum elhagyható. A kikapcsolás megőrzi a tárolt kapcsolatokat.

A `backend.json` fájl `Backend.Accounts.SubaccountSwitch` kapcsolója önállóan engedélyezi a fiókváltást, alapértéke igaz. A Beállítások hiányzó mező esetén is megjeleníti. Kikapcsoláskor a váltási kérés 404-es választ ad, de a család kezelése és a meglévő munkamenetek változatlanok. A `GET /accounts/settings` válasz tartalmazza a `subaccountSwitch` mezőt; a kliens induláskor olvassa be, és kikapcsolt állapotban elrejti a váltófelületet. A beállítás módosítása után a nyitott böngészőt frissíteni kell a vezérlő frissítéséhez. Az általános `Security.Accounts.Subaccounts` kapcsoló továbbra is érvényes.

Az opcionális `Security.Accounts.SwitchPinMaxLength` pozitív 32 bites egész számot fogad el, alapértéke 128. A korlát a létrehozás mindkét PIN-jére, a módosításra és a váltásra érvényes. A Beállítások elutasítja az érvénytelen értéket; kézzel beállított nem pozitív értéknél a PIN-kérés 500-as hibát ad, és hiba kerül a naplóba. A korlát csökkentése megőrzi a PIN-eket, de hosszabb PIN-nel a váltás 400-as hibát ad. A hosszabb PIN a korlát növelésével újra használható. A teljes bejelentkezés továbbra is elérhető. Adatmigráció nem szükséges.

## Bejelentkezési értesítések kézbesítési határideje

A `security.json` fájl `Security.SignInNotificationTimeoutMilliseconds` mezője
határozza meg, mennyi ideig vár a rendszer a bejelentkezés után küldött
biztonsági értesítésre. Alapértéke 10000 ezredmásodperc, pozitív 32 bites
egészek adhatók meg. Az időtúllépés megszakítja a megszakítható e-mail-küldést,
a csak alap e-mail-felületet biztosító szolgáltatóknál pedig korlátozza a várakozást.
A kézbesítési hibák és időtúllépések naplózásra kerülnek, de nem vonják vissza
a már véglegesített bejelentkezést. A meglévő fájlok elhagyhatják a mezőt;
az induló konfigurációgenerálás tartalmazza az alapértéket. Adatmigráció nem szükséges.
