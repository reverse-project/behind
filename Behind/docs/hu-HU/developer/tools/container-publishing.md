# Konténerközzétételi szkriptek

A repository [`tools`](../../../../tools) mappájában található szkriptek elkészítik és közzéteszik az alkalmazás konténerképeit. Az alapértelmezett célprefix `ghcr.io/reverse-project/behind`.

## Követelmények

- A projektekhez szükséges .NET SDK (jelenleg .NET 11)
- Podman
- Hozzáférés a célként használt konténerregisztrihez és hitelesítési adatok a `podman login` parancshoz

A projektkönyvtárakban található futásidejű JSON-konfigurációs fájlok a Debug
build kimenetébe bekerülnek, de a Release build kimenetébe, a közzétett
csomagokba és képekbe nem. A buildhez és a közzétételhez nem szükségesek.
A közzétett alkalmazás futtatásakor külön biztosítsa a megfelelő konfigurációt.
A közzététel hibával leáll, ha váratlan JSON-fájlok maradnak a kimeneti
könyvtárban; használjon tiszta könyvtárat, vagy távolítsa el a megmaradt fájlokat.

Az alkalmazások önálló futtatókörnyezettel kerülnek közzétételre, és legalább a
.NET 11.0.1 futtatókörnyezetet igénylik. A
[CVE-2026-128145](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)
biztonsági frissítés után a meglévő képeket újra kell építeni és telepíteni;
a gazdagép futtatókörnyezetének vagy az alapképnek a frissítése önmagában nem
cseréli le a már közzétett alkalmazásba beágyazott futtatókörnyezetet.

## A szkriptek futtatása

Az egyes szkriptek bármely könyvtárból futtathatók:

```bash
cd tools
bash publish-web-container.sh
```

Másik cél használatához adja meg a repository prefixét első argumentumként, például:

```bash
bash publish-web-container.sh registry.example.com/reverse-project/behind
bash publish-all.sh registry.example.com/reverse-project/behind
```

A prefix egy konténerregisztrit és repository-névteret azonosítson, URL-séma és záró perjel nélkül. Konténerképek feltöltését támogató regisztrit használjon; a GitHub konténerregisztrije `ghcr.io`, nem `github.com`.

Az egyes szkriptek a prefixben megadott regisztrire (a porttal együtt) futtatják a `podman login` parancsot, és szükség esetén bekérik a hitelesítési adatokat. A `publish-all.sh` egyszer jelentkezik be, majd további bejelentkezés nélkül, sorban futtatja a konténerközzétételi szkripteket. A Podman szokásos hitelesítési és hitelesítőadat-tárolási lehetőségei használhatók.

Minden szkript naplózza az előrehaladást, Linux x64 és ARM64 képet készít, majd `latest` és a projekt verziójával ellátott címkékkel feltölt egy többarchitektúrás manifestet. Hiba esetén a közzététel azonnal leáll; a helyben létrehozott manifestet lehetőség szerint eltávolítja. Sikertelen feltöltés előtt egyes címkék vagy képek már megjelenhettek, ezeket a szkript nem vonja vissza.

| Szkript | Kép |
|---|---|
| [`publish-core-tools-container.sh`](../../../../tools/publish-core-tools-container.sh) | Core Tools parancssori alkalmazás |
| [`publish-core-database-migrator-container.sh`](../../../../tools/publish-core-database-migrator-container.sh) | Core adatbázis-migrátor |
| [`publish-web-container.sh`](../../../../tools/publish-web-container.sh) | Webalkalmazás |
| [`publish-web-database-migrator-container.sh`](../../../../tools/publish-web-database-migrator-container.sh) | Web adatbázis-migrátor |
| [`publish-web-tools-container.sh`](../../../../tools/publish-web-tools-container.sh) | Web Tools gazdagép (`web-tools`, a Compose és a Helm chart használja) |
| [`publish-sites-fse-container.sh`](../../../../tools/publish-sites-fse-container.sh) | FSE webhely |
| [`publish-sites-fse-database-migrator-container.sh`](../../../../tools/publish-sites-fse-database-migrator-container.sh) | FSE adatbázis-migrátor |
| [`publish-sites-fse-tools-container.sh`](../../../../tools/publish-sites-fse-tools-container.sh) | FSE Tools parancssori alkalmazás |
| [`publish-sites-rpdothu-container.sh`](../../../../tools/publish-sites-rpdothu-container.sh) | RP.hu webhely |
| [`publish-sites-rpdothu-database-migrator-container.sh`](../../../../tools/publish-sites-rpdothu-database-migrator-container.sh) | RP.hu adatbázis-migrátor |
| [`publish-sites-rpdothu-tools-container.sh`](../../../../tools/publish-sites-rpdothu-tools-container.sh) | RP.hu Tools parancssori alkalmazás |
| [`publish-sites-behinddothu-container.sh`](../../../../tools/publish-sites-behinddothu-container.sh) | Behind.hu webhely |
| [`publish-sites-behinddothu-database-migrator-container.sh`](../../../../tools/publish-sites-behinddothu-database-migrator-container.sh) | Behind.hu adatbázis-migrátor |
| [`publish-sites-behinddothu-tools-container.sh`](../../../../tools/publish-sites-behinddothu-tools-container.sh) | Behind.hu Tools parancssori alkalmazás |
| [`publish-all.sh`](../../../../tools/publish-all.sh) | Az összes közzétételi szkript futtatása |

