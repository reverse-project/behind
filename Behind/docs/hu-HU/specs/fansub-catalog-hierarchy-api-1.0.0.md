# FanSub katalógushierarchia HTTP API 1.0.0

Állapot: aktuális a FanSub fejlesztése alatt. A kezelőlistákhoz és a
szerkesztési végpontokhoz `FanSubCatalogManagement.Write` jogosultság
szükséges, az alábbi életciklus-műveletekre vonatkozó külön szabályok mellett.

A szellemi tulajdonok és művek kezelőlistája minden rekordhoz visszaadja a
`version`, `isDeleted` és `lifecycleToken` mezőket. A lista a törlési állapotot
és a tokent egy szerializálható tranzakcióban olvassa; mindkét verziómezőt
`{expectedVersion,expectedLifecycleToken}` alakban kell elküldeni a megfelelő
`/delete/observed`, `/restore/observed` vagy `/hard/delete/observed` végpontra.
A `GET /fansub/manage/intellectual-properties/{id}/lifecycle` és a
`GET /fansub/manage/works/{id}/lifecycle` ugyanezt a
`{version,isDeleted,lifecycleToken}` pillanatképet adja vissza. A törölt
rekordokhoz mindkét kezelőlistán `deleted=true` szükséges; ehhez
`RawDatabase.Manage` jogosultság kell. A logikai törléshez
`FanSubCatalogManagement.Delete`, a visszaállításhoz és végleges törléshez
`RawDatabase.Manage` szükséges. A hivatkozott rekord végleges törlése 409
választ ad. Elavult verzió vagy életciklus-token esetén 409 érkezik, a rekord
nem változik.

A `GET /fansub/manage/catalog-aliases?ownerScope=0&ownerId={id}&page=1&pageSize=10`
válasza: `{items:{total,page,pageCount,pageSize,items:[{id,version,ownerId,ownerScope,name,isDeleted,lifecycleToken}]}}`.
Az `ownerScope` 0 esetén szellemi tulajdont, 1 esetén művet jelöl; a `search`
a lapozás előtt szűri a neveket. A kezelőlista ugyanabban a szerializálható
tranzakcióban olvassa az életciklus-pillanatképet. A törölt aliasokhoz
`deleted=true` szükséges, ehhez `RawDatabase.Manage` jogosultság kell. A törlés,
visszaállítás és végleges törlés a megfigyelt életciklus-végpontokat használja
`{expectedVersion,expectedLifecycleToken}` adattal. A logikai törléshez
`FanSubCatalogManagement.Delete`, a visszaállításhoz és végleges törléshez
`RawDatabase.Manage` szükséges. Elavult kérés 409 választ ad, az alias nem változik.

A `GET /fansub/manage/works/{workId}/groups?page=1&pageSize=10` válasza:
`{workKind,items:{total,page,pageCount,pageSize,items:[{id,version,workId,name,position,totalUnits,coverImageUrl,hasFiller,hasNonFiller,isDeleted,lifecycleToken}]}}`.
Az opcionális `search` paraméter lapozás előtt, kis- és nagybetűtől függetlenül
szűri a csoportneveket. Az opcionális `isFiller` szűrő a számlálás és lapozás
előtt választja ki azokat az évadokat, amelyekben legalább egy ilyen értékű
látható epizód van. A vegyes évad mindkét értékre, az üres egyikre sem illik.
A két logikai mező az aktuális látható epizódokat jelzi; üres évadnál és más
műtípusnál mindkettő hamis. Más műtípus szűrése üres listát ad.
A lista egy szerializálható tranzakcióban olvassa a csoportok törlési állapotát
és életciklus-tokenjét. A `deleted=true` törölt csoportokat listáz, használatához
`RawDatabase.Manage` szükséges. A csoport életciklus-pillanatképe és módosításai
a `GET /fansub/manage/work-groups/{id}/lifecycle`, valamint az elvárt
`{expectedVersion,expectedLifecycleToken}` adatot fogadó
`/delete/observed`, `/restore/observed` és `/hard/delete/observed` végpontokon
érhetők el. A logikai törléshez `FanSubCatalogManagement.Delete`, a
visszaállításhoz és végleges törléshez `RawDatabase.Manage` szükséges.
Az életciklus-műveletekhez a csoportot birtokló műnek és IP-nek láthatónak kell
lennie; a végleges törlés 409 választ ad, ha egység vagy katalógushivatkozás
mutat a csoportra.
A `GET /fansub/manage/works/{workId}/units` szintén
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

Az egységek kezelőlistája minden rekordhoz `isDeleted` és `lifecycleToken`
mezőt ad vissza. A lista az életciklus-pillanatképet ugyanabban a
szerializálható tranzakcióban olvassa. A törölt egységek listázásához
`deleted=true` kell; ehhez `RawDatabase.Manage` jogosultság szükséges. A
logikai törlés a
`POST /fansub/manage/work-units/{id}/delete/observed` végponton történik,
`{expectedVersion,expectedLifecycleToken}` adatokkal és
`FanSubCatalogManagement.Delete` jogosultsággal. A megfelelő
`/restore/observed` és `/hard/delete/observed` végpontokhoz
`RawDatabase.Manage` szükséges. Minden életciklus-művelethez a műnek és a
szellemi tulajdonának láthatónak kell maradnia. A végleges törlés 409 választ
ad, ha kiadás vagy katalógushivatkozás előzménye hivatkozik az egységre, és
ugyanabban a szerializálható tranzakcióban eltávolítja az egységhez tartozó
borítóadatokat. Elavult verzió vagy életciklus-token esetén 409 érkezik, az
egység nem változik.

A korábbi, csoportba nem sorolt egységek és kiadásaik azonosítói megmaradnak.
A nyilvános hierarchiát a
[katalóguslista API](./fansub-catalog-index-api-1.0.0.md) ismerteti.

A `GET /fansub/manage/works/{workId}/relationships` a `page`, `pageSize`,
`search`, `kind` és `deleted` paramétereket fogadja. A keresés bármelyik látható
mű nevére illeszkedik, kis- és nagybetűtől függetlenül; a `kind` az adaptációt
(0), előzményt (1), folytatást (2), melléktörténetet (3), forrásművet (4)
vagy más kapcsolatot (5) szűri. A szűrés a számlálás és lapozás előtt történik. Ismeretlen
kapcsolattípus esetén a válasz 400.
Minden elem mezői: `{id,version,sourceWorkId,sourceWorkName,targetWorkId,targetWorkName,kind,isDeleted,lifecycleToken}`.
Az életciklus-pillanatkép a kezelőlista olvasásával azonos szerializálható
tranzakcióban készül. A törölt kapcsolatok listázásához `deleted=true` kell;
ehhez a kezelőlista-jogosultság mellett `RawDatabase.Manage` is szükséges.
A logikai törlés a
`POST /fansub/manage/work-relationships/{id}/delete/observed` végponton,
`{expectedVersion,expectedLifecycleToken}` adattal történik; ehhez
`FanSubCatalogManagement.Delete` kell. A visszaállítás és a végleges törlés a
megfelelő `/restore/observed`, illetve `/hard/delete/observed` végpontot
használja, `RawDatabase.Manage` jogosultsággal. Mindkét kapcsolódó műnek
aktívnak kell maradnia az életciklus-műveletekhez. Elavult verzió vagy token
409 választ ad, a kapcsolat nem változik.
A JSON-séma: `docs/schemas/fansub-catalog-hierarchy-api-1.0.0.schema.json`.
