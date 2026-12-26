# FanSub kiadás-szerkesztő API 1.0.0

Állapot: aktuális. Az alábbi végpontokhoz bejelentkezett felhasználó és
`FanSubTranslationManagement.Write` jogosultság szükséges. A szerkesztő
adatainak felderítéséhez nincs szükség FanSub katalógus-/csapatkezelési,
PrivateMessage vagy Users jogosultságra.
A piszkozat elvetéséhez ezen felül `FanSubTranslationManagement.Delete`
jogosultság is szükséges. A meglévő piszkozatoldal-törlési végponthoz külön
ez a törlési jogosultság kell.
A következő oldal- és kézbesítési payloadok verziózott JSON-sémája:
[`fansub-release-editor-api-1.0.0.schema.json`](../../schemas/fansub-release-editor-api-1.0.0.schema.json).

## Beküldött piszkozat közzététele

A `POST /fansub/manage/releases/{id}/publish` törzse `{"expectedVersion": 1}`.
A jóváhagyott beküldést egy fordításszerkesztő közzéteheti. Függőben lévő
beküldést az a moderátor hagyhat jóvá és tehet közzé egy tranzakcióban, aki
legalább egy részt vevő csapat aktuálisan összekapcsolt tagja. Más elbírálási
állapot nem kap automatikus jóváhagyást. Sikertelen közzététel esetén az
automatikus jóváhagyás is visszagördül.

A közvetlen közzétételnél egy korábbi csapatprofil jóváhagyott vagy eltávolításra
váró fiókösszekapcsolása akkor is érvényes, ha a kapcsolt tagnév minden azóta
létrejött profilban szerepel. Eltávolított kapcsolat, a fiók későbbi
eltávolítása, a tag időközbeni távozása vagy más fiókhoz rendelése esetén a
korábbi kapcsolat nem használható fel.

## Piszkozat befejezése

A `POST /fansub/manage/releases/{releaseId}/complete` törzse
`{submitterTeamId,releaseVersion}`; fordítási írásjogosultságot és bejelentkezett
fiókot igényel. A pontos aktuális piszkozatot küldi be. Ha a hívó
`FanSubReleaseSubmissionModeration.Manage` jogosultsággal és egy részt vevő
csapat aktuális összekapcsolt tagságával is rendelkezik, ugyanabban a
tranzakcióban jóváhagyja és közzéteszi. Egyébként közzététel nélkül Pending
beküldést hoz létre. Siker esetén `200` és `{id,version,published}` a válasz:
igaz `published` esetén az azonosító és verzió a közzétett kiadást, egyébként
a beküldést jelöli. Sikertelen jóváhagyás vagy közzététel a beküldést is
visszagördíti.

Az ellenőrzőlista válaszának `canPublishImmediately` mezője ezt a moderációs
és tagsági jogosultságot jelzi; nem garantálja a piszkozatellenőrzés vagy
közzététel sikerét. A piszkozat, csapatregisztráció, ellenőrzőlista, fájlok és
megfigyelt verzió minden ellenőrzése továbbra is érvényes. Elavult vagy
elutasított műveletnél `409`, konfigurált fájlméretkorlát túllépésekor `413`
és `{maxBytes}` a válasz. A meglévő `/submit` útvonal csak beküld, és továbbra
is elérhető.

## Piszkozat elvetése

A `POST /fansub/manage/releases/{id}/discard` törzse
`{"expectedVersion": 1}`, válasza `{id,version}`. Az aktuális piszkozat
verzióját atomi módon ellenőrzi, beküldött piszkozat esetén is. Elavult
verziónál `409`, hiányzó kiadásnál `404` érkezik. A korábbi beküldés elavultként
megmarad az elbírálási előzményekben, de nem bírálható el és nem használható
közzétételhez.

Ha van korábban közzétett kiadás, az eredeti oldalaival és archívumával
nyilvános marad. A kezelőfelületen a közzétett kiadás az új párhuzamossági
verzióval jelenik meg; az új piszkozat ebből indul. Egyébként az elvetett
piszkozat eltűnik a kezelésből, és azonos részen és nyelven új piszkozat
hozható létre. Az elvetés nem törli véglegesen az előzményeket és fájlokat.

