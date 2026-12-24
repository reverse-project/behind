# FanSub csapatregisztrációs beküldési API 1.0.0

Állapot: aktuális. A modulnak engedélyezve kell lennie, a beküldőnek pedig be
kell jelentkeznie. A beküldéshez nem szükséges FanSub-kezelési jogosultság.

## Csapatprofil beküldése

A `POST /fansub/team-registration-requests` JSON-profilként a `fullName`,
`shortCode`, `members`, `description` és opcionális `websiteUrl` mezőket
fogadja. A hitelesített fiókot az aktuális munkamenet adja; a beküldő
azonosságát a hívó nem választhatja meg. Az űrlap nem támogat logófeltöltést.

A kiszolgáló szerializálható tranzakcióban hozza létre a profilt és a
regisztrációs kérelmet. A kérelem a létrehozott profil pontos verziójára
hivatkozik. Sikeres beküldéskor a válasz `200`, és a
`{teamId,teamVersion,requestId,requestVersion}` adatokat tartalmazza; a válasz
és a kérésvégpont nem gyorsítótárazható.

A kérelem függőben marad, amíg egy `FanSubTeamRegistrationModeration.Manage`
jogosultságú moderátor jóvá nem hagyja vagy el nem utasítja. A függőben lévő
vagy elutasított regisztráció nem jelenik meg nyilvános csapatként és nem
küldhet kiadást moderálásra. A kiadás jóváhagyásakor és közzétételekor a
rendszer a korábban beküldött kérelmeknél is ellenőrzi a regisztrációt.
A jóváhagyás a beküldött pontos profilverzióra vonatkozik. A kérelem nélkül
kezelt csapatok változatlanul elérhetők.

A moderátorok a `GET /fansub/manage/team-registration-requests` végponton
listázhatnak; a `status`, `search` (csapatnév vagy rövidítés), `page` és
`pageSize` paraméter használható. A keresés a lapozás előtt történik. A részlet-
és elbírálási végpontok ugyanazt a jogosultságot igénylik.

Egy meglévő kérelem alapján a moderátor a
`POST /fansub/manage/team-registration-requests/{id}/current-profile-review`
végponton kérheti az aktuális aktív csapatprofil elbírálását. A törzsben az
eredeti kérelem verzióját kell megadni: `{expectedVersion}`. Az új kérelem
függő állapotú, beküldője a moderátor, és külön jóváhagyást igényel. Létező
aktuális kérelem vagy elavult verzió esetén `409`, hiányzó kérelem vagy
inaktív csapat esetén `404` érkezik.

Érvénytelen mezők esetén `400`, be nem jelentkezett hívónál `401` érkezik; az
elutasított profil `409` választ és indoklást ad. Több csapat is használhatja
ugyanazt a rövid kódot; minden profilnak külön csapatazonosítója marad. A
profil csapatneve legfeljebb 200, rövid kódja legfeljebb 32 ASCII betű, szám,
kötőjel vagy aláhúzás lehet; legfeljebb 100, egyenként legfeljebb 120
karakteres névsorbejegyzést, legfeljebb 2 000 karakteres leírást és legfeljebb
2 048 karakteres, opcionális HTTP(S) weboldalcímet tartalmazhat.

A kapcsolódó JSON Schema:
`docs/schemas/fansub-team-registration-submission-api-1.0.0.schema.json`.
