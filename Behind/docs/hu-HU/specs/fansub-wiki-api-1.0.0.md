# FanSub wiki HTTP API 1.0.0

Állapot: aktuális. Az API csak telepített FanSub modul esetén érhető el.
Minden végpont hitelesítést és az alábbi táblázatban jelzett jogosultságot igényel.

## Oldalak olvasása

| Metódus és útvonal | Jogosultság | Szerződés |
| --- | --- | --- |
| `GET /fansub/wiki/pages?page=1&pageSize=20&search=guide` | `FanSubWikiManagement.Read` | Csak közzétett oldalakat ad vissza: `{items:{total,page,pageCount,pageSize,items:[...]}}`. |
| `GET /fansub/wiki/pages/{id}` | `FanSubWikiManagement.Read` | Közzétett oldalt ad vissza, vagy `404` választ, ha az oldal nincs közzétéve, törölt, tartalomkorlátozás miatt rejtett, vagy katalógushivatkozásai miatt nem érhető el. |
| `GET /fansub/manage/wiki/pages?page=1&pageSize=20&search=guide&deleted=false` | `FanSubWikiManagement.Write` | Lapozott kezelői listát ad vissza. A törölt rekordokhoz `deleted=true` szükséges; ehhez a `RawDatabase.Manage` jogosultság is kell. |
| `GET /fansub/manage/wiki/pages/{id}` | `FanSubWikiManagement.Write` | Aktív oldalt ad vissza, vagy `404` választ, ha az aktív kezelői lekérdezésben nem érhető el. |

Az oldalobjektum camelCase mezőket használ: `{id,version,title,body,status,intellectualPropertyId,workId,coreArticleUrl,isDeleted}`. A nem kötelező hivatkozások JSON `null` értékűek lehetnek. A `status` értéke `0` (`Draft`) vagy `1` (`Published`). A lapozás a közös `PageResponse` `total`, `page`, `pageCount`, `pageSize` és `items` mezőit használja.

A nyilvános lekérdezések csak az oldal legfrissebb közzétett verzióját adják vissza. Az oldalnak aktívnak kell lennie, és minden hivatkozott szellemi tulajdonnak vagy műnek is láthatónak, közzétett kiadással rendelkezőnek kell maradnia. Piszkozat, törölt, korhatár vagy rejtett nyelvi beállítás miatt nem látható, illetve nem elérhető hivatkozású tartalom nem kerül nyilvánosan visszaadásra.

## Katalógusválasztók

Ezek a végpontok a katalóguskezelési jogosultságtól függetlenül a
`FanSubWikiManagement.Write` jogosultságot igénylik. A felhasználó
tartalomkorlátozásának és nyelvének megfelelő aktív rekordokat adják vissza,
közzétett kiadás nélkül is. A válaszok `Cache-Control: no-store` fejlécet kapnak.

| Metódus és útvonal | Szerződés |
| --- | --- |
| `GET /fansub/manage/wiki/catalog/properties?page=1&pageSize=20&search=name` | Lapozott `{id,name}` választási lehetőségek. |
| `GET /fansub/manage/wiki/catalog/properties/{id}` | Egy `{id,name}` elem vagy `404`. |
| `GET /fansub/manage/wiki/catalog/works?page=1&pageSize=20&search=name&intellectualPropertyId={id}` | Lapozott `{id,name,intellectualPropertyId,intellectualPropertyName}` elemek; a szülőszűrő opcionális. |
| `GET /fansub/manage/wiki/catalog/works/{id}` | Egy azonos alakú mű vagy `404`. |

A keresés és lapozás a közös kezelői listakorlátokat követi. A számok és oldalak
csak a felhasználó számára látható rekordokat tartalmazzák.

## Oldalak kezelése