## Életciklus és párhuzamosság

A `GET /fansub/manage/releases/{id}/lifecycle` válasza a jelenlegi
`{version,isDeleted,lifecycleToken}` megfigyelés. Az értékeket együtt kell
felhasználni az életciklus-módosító kérésekhez:

| Metódus és útvonal | Jogosultság | Szerződés |
| --- | --- | --- |
| `POST /fansub/manage/releases/{id}/delete/observed` | `FanSubTranslationManagement.Delete` | `{expectedVersion,expectedLifecycleToken}` |
| `POST /fansub/manage/releases/{id}/restore/observed` | `RawDatabase.Manage` | `{expectedVersion,expectedLifecycleToken}` |
| `POST /fansub/manage/releases/{id}/hard/delete/observed` | `RawDatabase.Manage` | `{expectedVersion,expectedLifecycleToken}` |
| `GET /fansub/manage/release-credits/{id}/lifecycle` | `FanSubTranslationManagement.Write` | Visszaadja a kredit jelenlegi megfigyelését. |
| `POST /fansub/manage/release-credits/{id}/delete/observed` | `FanSubTranslationManagement.Write` | `{expectedVersion,expectedLifecycleToken}` |

Az elavult verziójú vagy életciklus-tokenű módosítás `409` választ ad.
A régi, csak azonosítót használó életciklus-végpontok kompatibilitás miatt
megmaradnak, de nem védenek a törlés-visszaállítás-törlés ABA-helyzettől.

## Kezelői kiadáslista

A `GET /fansub/manage/releases?page=1&pageSize=20` lapozott kiadáslistát ad
vissza. Az opcionális `workUnitId` és `locale` szűrők szűkítik a listát;
`deleted=true` esetén a törölt kiadások jelennek meg, ehhez
`RawDatabase.Manage` jogosultság szükséges. Minden listaelem tartalmazza az
`id`, `version`, `isDeleted` és `lifecycleToken` mezőket a kiadás és a
műegység címkéi mellett. Az életciklus-token a kiadás verziójával együtt,
szerializálható pillanatképben olvasható, és a fenti megfigyelt törlési,
visszaállítási és végleges törlési végpontokhoz szükséges. Aktív beküldéssel
rendelkező kiadás logikailag nem törölhető.

## Kiadáscsapatok és ellenőrzőlista

| Metódus és útvonal | Szerződés |
| --- | --- |
| `GET /fansub/manage/releases/{releaseId}/teams?releaseVersion=1&page=1&pageSize=20` | A pontos kiadásverzióhoz tartozó csapattagságok lapját adja vissza. |
| `POST /fansub/manage/releases/{releaseId}/teams` | Törzs: `{teamId,releaseVersion,teamVersion}`. Hozzáadja az aktív csapatprofil kiválasztott verzióját; `201` választ és `{id,version}` értéket ad. |
| `POST /fansub/manage/releases/{releaseId}/teams/{membershipId}/delete` | Törzs: `{releaseVersion,expectedVersion}`. Csak az adott kiadásverzióhoz tartozó tagság pontos verzióját távolítja el; `204` választ ad. |
| `GET /fansub/manage/releases/{releaseId}/checklist-items?releaseVersion=1&page=1&pageSize=20` | A pontos kiadásverzió `{items,progress,isSubmitted,canPublishImmediately}` adatait adja vissza. Üres ellenőrzőlistánál a `progress` értéke `null`; az `isSubmitted` jelzi, hogy a verziót beküldték elbírálásra, ezért zárolt. |
| `POST /fansub/manage/releases/{releaseId}/checklist-items` | Törzs: `{releaseVersion,text,locale,completed}`. Elemet ad az aktuális piszkozathoz; `201` választ és `{id,version}` értéket ad. |
| `POST /fansub/manage/releases/{releaseId}/checklist-items/{itemId}` | Törzs: `{releaseVersion,text,locale,completed,expectedVersion}`. Csak akkor hoz létre új elemverziót, ha az elem és a kiadás verziója is aktuális. |
| `POST /fansub/manage/releases/{releaseId}/checklist-items/{itemId}/delete` | Törzs: `{releaseVersion,expectedVersion}`. Csak akkor törli logikailag a pontos elemverziót, ha a megfelelő kiadáspiszkozat módosítható; `204` választ ad. |
| `POST /fansub/manage/releases/{releaseId}/submit` | Törzs: `{submitterTeamId,releaseVersion}`. A beküldő személyazonossága a bejelentkezett munkamenetből származik, a kliens nem adhatja meg. |

