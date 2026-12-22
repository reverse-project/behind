# FanSub megjelenésbeküldések moderációs API-ja 1.0.0

A `GET /fansub/manage/release-submissions` végpont
`FanSubReleaseSubmissionModeration.Manage` jogosultságot igényel, és egy
nem gyorsítótárazható `{submissions}` oldalt ad vissza. A `page` és
`pageSize` az általános kezelői lista korlátait követi. Az opcionális
`status` értékei: Pending, ChangesRequested, Approved, Rejected; hiányában
minden állapot szerepel.

Az opcionális `search` a mű és rész nevében, a beküldő csapat nevében és
rövidítésében, a megjelenés nyelvében és leírásában keres részszöveget,
kis- és nagybetűtől függetlenül. Az opcionális `locale` a teljes nyelvkódra
illeszkedik, ugyancsak kis- és nagybetűtől függetlenül. Mindkét érték
szóközöktől megtisztítva legfeljebb 100 karakteres; üresen nem szűr.
A szűrés a számlálás és lapozás előtt történik. A keresés a beküldött
megjelenés- és csapatverziót használja, nem a későbbi módosításokat.

A `POST /fansub/manage/release-submissions/{id}/review` továbbra is a
megfigyelt verziót várja (`expectedVersion`, `decision`, opcionális `note`);
elavult vagy már nem aktuális beküldés nem bírálható el sikeresen.
