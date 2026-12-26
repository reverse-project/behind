# Behind Core Tools

A Behind Core Tools egy parancssori alkalmazás, amellyel indítási és adatvédelmi konfiguráció hozható létre, TOTP titkok kezelhetők, valamint kiadási jegyzetek generálhatók. A projekt a [`src/Core/Behind.Core.Tools`](../../../../src/Core/Behind.Core.Tools) mappában található. A modulokat tartalmazó gazdagép parancssori alkalmazása a [`src/Web/Behind.Web.Tools`](../../../../src/Web/Behind.Web.Tools); a konténerképét a `tools/publish-core-tools-container.sh` teszi közzé.

## Futtatás a repositoryból

Az eszköz .NET 11-et használ. A repository gyökeréből a `dotnet run` paranccsal futtatható:

```bash
dotnet run --project Behind/src/Core/Behind.Core.Tools -- --help
```

A `--` választja el a `dotnet run` kapcsolóit a `behind-core` parancsnak átadott argumentumoktól. Ha nem ad meg parancsot, az eszköz megjeleníti a súgót.

## Parancsok

### Indítási konfiguráció

Indítási konfigurációs fájlok, adatvédelmi tanúsítvány és kulcsok létrehozása a modulokat tartalmazó gazdagéppel:

```bash
dotnet run --project Behind/src/Web/Behind.Web.Tools -- startup create
```

Webhely telepítéséhez használja a saját eszközprojektjét, hogy a generált modulkapcsolók és konfigurációk megfeleljenek a webhelynek:

```bash
dotnet run --project Behind/src/Sites/Behind.Sites.FSE.Tools -- startup create
dotnet run --project Behind/src/Sites/Behind.Sites.RPDotHu.Tools -- startup create
dotnet run --project Behind/src/Sites/Behind.Sites.BehindDotHu.Tools -- startup create
```

Az alapértelmezett adatkönyvtár a `data`, a konfigurációs könyvtár pedig a `.`. A gazdagép az indítási konfiguráció létrehozásához átadja a telepített modulok leíróit. Az opcionális `Backend:Modules:<kulcs>` kapcsolók és a modulkonfigurációs fájlok ezekből a leírókból és mezőikből készülnek. A modulmező szokásos alapértéke továbbra is a Beállítások alapértéke; egy opcionális indítási alapérték-előállító a generáláskor megkapja az adatkönyvtár útvonalát (a Markdown Viewer így adja meg a `docs` és `docs-site` útvonalakat). Ezek a generálási alapértékek nem változtatják meg a meglévő modulkonfigurációs értékeket. Az önálló Core Tools üres modulkatalógust használ, ezért nem generál opcionális modulkapcsolókat vagy modulkonfigurációs fájlokat:

```bash
dotnet run --project Behind/src/Core/Behind.Core.Tools -- startup create
```

A `--help` megmutatja az adat- és konfigurációs könyvtár, a JWT-kibocsátó és -közönség, a webhely nyilvános címe (`--frontend-url`, alapértelmezés: `http://localhost:8080/`), az e-mail-megerősítés, a tanúsítványjelszó bekérése, a meglévő fájlok felülírása és a meglévő konfigurációk `--skip-existing` kapcsolóval történő megtartásának lehetőségeit.

A Helm chart a `--track-generated-backend-configuration` kapcsolóval rögzíti az újonnan generált `database.json` és `caching.json` tartalmát, hogy a megszakított indítás után biztonságosan egyeztesse őket. Ez a kapcsoló nem rögzíti és nem módosítja a meglévő fájlokat.

A BehindDotHu helyi futtatásához hozza létre a konfigurációt, migrálja az adatbázist, majd indítsa el a webhelyet a projekt könyvtárából:

```bash
cd Behind/src/Sites/Behind.Sites.BehindDotHu
dotnet run --project ../Behind.Sites.BehindDotHu.Tools -- startup create --skip-existing --frontend-url http://localhost:5003/
dotnet run --project ../Behind.Sites.BehindDotHu.Database.Migrator
dotnet run --project .
```

A `--skip-existing` megtartja a meglévő `Frontend:Url` értéket; annak módosításához szerkessze a `frontend.json` fájlt. A webhely címe és alapértelmezett nyelve a `frontend.json` fájlban vagy a Beállítások között módosítható. A régi minták csak a megjelenés alapjául szolgálnak: a tartalmat, menüket, elrendezéseket és hozzáférési jogosultságokat az alkalmazásban lehet kezelni, importálás nem történik. A FanSub-katalógus és a kiadásokat megjelenítő widgetek használatához bejelentkezés és a megfelelő olvasási jogosultság szükséges.

Mentett elrendezés hiányában a BehindDotHu kezdőlapja FanSub-katalógusfejlécet, friss katalóguskiadásokat, híreket, navigációt és csevegést jelenít meg. Az elrendezés a kezelőfelületen szerkeszthető és menthető; a meglévő mentett elrendezések nem íródnak felül.

A konfigurációs fájlokat és a tanúsítványt az eszköz közvetlenül írja, a meglévő fájlokat felülíró `--force` esetén is, így a fájlok bind csatolásai megmaradnak. Az írás nem atomi; kényszerített újrageneráláskor állítsa le az olvasókat, írási hiba után pedig futtassa újra a parancsot. Ha egy elvárt fájl helyén könyvtár található, tartalmának ellenőrzése után helyezze azt át.

### Adatbázis-migrátor modul

