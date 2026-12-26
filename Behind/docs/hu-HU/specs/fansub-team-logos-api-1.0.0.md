# FanSub csapatlogók HTTP API 1.0.0

Állapot: aktuális. Az API telepített és engedélyezett FanSub modult igényel.
A kezelői útvonalakhoz hitelesítés és `FanSubTeamManagement.Write`, a nyilvános
logóútvonalhoz `FanSubCatalogManagement.Read` jogosultság szükséges.

## Logó feltöltése vagy cseréje

A `POST /fansub/manage/teams/{id}/logo?expectedVersion=4&fileName=team.png`
útvonal törzse a kép bájtjait tartalmazza. A feltöltéshez aktív csapat és
annak megfigyelt profilverziója szükséges. Sikeres kéréskor csak a logó
módosul; a `201` válasz alakja `{id,version,logoId,url}`. A válasz URL-je a
kizárólag kezelői útvonalra mutat:
`/fansub/manage/teams/{id}/logos/{logoId}`.

A kiszolgáló a bájtok alapján ismeri fel a képet, alkalmazza a
`FanSub:MaxPageImageBytes` és `FanSub:MaxDecodedPagePixels` beállított
korlátokat, majd a `FanSubTeamLogos` fájltípusban tárolja. Üres vagy hibás
kérés esetén `400`, elavult verziónál `409`, túl nagy képnél `413` és
`{maxBytes}` válasz érkezik; nem támogatott vagy érvénytelen kép esetén `415`
a válasz. Elutasított verziózott profilfrissítéskor a feltöltött kép törlődik.

## Logó eltávolítása és előnézete

A `POST /fansub/manage/teams/{id}/logo/remove?expectedVersion=4` eltávolítja
az aktuális logót a többi profiladat módosítása nélkül, és `{id,version}`
választ ad. A művelet verzióellenőrzött; elavult verzió esetén `409` a válasz.
Hiányzó, inaktív vagy logó nélküli csapat esetén `404` érkezik.

A `GET /fansub/manage/teams/{id}/logos/{logoId}` csak a csapat aktuális,
hatókörhöz kötött logóját szolgálja ki. A kezelői képek
`Cache-Control: no-store` fejlécet kapnak.

A `GET /fansub/catalog/teams/{id}/logos/{logoId}` aktív, nyilvánosan látható
csapat aktuális, hatókörhöz kötött logóját szolgálja ki. Az aktuális profilnak
meg kell felelnie a regisztrációs, korhatár-, tartalomnyelvi és törlési
láthatósági ellenőrzéseknek. Hiányzó, lecserélt vagy más csapathoz tartozó logó
esetén `404` érkezik. A válasz `Cache-Control: no-store` fejlécet kap.
A nyilvános csapatlista és profil null értéket is elfogadó `logoImageUrl`
mezője ezt az útvonalat adja meg, soha nem a kizárólag kezelői URL-t.

A hozzá tartozó JSON-séma:
`docs/schemas/fansub-team-logos-api-1.0.0.schema.json`.

## Perzisztencia

A meglévő nullable `LogoId` mezőt és a `FanSubTeamLogos` fájltípust használja.
Adatbázis-migrációra vagy tárolt adatok átalakítására nincs szükség.
