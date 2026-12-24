# FanSub műfeliratkozási API 1.0.0

A bejelentkezett felhasználó feliratkozása a
`/fansub/work-subscriptions/{workId}` útvonalon kezelhető. Minden művelethez
`FanSubCatalogManagement.Read` jogosultság és bejelentkezés szükséges; a végpont
válaszai `Cache-Control: no-store` fejlécet tartalmaznak.

* A `GET` válasza `200`, törzse `{"isSubscribed":true}` vagy `false`, a
  [JSON Schema](../../schemas/fansub-work-subscriptions-1.0.0.schema.json) szerint.
* A `PUT` feliratkoztat egy aktuálisan látható műre, válasza `204`.
* A `DELETE` leiratkoztat, válasza `204`, akkor is, ha a mű már nem látható.

A `GET` és `PUT` nem elérhető vagy hiányzó műnél `404` választ ad. Hitelesítés
nélkül `401`, jogosultság hiányában `403` a válasz. A módosítások idempotensek.
Egyidejű PostgreSQL módosítások szerializációs ütközésnél `409` választ adhatnak; a kliens
újraolvashatja az aktuális állapotot, majd megismételheti a kívánt módosítást.
Minden sikeres kiadásközzététel, beleértve az új változatot vagy más nyelvű
kiadást is, értesíti az akkori feliratkozókat. A wiki módosításai nem hoznak
létre ilyen értesítést. A megjelenítés és push küldés újra ellenőrzi
az aktuális jogosultságot, nyelvet, életkort és a közzétett kiadás láthatóságát.
A leiratkozás a későbbi értesítéseket leállítja, a korábbiakat nem törli.

Az SQLite és PostgreSQL modulmigráció feliratkozási tárolót ad hozzá; meglévő
adatot nem módosít, és a kedvencekből nem hoz létre feliratkozást.
