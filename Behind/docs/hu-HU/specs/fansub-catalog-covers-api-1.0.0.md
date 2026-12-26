# FanSub katalógusborítók HTTP API 1.0.0

Állapot: aktuális. A FanSub modul telepítése és engedélyezése esetén érhető el.

Az IP-, mű-, műcsoport- és műegységborítók egymástól, valamint a meglévő IP-fejlécképtől is külön
álló képek. A kezelővégpontokhoz `FanSubCatalogManagement.Write`, a nyilvános
képekhez `FanSubCatalogManagement.Read` jogosultság szükséges.

## Kezelés

IP-borító feltöltése vagy cseréje:

`POST /fansub/manage/intellectual-properties/{id}/cover-image?expectedVersion=3&fileName=cover.png`

Műborító feltöltése vagy cseréje:

`POST /fansub/manage/intellectual-properties/{intellectualPropertyId}/works/{id}/cover-image?expectedVersion=3&fileName=cover.png`

Kötet vagy évad borítójának feltöltése vagy cseréje:

`POST /fansub/manage/works/{workId}/groups/{id}/cover-image?expectedVersion=3&fileName=cover.png`

Műegységborító feltöltése vagy cseréje:

`POST /fansub/manage/works/{workId}/units/{id}/cover-image?expectedVersion=3&fileName=cover.png`

Ezek a műveletek nyers képadatot fogadnak a kérés törzsében, és 201-es választ adnak
`{id,version,imageId,url}` alakban. A válasz helye a kezelői képvégpontot
azonosítja. A kliens az elem megfigyelt verzióját küldi; elavult verzió esetén
409 a válasz. A képméretet a `FanSub:MaxPageImageBytes` korlátozza; feltöltés
előtt a képaláírás és a dekódolt képpontok száma is ellenőrzésre kerül.
Érvénytelen kép esetén 415, túl nagy kép esetén 413 és `{maxBytes}` a válasz.

A jelenlegi borító eltávolítása:

`POST /fansub/manage/intellectual-properties/{id}/cover-image/remove?expectedVersion=4`

vagy

`POST /fansub/manage/intellectual-properties/{intellectualPropertyId}/works/{id}/cover-image/remove?expectedVersion=4`

vagy `POST /fansub/manage/works/{workId}/groups/{id}/cover-image/remove?expectedVersion=4`,
vagy `POST /fansub/manage/works/{workId}/units/{id}/cover-image/remove?expectedVersion=4`.

A sikeres eltávolítás `{id,version}` választ ad. A művelet megőrzi az IP
fejlécképét és az egyéb katalógusmezőket, köztük a műegység csoportját és
filler állapotát. A műegység kezelői képútvonala:
`/fansub/manage/works/{workId}/units/{id}/cover-images/{imageId}`.

A kezelői kép-GET végpontok csak akkor adnak vissza képadatot, ha a kép még
mindig az elem aktuális borítója. A válasz nem gyorsítótárazható. Hiányzó,
lecserélt vagy nem megfelelő tulajdonosú kép esetén 404 a válasz.

## Nyilvános képvégpontok

A `GET /fansub/catalog/intellectual-properties/{id}/cover-images/{imageId}`
csak akkor szolgálja ki az IP-borítót, ha az aktuális, és az IP nyilvánosan
látható.

A
`GET /fansub/catalog/intellectual-properties/{intellectualPropertyId}/works/{id}/cover-images/{imageId}`
csak akkor adja vissza a mű képét, ha az aktuális, a mű aktív, és a szülő IP
nyilvánosan látható. Rejtett vagy eltérő tulajdonosi lánc esetén 404 a válasz.

A `GET /fansub/catalog/intellectual-properties/{intellectualPropertyId}/works/{workId}/groups/{id}/cover-images/{imageId}`
csak az aktuális csoportborítót szolgálja ki, ha a csoport, a mű és az IP is
látható a kért tartalomnyelv és korhatár szerint. A kezelői GET útvonal:
`/fansub/manage/works/{workId}/groups/{id}/cover-images/{imageId}`.
A kezelői és nyilvános részletválasz csoportjaiban a `coverImageUrl` null is
lehet. A csoport szerkesztése megőrzi a borítót. A meglévő csoportok borító
nélkül migrálódnak.

A `GET /fansub/catalog/intellectual-properties/{intellectualPropertyId}/works/{workId}/units/{id}/cover-images/{imageId}`
csak az aktuális műegységborítót szolgálja ki, ha a műegység és a mű aktív,
és tulajdonosi láncuk a kért tartalomnyelv és korhatár szerint nyilvánosan
látható. Hiányzó, elavult vagy nem megfelelő tulajdonos esetén 404 a válasz.
A műegység kezelői és nyilvános részletválasza `coverImageUrl` mezőt
tartalmaz, ha van aktuális borító; egyébként a mező kimarad.

A nyilvános IP-lista és részletek változásait a
[katalóguslista API 1.0.0](./fansub-catalog-index-api-1.0.0.md) dokumentálja.
A feltöltési és eltávolítási válaszok sémája a
`fansub-catalog-covers-api-1.0.0.schema.json` fájlban található.