Beküldés után vagy ha a kiadás már nem az aktuális piszkozat, az ellenőrzőlista
és a tagság nem módosítható. A frissítés és törlés szerializálható tranzakción
belül ellenőrzi a kiadás és gyermekrekord pontos azonosítóját/verzióját.
Ellenőrzőlista-elem nem helyezhető át másik kiadásra vagy verzióra. Elavult
verzió esetén `409`, hiányzó vagy eltérő útvonal-erőforrás esetén `404` érkezik.

A csapatok, az ellenőrzőlista és a
`GET /fansub/manage/releases/{releaseId}/credits` lista opcionális `search`
paramétert fogad (legfeljebb 100 karakter). A keresés kis- és nagybetűtől
függetlenül a csapat nevére vagy rövid kódjára, az ellenőrzőlista szövegére,
illetve a közreműködő nevére vagy feladatára illeszkedik. Az ellenőrzőlista
`completed=true|false`, a közreműködők `scope=0|1|2|3` szűrőt is elfogadnak;
ezek rendre a szellemi tulajdont, művet, műegységet és kiadást jelölik.
Érvénytelen szűrő esetén `400` érkezik. A szűrés lapozás előtt történik,
és csak a lista összesített számát érinti: az ellenőrzőlista előrehaladása a
teljes kiadásverzióra vonatkozik. Szűrők nélkül a korábbi működés megmarad.

## Oldalrendezés párhuzamossága

A régi rendezési végpont változatlanul támogatott:

`POST /fansub/manage/releases/{releaseId}/pages/reorder`

```json
{
  "releaseVersion": 1,
  "pageIds": ["page-guid-2", "page-guid-1"]
}
```

Ellenőrzi a pontos kiadásverziót, és minden aktív oldalazonosítót pontosan
egyszer követel meg, de nem észleli az elavult oldalverziókat. A meglévő
kliensek tovább használhatják ezt a szerződést.

Az új szerkesztők az atomi verzióellenőrzést végző végpontot használják:

`POST /fansub/manage/releases/{releaseId}/pages/reorder/versioned`

```json
{
  "releaseVersion": 1,
  "pages": [
    { "id": "page-guid-1", "expectedVersion": 2 },
    { "id": "page-guid-2", "expectedVersion": 1 }
  ]
}
```

A `pages` lista a piszkozat minden aktív oldalát pontosan egyszer, a szerkesztő
által látott verzióval együtt tartalmazza. A szerver egyetlen szerializálható
tranzakcióban ellenőrzi a kiadásverziót, az oldal-tagságot és minden
oldalverziót, mielőtt pozíciót módosít. Elavult oldal esetén `409` érkezik, a
kérés részleges alkalmazása nélkül.

A `POST /fansub/manage/releases/{releaseId}/pages/{pageId}/delete` végpont
`FanSubTranslationManagement.Delete` jogosultsággal továbbra is támogatja a
`{"releaseVersion":1}` törzset. A kiadásverziót ellenőrzi, de a megfigyelt
oldalverziót nem.

Az új szerkesztők a
`POST /fansub/manage/releases/{releaseId}/pages/{pageId}/delete/versioned`
végpontot használhatják ugyanazzal a jogosultsággal és
`{"releaseVersion":1,"expectedPageVersion":2}` törzzsel. Mindkét verziót
atomikusan ellenőrzi; elavult oldalverzió esetén `409` érkezik. A
visszaállítás törzse és jogosultsága változatlan.

