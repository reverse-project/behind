# FanSub műfaj-hozzárendelés kezelési HTTP API 1.0.0

Állapot: aktuális. Az útvonalakhoz telepített és engedélyezett FanSub modul
szükséges. A hozzárendelések olvasásához és írásához
`FanSubCatalogManagement.Write` jogosultság kell. A nem hitelesített kérés
válasza `401`; hozzáférés hiányában `403`.

## Hozzárendelések olvasása

Mindhárom olvasás elfogadja az opcionális `page`, `pageSize`, `search` és `letter`
lekérdezési paramétert, és `200` választ ad `Cache-Control: no-store` fejléccel.
Az effektív olvasás csak aktív eredményeket ad vissza. A két közvetlen
hozzárendelés olvasása a `deleted=true` paramétert fogadja; a törölt lista
`RawDatabase.Manage` jogosultságot igényel, és csak törölt hozzárendeléseket
ad vissza. Nem elérhető, rejtett vagy törölt
tulajdonos esetén üres oldal érkezik, nem `404`. Az aktuális élő
láthatósági szűrők érvényesek.

A `search` a műfaj nevének kis- és nagybetűtől független részlete; a szélső
szóközöket eltávolítja, legfeljebb 200 karaktert használ. A `letter` az
`A`–`Z` kezdőbetűk vagy az egyéb kezdőkarakterek `#` csoportja; üresen vagy
elhagyva minden csoportot tartalmaz. Érvénytelen nem üres értékre `400` jár.
A keresés és a kezdőbetű együtt, a számlálás és lapozás előtt szűr, az effektív
lista esetén a közvetlen és örökölt műfajok ismétlődéseinek eltávolítása után.

| Metódus és útvonal | Válasz |
| --- | --- |
| `GET /fansub/manage/intellectual-properties/{intellectualPropertyId}/genres` | `{items:{total,page,pageCount,pageSize,items:[{id,version,ownerId,genreId,genreName,isDeleted,lifecycleToken}]}}` |
| `GET /fansub/manage/works/{workId}/genres` | `{items:{total,page,pageCount,pageSize,items:[{id,version,ownerId,genreId,genreName,isDeleted,lifecycleToken}]}}` |
| `GET /fansub/manage/works/{workId}/genres/effective` | `{genres:{total,page,pageCount,pageSize,items:[{id,version,name,isDeleted}]}}` |

Az első két útvonal a közvetlen hozzárendeléseket listázza. Az effektív lista
egyesíti a mű közvetlen műfajait a szülő szellemi tulajdontól örökölt
műfajokkal; a mindkét forrásban szereplő műfajok lapozás előtt csak egyszer
kerülnek a listába.
Az `id` és a `version` a közvetlen listákban a hozzárendelést, az effektív
listában a műfajt azonosítja.

## Közös műfajok kezelése

A `GET /fansub/manage/genres` útvonal `page`, `pageSize`, `search` és `deleted`
paramétereket fogad. `200` választ ad `Cache-Control: no-store` fejléccel; a
sorok `id`, `version`, `name`, `isDeleted` és `lifecycleToken` mezőket
tartalmaznak. A `deleted=true` nézethez ezen felül `RawDatabase.Manage`
jogosultság szükséges.

A kezelőlista az entitás verziójával azonos szerializálható pillanatképből
adja vissza az életciklus-tokeneket. Az életciklus-kérések mindkét értéket
megkövetelik:

| Metódus és útvonal | Jogosultság | Eredmény |
| --- | --- | --- |
| `GET /fansub/manage/genres/{id}/lifecycle` | `FanSubCatalogManagement.Write` | Aktuális `{version,isDeleted,lifecycleToken}` pillanatkép. |
| `POST /fansub/manage/genres/{id}/delete/observed` | `FanSubCatalogManagement.Delete` | Törlés a megfigyelt `{expectedVersion,expectedLifecycleToken}` értékekkel. |
| `POST /fansub/manage/genres/{id}/restore/observed` | `RawDatabase.Manage` | Visszaállítás a megfigyelt életciklus-értékekkel. |
| `POST /fansub/manage/genres/{id}/hard/delete/observed` | `RawDatabase.Manage` | Nem hivatkozott műfaj végleges törlése. |

