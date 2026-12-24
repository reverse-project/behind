# FanSub katalóguskiadások HTTP API 1.0.0

Állapot: aktuális. A FanSub modul telepítése és engedélyezése esetén érhető el.

A `GET /fansub/catalog/intellectual-properties/{id}/releases?page=1&pageSize=10`
útvonal `FanSubTranslationManagement.Read` jogosultságot igényel. Válasza:
`{items:{total,page,pageCount,pageSize,items:[{id,workName,workUnitName,locale}]}}`.
Az azonosító egy kiadásra és a `#/fansub/reader/{id}` olvasóra mutat. Az
oldalméret alapértéke 10, legnagyobb értéke 100. A rendezés a mű nevét
kis- és nagybetűtől függetlenül, a mű azonosítóját, az egység nevét kis- és
nagybetűtől függetlenül, az egység azonosítóját, a nyelvet és a kiadás
azonosítóját követi.

A szellemi tulajdonnak aktívnak, korhatár és tartalmi nyelv szerint
nyilvánosan láthatónak kell lennie, különben a válasz 404. Közzétett fordítás
nélkül egy látható tulajdon üres oldalt ad vissza. Kizárólag az aktív kiadások
legutóbbi közzétett változata jelenik meg látható és aktív szellemi
tulajdonnal, művel és egységgel; újabb vázlat nem helyettesíti a közzétett
változatot. A szűrés megelőzi a számlálást és lapozást. A válasz nem
gyorsítótárazható (`Cache-Control: no-store`).
Az opcionális `teamId` paraméter a számlálás és lapozás előtt a pontosan
megadott látható csapat kiadásaira szűkíti az eredményt.

A `GET /fansub/catalog/intellectual-properties/{propertyId}/works/{workId}/contributors`
`FanSubCatalogManagement.Read` jogosultságot igényel, válasza:
`{teams:[{id,name,shortCode}],credits:[{personName,position,accountId?}]}`.
A tulajdonnak és a hozzá tartozó műnek aktívnak és láthatónak kell lennie,
különben a válasz 404. Közzétett kiadás nélküli látható műnél a tömbök üresek.
A csapatok azonosító szerint egyszer szerepelnek, az aktuális látható aktív
nevükkel; a közreműködők pontos név, szerepkör és megadott fiókazonosító
szerint szerepelnek egyszer. Az `accountId` csak a közreműködésnél kifejezetten
megadott fiók esetén jelenik meg. A feltöltési jogosultsági hozzárendelések és a
csapattaglisták nem számítanak közreműködésnek.

Csak a legutóbbi közzétett kiadás pontos változatához tartozó aktív és látható
közreműködések és csapatok szerepelnek. Újabb vázlat nem helyettesíti a
közzétett változatot és maga nem járul hozzá a listához. A teljes tulajdon–mű–
egység–kiadás láncnak meg kell felelnie a törlési, korhatár- és tartalmi nyelvi
szűrésnek; a részt vevő csapatoknak aktívnak kell lenniük. A válasz
`Cache-Control: no-store`.

A JSON-séma: `docs/schemas/fansub-catalog-releases-api-1.0.0.schema.json`;
a közreműködők válaszát a `#/$defs/workContributors` írja le.

## Kompatibilitás

Az új végpont kiegészítő jellegű, a meglévő útvonalakat és tárolt adatokat nem
módosítja; migráció nem szükséges.
