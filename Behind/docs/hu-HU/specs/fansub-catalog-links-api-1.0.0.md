# FanSub katalógushivatkozások HTTP API 1.0.0

Állapot: aktuális. Az API csak telepített és engedélyezett FanSub modul esetén
érhető el. A hivatkozások tájékoztató jellegűek; nem biztosítanak jogot fájlok
tárolására vagy terjesztésére.

## Hivatkozások olvasása

| Metódus és útvonal | Jogosultság | Szerződés |
| --- | --- | --- |
| `GET /fansub/catalog/{kind}/{ownerId}/links?page=1&pageSize=20` | `FanSubCatalogManagement.Read` | A nyilvánosan látható tulajdonos aktív hivatkozásait adja vissza; nem elérhető tulajdonos esetén `404`. A `kind` értéke `ip`, `work`, `unit` vagy `group`. |
| `GET /fansub/manage/catalog-links?ownerScope=0&ownerId={id}&page=1&deleted=false&search=shop&kind=1` | `FanSubCatalogManagement.Write` | A kiválasztott tulajdonos hivatkozásainak egy oldalát adja vissza. A törölt rekordok listázásához `RawDatabase.Manage` is kell. |

Mindkét válasz alakja `{items:{total,page,pageCount,pageSize,items:[...]}}`.
A hivatkozás mezői: `{id,version,ownerScope,ownerId,kind,label,url,isDeleted,lifecycleToken}`.
A törlési token az adott entitásverzió monoton növekvő generációja; nem
hozzáférési hitelesítő adat.
Az `ownerScope` értéke `0` szellemi tulajdon, `1` mű, `2` műegység,
`3` kötet vagy évad esetén.
A `kind` értéke `0` külső hivatkozás, `1` vásárlási hivatkozás esetén. Az URL
abszolút HTTP- vagy HTTPS-cím.
A címke kötelező és legfeljebb 200 karakter hosszú. Az URL legfeljebb 2048
karakter lehet, és nem tartalmazhat hitelesítési adatot vagy szóközt.
A kezelt listán az opcionális `search` a címkében vagy URL-ben keres,
kis- és nagybetűtől függetlenül (szélső szóközök nélkül, legfeljebb 200
karakterrel); az opcionális `kind` értéke `0` vagy `1`. Érvénytelen típusra
`400` érkezik. A szűrés megelőzi a számlálást és lapozást, az aktív és a
jogosult törölt listán is, a tulajdonos láthatóságának módosítása nélkül.
Szűrők nélkül a korábbi listázási viselkedés marad érvényben.

A nyilvános olvasás ellenőrzi a tulajdonos hozzáférhetőségét, korhatárát,
nyelvét és törlési állapotát. A látható szellemi tulajdonhoz és csoporthoz nem
szükséges közzétett kiadás; mű és műegység esetén látható közzétett kiadás
szükséges. A csoportnak, a műnek és az IP-nek is láthatónak kell lennie.
Törölt hivatkozások nem jelennek meg.

## Hivatkozások kezelése

| Metódus és útvonal | Jogosultság | Szerződés |
| --- | --- | --- |
| `POST /fansub/manage/catalog-links` | `FanSubCatalogManagement.Write` | A `{ownerScope,ownerId,kind,label,url}` adatokból létrehoz egy hivatkozást, és `{id,version}` választ ad. |
| `POST /fansub/manage/catalog-links/{id}` | `FanSubCatalogManagement.Write` | Azonos mezőkkel és `expectedVersion` értékkel új verziót ment; a tulajdonos nem módosítható. |
| `POST /fansub/manage/catalog-links/{id}/delete/versioned` | `FanSubCatalogManagement.Delete` | Az `{expectedVersion}` alapján törli a megfigyelt verziót. |
| `POST /fansub/manage/catalog-links/{id}/restore/versioned` | `RawDatabase.Manage` | Az `{expectedVersion}` alapján visszaállítja a megfigyelt törölt verziót. |
| `POST /fansub/manage/catalog-links/{id}/hard/delete/versioned` | `RawDatabase.Manage` | Az `{expectedVersion}` alapján véglegesen törli a megfigyelt törölt verziót. |
| `POST /fansub/manage/catalog-links/{id}/delete/observed` | `FanSubCatalogManagement.Delete` | Az `{expectedVersion,expectedLifecycleToken}` értékekkel töröl, az elavult életciklus-tokeneket elutasítja. |
| `POST /fansub/manage/catalog-links/{id}/restore/observed` | `RawDatabase.Manage` | Az `{expectedVersion,expectedLifecycleToken}` értékekkel állít vissza, az elavult életciklus-tokeneket elutasítja. |
| `POST /fansub/manage/catalog-links/{id}/hard/delete/observed` | `RawDatabase.Manage` | Az `{expectedVersion,expectedLifecycleToken}` értékekkel véglegesen töröl, az elavult életciklus-tokeneket elutasítja. |