Az ABA-helyzetek kivédésére a kezelt oldal-lista `lifecycleToken` értéket is
ad. A
`GET /fansub/manage/releases/{releaseId}/pages?releaseVersion=1&deleted=true`
útvonal a törölt oldalakat listázza, és `RawDatabase.Manage` jogosultságot
igényel. A `{releaseVersion,expectedPageVersion,expectedLifecycleToken}`
adatokkal használhatók az új `/delete/observed`, `/restore/observed` és
`/hard/delete/observed` végpontok. A törléshez továbbra is
`FanSubTranslationManagement.Delete`, a visszaállításhoz és végleges
törléshez `RawDatabase.Manage` szükséges. Az elavult megfigyelés `409`
választ ad. A régi oldal-életciklus útvonalak kompatibilisek maradnak, de az
ABA-helyzet ellen nem védenek.

A piszkozat kézbesítési elemeinek listája szintén tartalmaz `lifecycleToken`
értéket; a `deleted=true` lekérdezéshez `RawDatabase.Manage` jogosultság kell.
Az új
`/deliveries/{itemId}/delete/observed` végpont
`{releaseVersion,expectedVersion,expectedLifecycleToken}` törzset és
`FanSubTranslationManagement.Delete` jogosultságot igényel. A
`/deliveries/{itemId}/restore/observed` végpont ugyanezt a törzset és
`RawDatabase.Manage` jogosultságot igényel. A
`/deliveries/{itemId}/hard/delete/observed` végpont
`{expectedVersion,expectedLifecycleToken}` törzset és `RawDatabase.Manage`
jogosultságot igényel. A törlés, a visszaállítás és a végleges törlés a kiadás
és az elem állapotával együtt, atomikusan ellenőrzi a tokent; a végleges törlés
megtartja a meglévő, hatókörhöz kötött fájltakarítást. A visszaállítás csak az
aktuális, nem befagyasztott piszkozatban engedélyezett, és ellenőrzi, hogy a
kézbesítési fájl továbbra is a kiadás hatókörében található.

## Oldal- és kézbesítési fájlok

| Metódus és útvonal | Szerződés |
| --- | --- |
| `GET /fansub/manage/releases/{releaseId}/pages?releaseVersion=1` | `{pages}` választ ad. Minden oldal mezői: `id`, `version`, `releaseId`, `releaseVersion`, `imageId`, `fileName`, `position` és `lifecycleToken`. A törölt oldalak listázásához `deleted=true` kell; ehhez `RawDatabase.Manage` jogosultság szükséges. |
| `POST /fansub/teams/{teamId}/releases/{releaseId}/pages?releaseVersion=1&fileName=page.jpg` | Egy képet tölt fel a nyers kérés-törzsben. `201` választ és `{id,version,imageId,fileName,position}` értéket ad. Nem támogatott képadat esetén `415`, túl nagy kép esetén `413` és `{maxBytes}` érkezik. |
| `POST /fansub/teams/{teamId}/releases/{releaseId}/pages/import?releaseVersion=1` | Kizárólag képeket tartalmazó ZIP-et importál a nyers kérés-törzsből. A könyvtárbejegyzéseket figyelmen kívül hagyja; minden fájlbejegyzésnek támogatott képnek kell lennie. Csak üres aktuális piszkozatba importálható. `201` választ és az oldallista alakú `{pages}` értéket ad. Hibás archívum esetén `400`, nem támogatott archívum/kép esetén `415`, a méret- vagy darabszámkorlát túllépésekor `413` és `{maxArchiveBytes,maxExpandedBytes,maxPageBytes,maxPages}` érkezik. |
| `POST /fansub/manage/releases/{releaseId}/deliveries/links` | Törzs: `{releaseVersion,teamId,name,address}`. HTTP(S)- vagy magnet-hivatkozást ad hozzá; a `name` legfeljebb 200, az `address` legfeljebb 2048 karakter lehet. `201` választ és `{id,version}` értéket ad. |
| `POST /fansub/teams/{teamId}/releases/{releaseId}/deliveries/files?releaseVersion=1&fileName=archive.zip` | Fájlt tölt fel a nyers kérés-törzsben. `201` választ és `{id,version}` értéket ad. Túl nagy tartalom esetén `413` és `{maxBytes}` érkezik. |
| `GET /fansub/manage/releases/{releaseId}/deliveries?releaseVersion=1` | `{items,release}` választ ad. A piszkozat elemei tartalmazzák az `id`, `version`, numerikus `kind` (`0` fájl, `1` webes hivatkozás, `2` magnet), `name`, nullable `address`, nullable `downloadUrl` és `lifecycleToken` mezőket; a `release` értéke `null`. Törölt elemek listázásához `deleted=true` kell; ehhez `RawDatabase.Manage` jogosultság szükséges. |
| `GET /fansub/reader/releases/{releaseId}/deliveries` | Ugyanezt a `{items,release}` burkot adja vissza a legutóbbi nyilvános kiadáshoz. A `release` tartalmazza a kiadás listanézetét; a fájloknak `downloadUrl`, a hivatkozásoknak `address` mezőjük van. |
| `GET /fansub/moderation/release-submissions/{submissionId}/deliveries` | Ugyanezt a burkot adja vissza a pontos beküldött kiadásverzióhoz; `release` értéke `null`. |
| `GET /fansub/manage/releases/{releaseId}/deliveries/{itemId}/file?releaseVersion=1` | Letölti a fájlt az aktuális piszkozatból. `FanSubTranslationManagement.Write` jogosultság kell; hiányzó vagy nem fájl típusú elem esetén `404` érkezik. |
| `GET /fansub/reader/releases/{releaseId}/deliveries/{itemId}/file` | Fájlt tölt le a legutóbb közzétett kiadásból. `FanSubTranslationManagement.Read` jogosultság kell. |
| `GET /fansub/moderation/release-submissions/{submissionId}/deliveries/{itemId}/file` | Fájlt tölt le a pontosan beküldött verzióból. A kiadásbeküldés elbírálói jogosultság szükséges. |

