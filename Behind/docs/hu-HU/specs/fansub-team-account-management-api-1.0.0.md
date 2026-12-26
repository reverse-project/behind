# FanSub csapattagság-kezelési API 1.0.0

Állapot: aktuális. A modulnak engedélyezve kell lennie, a hívónak pedig
rendelkeznie kell a `FanSubTeamManagement.Write` jogosultsággal. A fiókkeresés
csak nyilvános címkéket ad vissza. A válaszok nem kerülnek gyorsítótárba.

## Fiókok keresése

A `GET /fansub/manage/team-accounts?query={query}` legalább 2, legfeljebb 100
karakteres, levágott keresőkifejezést fogad, és legfeljebb 20 nyilvános
fiókcímkét ad vissza: `{accounts:[{id,label}]}`. Ismeretlen vagy nem nyilvános
fiókadat nem jelenik meg.

## Fiókhivatkozások listázása

A `GET /fansub/manage/teams/{teamId}/account-links?page=1` a csapat
profilverziói közötti minden fiókhivatkozás legfrissebb verzióját listázza.
Minden elem tartalmazza a névsorindexet, a nevet és profilverziót, a fiók
azonosítóját és – ha elérhető – nyilvános címkéjét, az állapotot, valamint a
kérési, felülvizsgálati és eltávolítási előzményeket. Így a kezelők a régebbi
profilverziókhoz kötött aktív hivatkozásokat is megtalálják.
Az opcionális `search` (levágva és 200 karakterre rövidítve) a hivatkozott
névsornévre, a pillanatkép csapatnevére vagy rövid kódjára, illetve a fiók
azonosítójára keres, kis- és nagybetűtől függetlenül; fiókcímkére nem keres.
Az opcionális `status` egy numerikus állapotot választ. A szűrés a teljes
eredményen, a `page` és `pageSize` lapozás előtt történik; a beágyazott
csapatszerkesztő lapozáskor megőrzi a szűrőket.
A meglévő fiókhivatkozási API-val való kompatibilitás miatt az állapot numerikus
enum: `0` Függőben, `1` Jóváhagyva, `2` Elutasítva, `3` Eltávolítás kérve és
`4` Eltávolítva.

A moderátori `GET /fansub/manage/team-member-account-links` ugyanezeket a
`page`, `pageSize`, `search` és `status` paramétereket, valamint opcionális
`teamId` UUID-t fogad. Az azonosító azonos rövid kódok esetén is a pontos
csapatot választja. Szükséges jogosultság:
`FanSubTeamMemberAccountModeration.Manage`. A keresés nem tesz elérhetővé
további fiókadatokat.

## Fiók közvetlen hozzárendelése

A `POST /fansub/manage/teams/{teamId}/account-links/assign` törzse:
`{teamVersion,memberIndex,accountId}`. A fióknak léteznie kell, a kiválasztott
csapatprofil-verziónak aktuálisnak kell lennie, a névsorindexnek pedig
érvényesnek. A bejelentkezett kezelő kérőként és jóváhagyóként is rögzül. A
hivatkozás `Approved` állapotban jön létre, így a hozzáférés azonnal érvénybe
lép. A pontosan egyező, önkiszolgáló módon beküldött függő kérelem helyben
jóváhagyódik, az eredeti kérő és hivatkozásazonosító megőrzésével. Siker esetén
a válasz `{id,version}`. Hibás adat esetén `400`, ismeretlen
csapat vagy fiók esetén `404`, elavult verzió vagy ismételt hozzárendelés
esetén `409` a válasz.

## Fiók azonnali eltávolítása

A `POST /fansub/manage/teams/{teamId}/account-links/{id}/remove` törzse:
`{teamVersion,expectedVersion}`. A `teamVersion` az aktuális csapatprofilra,
az `expectedVersion` a kiválasztott hivatkozásra vonatkozik; utóbbi régebbi
profilverzióhoz is tartozhat. A kezelő felülvizsgálóként kerül rögzítésre. A
művelet új `Removed` verziót hoz létre a fiók csapathoz tartozó
minden aktív hozzárendeléséhez, a régebbi csapatprofil-verziókhoz kötött
hivatkozásokat is beleértve. Ezért a fiók azonnal elveszíti a feltöltési
hozzáférést azokhoz a piszkozatokhoz is, amelyek még ezekre a régi
profilverziókra hivatkoznak. A hivatkozások előzményei, a kiadási részvétel és
a közzétett kreditek megmaradnak. A válasz a kiválasztott hivatkozás
`{id,version}` értéke. Elavult verzió esetén `409`, nem elérhető hivatkozás
esetén `404` a válasz.

A `Approved`, `RemovalPending` vagy `Removed` hivatkozás a csapatot a
profilverziókon át kezelt hozzáférési módba helyezi: csak aktuális,
jóváhagyott vagy eltávolításra váró tagsággal rendelkező fiókok tölthetnek fel.
A tagság profilfrissítés után is megmarad, amíg a tag folyamatosan szerepel a
névsorban, és a hivatkozást nem vonják vissza vagy nem váltják fel. Így az
utolsó közvetlen eltávolítás után sem válik ismét minden fiók számára
elérhetővé a korábbi, nyitott névsoros működés. Az ilyen hivatkozáselőzmény
nélküli csapatoknál megmarad a nem üres névsorhoz tartozó korábbi működés. A
felhasználói kérések és a moderátori ellenőrzés továbbra is használható; a
felhasználó által kért eltávolítás nem azonnali.

A kapcsolódó JSON Schema:
`docs/schemas/fansub-team-account-management-api-1.0.0.schema.json`.
