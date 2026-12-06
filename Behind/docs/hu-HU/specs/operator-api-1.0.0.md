# Operator gráf API 1.0.0

A [séma](../../schemas/operator-api-1.0.0.schema.json) az Operator HTTP-szerződését írja le. Futtassa a webes adatbázis-migrátort a Core verziókezelő migrációival.

## Feltöltőoldalak

* A `GET /operator/upload-sites` `OperatorUploads.Read` jogosultságot igényel,
  és a beállított oldalakat `[{id,name}]` alakban adja. A válasz nem tárolható
  gyorsítótárban.
* A `POST /operator/upload-sites/{id}/runs` hitelesített felhasználót,
  `OperatorUploads.Read` és `OperatorUploads.Write` jogosultságot igényel.
  `multipart/form-data` törzsben egy vagy több `files` részt fogad fájlnévvel
  és tartalomtípussal, valamint legfeljebb egy `inputs` részt, amely a típusos
  gráfbemenetek JSON-objektuma. Ismeretlen rész, ismételt `inputs` vagy külön
  megadott fájlbemenet nem megengedett. A válasz a meglévő futtatási válasz,
  nem tartalmaz bemenetet vagy fájltartalmat.
* Egy köteg pontosan egy futást hoz létre. A fájlbemenet a fájl-UUID-k rendezett
  `textList` listája a részek sorrendjében. A fájlok a gyökérfutás VFS-köréhez
  tartoznak. A fájlmetaadatok és a védett kezdeti futás együtt véglegesülnek
  végrehajtás előtt; a visszagörgetés után maradó fizikai fájlokat az ütemezett
  VFS-takarítás távolítja el. A futástár nem titkosítja a fájlok tartalmát.
* A beállított szolgáltatásfelhasználónak aktívnak kell lennie, `Operator.Write`
  és az összes gráfképesség jogosultsága szükséges. A konfigurációt és a
  felhasználói jogosultságokat a törzs beolvasása után, a képességek
  jogosultságát végrehajtás közben is újra ellenőrzi.
* Hibás multipart vagy bemenet esetén 400, túl nagy kérés/fájl/köteg vagy túl
  sok fájl esetén 413, hibás médiatípusra 415, nem elérhető konfigurációra vagy
  szolgáltatásjogosultságra 503, váratlan végrehajtási vagy mentési hibára 500
  a válasz. Hiányzó oldal esetén 404. A feltöltés nem MCP-eszköz.

Az `OperatorUpload` az `operator.json` fájlban állítható be. A pozitív korlátok:
`MaximumFileBytes` (10485760), `MaximumBatchBytes` (52428800),
`MaximumFilesPerBatch` (100), `MaximumRequestOverheadBytes` (1048576) és
`MaximumBoundaryCharacters` (128). A fájlok számát az
`OperatorExecution:MaximumListItems` is korlátozza. A `Sites` minden eleme
egyedi, nem üres UUID `Id`, nem üres `Name`, gráf UUID `GraphId`, pozitív
rögzített `GraphVersion`, szolgáltatásfelhasználó UUID `ServiceUserId` és
`textList` gráfbemenet nevét tartalmazó `FileInput` mezőkből áll. Az
alapértelmezett lista üres. A `Configuration.Read` és `Configuration.Manage`
jogosultságú adminisztrátor a **Beállítások > operator.json** alatt
szerkesztheti a korlátokat és az oldalak tömbjét. Objektumok hozzáadásához
váltson a `Sites` mező JSON-szerkesztésére. A hibás azonosítók, ismétlődő
oldalak, ismeretlen mezők és nem pozitív korlátok nem menthetők; csak olvasható
konfiguráció nem módosítható. A fájlmódosításokat az újratöltő konfigurációs
szolgáltató is átveszi.

Például az azonosítókat és a gráfbemenet nevét az adott telepítés értékeire
cserélve:

```json
{
  "OperatorUpload": {
    "Sites": [
      {
        "Id": "11111111-1111-4111-8111-111111111111",
        "Name": "Beérkező fájlok",
        "GraphId": "22222222-2222-4222-8222-222222222222",
        "GraphVersion": 1,
        "ServiceUserId": "33333333-3333-4333-8333-333333333333",
        "FileInput": "files"
      }
    ]
  }
}
```

A szakaszt a meglévő fájlba kell illeszteni; a kihagyott korlátok alapértéket
kapnak.

Az opcionális Operator modul `Backend:Modules:operator` kapcsolója adatok
törlése nélkül tiltja az útvonalakat. A gráf- és képességolvasások és az
ellenőrzési válaszok nem gyorsítótárazhatók.

