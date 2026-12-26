# FanSub megjelenésbeküldések moderációs API-ja 1.0.0

Állapot: aktuális. A FanSub modulnak telepítve és engedélyezve kell lennie.

## Beküldések listázása

A `GET /fansub/manage/release-submissions` végpont
`FanSubReleaseSubmissionModeration.Manage` jogosultságot igényel, és egy
nem gyorsítótárazható `{submissions:{total,page,pageCount,pageSize,items:[...]}}`
oldalt ad vissza. A `page` és `pageSize` az általános kezelői lista korlátait
követi: az alapértelmezett oldalméret 10, a felső korlát 100. Az opcionális
`status` értékei: Pending, ChangesRequested, Approved, Rejected; hiányában
minden állapot szerepel.

Az opcionális `search` a mű és rész nevében, a beküldő csapat nevében és
rövidítésében, a megjelenés nyelvében és leírásában keres részszöveget,
kis- és nagybetűtől függetlenül. Az opcionális `locale` a teljes nyelvkódra
illeszkedik, ugyancsak kis- és nagybetűtől függetlenül. Mindkét érték
szóközöktől megtisztítva 200 karakterre csonkolódik; üresen nem szűr.
A szűrés a számlálás és lapozás előtt történik. A keresés a beküldött
megjelenés- és csapatverziót használja, nem a későbbi módosításokat.

## Beküldés részletei

A `GET /fansub/manage/release-submissions/{id}` ugyanazt a jogosultságot
igényli, és egy beküldést ad vissza, vagy `404` választ, ha nem érhető el.
A lista és a részletes válasz mezői:

* `id`, `version`, `releaseId`, `releaseVersion`: a beküldés és a beküldött
  megjelenés pontos azonosítója és verziója;
* `workUnitId`, `workUnitName`, `workId`, `workName`, `locale`,
  `releaseStatus`, `releaseDescription`;
* `submitterTeamId`, `submitterTeamVersion`, `submitterTeamFullName`,
  `submitterTeamShortCode`, `submittedBy`;
* `status`, null értéket is elfogadó `reviewedBy`, `reviewedAt`, `decisionNote`,
  valamint `isCurrentDraft`.

A beküldés JSON `status` mezője szám: `0` Pending, `1` ChangesRequested,
`2` Approved, `3` Rejected. Az `isCurrentDraft` csak akkor igaz, ha a beküldött
verzió még a megjelenés aktuális verziója és piszkozat. A történeti beküldések
közzététel vagy piszkozatmódosítás után is szerepelhetnek a listában; ez nem
jelenti azt, hogy elbírálhatók. A részletes válasz is
`Cache-Control: no-store` fejlécet használ.

## Beküldés elbírálása

A `POST /fansub/manage/release-submissions/{id}/review` továbbra is a
megfigyelt verziót várja (`expectedVersion`, `decision`, opcionális `note`);
elavult vagy már nem aktuális beküldés nem bírálható el sikeresen.

Az útvonal ugyanazt a moderációs jogosultságot és bejelentkezett bírálót
igényel. Az `expectedVersion` legalább 1. A JSON `decision` értéke `1`
módosításkéréshez, `2` jóváhagyáshoz, `3` elutasításhoz; Pending nem lehet
elbírálási döntés. Az opcionális megjegyzés legfeljebb 2 000 karakteres,
tárolás előtt a szélső szóközök eltűnnek; az üres megjegyzés nullként
tárolódik. Csak Pending beküldés bírálható el. Siker esetén `200` és
`{id,version}` a válasz. Hiányzó beküldés `404`; elavult verzió, már elbírált
beküldés, nem aktuális piszkozat vagy sikertelen csapatjogosultsági ellenőrzés
`409` választ eredményez. Hibás kérésmezők esetén `400`, be nem jelentkezett
bíráló esetén `401` érkezik.

A jóváhagyás önmagában nem teszi közzé a megjelenést. A közzétételt és az
arra jogosult moderátorok együttes jóváhagyási és közzétételi műveletét a
[kiadás-szerkesztő API](./fansub-release-editor-api-1.0.0.md) írja le.
