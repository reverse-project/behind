# FanSub közzétett kiadásarchívumának letöltése 1.0.0

Állapot: aktuális. A `GET /fansub/downloads/{fileId}` a kért fájlhoz tartozó
legutóbbi közzétett kiadásverzió előre elkészített ZIP-archívumát adja vissza.
A [JSON Schema](../../schemas/fansub-release-download-1.0.0.schema.json) a
JSON-méretkorlát-választ írja le; a sikeres archívtartalom bináris, nem JSON.

Az útvonalhoz `FanSubTranslationManagement.Read` jogosultság szükséges. Ellenőrzi, hogy a kiadás
és a work unit, work, valamint intellectual property tulajdonosi lánca aktív
és látható-e, majd a pontos archívum-fájlazonosítót a legutóbbi közzétett
verzióhoz hasonlítja. Egy újabb piszkozat nem rejti el a korábbi közzétett
archívumot. Újabb verzió közzététele után a korábbi archívum azonosítója ezen
az útvonalon már nem használható.

A sikeres válasz `200 application/zip`; a letöltési fájlnév a hatókörhöz kötött
VFS-metaadatból származik. A válasz `Cache-Control: no-store` fejlécet kap, a
fájl tartalmát pedig a konfigurált `FanSub:MaxReleaseArchiveBytes` korláttal
olvassa be. A hiányzó, elavult, nem hozzáférhető vagy nem elérhető fájl 404-et
ad. Hiányzó hitelesítés esetén 401, elégtelen jogosultság esetén 403 érkezik.
Ha a tárolt tartalom meghaladja a konfigurált olvasási korlátot, az útvonal
413-at ad vissza egy JSON-válasszal, amelynek `maxBytes` mezője a konfigurált
bájtlimitet tartalmazza.

## Kompatibilitás és migráció

Ez egy FanSub-specifikus olvasási útvonalat ad hozzá, és nem módosítja a ZIP
tartalmát, a meglévő API-kat vagy a tárolt adatokat. Az ügyfelek csak addig
tekintsék érvényesnek az archívumazonosítókat, amíg a kiadásuk a legutóbb
közzétett verzió. Adatmigráció nem szükséges.