* `GET /operator/graphs`: `Operator.Read` szükséges; a nem törölt gráftérképek
  legújabb verzióit lapozza. A `deleted=true`-hoz `RawDatabase.Manage` is kell.
* `GET /operator/graphs/{id}`: `Operator.Read` mellett a legújabb nem törölt
  gráftérkép-verziót adja, amely nem feltétlenül az aktív. A válasz
  `OperatorGraphMapDocument`.
* `GET /operator/graphs/{id}/versions`: `Operator.Read` mellett
  `{id,latestVersion,activeVersion,versions}` választ ad; a verzióelemek
  `{id,version,name}` alakúak, a legújabb elöl áll.
* `GET /operator/graphs/{id}/versions/{version}`: `Operator.Read` mellett a
  pontosan megadott mentett gráftérképet adja.
* `POST /operator/graphs/{id}/versions/{version}/activate`: `Operator.Write`
  mellett egy létező, nem törölt verziót aktivál, és `{id,version}` választ ad.
  Érvénytelen verzióra 400, hiányzó vagy törölt gráfra/verzióra 404,
  párhuzamos ütközésre 409 a válasz.
* `POST /operator/graph-maps`: `Operator.Write` mellett
  `{expectedVersion,document,entities}` törzset fogad; az `entities` az új,
  hivatkozott entitásdokumentumokat tartalmazza (vagy üres), a dokumentum az
  [operator-graph-map 1.0.0](../../schemas/operator-graph-map-1.0.0.schema.json)
  sémát követi. Új gráfnál a várt verzió nulla és a dokumentum verziója 1; frissítésnél a legutóbb
  megfigyelt verzió és a következő verzió szükséges. Sikeres válasz
  `{id,version}`; ütközéskor 409, hiányzó/törölt elemnél 404. A rögzített
  gyermekverziók és az új entitások mentése atomikus. A mentés piszkozat lehet.
* `POST /operator/graph-maps/validate`: `Operator.Write` mellett `{document,entities}` törzset fogad a nem mentett [graph map 1.0.0](./operator-graph-map-1.0.0.md) dokumentummal és új entitásaival. A válasz HTTP 200 és `{valid,errors}`; hibás JSON vagy sémasértés esetén 400. Az aktív entitásverziókat és a pontos rögzített gyermekgráfokat serializable pillanatképből oldja fel. Hiányzó, törölt vagy hibás típusú entitás, hiányzó gyermek, ciklus, nem elérhető képesség vagy elégtelen jogosultság ellenőrzési hibát okoz. A törölt, rögzített gyermekek megőrzött pillanatképei továbbra is használhatók. Nem ment és nem futtat; `Cache-Control: no-store` választ ad. Az ellenőrzés nem garantálja a későbbi futást.
* `GET /operator/capabilities`: `Operator.Read` mellett a regisztrált, elérhető,
  engedélyezett modulhoz és jogosultságokhoz tartozó webes végrehajtókat adja.
* `POST /operator/graphs/{id}/versions/{version}/runs`: hitelesített
  felhasználót, `Operator.Write` engedélyt, aktív modult és a képességekhez
  szükséges jogosultságokat kíván. A törzs `{inputs:{...}}`, típusos Operator
  értékekkel. Ismeretlen, ismételt, hiányzó, hibás vagy inkompatibilis bemenet
  elutasított. A pontos gráf és rögzített gyermekei szinkron futnak. A futó
  verzió a mellékhatások előtt, a záró verzió utána kerül mentésre. A válasz
  azonosítókat, állapotokat és diagnosztikai kódokat tartalmaz, bemeneti,
  kimeneti és diagnosztikai részleteket nem. Váratlan vagy mentési hiba esetén
  nem érzékeny HTTP 500 válasz érkezik. Leállás vagy sikertelen záró mentés
  után a futás futó állapotban maradhat; automatikus helyreállítás,
  újrapróbálás és elosztott pontosan egyszeri végrehajtás nem biztosított.
  Az új futási pillanatképekhez a hoszt tanúsítvánnyal védett Data Protection
  beállítása szükséges; hiányában az első mentés a végrehajtás előtt sikertelen.
  Ez az ütemezett futtatásra is vonatkozik. Lásd a
  [futástárolást](./operator-run-storage-1.0.0.md).
* `POST /operator/graphs/{id}/delete`: `Operator.Delete`; a `restore` és
  `hard/delete` végződésekhez `RawDatabase.Manage` szükséges. Siker 204,
  hiányzó életciklusállapot 404, hivatkozott gráf végleges törlése 409.

Aktív mutató nélküli gráfoknál a legújabb verzió implicit aktív. Kifejezett
aktiválás után az új mentések aktiválásig piszkozatok. A törlés elrejti a
verziókat, a visszaállítás megőrzi a mutatót, a végleges törlés eltávolítja.
Algráf vagy ütemezés választásakor az akkori aktív verzió rögzül; későbbi
aktiválás nem módosítja a meglévő hivatkozást vagy ütemezést. A megadott
verziójú futtatás is rögzített marad.