## Telepítések frissítése

A frissítőszkriptet a telepítés Compose-fájlját tartalmazó könyvtárból futtassa. A Podman Compose szolgáltatónak támogatnia kell a `config --images` parancsot szolgáltatásnévvel, amely csak az adott szolgáltatás képét adja vissza. A szkriptek bejelentkeznek, ellenőrzik a Compose által feloldott képneveket, letöltik a három `latest` képet, futtatják az indítási konfiguráció létrehozását és a megfelelő adatbázis-migrátort, majd újra létrehozzák az alkalmazás szolgáltatását:

```bash
bash /path/to/Behind/tools/refresh-web.sh
bash /path/to/Behind/tools/refresh-site-fse.sh
bash /path/to/Behind/tools/refresh-site-rpdothu.sh
bash /path/to/Behind/tools/refresh-site-behinddothu.sh
```

A webes Compose-szkript a `web-tools`, `web-database-migrator` és `web` szolgáltatásokat használja; a Helm chart ugyanezt a különálló `web-tools` képet használja a webes indítási konfigurációhoz. A webhelyszkriptek a megfelelő `site-<név>-tools`, `site-<név>-database-migrator` és `site-<név>` szolgáltatásokat használják. Külön Compose-példa található a [webes](../../../../examples/container-compose), az [FSE](../../../../examples/container-compose-site-fse), az [RP.hu](../../../../examples/container-compose-site-rpdothu) és a [Behind.hu](../../../../examples/container-compose-site-behinddothu) telepítéshez. Például:

```bash
cd Behind/examples/container-compose-site-fse
bash ../../tools/refresh-site-fse.sh
```

A webhelypéldák saját `config` és `data` könyvtárban tartják a konfigurációt és az adatokat. Az FSE alapértelmezett portja 8081, az RP.hu-é 8082, a Behind.hu-é 8083. A port vagy a nyilvános cím módosításakor a `BEHIND_PORT` és a `BEHIND_FRONTEND_URL` értékét együtt állítsa be. Az indítási konfiguráció létrehozása megőrzi a meglévő beállításokat; a frontend URL későbbi változtatásakor a meglévő `frontend.json` fájlt is módosítani kell. A webhely indítása előtt futtassa a tools és migrátor szolgáltatást: hiányzó konfigurációs fájloknál a bind csatolás hibával leáll, nem hoz létre könyvtárat.

Az opcionális argumentumok sorrendben a regisztri és a repository prefixe. A prefix alapértelmezése `<regisztri>/reverse-project/behind`, és az adott regisztrihez kell tartoznia:

```bash
bash /path/to/Behind/tools/refresh-web.sh registry.example.com:5000 registry.example.com:5000/team/behind
```

A szkriptek a `BEHIND_REPOSITORY` változót átadják a Compose-nak. Egyéni prefixhez használja a `${BEHIND_REPOSITORY:-ghcr.io/reverse-project/behind}` értéket minden szolgáltatás képnevében, a mellékelt példához hasonlóan. Eltérő képnevek esetén a szkriptek a letöltés és a konténerek futtatása előtt leállnak.

A `refresh-all.sh` egyszer jelentkezik be, majd ugyanabban a Compose-projektben sorban frissíti a webes, FSE, RP.hu és Behind.hu telepítést; minden szolgáltatásuknak szerepelnie kell benne. Hiba esetén leáll, de a végrehajtott migrációkat és frissítéseket nem vonja vissza. Migráció előtt készítsen adatbázis-mentést, és számoljon az esetleges leállással.
