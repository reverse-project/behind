# FanSub műfaj-hozzárendelés kezelési HTTP API 1.0.0

Állapot: aktuális. Minden útvonalhoz telepített és engedélyezett FanSub modul,
valamint `FanSubCatalogManagement.Write` jogosultság szükséges. A nem
hitelesített kérés válasza `401`; hozzáférés hiányában `403`.

## Hozzárendelések olvasása

Mindhárom olvasás elfogadja az opcionális `page`, `pageSize`, `search` és `letter`
lekérdezési paramétert, és `200` választ ad `Cache-Control: no-store` fejléccel.
Csak aktív eredményeket adnak vissza. Nem elérhető, rejtett vagy törölt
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
| `GET /fansub/manage/intellectual-properties/{intellectualPropertyId}/genres` | `{items:{total,page,pageCount,pageSize,items:[{id,version,ownerId,genreId,genreName,isDeleted}]}}` |
| `GET /fansub/manage/works/{workId}/genres` | `{items:{total,page,pageCount,pageSize,items:[{id,version,ownerId,genreId,genreName,isDeleted}]}}` |
| `GET /fansub/manage/works/{workId}/genres/effective` | `{genres:{total,page,pageCount,pageSize,items:[{id,version,name,isDeleted}]}}` |

Az első két útvonal a közvetlen hozzárendeléseket listázza. Az effektív lista
egyesíti a mű közvetlen műfajait a szülő szellemi tulajdontól örökölt
műfajokkal; a mindkét forrásban szereplő műfajok lapozás előtt csak egyszer
kerülnek a listába.
Az `id` és a `version` a közvetlen listákban a hozzárendelést, az effektív
listában a műfajt azonosítja.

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

## Hatókör és kompatibilitás

Ez a szerződés nem vezet be módosítási, eltávolítási vagy törölt elemeket
listázó műveletet, és nem ad életciklus-egyidejűségi garanciát. A meglévő
adattárat használja; migráció nem szükséges.

A válaszsémák a
[`fansub-genre-assignments-api-1.0.0.schema.json`](../../schemas/fansub-genre-assignments-api-1.0.0.schema.json)
fájlban találhatók: `assignmentListResponse`, `effectiveGenresResponse`,
`versionedSavedResponse` és `conflictResponse`. Kéréspéldák:
`src/FanSub/Behind.FanSub.WebApi/FanSubGenreAssignments.http`.