Az opcionális `database-migrator` modul biztosítja az Adminisztráció > Adatbázis-migrátor felületet, és `RawDatabase.Manage` jogosultságot igényel. A `databasemigrator.json` beállításai elnevezett forrás- és célkapcsolatokat, egymástól független SQLite/PostgreSQL szolgáltatótípusokat választanak, növekményes másolást kapcsolhatnak be, valamint kizárható migrációs előzményeket és táblákat sorolhatnak fel. A kizárások kifejezettek, és egyik sem következik a másikból. A teljes másolás lecseréli a cél sorait; a növekményes futások mentik a táblák ellenőrzőpontját, és a leképezés sorszámoszlopának változásakor vissza kell állítani a megfelelő ellenőrzőpontot. A növekményes másolás csak az ellenőrzőpontnál nagyobb sorszámú sorokat szúrja be; a meglévő sorok módosításait és törléseit nem viszi át, a később beszúrt, ellenőrzőponttal egyenlő vagy annál kisebb értékű sorokat pedig kihagyja. Csak az `IncrementalMappings` listában szereplő táblák másolódnak növekményesen, ezért minden másolandó táblához külön leképezést kell megadni. Növekvő egészértékű sorszámoszlopot használjon.

A modul állapot-, indítás- és megszakítási végpontokat tesz elérhetővé; az ütemező is meghívhatja a `database-migrator.incremental` műveletet. A művelet nem hajt végre másolást, ha a modul letiltott, vagy ha már fut egy másik migráció. A modul felülete és ütemezett művelete nem helyettesíti a szolgáltató migrátorát: az adatok másolása előtt futtassuk az alkalmazás adatbázis-migrátor konténerét vagy projektjét az EF-sémák összehangolásához.

Bármely olyan Tools gazdagép elindíthatja ezt az ütemezett, növekményes műveletet, amely az `AddTools` metódusnak átadja a `ModuleCatalog` példányát; a szolgáltatóspecifikus kontextusokat a modulok leíróiból deríti fel. Az alábbi példa a modulokat tartalmazó Web Tools gazdagépet a repository gyökeréből futtatja, és az ott, a fenti `startup create` paranccsal létrehozott konfigurációt használja. Futtatás előtt adjon meg egy érvényes PostgreSQL-kapcsolati karakterláncot a `database.json` fájl `ConnectionStrings:PostgresConnection` bejegyzésében:

```bash
dotnet run --project Behind/src/Web/Behind.Web.Tools -- database-migrator \
  --source DefaultConnection --source-provider Sqlite \
  --target PostgresConnection --target-provider Postgres \
  --config-directory .
```

A `--source` és `--target` a `ConnectionStrings` szakasz bejegyzéseinek kulcsai; nyers kapcsolati karakterlánc megadásához használja a megfelelő `--source-connection-string` vagy `--target-connection-string` kapcsolót. Mindkét szolgáltatót meg kell adni; értéke `Sqlite` vagy `Postgres` lehet. A parancs növekményes másolást végez, ezért a `databasemigrator.json` fájlban engedélyezni kell a növekményes másolást, és minden másolandó táblához meg kell adni egy leképezést (a táblát és a növekvő egészértékű sorszámoszlopot). A leképezés nélküli táblák növekményes másolása nem történik meg. A konfigurációs könyvtárnak tartalmaznia kell a `database.json`, `backend.json` és `email.json` fájlokat. Lehetőség szerint a konfigurációban tárolja a kapcsolati karakterláncokat: a parancssorban megadott értékek megjelenhetnek a shell előzményeiben vagy a folyamatlistákban. A parancs a `--config-directory` könyvtárból (alapértelmezés szerint az aktuális könyvtárból) tölti be az alkalmazás konfigurációs fájljait.

### Adatvédelmi tanúsítvány

Adatvédelmi tanúsítvány és a hozzá tartozó `security.json` konfiguráció létrehozása:

```bash
dotnet run --project Behind/src/Core/Behind.Core.Tools -- dataprotection create
```

Az alapértelmezett fájlnevek és útvonalak: `dataprotection.pfx`, `DataProtection-Keys` és `security.json`. A `--help` megmutatja az egyéni útvonalak, a tanúsítványjelszó bekérése és a meglévő fájlok felülírása kapcsolóit.

### TOTP titkok

TOTP titok és hitelesítőalkalmazás-URI generálása (az alapértelmezett titokméret 20 bájt):

```bash
dotnet run --project Behind/src/Core/Behind.Core.Tools -- secret generate --type totp
```

Hitelesítőalkalmazás-URI kiírása meglévő TOTP titokhoz:

```bash
<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:8c7ed70ebb3b9495961fccd784b5d56b2e4614a31045352f01e9f9ce7a2ace72 -->

dotnet run --project Behind/src/Core/Behind.Core.Tools -- secret uri --account admin

<!-- /coderabbit-ai-generated:v1 -->
```

Az `--account` alapértelmezett értéke `admin`. A kimenet tartalmaz egy `security.json` konfigurációhoz használható értéket és a hitelesítőalkalmazáshoz hozzáadható teljes URI-t.

### Kiadási jegyzetek

Markdown kiadási jegyzetek generálása a változásnaplóból:

```bash
dotnet run --project Behind/src/Core/Behind.Core.Tools -- release-notes
```

Alapértelmezés szerint a parancs a repository változásnaplójának első (legújabb) kiadását választja ki. A `--version` és `--changelog` kapcsolóval másik verzió vagy változásnapló-fájl választható:

```bash
dotnet run --project Behind/src/Core/Behind.Core.Tools -- release-notes --version 1.0.0 --changelog path/to/changelog.json
```

A generált Markdown a szabványos kimenetre kerül.