Az oldal feltöltéséhez/importjához és a kézbesítési fájl feltöltéséhez is
`FanSubTranslationManagement.Write` jogosultság kell; az útvonal csapatazonosítója
határozza meg a csapathoz kötött jogosultság-ellenőrzést. A fájlletöltések
`application/octet-stream` tartalomtípust használnak. A hivatkozások a
kézbesítési listában jelennek meg, fájlletöltési útvonaluk nincs. Minden
fájlírás betartja a konfigurált bájt-, dekódolt képpont-, archívumkibontási és
oldaldarabszám-korlátokat; a szerverkorlátokat a `413` válaszok tartalmazzák.

## Szerkesztői keresés

| Metódus és útvonal | Szerződés |
| --- | --- |
| `GET /fansub/translation/work-units?search=episode&page=1&pageSize=20` | Aktív munkákhoz és IP-khez tartozó aktív egységeket adja vissza. A legfeljebb 100 karakteres keresés az egység, a mű vagy az IP nevében keres. |
| `GET /fansub/translation/teams?search=example&page=1&pageSize=20` | Aktív csapatválasztási elemeket ad vissza `{id,version,fullName,shortCode}` formában. A keresés legfeljebb 100 karakter lehet. |
| `GET /fansub/translation/accounts?query=alex` | 2–100 karakteres keresést igényel. Legfeljebb 20, emberi felhasználói fiókhoz tartozó `{id,label}` elemet ad vissza, nyilvános megjelenített névre keresve. |

A fiókcímkék a meglévő nyilvános `megjelenítettNév#tag` formátumot használják.
A keresés nem ad vissza e-mail-címet, profilképet azonosító értéket, szerepkört,
privát profilmezőt vagy szolgáltatásfiók-hitelesítő adatot. A modulfüggetlen
`IModuleUsers` nyilvános címkekeresését használja, nem a PrivateMessage vagy
felhasználó-kezelő szolgáltatásokat. A fiókazonosító opcionális kreditkapcsolat;
az editor kreditmódosításkor ezen a végponton kérje le.

A `src/FanSub/Behind.FanSub.WebApi/FanSubReleaseEditor.http` fájl minden
végponthoz tartalmaz mintakérést.

## Kompatibilitás

Az egzakt verziót ellenőrző oldalrendezési és oldaltörlési útvonalak új
végpontok; a régi végpontok korábbi törzsükkel továbbra is működnek, a korábbi
oldalszintű utolsó írás győz szemantikával. A megosztott
felhasználóprofil-kereső interfész egy új metódust kapott. Adatbázis-migrációra
vagy tárolt adatok módosítására nincs szükség.