A tárolt verziók és a gráfolvasások kizárólag gráftérképeket használnak. A
korábbi `POST /operator/graphs` mentési és `POST /operator/validate`
gráfcsomag-ellenőrzési útvonal megszűnt. Az `OperatorGraphDocument` belső,
feloldott tartományi csomag marad; az 1.0.0 gráfséma a tartományi és jelentési
gráfokat írja le, nem a tárolt gráfok API-formátumát.
A korábbi gráfcsomagokat és futási pillanatképeket nem migrálja és nem olvassa.
Az új verzió használata előtt állítsa le a régi hosztokat, és törölje a nem
kompatibilis Operator-adatokat.

## Újrahasználható entitások

Az entitás dokumentuma az [operator-entity 1.0.0](./operator-entity-1.0.0.md) sémát követi, amely csomópont-, rögzített érték-, port-, indító- és adatmodell-definíciókat tartalmaz. A csomópont alapértékei és az indító paraméterei típusos Operator értékek. A [gráftérképek](./operator-graph-map-1.0.0.md) ezekre az önálló rekordokra hivatkoznak, és futtatáskor az aktív verzióikat oldják fel. Az adatmodellek adathalmaz-csomópontokban használhatók.

* `GET /operator/entities`: `Operator.Read`, a legújabb verziók lapozott listája; a `deleted=true` emellett `RawDatabase.Manage` jogosultságot igényel.
* `GET /operator/entities/{id}` a legújabb nem törölt verziót adja. A `GET /operator/entities/{id}/versions` válasza `{id,latestVersion,activeVersion,versions}`, legújabb verzióval elöl; a `GET /operator/entities/{id}/versions/{version}` az adott verziót adja. Mindegyikhez `Operator.Read` kell.
* `POST /operator/entities`: `Operator.Write`, törzse `{expectedVersion,document}`. Új entitásnál a várt verzió 0 és az új verzió 1. Frissítéskor az észlelt legújabb verziót és a következő verziót kell megadni. Siker: `{id,version}`; hibás adat 400, hiányzó/törölt elem 404, ütközés 409.
* `POST /operator/entities/{id}/versions/{version}/activate`: `Operator.Write`, kiválaszt egy létező, nem törölt verziót, válasza `{id,version}`. Hibás verzió 400, hiányzó/törölt verzió 404, ütközés 409.
* `POST /operator/entities/{id}/delete`: `Operator.Delete`; a `/restore` és `/hard/delete` műveletekhez `RawDatabase.Manage` szükséges. Siker 204, hiányzó állapot 404. Véglegesen csak törölt entitás távolítható el; 409 a válasz, ha megőrzött gráfverzió, köztük törölt gráf, vagy futás hivatkozik rá. A művelet minden verziót és az aktív verzió kiválasztását is eltávolítja.

Kifejezett választás nélkül a legújabb verzió aktív. Az aktiválás külön tárolódik; a későbbi mentések piszkozatok. A törlés elrejti a verziókat, a visszaállítás megőrzi a választást. Az entitásolvasások nem gyorsítótárazhatók. az útvonalakhoz futtassa az Operator entitás- és a Core verziókezelő migrációit.

## Kapcsolatok és titkok

A `POST /operator/secrets` az `Operator.Write` jogosultsággal
`{name,value,kind,generate,passphrase,owners}` adatból titkosított értéket hoz
létre, és csak `{id,name,version,kind,publicKey,owners}` metaadatot ad
vissza. A lista és az egyedi metaadatok is `Operator.Write` jogosultságot
igényelnek. Az aktív titok kifejezett megjelenítéséhez a
`POST /operator/secrets/{id}/value?version={version}` művelethez `Operator.Read`
és `OperatorFixtureSecrets.Read` szükséges; eltérő aktív verzió esetén 409 a
válasz. A válaszok nem gyorsítótárazhatók. Az RSA érték generálható
(`kind: "rsa"`, `generate: true`) vagy privát kulcsként importálható opcionális
jelszóval. A tulajdonosok `{kind,id}` elemek (`user` vagy `role`); üres lista
minden jogosult felhasználónak hozzáférést ad. Keresésük:
`GET /operator/secrets/owners?search=...`.

