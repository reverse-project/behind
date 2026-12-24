# FanSub üzemeltetése

## Telepítés és konfiguráció

Csak olyan hosztban engedélyezd a FanSubot, amely telepíti a modult, és a
végpontok elérhetővé tétele előtt futtasd le az adott adatbázis-szolgáltató
FanSub-migrációit a telepítés szokásos migrációs folyamatában. A modult ne
engedélyezd olyan hosztokban, amelyek nem telepítik a FanSubot.

A FanSub `FanSub` konfigurációs szakasza kezeli a feltöltési és képfeldolgozási
korlátokat. Az alapértelmezések:

| Beállítás | Alapértelmezett | Ellenőrzött maximum |
| --- | ---: | ---: |
| `MaxPageImageBytes` | 10 MiB | 128 MiB |
| `MaxReleaseArchiveBytes` | 128 MiB | 128 MiB |
| `MaxReleaseImportBytes` | 64 MiB | 128 MiB |
| `MaxReleaseImportExpandedBytes` | 128 MiB | 256 MiB |
| `MaxReleaseImportPages` | 500 | 1 000 |
| `MaxDecodedPagePixels` | 4 000 000 képpont | 100 000 000 képpont |

Az értékeknek pozitívnak és az ellenőrzött maximumon belülinek kell lenniük.
Az alkalmazás a `413` válaszokban visszaadja a vonatkozó konfigurált
korlátot; a kliensek és az alkalmazás elé telepített kéréshossz-korlátok
beállításakor ezt vedd figyelembe. Az importkorlátok külön vonatkoznak a
tömörített archívumra, a kibontott tartalomra, az egyes képekre és az
oldalak számára.

## Jogosultságok

A hozzáférést a szokásos jogosultságkezelő felületen állítsd be, szerepkörönként
csak a szükséges műveleteket engedélyezve:

| Jogosultsági terület | Jellemző feladat |
| --- | --- |
| `FanSubCatalogManagement.Read/Write/Delete` | Katalógusrekordok böngészése vagy kezelése. |
| `FanSubTeamManagement.Read/Write/Delete` | Csapatok és csapatprofilok böngészése vagy kezelése. |
| `FanSubTranslationManagement.Read/Write/Delete` | Közzétett fordítások olvasása; piszkozatok és kézbesítések szerkesztése; piszkozat-tartalom törlése. |
| `FanSubWikiManagement.Read/Write/Delete` | Wikioldalak olvasása vagy kezelése. |
| `FanSubTeamRegistrationModeration.Manage` | Csapatregisztrációk elbírálása. |
| `FanSubTeamMemberAccountModeration.Manage` | Csapattag- és fiókmódosítások elbírálása. |
| `FanSubReleaseSubmissionModeration.Manage` | Fordítási kiadásbeküldések elbírálása és beküldött kézbesítési fájljaik elérése. |
| `RawDatabase.Manage` | Törölt rekordok listázása, visszaállítása vagy végleges törlése az ilyen végpontokon. |

A moderációs jogosultságok különállnak az általános írási jogosultságoktól.
A `RawDatabase.Manage` jogosultságot ne add meg rutinszerű szerkesztőknek:
törölt adatokat tesz elérhetővé és visszafordíthatatlan műveleteket engedélyez.

## Kiadások elbírálása

A beküldések szűréséhez és elbírálásához használd a kiadásbeküldések
kezelőlistáját. Az elbírálási kérésnek tartalmaznia kell a megfigyelt
beküldésverziót; az elavult vagy már nem aktuális beküldés nem bírálható el
sikeresen. Az elbírálási döntések: `ChangesRequested`, `Approved` és
`Rejected`; a `Pending` a még el nem bírált állapot. Az elbírálást kizárólag
a kiadásbeküldés-moderációs jogosultság engedélyezi. A beküldés az akkori
pontos kiadás- és csapatverzióra vonatkozik, nem a későbbi módosításokra.

## Életciklus-helyreállítás

Logikailag törölt rekordokhoz a megfelelő kezelőfelület töröltrekord-listáját
és a megfigyelt törlési/visszaállítási/végleges törlési műveleteit használd.
A megfigyelt verziót és életciklus-tokent tartalmazó kérés elavult állapot
esetén `409` választ ad. Ütközéskor frissítsd a listát vagy az életciklus
megfigyelését, ellenőrizd, hogy a rekord és tulajdonosa továbbra is megfelelő-e,
majd a kezelő válassza ki, hogy újrapróbálja-e. Elavult törlési kérést ne
játssz vissza automatikusan.

A végleges törlés visszafordíthatatlan, és elutasítható, ha a rekordra még
hivatkoznak, közzétették, archiválták vagy más okból meg kell őrizni. Különösen
őrizd meg a kiadáselőzményeket és fájlokat, ha a kiadásnak van közzétett
verziója. Végleges törlés csak a tulajdonosi és hivatkozási ellenőrzések
sikeressége után takarítja el a hatókörhöz kötött fájlmetaadatokat; ez nem
egy sikertelen feltöltés helyreállítási módszere.

## VFS-takarítás

A FanSub a Core VFS-en keresztül tárolja a feltöltött tartalmakat. Ne törölj
fájlokat közvetlenül a tárolóból: ez megkerüli a VFS-metaadatokat, és
használatban lévő kiadásokat tehet elérhetetlenné. Sikertelen vagy visszagörgetett
feltöltések után maradhatnak olyan fizikai fájlok, amelyekre már nem hivatkozik
metaadat; ezeket az egyeztető folyamat kezeli.

A Core regisztrálja a `core.vfs-cleanup` ütemezett műveletet. A hoszt szokásos
ütemezéskezelésén keresztül konfiguráld vagy indítsd. Az egyeztető folyamat
fájlonkénti zárolást használ, eltávolítja azokat az ismert tárolási útvonalakat,
amelyekhez nincs VFS-metaadat, az ismeretlen útvonalakat pedig érintetlenül
hagyja. Tárhelytakarítás vizsgálatakor nézd meg az ütemezett művelet
(`Examined`, `Removed`, `Unrecognized`) eredményét. Az egyeztetés saját
tranzakciókat igényel, meglévő adatbázis-tranzakción belül nem indítható.
