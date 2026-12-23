# FanSub katalóguslista HTTP API 1.0.0

Állapot: aktuális. A FanSub modul telepítése és engedélyezése esetén érhető el.

A `GET /fansub/catalog/intellectual-properties?page=1&pageSize=10&search=title`
útvonal `FanSubCatalogManagement.Read` jogosultságot igényel. Válasza:
`{items:{total,page,pageCount,pageSize,items:[{id,name,description,coverImageUrl,languages,teams:[{id,name,shortCode}]}]}}`.
Az opcionális keresés a szellemi tulajdon nevében keres a szélső szóközök
eltávolítása után, kis- és nagybetűtől függetlenül, legfeljebb 200 karakterrel.
Az eredmény név, majd azonosító szerint rendezett. Az oldalméret alapértéke 10,
legnagyobb értéke 100.

Az opcionális szűrők ÉS kapcsolatban állnak egymással és a `search` feltétellel:

| Paraméter | Elfogadott értékek / illesztés |
| --- | --- |
| `team` | Részt vevő csapat aktuális aktív teljes nevének vagy rövid kódjának, illetve a közzétett tagságban hivatkozott történeti névnek/kódnak a részlete, szélső szóközök nélkül, kis- és nagybetűtől függetlenül, legfeljebb 200 karakter. |
| `teamId` | A részt vevő csapat pontos, stabil azonosítója. |
| `genre` | Az IP-hez vagy egy látható műhöz rendelt aktív műfaj nevének részlete, szélső szóközök nélkül, kis- és nagybetűtől függetlenül, legfeljebb 200 karakter. |
| `kind` | `Manga`, `AnimeSeries`, `AnimeFilm`, `OriginalVideoAnimation`, `VisualNovel`, `LightNovel`. |
| `status` | `Active`, `Closed`, `Planned`, `Rejected`. |

Az enumnevek szélső szóközeit eltávolítjuk, a betűméret nem számít.
Az üres vagy csak szóközből álló szűrő hiányzónak számít. Az érvénytelen
enumnevek (számok és vesszővel elválasztott nevek is), valamint a túl hosszú
`team`/`genre` feltételek `400` validációs Problem Details választ adnak,
paraméternév szerinti hibákkal; nem hagyjuk figyelmen kívül vagy csonkoljuk őket.
A korábbi névkeresési és lapozási működés változatlan.

A `team`, `teamId`, `kind` vagy `status` megadásakor ugyanannak a látható műnek kell
minden megadott, műhöz kapcsolódó szűrőt teljesítenie, a `genre` feltételt is.
Az IP-szintű műfajokat minden látható mű örökli. Kizárólag `genre` megadásakor
egy IP-szintű műfaj művek nélküli, látható IP-t is találhat. A csapatnak az
illeszkedő mű ténylegesen látható, közzétett kiadásában kell részt vennie;
a műhöz rendelés önmagában nem elég.
A tagság a kiválasztott közzétett kiadás pontos verziójához és a hivatkozott
csapatverzióhoz illeszkedik; egy újabb vázlat nem váltja le a kiadást, és annak
tagságai sem használhatók. A hivatkozott csapatverziónak léteznie kell, és a
csapatnak jelenleg is aktívnak és láthatónak kell lennie. A logikailag törölt
kiadás nem illeszkedik akkor sem, ha létezik korábbi közzétett verziója.
Törölt vagy nem elérhető csapatok, tagságok, műfajok,
hozzárendelések és tulajdonosok nem illeszkednek. Minden érintett bejegyzés
tulajdonosi, törlési, korhatár- és tartalmi nyelvi szabályai a szűrés, számlálás
és lapozás előtt érvényesülnek. Több illeszkedő mű vagy kiadás nem duplikál IP-t.

Minden aktív, az aktuális tulajdonosi, korhatár- és tartalmi nyelvi szabályok
szerint látható szellemi tulajdon megjelenik, közzétett kiadás nélkül is. A
szűrés megelőzi a számlálást és lapozást. A `coverImageUrl` null, ha nincs
aktuális borítókép. A kártyák ismétlés nélküli `languages` és `teams` tömbjei
az összes látható mű összes látható, közzétett kiadását összesítik, függetlenül
attól, melyik mű illeszkedett a szűrőkre. A csapatokat a kiadásban való részvétel,
nem a feltöltési jogosultság adja; a közzétett kiadás és a hivatkozott csapat
pontos verziójának léteznie kell, a nevek az aktuális aktív, látható csapatból
származnak. Újabb vázlat nem váltja fel a közzétett verziót, de a legfrissebb
törölt kiadás kizárt. A korhatár-, nyelvi és törlési szabályok minden kapcsolódó
elemre érvényesek. Találat nélkül mindkét tömb üres. A nyelvek ordinálisan,
a csapatok aktuális név szerint (betűmérettől függetlenül), majd azonosító
szerint rendezettek. A válasz nem gyorsítótárazható
(`Cache-Control: no-store`).

A `GET /fansub/catalog/filter-choices` végpont `FanSubCatalogManagement.Read`
jogosultságot igényel, és `{teams:[string],genres:[string],teamItems:[{id,name,shortCode}]}` választ ad a
választómezőkhöz. A csapatok látható, közzétett kiadások aktív és látható
résztvevőinek aktuális nevei; a műfajok látható IP-hez vagy műhöz rendelt aktív
műfajok. Az értékek rendezve szerepelnek. A felület csapatazonosítót használ;
a korábbi név szerinti részszöveges szűrés továbbra is elérhető.