A `PUT /operator/secrets/{id}` tulajdonosi hozzáférést és `Operator.Write`
jogosultságot igényel, törzse `{expectedVersion,value,generate,passphrase,owners}`.
Null érték, hamis `generate` és null jelszó esetén csak a tulajdonosok változnak.
A módosítás növeli a titok verzióját; elavult verzióra 409 a válasz. A régi érték
nem marad meg, a verzió független az entitás verziójától, a kapcsolatok
hivatkozásai nem változnak. A gráf futtatójának (ütemezésnél a
szolgáltatásfelhasználónak) hozzá kell férnie a titokhoz. A megjelenítési
jogosultságtól függetlenül a hozzáférhető titkok HTTP-n elküldhetők, ezért az
`Operator.Write` jogosultság csak megbízható felhasználóknak adható.

A kapcsolatokat a `GET /operator/connections` listázza `Operator.Read`
jogosultsággal, a `PUT /operator/connections/{id}` menti `Operator.Write`
jogosultsággal, a `DELETE /operator/connections/{id}` pedig törli
`Operator.Delete` jogosultsággal. Az `ExternalBrowser` esetén mindkét titokazonosító
null, más hitelesítéshez titok szükséges; jelszó csak a `KeyPair` esetén adható meg.
A böngészős hitelesítés az Operator szerverén interaktív.


## Adathalmazrekordok

Futtassa az Operator adatbázis-migrációkat, és állítsa be a tanúsítvánnyal
védett Data Protection rendszert az [adattárolás](./operator-data-storage-1.0.0.md)
leírása szerint. A modul kikapcsolása ezeket az útvonalakat is tiltja. A
válaszok `no-store` jelölésűek.

* A `GET /operator/data-models/{model}/records?page=1&pageSize=10`
  `Operator.Read` engedélyt igényel. A válasz
  `{records:{total,page,pageCount,pageSize,items}}`, az aktív rekordok legújabb
  verzióival (`{id,version,modelVersion}`). A `deleted=true` a törölteket
  listázza, és `RawDatabase.Manage` engedély is szükséges.
* A `GET /operator/data-models/{model}/records/{id}/versions`
  `Operator.Read` engedéllyel `{versions:[{id,version,modelVersion},...]}`
  választ ad csökkenő verziórendben.
* A `GET /operator/data-models/{model}/records/{id}/versions/{version}`
  `Operator.Read` engedéllyel az aktív, pontos verzió
  `{id,version,modelId,modelVersion,values}` adatait adja vissza; az értékek
  típusos Operator értékek.
* A `POST /operator/data-models/{model}/versions/{version}/records`
  `Operator.Write` engedélyt igényel, és `{expectedVersion,expectedKey,values}`
  törzset fogad. Létrehozáshoz a várt verzió 0, a kulcs hiányzik vagy null.
  Módosításhoz a megfigyelt rekordkulcsot és legújabb verziót kell megadni.
  A modellverziónak léteznie kell, a mezőknek és összetett azonosítóknak
  érvényesnek kell lenniük. Sikeres válasz: 200 és `{id,version,changed}`.
  Változatlan értékeknél az eredeti rekord és modellverzió megmarad.
  Azonosítómódosítás frissítésnél ütközés; hozzon létre külön rekordot.
  Megőrzött törölt azonosító nem hozható újra létre. Érvénytelen bemenet 400,
  hiányzó modell 404, párhuzamos vagy azonosítóütközés 409 választ ad.
* A `POST /operator/data-models/{model}/records/{id}/delete` engedélye
  `Operator.Delete`; a `/restore` és `/hard/delete` engedélye
  `RawDatabase.Manage`. Siker: 204; hiányzó állapot: 404; végleges törlés
  csak előzőleg törölt rekordnál lehetséges, különben 409.


## Jelentések

* A `GET /operator/reports?page=1&pageSize=10` `Operator.Read` jogosultságot
  igényel, és `{reports:{total,page,pageCount,pageSize,items}}` választ ad.
  Az elemek a védett gyökérfutások legújabb verzióját, gráfverzióját, nevét,
  állapotát, szakaszát és időpontját azonosítják.
* A `GET /operator/reports/{id}` `Operator.Read` jogosultságot igényel, és
  `{root:{run,graph},children:[{run,graph},...]}` választ ad aktív védett
  gyökérfutásra. A gyermek hatókörök tartalmazzák a gyökér azonosítóját és a
  teljes hívási útvonalat. A gráfokat a futás által rögzített gráf- és
  entitásverziókból állítja össze. Gyermekazonosító vagy nem elérhető gyökér
  esetén 404 a válasz.

A válaszok `no-store` jelölésűek, és érzékeny bemeneteket, kimeneteket, osztályozást és gráfértékeket tartalmazhatnak. Hiányzó vagy olvashatatlan védett adat esetén a kérés meghiúsul. Az `operator.json` opcionális megőrzési beállítása atomikusan törli a lejárt futáscsoportokat; a jelentés olvasása nem töröl adatot.
