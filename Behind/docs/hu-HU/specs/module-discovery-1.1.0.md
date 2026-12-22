# Modulfelderítés 1.1.0

Állapot: aktuális. A nyilvános `GET /modules` válasz a
[konfiguráció 1.2.0](./configuration-json-1.2.0.md) modulkapcsolóit tükrözi,
`Cache-Control: no-store` fejlécet ad, és megfelel a
[sémának](../../schemas/module-discovery-1.1.0.schema.json).

## Felderítés

Csak a bekapcsolt modulok leírói jelennek meg. Minden leíró tartalmazza a
kulcsot, nevet, frontend útvonalat, útvonalakat (path, controller, open),
adminisztrációs oldalakat (name, icon, href, grant), stílusokat, widgeteket
(key, name, model), valamint a `userSettings` beállításokat. A beállítások
modul-előtagos `key` kulcsot, fordítási kulcs `name` nevet, `defaultValue`
alapértéket és `value`, illetve fordítási kulcs `name` mezőket tartalmazó
`options` listát adnak meg. Az alapérték a választható értékek egyike.

Az `availableGrants` tömb a telepített hozzáférési katalógus jogosultságait
adja a kikapcsolt modulok területei nélkül. Csak megjelenítés szűrésére
szolgál, nem jogosultsági döntésre. A Core jogosultságai megmaradnak. A
szerepkör-, felhasználó- és munkamenet-API-k megtartják teljes adataikat.

A felület szűri a szerepkörök jogosultságait és korlátozásait, a felhasználói
szerkesztőket és számított jogosultságokat, a munkamenet szerepkör-jogosultságait
és a profil kezelési adatait. A szerepkör- és felhasználószerkesztő mentéskor
változatlanul továbbítja a rejtett választásokat. A jogosultságok kifejezett
visszaállítása minden alapértelmezett jogosultságot visszaállít. A kikapcsolás
nem törli a hozzárendeléseket vagy a felhasználói beállításokat; ezek
visszakapcsolás és böngészőfrissítés után újra láthatók.

A bejelentkezett felhasználók a profiljukban módosíthatják a bekapcsolt modulok
beállításait. A `PUT /profile/settings/{key}` választott értéket vagy a tárolt
értéket törlő üres szöveget fogad. Hibás értékre 400, nem elérhető modulkulcsra
404 a válasz. A korábbi `fansub.reader.mode` kulcs kompatibilitásból továbbra is
elfogadott. A FanSub új `fansub.reader.fit` kulcsának értéke `width`
(alapértelmezett) vagy `screen`; az olvasó kapcsolója bejelentkezett
felhasználónak menti, vendégnek az aktuális olvasóban megőrzi a választást.

## Kompatibilitás és migráció

Az 1.1.0 verzió a `userSettings` mezőt adja hozzá a modulleírókhoz; az 1.0.0
összes mezője és jelentése változatlan. A kliensek kezeljék az új mezőket.
Adatbázis- vagy konfigurációmigráció nem szükséges. A modulkapcsoló módosítása
után a többi nyitott böngészőt újra kell tölteni.
