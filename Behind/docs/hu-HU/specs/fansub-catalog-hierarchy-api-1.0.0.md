# FanSub katalógushierarchia HTTP API 1.0.0

Állapot: aktuális a FanSub fejlesztése alatt. Minden kezelési végponthoz
`FanSubCatalogManagement.Write` jogosultság szükséges.

A `GET /fansub/manage/works/{workId}/groups?page=1&pageSize=10` válasza:
`{workKind,items:{total,page,pageCount,pageSize,items:[{id,version,workId,name,position,totalUnits,coverImageUrl}]}}`.
Az opcionális `search` paraméter lapozás előtt, kis- és nagybetűtől függetlenül
szűri a csoportneveket. A `GET /fansub/manage/works/{workId}/units` szintén
fogad `page`, `pageSize` és `search` paramétert, és lapozás előtt szűri az egységek nevét.
Az opcionális `groupId` a mű egyik látható csoportjának részeit választja ki;
az `ungrouped=true` a látható csoport nélküli részeket mutatja. Mindkét szűrő
a számlálás és lapozás előtt érvényesül, és kereséssel kombinálható. Együttes
megadásuk vagy csupa nullából álló `groupId` esetén a válasz 400.
Az opcionális `isFiller=true` vagy `isFiller=false` animesorozat-epizódokat
szűr a számlálás és lapozás előtt, kereséssel és csoporttal kombinálhatóan.
Más műtípusra a filler szűrő üres listát ad; elhagyása megtartja a szűretlen
listát. Minden egység tartalmazza a logikai `isFiller` mezőt.
A csoportok manga-, visual novel- vagy light novel-kötetek, illetve animesorozat-évadok.
A `totalUnits` opcionális, nemnegatív fejezet- vagy epizódszám. Más
műtípusnak nincs csoportja.
A `coverImageUrl` az aktuális kezelői borító URL-je vagy null; a módosításokat
a [katalógusborítók](./fansub-catalog-covers-api-1.0.0.md) írják le.

A mű létrehozásakor és módosításakor megadható a `status` (0 aktív, 1 lezárt,
2 tervezett, 3 elutasított), valamint a `translationProgress` tömb
`{locale,completedUnits,totalUnits,completedGroups,totalGroups}` elemekkel.
A számlálók egymástól függetlenül lehetnek null értékűek; nyelvenként legalább
egy nemnegatív érték kell, és az elkészült mennyiség nem haladhatja meg az
ismert összmennyiséget. A nyelvkódok kis- és nagybetűtől függetlenül egyediek.
Létrehozáskor a hiányzó mezők alapértéke aktív és üres tömb; módosításkor a
hiányzó vagy null mező megőrzi a korábbi értéket, az üres tömb törli az
előrehaladást. A módosításhoz `expectedVersion` szükséges. A meglévő művek
aktív állapottal és üres előrehaladással kerülnek migrálásra. Az állapot csak
tájékoztató, nem változtatja meg a láthatóságot vagy a közzétételt. Az 5-ös
műtípus light novel. A kiadások továbbra is csak képoldalakat támogatnak,
e-könyv feltöltése nem lehetséges.

A `POST /fansub/manage/works/{workId}/groups` csoportot hoz létre
`{name,position,totalUnits}` alapján. A `POST /fansub/manage/works/{workId}/groups/{id}`
új változatot ment `{name,position,expectedVersion,totalUnits}` alapján. Módosításkor
a kihagyott összérték megmarad, a kifejezett null törli azt. A régi kézi
előrehaladási adatok megmaradnak, de nem befolyásolják a nyilvános számlálókat.

A `POST /fansub/manage/works/{workId}/units/{id}/group` egy egységet
csoporthoz rendel, vagy null `groupId` esetén megszünteti a hozzárendelést:
`{expectedVersion,groupId}`. A csoportnak ugyanahhoz a látható műhöz kell
tartoznia. Az egységlista `groupId` és `groupName` mezőket tartalmaz; a
szokásos szerkesztés megőrzi a csoportot. Az elavult verzió mentése ütközést
eredményez.

Egység létrehozása `{name,position,isFiller}`, verzióellenőrzött módosítása
`{name,position,expectedVersion,isFiller}` alapján történik. A kihagyott vagy
null `isFiller` létrehozáskor false, módosításkor megőrzi a korábbi értéket,
csoportosításkor is. Csak animesorozat epizódja lehet filler. Amíg egy mű
aktuális epizódjai között rejtett vagy törölt filler is van, a típusa nem
változtatható másra a jelölések törlése nélkül. A meglévő verziók false
értékkel migrálódnak.

A korábbi, csoportba nem sorolt egységek és kiadásaik azonosítói megmaradnak.
A nyilvános hierarchiát a
[katalóguslista API](./fansub-catalog-index-api-1.0.0.md) ismerteti.

A `GET /fansub/manage/works/{workId}/relationships` a `page`, `pageSize`,
`search`, `kind` és `deleted` paramétereket fogadja. A keresés bármelyik látható
mű nevére illeszkedik, kis- és nagybetűtől függetlenül; a `kind` az adaptációt
(0), előzményt (1), folytatást (2), melléktörténetet (3), forrásművet (4)
vagy más kapcsolatot (5) szűri. A szűrés a számlálás és lapozás előtt történik. Ismeretlen
kapcsolattípus esetén a válasz 400.
A JSON-séma: `docs/schemas/fansub-catalog-hierarchy-api-1.0.0.schema.json`.
