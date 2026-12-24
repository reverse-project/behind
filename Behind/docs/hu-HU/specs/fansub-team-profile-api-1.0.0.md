# FanSub nyilvános csapatprofil API 1.0.0

Állapot: aktuális. Akkor érhető el, ha a FanSub telepítve és engedélyezve van.

A `GET /fansub/catalog/teams/{id}` végpont használatához
`FanSubCatalogManagement.Read` jogosultság szükséges. Egy aktív, látható csapat
nyilvános profilját és megjelent kiadásainak statisztikáit adja vissza:

```json
{
  "id": "00000000-0000-0000-0000-000000000001",
  "name": "Example Team",
  "shortCode": "ET",
  "description": "A team description.",
  "members": [
    { "name": "Alice", "status": "Active", "profileUrl": "#/user/00000000-0000-0000-0000-000000000002" },
    { "name": "Bob", "status": "Inactive", "profileUrl": null }
  ],
  "websiteUrl": null,
  "logoImageUrl": null,
  "releaseCount": 4,
  "workCount": 2,
  "languages": ["en-US", "hu-HU"]
}
```

A csapatnak az aktuális, jóváhagyott profilverziója alapján nyilvánosan
láthatónak kell lennie. A hiányzó, inaktív, törölt vagy nem jóváhagyott profil
`404` választ ad. A tag kötelező `status` mezőjének értéke `Active` vagy
`Inactive`. A tag `profileUrl` mezője csak akkor tartalmazza az
alkalmazáson belüli nyilvános profilhivatkozást, ha az adott névsorbejegyzéshez
az aktuális csapatprofil-verzióban jóváhagyott fiók-hozzárendelés tartozik (az
eltávolításra váró hozzárendelés az eltávolítás jóváhagyásáig aktív marad).
Korábbi profilverzióból származó jóváhagyott hozzárendelés is érvényes marad,
ha a névsorbejegyzés minden köztes verzióban megmaradt és aktív volt; a név
törlése, majd későbbi újbóli felvétele, illetve az inaktív tag újraaktiválása
nem éleszti fel a régi hozzárendelést. Ha egy későbbi profilverzióban ugyanehhez
a taghoz másik fiókot hagynak jóvá, az új hozzárendelés felülírja a régit akkor
is, ha a tag végig szerepelt a névsorban és aktív volt. Más esetben az érték
null. A függőben lévő és elutasított hozzárendelések nem hoznak létre
profilhivatkozást. A `profileUrl` a `#/user/{id}` útvonalban tartalmazza a
fiókazonosítót; külön fiókazonosító-mező nincs. A válasz nem tartalmaz
linkállapotot vagy regisztrációs munkafolyamat-adatot. A `websiteUrl` és a
`logoImageUrl` értéke lehet null. A logó URL-je kizárólag a csapat aktuális,
látható logóját szolgálja ki.

A darabszámok és a nyelvek a nyilvánosan látható, megjelent kiadásokból
származnak. A piszkozatok, törölt kiadások, rejtett tulajdonosok, nem látható
hozzárendelések és hiányzó rögzített csapatverziók kimaradnak. A `workCount`
az egyedi lefordított művek száma. A nyelvek egyediek és rendezettek. A
tartalomnyelvi, korhatár- és törlési láthatósági szabályok érvényesek. A válasz
nem gyorsítótárazható (`Cache-Control: no-store`).

A visszaadott csapatazonosítóval a
`GET /fansub/catalog/intellectual-properties?teamId={id}` végpont lapozva
listázza a csapatnak tulajdonított, látható kiadással rendelkező nyilvános
katalógusbejegyzéseket. A JSON Schema helye:
`docs/schemas/fansub-team-profile-api-1.0.0.schema.json`.
