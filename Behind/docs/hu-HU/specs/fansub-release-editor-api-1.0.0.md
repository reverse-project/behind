# FanSub kiadás-szerkesztő API 1.0.0

Állapot: aktuális. Az alábbi végpontokhoz bejelentkezett felhasználó és
`FanSubTranslationManagement.Write` jogosultság szükséges. A szerkesztő
adatainak felderítéséhez nincs szükség FanSub katalógus-/csapatkezelési,
PrivateMessage vagy Users jogosultságra.
A piszkozat elvetéséhez ezen felül `FanSubTranslationManagement.Delete`
jogosultság is szükséges. A meglévő piszkozatoldal-törlési végponthoz külön
ez a törlési jogosultság kell.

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

## Kiadáscsapatok és ellenőrzőlista

| Metódus és útvonal | Szerződés |
| --- | --- |
| `GET /fansub/manage/releases/{releaseId}/teams?releaseVersion=1&page=1&pageSize=20` | A pontos kiadásverzióhoz tartozó csapattagságok lapját adja vissza. |
| `POST /fansub/manage/releases/{releaseId}/teams` | Törzs: `{teamId,releaseVersion,teamVersion}`. Hozzáadja az aktív csapatprofil kiválasztott verzióját; `201` választ és `{id,version}` értéket ad. |
| `POST /fansub/manage/releases/{releaseId}/teams/{membershipId}/delete` | Törzs: `{releaseVersion,expectedVersion}`. Csak az adott kiadásverzióhoz tartozó tagság pontos verzióját távolítja el; `204` választ ad. |
| `GET /fansub/manage/releases/{releaseId}/checklist-items?releaseVersion=1&page=1&pageSize=20` | A pontos kiadásverzió `{items,progress,isSubmitted}` adatait adja vissza. Üres ellenőrzőlistánál a `progress` értéke `null`; az `isSubmitted` jelzi, hogy a verziót beküldték elbírálásra, ezért zárolt. |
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