A `GET /fansub/catalog/teams?page=1&pageSize=10&search=name&language=en`
ugyanezt a jogosultságot igényli, válasza `{items:{total,page,pageCount,pageSize,
items:[{id,name,shortCode,description,websiteUrl,logoImageUrl,releaseCount,
workCount,languages}]}}`. Az aktív, látható csapatokat közzétett kiadás nélkül
is felsorolja. A keresés névben vagy rövid kódban, a nyelvi szűrés közzétett
kiadás nyelvében keres, kis- és nagybetűtől függetlenül. A kétbetűs nyelvkód
a területi változatokra is illeszkedik (például az `en` az `en-US` értékre);
a hosszabb nyelvkód továbbra is pontos egyezést keres. A rendezés név, majd
azonosító szerinti. A számlálók különböző látható közzétett kiadásokat és
műveket számolnak, a nyelvek ismétlés nélkül, rendezve szerepelnek. A piszkozatok,
törölt vagy korlátozott tulajdonosok, kiadások és tagságok, valamint hiányzó
hivatkozott verziók nem számítanak. Az opcionális logócím csak a csapat aktuális
látható logóját szolgálja ki. A válaszok nem gyorsítótárazhatók.

A beküldött csapatprofilok csak az aktuális pontos verzió jóváhagyása után
jelennek meg. A kérelem nélkül kezelt csapatok továbbra is láthatók.

A `GET /fansub/catalog/intellectual-properties/{id}` válasza tartalmazza a
nyilvános IP-adatokat és a böngészhető katalógust:
`{id,name,description,headerImageUrl,coverImageUrl,aliases,genres,works}`.
Minden mű tartalmazza az `id` azonosítóját, az opcionális `coverImageUrl`
borítócímet, nevét, leírását, típusát, alternatív neveit, közvetlen
és az IP-től örökölt műfajait, a látható kapcsolatait, rendezett egységeit,
valamint az elérhető közzétett fordításokra mutató hivatkozásokat. A
`units` továbbra is az összes egység lapos listája. A `groups` a rendezett
mangaköteteket vagy animesorozat-évadokat és egységeiket tartalmazza; az
`ungroupedUnits` a csoportba nem sorolt egységeket adja meg. Más műtípusoknak
nincsenek csoportjai, a light és visual noveleknek viszont köteteik vannak. Minden csoport
és egység `id` mezője a katalógushivatkozásaihoz használható.
Minden egység tartalmazza az `isFiller` mezőt; a nyilvános oldal a már
lekért, nem lapozott epizódlistát helyben szűri, a kiadási és előrehaladási
számlálók módosítása nélkül.
Minden csoport `coverImageUrl` értéke null is lehet; a képre ugyanazok a
csoport-, mű-, IP-, korhatár- és tartalmi nyelvi szabályok vonatkoznak.
A műegység csak aktuális borító esetén tartalmaz `coverImageUrl` mezőt; a kép
aktív műegységet és nyilvánosan látható tulajdonosi láncot igényel.
A művek tájékoztató `status` mezője `Active`, `Closed`, `Planned` vagy
`Rejected`, a `translationProgress` pedig nyelvenkénti kiadásszámlálókat tartalmaz.
Az elemek mezői: `locale`, `completedUnits`, `totalUnits`, `completedGroups`,
`totalGroups`. Egy fejezet vagy epizód nyelvenként egyszer számít, ha legalább
egy látható, közzétett kiadása van. A csoportok szerkesztő által megadható
`totalUnits` értékeinek összege csak akkor a mű összesítése, ha minden látható
csoport összértéke ismert és minden látható egység csoporthoz tartozik;
egyébként null. Az elkészült csoportok száma null. Az ismeretlen érték null.
Ezek nem befolyásolják a láthatóságot
vagy a közzétételt, a kiadások kezelése ettől független. A
fordításhivatkozások tartalmazzák a tartalmi nyelvet és az olvasó útvonalát.
Kapcsolat csak akkor jelenik meg, ha mindkét mű tulajdonosa látható; a
hivatkozás a kapcsolódó IP nyilvános katalógusoldalára mutat. Piszkozatok, rejtett
vagy törölt katalóguselemek nem jelennek meg.

Az opcionális `teamId` paraméter a műveket, közzétett kiadáshivatkozásokat és
haladást a megadott részt vevő csapatra szűri. Nélküle a teljes látható
katalógus változatlanul elérhető.

A művek poszterei a `#/fansub/catalog/{id}/works/{workId}` oldalra mutatnak.
Az oldal ugyanazt a látható IP-katalógust tölti be, és azonosító alapján
választja ki a művet; a nem elérhető vagy nem oda tartozó mű nem jelenik meg.
A művek borítócíme a saját nyilvános borítóvégpontot használja, annak
láthatósági ellenőrzéseivel. A műoldal legfeljebb öt kötetet vagy évadot mutat
csökkenő pozíciós sorrendben, és hivatkozik a teljes kereshető böngészőre.

A `headerImageUrl` a különálló IP-fejlécgrafikára mutat. Mindkét URL csak az
aktuális képet jelöli, és kizárólag akkor érhető el, ha az IP nyilvánosan
látható. A borítókép feltöltését és eltávolítását a
[katalógusborítók API](./fansub-catalog-covers-api-1.0.0.md) írja le. A JSON
séma: `docs/schemas/fansub-catalog-index-api-1.0.0.schema.json`; a csapatlista
és a szűrőválaszték a `teamPage` és `filterChoices` definíciókban szerepel.

## Kompatibilitás

A lapos `units` lista a meglévő kliensek számára megmarad. A korábbi,
csoportba nem sorolt egységek és kiadásaik azonosítói változatlanok.
