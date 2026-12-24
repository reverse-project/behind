# Konfigurációs JSON és beállítások 1.3.0

Állapot: aktuális. Ez a szerződés megőrzi a teljes
[1.2.0 konfigurációs szerződést](./configuration-json-1.2.0.md) és annak
[JSON-sémáját](../../schemas/configuration-1.2.0.schema.json), az alábbi
kiegészítéssel.

## Egyéni kezdőlap útvonala

A `frontend.json` `Frontend.Sites.IndexSlug` beállítása a közzétett oldal
URL-szegmense mellett alkalmazásbeli hash útvonalat, például `#/news` értéket
is elfogad. Az érték körüli szóközöket figyelmen kívül hagyja. A gyökértől
eltérő hash útvonal a megfelelő alkalmazásoldalt jeleníti meg a `#/` címen,
a cím megváltoztatása nélkül. A szokásos útvonal-jogosultságok,
modul-elérhetőség és tartalomnyelvi szabályok érvényesek. A gyökérútvonal és
az útválasztóban nem illeszkedő útvonalak esetén a meglévő kezdőlap jelenik
meg. A beépített vagy modulútvonalként nem ismert egyszegmenses útvonalakat
oldal-URL-szegmensként, nem útvonalálnévként kezeli. Az egyszerű URL-szegmens
továbbra is közzétett oldalt választ; üres érték vagy nem közzétett oldal
esetén az üdvözlőoldal látható.

A nyilvános `GET /sites/index-route` HTTP 200 választ ad UTF-8 `text/plain`
törzzsel: a beállított, gyökértől eltérő hash útvonalat, vagy ilyen beállítás
hiányában üres törzset. A válasz `Cache-Control: no-store` fejlécet tartalmaz.
A meglévő `GET /sites/index` továbbra is közzétett oldalakat ad vissza,
hash útvonal esetén pedig 404 választ ad. A `GET /sites/settings` hash útvonal
esetén null `indexSlug` értéket ad, mert ez nem közzétett oldalt azonosít.

A meglévő konfiguráció nem igényel migrációt. Hash útvonal beállítása előtt
együtt frissítse a háttér- és az előtéralkalmazást: a régebbi verziók ezt az
értéket oldal URL-szegmenseként értelmezik. A séma változatlan.