Elavult verzió vagy elutasított mentés esetén `409`, hiányzó vagy nem elérhető
rekord esetén `404` a válasz. A kiszolgáló mentéskor ellenőrzi a hivatkozást
és a tulajdonosi láncot. A hivatkozási előzményekkel rendelkező tulajdonos
csak a hivatkozások végleges törlése után törölhető véglegesen. A hivatkozások
kezelése előtt a törölt tulajdonost vissza kell állítani. Példák a
`src/FanSub/Behind.FanSub.WebApi/FanSubCatalogLinks.http` fájlban találhatók.
A `/versioned` végpontok kompatibilitási okból megmaradnak, de csak az
`expectedVersion` értéket ellenőrzik; a törlés-visszaállítás-törlés ABA
helyzetet csak az `/observed` végpontok hárítják el a törlési tokennel.
A kérés- és válaszformákat a `docs/schemas/fansub-catalog-links-api-1.0.0.schema.json`
írja le.

## Művek hírcsoportjai

A mű beállításakor új hírcsoport hozható létre vagy meglévő kapcsolható hozzá.
A csoport létrehozása és közös fejlécének módosítása a meglévő News API-t
használja, `News.Write` jogosultsággal; a fejléc a csoporthoz tartozik, és
minden felhasználási helyén megváltozik.

| Metódus és útvonal | Jogosultság | Szerződés |
| --- | --- | --- |
| `GET /fansub/catalog/intellectual-properties/{ipId}/works/{workId}/news-groups` | `FanSubCatalogManagement.Read` | A látható mű látható hírcsoportjait adja vissza; kiadás nélküli műnél is használható. |
| `GET /fansub/manage/intellectual-properties/{ipId}/works/{workId}/news-groups` | `FanSubCatalogManagement.Write` | Az aktív, kezelt mű látható hírcsoportjait adja vissza. |
| `PUT /fansub/manage/intellectual-properties/{ipId}/works/{workId}/news-groups/{categoryId}` | `FanSubCatalogManagement.Write` | Aktív, látható hírcsoportot kapcsol; siker esetén `204`, nem elérhető cél vagy elért korlát esetén `409`. |
| `DELETE /fansub/manage/intellectual-properties/{ipId}/works/{workId}/news-groups/{categoryId}` | `FanSubCatalogManagement.Write` | Csak a kapcsolatot távolítja el, a csoportot nem; siker esetén `204`. |

Az olvasás `{target:{moduleKey,resourceKind,resourceId,version},title,url}`
elemek tömbjét adja: a `moduleKey` értéke `core`, a `resourceKind` értéke
`news-category`, az URL a szűrt híroldalra mutató hash útvonal. A rendszer
minden olvasáskor újra ellenőrzi a célok láthatóságát; a nem elérhető
csoportokat nem jeleníti meg. Egy kapcsolat módosítása megőrzi a többi,
köztük a nem elérhető kapcsolatokat is. Hibás vagy nem elérhető műre `404`
érkezik. Az olvasási válaszok nem gyorsítótárazhatók.

## Kompatibilitás

Ez a katalógushivatkozások kezdeti HTTP-szerződése. A FanSub
adatbázis-migrációi megőrzik a meglévő katalógusrekordokat.
