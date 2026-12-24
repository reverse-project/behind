# FanSub mű-csapat hozzárendelési API 1.0.0

Állapot: aktuális. A modulnak engedélyezve kell lennie, a hívónak pedig
rendelkeznie kell a `FanSubCatalogManagement.Write` jogosultsággal. Az API
aktív csapatokat rendel egy műhöz; az eltávolítás verziózott, az előzmény
megmarad.

## Hozzárendelések listázása

A `GET /fansub/manage/works/{workId}/team-assignments?page=1&search={term}&teamStatus=active`
végpont lapozott `{items:{...}}` választ ad. A `page` és `pageSize` a lapozást
vezérli; a `search` a csapatnevekben és rövid kódokban keres; a `teamStatus`
értéke `all`, `active` vagy `inactive` lehet (alapértelmezés: `all`). Minden
elem tartalmazza a mű, a csapat és a hozzárendelés azonosítóját és verzióját,
valamint a csapat aktuális profilverzióját. A törölt csapat `teamIsDeleted: true`
jelöléssel továbbra is látható, így a hozzárendelése eltávolítható.

## Csapatok keresése

A `GET /fansub/manage/works/{workId}/team-choices?page=1&search={term}` végpont
név vagy rövid kód alapján keres az aktív csapatok között, és lapozott
`{items:{...}}` választ ad. A válasz tartalmazza a csapat aktuális
profilverzióját.

## Csapat hozzárendelése

A `POST /fansub/manage/works/{workId}/team-assignments` kérés törzse:
`{teamId,expectedTeamVersion}`. A műnek és a csapatnak aktívnak kell lennie,
az elvárt csapatprofil-verziónak meg kell egyeznie az aktuálissal, a csapat
pedig még nem lehet a műhöz rendelve. Sikeres válasz: `{id,version}`.
Ismeretlen mű vagy csapat esetén `404`, elavult verzió, duplikált vagy
érvénytelenség miatt ütköző hozzárendelés esetén `409` a válasz. Hibás
kérés törzse esetén `400` érkezik.

## Hozzárendelés eltávolítása

A `POST /fansub/manage/works/{workId}/team-assignments/{assignmentId}/remove`
kérés törzse `{expectedVersion}`, a válasz pedig `{id,version}`. Elavult
hozzárendelés-verzió esetén `409`, nem elérhető vagy nem egyező hozzárendelés
esetén `404` érkezik. Az eltávolítás megőrzi a hozzárendelési előzményt.

## Feltöltési jogosultság

Az oldal- és képeket tartalmazó ZIP-feltöltéshez a csapatnak részt kell vennie
a pontos kiadásverzióban. Ha a műhöz már tartozik hozzárendelési előzmény, a
részt vevő csapatnak aktívan hozzá kell lennie rendelve a műhöz. Az `Approved`
vagy `RemovalPending` fiókhivatkozás profilfrissítés után is érvényes, amíg a
névsorban szereplő tag minden következő profilban megmarad, és a hivatkozást
nem vonták vissza vagy váltották fel. A tag, a fiókhivatkozás vagy az utolsó
mű-hozzárendelés eltávolítása a régebbi piszkozatok további feltöltéseit is
letiltja, és nem engedélyezi újra a korábbi tartalék jogosultságot.

A hozzárendelési előzmény nélküli műveknél a kezelt fiókhivatkozás-előzmény
nélküli csapatoknál megmarad a korábbi, nem üres névsorhoz kötött jogosultság.
A kezelt hivatkozásokat ezeknél a műveknél is a profilverziókon át ellenőrizzük.
A mű-hozzárendelések nem módosítják a meglévő kiadások csapat-pillanatképeit.

A kapcsolódó JSON Schema:
`docs/schemas/fansub-work-team-assignments-api-1.0.0.schema.json`.