Az elavult verzió vagy életciklus-token válasza `409`. Végleges törléskor
szintén `409` érkezik, ha bármely műfaj-hozzárendelés hivatkozik a műfajra.
A felület minden művelet előtt megerősítést kér, majd frissíti a listát.

## Műfaj hozzárendelése

| Metódus és útvonal | Eredmény |
| --- | --- |
| `POST /fansub/manage/intellectual-properties/{intellectualPropertyId}/genres/{genreId}` | Műfajt rendel egy szellemi tulajdonhoz. |
| `POST /fansub/manage/works/{workId}/genres/{genreId}` | Műfajt rendel egy műhöz. |

Egyik kérésnek sincs törzse. Siker esetén a válasz `200`, tartalma
`{id,version}`. Elutasított vagy ismételt hozzárendelés esetén – beleértve az
aktuális élő láthatósági szűrők által rejtett hivatkozásokat is – a válasz
`409`, tartalma `{reason}`. A hivatkozásokat az aktuális élő láthatósági
szűrők alapján ellenőrzi a rendszer.

## Hozzárendelés életciklusa

A közvetlen hozzárendelésekhez életciklus-műveletek tartoznak ugyanabból a
szerializálható pillanatképből:

| Metódus és útvonal | Jogosultság | Eredmény |
| --- | --- | --- |
| `POST /fansub/manage/intellectual-property-genres/{id}/delete/observed` | `FanSubCatalogManagement.Delete` | Megfigyelt értékekkel történő törlés. |
| `POST /fansub/manage/work-genres/{id}/delete/observed` | `FanSubCatalogManagement.Delete` | Megfigyelt értékekkel történő törlés. |
| `POST /fansub/manage/intellectual-property-genres/{id}/restore/observed` | `RawDatabase.Manage` | Visszaállítás, ha a tulajdonos és műfaj látható és nincs aktív másodpéldány. |
| `POST /fansub/manage/work-genres/{id}/restore/observed` | `RawDatabase.Manage` | Visszaállítás, ha a tulajdonosi lánc és műfaj látható és nincs aktív másodpéldány. |
| `POST /fansub/manage/intellectual-property-genres/{id}/hard/delete/observed` | `RawDatabase.Manage` | Látható törölt hozzárendelés végleges törlése. |
| `POST /fansub/manage/work-genres/{id}/hard/delete/observed` | `RawDatabase.Manage` | Látható törölt hozzárendelés végleges törlése. |

Az életciklus-műveletek a hozzárendelések olvasásával és létrehozásával
azonos tulajdonos-, műfaj-, nyelv- és korkorlátokat alkalmaznak. Az elavult
verzió vagy token `409` választ ad; aktív másodpéldány miatt a visszaállítás
szintén `409` választ ad, és a törölt sort változatlanul hagyja.

## Hatókör és kompatibilitás

A műfaj-életciklus kezelése és a megfigyelt útvonalak a meglévő adattárat
használják; migráció nem szükséges. A régi, megfigyelés nélküli életciklus-
útvonalak kompatibilitás miatt megmaradnak, de a kezelőfelület megfigyelt
kéréseket használ.

A válaszsémák a
[`fansub-genre-assignments-api-1.0.0.schema.json`](../../schemas/fansub-genre-assignments-api-1.0.0.schema.json)
fájlban találhatók: `managedGenresResponse`, `lifecycleRequest`,
`lifecycleSnapshot`, `assignmentListResponse`, `effectiveGenresResponse`,
`versionedSavedResponse` és `conflictResponse`. Kéréspéldák:
`src/FanSub/Behind.FanSub.WebApi/FanSubGenreAssignments.http`.
