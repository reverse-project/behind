# FanSub olvasó archívum HTTP API 1.0.0

Állapot: aktuális. A FanSub modul telepítése és engedélyezése esetén érhető el.

A `GET /fansub/reader/releases/{releaseId}/archive` útvonal
`FanSubTranslationManagement.Read` jogosultságot igényel, és a kiadás legutóbbi
közzétett változatához elkészített ZIP-archívumot adja vissza. Egy újabb
vázlat nem rejti el a korábbi közzétett változatot. A kiadásnak, tulajdonosi
láncának és a hozzá rendelt archívumnak láthatónak és aktívnak kell maradnia.
Hiányzó vagy nem elérhető tartalom esetén a válasz 404.

Siker esetén a válasz `200 application/zip`, a tárolt fájlnévvel és
`Cache-Control: no-store` fejléccel. Hiányzó hitelesítés esetén 401, elégtelen
jogosultság esetén 403 a válasz. A `FanSub:MaxReleaseArchiveBytes` korlátot
meghaladó fájlra 413-as válasz érkezik a
[séma](../../schemas/fansub-reader-archive-api-1.0.0.schema.json) szerinti
JSON-törzzsel.

## Kompatibilitás

Az új útvonal kiegészítő jellegű; a meglévő fájlazonosítós letöltési útvonal
és a tárolt archívumok változatlanok. Migráció nem szükséges.