| Metódus és útvonal | Jogosultság | Szerződés |
| --- | --- | --- |
| `POST /fansub/manage/wiki/pages` | `FanSubWikiManagement.Write` | Piszkozatot hoz létre a `{title,body,intellectualPropertyId,workId,coreArticleUrl}` adatokból, és `{id,version}` választ ad. |
| `POST /fansub/manage/wiki/pages/{id}` | `FanSubWikiManagement.Write` | Azonos mezőkkel, valamint `expectedVersion` értékkel új verziót ment; elavult verzió esetén `409` választ ad. |
| `POST /fansub/manage/wiki/pages/{id}/publish` | `FanSubWikiManagement.Write` | `{expectedVersion}` törzs. Pontosan a megadott piszkozatverziót teszi közzé; elavult verzió esetén `409` választ ad. |
| `POST /fansub/manage/wiki/pages/{id}/delete/versioned` | `FanSubWikiManagement.Delete` | `{expectedVersion}` törzs. Csak akkor törli az oldalt, ha a kiválasztott verzió még aktuális; elavult verzió esetén `409` választ ad. |
| `POST /fansub/manage/wiki/pages/{id}/restore/versioned` | `RawDatabase.Manage` | `{expectedVersion}` törzs. Csak akkor állítja vissza az oldalt, ha a kiválasztott törölt verzió még aktuális; elavult verzió esetén `409` választ ad. |
| `POST /fansub/manage/wiki/pages/{id}/hard/delete/versioned` | `RawDatabase.Manage` | `{expectedVersion}` törzs. Csak akkor törli véglegesen az oldalt, ha a kiválasztott törölt verzió még aktuális; elavult verzió esetén `409` választ ad. |

A cím kötelező, legfeljebb 200 karakter lehet. A törzs üres is lehet, legfeljebb 100 000 karakterrel. Az opcionális hivatkozások `null` vagy GUID értékek; aktív katalógusrekordra kell mutatniuk, a kiválasztott műnek pedig a kiválasztott IP-hez kell tartoznia. A `coreArticleUrl` lehet `null` vagy legfeljebb 2048 karakteres, érvényes core-cikk URL. A perzisztencia parancs ellenőrzi ezeket a feltételeket, az elutasított mentések konfliktusválaszt adnak.

A vizuális szerkesztő a formázott törzset `fansub-wiki-delta-v1:` előtaggal és utána egy JSON Quill Delta dokumentummal (`{"ops":[...]}`) tárolja. Csak szövegbeszúrások, `fansubWikiLink` és `fansubWikiCarriageReturn` beágyazások, valamint címsor-, félkövér, dőlt, aláhúzott, áthúzott, lista-, idézet- és kódblokk-formázások támogatottak. A wikihivatkozás értéke `[[page-id|label]]`; a címkében a fordított perjeleket és záró szögletes zárójeleket escape-elni kell. Kódblokkokba nem szúrható be wikihivatkozás. Az utolsó beszúrásnak sortöréssel kell végződnie. Az üres törzs üres karakterlánc is lehet. A 100 000 karakteres korlát a teljes szerializált törzsre, az előtagra és JSON-ra együtt vonatkozik. A többi törzs egyszerű szövegként, wikihivatkozásokkal értelmezett. Az API a kapott törzset tárolja; a klienseknek nem megbízhatóként kell kezelniük, és a hibás formázott dokumentumokat el kell utasítaniuk tetszőleges HTML vagy beágyazások megjelenítése helyett.

Az életciklus-módosítások szerializálható tranzakción belül hasonlítják össze az `expectedVersion` értékét az aktuális aktív vagy törölt verzióval, és elavult kiválasztás módosítása helyett `409` választ adnak. A létrehozás, módosítás, közzététel és az életciklus-módosítások pontos verzióellenőrzést végeznek. Az egyedi kezelői lekérdezés csak aktív rekordokat ad vissza; a törölt rekordok és verzióik megkereséséhez visszaállítás vagy végleges törlés előtt a `deleted=true` listát kell használni.

A `src/FanSub/Behind.FanSub.WebApi/FanSubWiki.http` fájl minden útvonalhoz tartalmaz példakérést. A hozzá tartozó séma: `docs/schemas/fansub-wiki-api-1.0.0.schema.json`.

## Kompatibilitás

Ez a meglévő FanSub wiki perzisztencia fölötti kezdeti HTTP API-szerződés, beleértve a katalógusválasztó végpontokat is. Adatbázis-migrációra vagy tárolt adatok átalakítására nincs szükség.
