# Beállítások

A **Beállítások** a telepítés konfigurációs fájljait mutatja, fájlonként egy fülön, és lehetővé teszi egy fejlesztő számára, hogy a kiszolgáló megnyitása nélkül módosítsa őket. Az [Adminisztráció](./administration.md) oldal egyik eszköze.

## Ki használhatja

| Ön képes rá | Ehhez kell |
|-------------|------------|
| megnyitni az oldalt és olvasni a beállításokat | a `Configuration.Read` engedély |
| módosításokat menteni, titkokat generálni és forgatni | a `Configuration.Manage` engedély |

Mindkét engedély a `Developers` szerepkörhöz tartozik. Az adminisztrátorok soha nem rendelkeznek ezekkel az engedélyekkel.

A Beállításokban mentett módosítások, beleértve a titkok generálását és forgatását,
a naplóba kerülnek a műveletet végző (és megszemélyesítéskor az érintett)
felhasználóval, a fájl és a módosított mezők nevével. Értékek, hitelesítő adatok
és szolgáltatónevek nem kerülnek a naplóba. Elutasított vagy változatlan mentés
nem hoz létre bejegyzést. A fájl és az adatbázis írása nem lehet atomi: ha a
naplózás a fájl írása után meghiúsul, a kérés hibát jelez, de a fájl már
megváltozhatott. Újrapróbálás előtt ellenőrizze a konfigurációt és a naplót is.
A Beállításokon kívüli módosításokra ez a naplózás nem vonatkozik.
A Beállítások kérései egy alkalmazásfolyamaton belül sorban futnak; más
folyamatok és háttérben író feladatok nem osztoznak ezen a záron, így
átfedhetik a naplózást.

## Fülek

Minden ismert beállítás megjelenik akkor is, ha JSON-tulajdonsága hiányzik vagy
null. A hiányzó értékek az alapértéket mutatják, fájlírás nélkül; a Mentés csak
a módosításokat írja ki. A listák és kapcsolati térképek strukturált szerkesztőt
kapnak; összetett egyéni értékek JSON-ként is szerkeszthetők. Az e-mail,
naplózás, telemetria, OIDC és továbbított fejlécek saját űrlapjai megtartják
ellenőrzéseiket és a titkok védelmét.

## Modulok vészkapcsolói

A **backend.json > Backend > Modules** rész minden telepített opcionális
modulhoz kapcsolót ad. A hiányzó kapcsoló bekapcsoltat jelent; a kötelező Core
modulnak nincs kapcsolója. Kikapcsolva a modul API-jai és fájljai, médiái,
hírfolyamai és kezelési műveletei elutasítottak, oldalai, menüpontjai és widgetjei
eltűnnek. A megszakítható aktív kérések megszakadnak. A tárolt adatok és
konfiguráció megmaradnak. A modul beállításai továbbra is szerkeszthetők,
visszakapcsolva az eredeti jogosultságok szerint ismét elérhető.

A modul jogosultságai és korlátozásai a szerepkör-, felhasználó-, munkamenet- és
profilnézetekben a visszakapcsolásig rejtve maradnak. Más hozzáférések szerkesztése
megőrzi ezeket az értékeket. A szerepkör jogosultságainak kifejezett alaphelyzetbe
állítása továbbra is az alapértelmezett jogosultságokat állítja vissza.

A kapcsolók kiszolgáló-újraindítás nélkül érvényesülnek. Mentésük frissíti a
böngészőt az útvonalak és widgetek újraépítéséhez. Más nyitott böngészőkben az
előzőleg megjelenített tartalom eltávolításához újratöltés kell; a kiszolgáló
azonnal tiltja a hozzáférést.
Például a FanSub kikapcsolásakor eltűnik a katalógus, a csapatok, a Wiki és az
oldal-widgetek, de a tárolt adatok nem törlődnek.

A **caching.json** fül a HybridCache beállításait tartalmazza. A **Provider**
választó értékei **Memory** (alapérték) és **RedisCompatible** (Valkey).
A **Key** a **ConnectionStrings** egyik kapcsolatának neve; a létrehozott név
**CachingConnection**. A maszkolt jelszómező új értéke lecseréli a végpontot és
hitelesítést; üresen hagyva megmarad a titok. A Key törlése kikapcsolja az
elosztott gyorsítótárat. Hiányzó kulcs vagy üres/hiányzó kapcsolat esetén csak
memória használható. Mentés után indítsa újra az alkalmazást. Meglévő telepítésnél
a `startup create --skip-existing` létrehozza a fájlt.

Minden, az alkalmazás mellett létező konfigurációs fájl kap egy fület:
`appsettings.json`, `backend.json`, `caching.json`, `database.json`,
`email.json`, `frontend.json` és `security.json`, valamint minden telepített
modul fájlja, amelynek van ilyen (például `fansub.json`,
`databasemigrator.json` vagy a [Dokumentáció](./managing-markdown-viewer.md)
modul `markdownviewer.json` fájlja). Az `email.json` és az `appsettings` fájlok
kivételével, amelyeknek saját űrlapjuk van (lásd alább), a fül a fájl
beállításait szakaszok szerint csoportosítva listázza, például `Security › Jwt`.
A szöveges beállítások szövegmezők, a be- és kikapcsolós beállítások kapcsolók,
a számok pedig számmezők.

Az oldalak képforgóinak korlátai a `frontend.json` számai (`Frontend › Carousels`): **MaxSlides** (képek száma képforgónként), **MinIntervalSeconds** és **MaxIntervalSeconds** (az engedélyezett másodpercek képenként), **IntervalSeconds** (ezzel az értékkel indul egy új képforgó), **MaxCaptionLength** és **MaxImageBytes**. Lásd az [Oldalak kezelése](./managing-sites.md) részt.

A `frontend.json` **DefaultLocale** beállítása (`Frontend › Site`) az elérhető nyelvek legördülő listája azok hivatalos nevével, például **English (International)** és **Magyar**. A nyelv minden látogatóra érvényes; a fájl nélküli nyelvet a rendszer elutasítja.

## Korhatárszűrés

A **backend.json > Backend > ContentRestrictions** szakasz **Enabled** kapcsolója vezérli a globális korhatárszűrést. **Alapértelmezés szerint kikapcsolt**, és újraindítás nélkül frissül. Kikapcsolva a tárolt korhatárok nem korlátozzák a hozzáférést. Bekapcsolva az olvasó privát születési dátumának meg kell felelnie az elem korhatárának; ismeretlen dátummal a korlátozott elem, kapcsolódó tartalma és fájljai nem érhetők el.

Az egyes elemek korhatára a saját szerkesztőjükben állítható be. Ehhez a `ContentRestriction.Write` és az elem meglévő szerkesztési jogosultsága szükséges, ideértve a tulajdonosi ellenőrzést is. A korhatár megszüntetéséhez válassza a **Korlátozás nélkül** lehetőséget.

A választható korhatárok a `ContentAge.Manage` jogosultságot igénylő **Korhatárok** adminisztrációs oldalon kezelhetők. Kezdetben a meglévő korhatárok, valamint a 12, 16 és 18 éves értékek érhetők el. Egy korhatár eltávolítása csak a választható értékek közül törli azt; a meglévő elemek megtartják és alkalmazzák a számmal tárolt korhatárt. A szerkesztő megtarthatja vagy kifejezetten módosíthatja ezt az értéket. Az eltávolított korhatárok listázásához, visszaállításához és végleges törléséhez `RawDatabase.Manage` is szükséges.

Hozzáadáskor minden korhatárhoz adjon meg egy megjelenített nevet, például **Felnőtt**. A név később módosítható a korhatár és a meglévő korlátozások megváltoztatása nélkül. A meglévő korhatárok kezdetben a számukat használják névként.

## Fiók-bejelentkezési módok

A **backend.json > Backend > Accounts** szakasz **Password**, **MagicLink**, **Oidc**, **TwoFactor**, **Passkey** és **EmailTwoFactor** kapcsolói vezérlik a bejelentkezési és második hitelesítési módokat. Mindegyik alapértelmezett értéke **true**, a módosítások újraindítás nélkül érvénybe lépnek.

- A **Password** engedélyezi vagy letiltja a jelszavas bejelentkezést.
- A **MagicLink** engedélyezi vagy letiltja az e-mailes bejelentkezési hivatkozásokat. Az **LostPassword** jelszó-helyreállító hivatkozásokat **nem** tiltja le; ezek csak jelszó-visszaállítást tesznek lehetővé, teljes bejelentkezett munkamenetet nem adnak.
- Az **Oidc** az összes OpenID Connect szolgáltatót engedélyezi vagy tiltja. A globális kapcsoló a `backend.json` `Backend:Accounts` részén található, alapértéke true, újraindítás nélkül frissül. Kikapcsolva az új OIDC bejelentkezések, függő callbackek, ticketbeváltások és második lépések elutasítottak; meglévő munkamenetek megmaradnak.
- A **TwoFactor** engedélyezi vagy letiltja a kétlépcsős hitelesítést. Kikapcsolása nem kerüli meg a védelmet: a kétlépcsős hitelesítést már beállított felhasználók nem tudnak bejelentkezni, amíg az ki van kapcsolva; akkor sem lehet bejelentkezni, ha a kétlépcsős hitelesítés kötelező, de ki van kapcsolva.
- A **Passkey** a hozzáférési kulcsokat bejelentkezési és második hitelesítési módként is engedélyezi vagy tiltja. A bejelentkezéshez használt kulcs ugyanannak a bejelentkezésnek a második lépéséhez nem használható. Kikapcsolva a helyreállító kódok továbbra is használhatók.
- Az **EmailTwoFactor** az e-mailes második hitelesítési kódokat engedélyezi vagy tiltja. A felhasználó az első hitelesítés után választhat a fiók megerősített címei közül. E-mailes bejelentkezési vagy jelszó-helyreállító hivatkozás után nem használható e-mailes kód, mert ugyanazt a csatornát használná.

Jelszó-helyreállítás után minden meglévő munkamenet, valamint a még érvényes bejelentkezési és helyreállítási hivatkozás érvényét veszti.

Ha egy mód le van tiltva, a korábban kiadott hivatkozásokat és az adott módhoz tartozó aktív kihívásokat a rendszer elutasítja.

## OpenID Connect szolgáltatók

A **security.json** fül az általános biztonsági mezők és Generálás/Forgatás műveletek mellett **OpenID Connect szolgáltatók** szerkesztőt kap. A **Szolgáltató hozzáadása** gombbal új szolgáltató vehető fel, mezői, scope-jai és szerepkör-leképezései módosíthatók, a szolgáltató eltávolítható, majd a szerkesztő saját **Mentés** gombjával menthető. Üres kliens-titok megtartja a korábbit, új érték lecseréli, kifejezett törlés eltávolítja. Titok nem kerül vissza a böngészőbe. A meglévő szolgáltatóazonosítók maradjanak állandók. A szerkesztő a Configuration.Read/Manage és csak olvasható konfiguráció szabályait követi.

A szerkesztő a `security.json` fájl `Security:Oidc` szakaszát írja; teljes példa és API-szerződés az [OIDC bejelentkezési specifikációban](../specs/oidc-sign-in-2.0.0.md) található. Az ottani újraindítási követelmény egy korábbi kiadásra vonatkozik; helyette az alábbiak érvényesek. A `Providers` alapértelmezésben üres, így a meglévő telepítések működése változatlan. Minden szolgáltatónak állandó `Id`, `DisplayName`, HTTPS `Authority`, `ClientId`, opcionális titok, scope-ok és önálló fiók-/szerepkör-beállítások tartoznak. Pontos átirányítási címként a `https://<backend>/sign/in/oidc/callback/<Id>` címet regisztrálja. A backend és a `Frontend:Url` HTTPS-t igényel; azonos eredetű kiszolgálás ajánlott.

A `LinkByVerifiedEmail` külön engedélyezendő. Első bejelentkezéskor csak a szolgáltató `email_verified=true` állítása és a pontos helyi cím korábbi megerősítése esetén kapcsolható meglévő fiókhoz. Később a tárolt szolgáltató/issuer/subject kapcsolat azonosít, nem az e-mail. Az `AutoCreateUsers` alapértéke true, de globálisan is engedélyezett regisztráció szükséges; moderált regisztrációnál a jóváhagyás továbbra is kötelező.

A `RoleMappings` külső szerepköröket meglévő helyi szerepkörnevek tömbjeihez rendel. A külső és helyi szerepkörneveknek pontosan, a kis- és nagybetűk figyelembevételével kell egyezniük (`Editor` és `editor` különböző). Az `AutoCreateRoles=true` a nem leképezett szerepkörökből engedély és fejlesztői hozzáférés nélküli normál szerepköröket hoz létre, az `AutoCreateRolePrefix` előtaggal (alapérték `oidc:<Id>:`). Emelt jogosultságú szerepkör automatikus felhasználása tiltott. A szinkronizáció csak az adott szolgáltató megszűnt hozzárendeléseit vonja vissza; a kézi és más szolgáltatói szerepkörök megmaradnak. A változások a következő sikeres OIDC fiókfeloldáskor érvényesülnek; egy szolgáltató eltávolítása önmagában nem von vissza szerepköröket vagy munkameneteket.

A szolgáltatók hozzáadása, eltávolítása, beállításai és korlátai újraindítás nélkül frissülnek, a fájlfigyelés késleltetésével. Hibás beállítás esetén naplóbejegyzés készül, és a korábbi konfiguráció marad érvényben. A folyamatban lévő bejelentkezés a szolgáltató módosításakor vagy eltávolításakor meghiúsulhat; ilyenkor újra kell kezdeni. A meglévő munkamenetek aktívak maradnak. A globális ki-/bekapcsoló külön, a **backend.json > Backend > Accounts > Oidc** helyen van. A `TicketLifetime` (alapérték két perc), az `AuthenticationTimeout` (tíz perc) és a `MaxPendingTickets` (1000) korlátozza az ideiglenes böngészős átadást. Újraindítás után a folyamatot újra kell kezdeni.

## E-mail beállítások

Az `email.json` fül értéklista helyett űrlap:

1. Válassza ki az **E-mail szolgáltatót**. A **Logger** csak az alkalmazásnaplóba írja az e-maileket (fejlesztéshez jó). Az **Smtp** levelezőszerveren keresztül küldi őket.
2. Az **Smtp** esetén töltse ki a **Szerver**, a **Port** (1–65535) mezőt, az **SSL használata** beállítást és szükség esetén a **Feladó címe** mezőt. Feladó címe nélkül az alapszintű hitelesítés felhasználóneve szolgál feladóként.
3. Válassza ki a **Hitelesítés** típusát: **No** vagy **Basic** felhasználónévvel és jelszóval. A jelszó maszkolva van; hagyja üresen a tárolt jelszó megtartásához.
4. Szükség esetén írja meg a saját **E-mail sablonjait** (`ConfirmationEmail`, `PasswordResetCodeEmail`, `PasswordResetLinkEmail`, `MagicLinkEmail`, `EmailSignInAlert`). Az elérhető paraméterek minden sablon mellett láthatók; a helyőrzőket pontosan a megadott formában használja. Az üres sablon a beépítettet használja. Nyissa meg a beépített sablont, vagy másolja kiindulási alapként. Válthat HTML és vizuális szerkesztés között. A vizuális szerkesztés átírhatja a nem támogatott HTML-t, stílusokat, képeket és hivatkozás-helyőrzőket; összetett sablonhoz használjon HTML-t, és mentés előtt ellenőrizze az eredményt. A módváltás önmagában nem módosítja a tárolt HTML-t. A bejelentkezési értesítés a `{{RemoteIp}}` és `{{UserAgent}}` helyőrzőket támogatja.
5. Válassza a **Mentés** gombot. Az értékeket a rendszer ellenőrzi, és elutasítja, ha nem érvényesek. Az új szolgáltató azonnal érvénybe lép.

## Naplószintek

Az `appsettings.json` fül értéklista helyett a naplószintek űrlapja:

1. Válassza ki az **Alapértelmezett szintet**: a naplóba írt legalacsonyabb szintet (Verbose, Debug, Information, Warning, Error vagy Fatal). A **Nincs beállítva** meghagyja a beépített alapértéket (Information).
2. A **Szintek forrásonként** alatt vegyen fel egy forrást, egy névteret, például `Microsoft.AspNetCore` vagy `Behind`, és válassza ki a szintjét. A saját szinttel rendelkező forrás figyelmen kívül hagyja az alapértelmezett szintet. Minden forrásnak különböző névvel kell rendelkeznie; az **Eltávolítás** töröl egyet.
3. A **Mentés** kiírja a szinteket, a telemetriát és a módosított mezőket, a többi tulajdonság megtartásával. Az új szintek azonnal érvénybe lépnek. Az **Elvetés** újratölti a mentett értékeket.

Ugyanez a fül szerkesztőt ad a Serilog assemblykhez, gazdagítókhoz, sinkekhez,
szűrőkhöz, strukturáláshoz és argumentumaikhoz. Elemek hozzáadhatók és eltávolíthatók a többi egyéni
tulajdonság elvesztése nélkül. Az érzékeny argumentumok maszkoltak; a csere
üresen hagyása megtartja a titkot. Egy elem eltávolítása az argumentumait,
köztük a titkokat is törli. Assemblyk, sinkek, gazdagítók, szűrők vagy strukturálás módosítása után
indítsa újra az alkalmazást.

## A titkok maszkolva vannak

A jelszavak, titkos kulcsok, aláírókulcsok, tokenek és kapcsolati karakterláncok soha nem jelennek meg. Csak az első és az utolsó karakterük látható, például `to...........UL`. Egy ilyen érték cseréjéhez írja be az újat a mezőjébe; a mező üresen hagyása megtartja a jelenlegi értéket.

## Beállítások módosítása

1. Módosítsa a kívánt értékeket egy fülön.
2. Válassza a **Mentés** gombot. Csak a módosított értékek íródnak a fájlba; minden más a fájlban úgy marad, ahogy volt.
3. Az **Elvetés** visszaállítja az eredeti értékeket a mezőkben.

A lent felsorolt, induláskor olvasott beállítások kivételével az újratölthető módosítások az alkalmazás általi elfogadás után lépnek érvénybe, újraindítás nélkül. Ugyanez igaz, ha kézzel szerkeszt egy konfigurációs fájlt: az alkalmazás figyeli a `database.json`, `backend.json`, `email.json`, `security.json`, `frontend.json` és `appsettings.json` fájlokat, és módosításukkor újratölti őket. Az érvénytelen JSON fájlt vagy a használhatatlan értékeket a rendszer elutasítja, és az előző értékek maradnak aktívak (a hiba a naplóba kerül). Csatolt kötettel rendelkező tárolóban a fájlfigyelőhöz a `DOTNET_USE_POLLING_FILE_WATCHER=true` beállítás szükséges; a módosítást ilyenkor néhány másodpercen belül észleli.

Az összes OpenTelemetry-beállítás újraindítás nélkül újratöltődik, amikor egy elfogadott `appsettings.json` konfigurációmódosítás érvénybe lép. Ide tartoznak az engedélyezési jelölők, exportőrök, végpontok, protokollok, a szolgáltatás neve, az instrumentációk, a naplóbeállítások és a naplószűrő. A szolgáltatók cseréjekor a gyűjtés rövid ideig átfedhető, és a folyamatban lévő telemetria megszakadhat. Sikertelen újrakonfiguráláskor az előző szolgáltató marad aktív, a hiba pedig naplóba kerül. A mentés elindítja az újratöltési utat; nem garantálja, hogy minden szolgáltató azonnal lecserélődik.

Induláskor olvasódik továbbá az OpenID Connect (`Security:Oidc`), az adatvédelmi tanúsítvány és kulcsok (`Security:DataProtection`), valamint az adatbázis-szolgáltató.

## Adatbázis-migráció

Az opcionális **Adatbázis-migrátor** oldal az **Adminisztráció** alatt található,
és a `RawDatabase.Manage` engedély szükséges hozzá. Indítás előtt állítsa be a
`databasemigrator.json` fájlt: a `DatabaseMigrator:SourceKey` és `TargetKey`
különböző, `ConnectionStrings` alatti kapcsolatok nevei, a `SourceProvider` és
`TargetProvider` pedig az SQLite vagy PostgreSQL szolgáltatót választja ki.
Az adatbázis-migrátor modult telepíteni kell ahhoz, hogy megjelenjen a beállítási
füle és az adminisztrációs oldala.

A teljes másolás elindításához válassza a **Migráció indítása** gombot. A művelet
összehangolja a cél adatbázis sémáját a forrás migrációival, majd teljes
másolást végez. Az oldal mutatja az állapotot, a szakaszt és a másolt sorok
számát; a **Migráció megszakítása** leállítási kérést küld. A teljes másolás
lecseréli a másolt céltáblák sorait. Készítsen biztonsági másolatot mindkét
adatbázisról, olyan célt használjon, amelynek meglévő adatai lecserélhetők, és
a végső áthelyezés alatt szüneteltesse a forrásba írást. Ne állítsa át az
alkalmazást a cél adatbázisra, amíg a migráció állapota nem **Sikeres**.

Sikeres migráció után módosítsa az alkalmazás `database.json` fájljában a
szolgáltatót és a kapcsolati kulcsot a célra, majd indítsa újra az alkalmazást;
az adatbázis-szolgáltató az induláskor töltődik be. Az adatbázis-migrátor
haladó, ütemezhető növekményes másolást is kínál. Ehhez az
`IncrementalEnabled` értéknek és a megfelelő tábla/szekvencia-hozzárendeléseknek
szerepelniük kell a `databasemigrator.json` fájlban; ütemezés előtt olvassa el
az [Ütemezések kezelése](./managing-schedules.md) részt.

## Generálás és forgatás

Egyes titkokat nem lehet beírni; helyettük gomb van:

| Beállítás | Gomb | Mit csinál |
|-----------|------|------------|
| `Security:SecretKey` (adminisztrátori jogosultságemelés) | **Generálás** | Új hitelesítő titkot hoz létre. |
| `Security:Elevation:DeveloperSecretKey` (fejlesztői jogosultságemelés) | **Generálás** | Új hitelesítő titkot hoz létre, akkor is, ha még nincs beállítva. |
| `Security:Jwt:SigningKey` | **Generálás** | Új, véletlenszerű aláírókulcsot hoz létre. Mindenkinek újra be kell jelentkeznie. |
| `Security:MagicLink:ActualSecret` | **Forgatás** | A jelenlegi varázshivatkozás-titok régi titokká válik, amelyet a konfigurált átfedési ideig még elfogad a rendszer, és mostantól új titkot használ. Hiányzó titok esetén inicializálás történik. Azonnal érvénybe lép. |

Egy hitelesítő titok generálása **egyszer** megmutatja a hitelesítő címét és egy QR-kódot. Azonnal adja hozzá a hitelesítőjéhez; az oldal soha többé nem mutatja meg. Az új titok azonnal érvénybe lép. Minden gomb megerősítést kér.

## Amikor semmi sem módosítható

Ha a telepítés csak olvasható konfigurációval fut (`Security:ReadOnlyConfiguration`), az oldal megmutatja a maszkolt értékeket, de minden módosítást, generálást és forgatást elutasít. Az ilyen telepítést a külső konfigurációszolgáltatóján keresztül módosítsa.

A módosítások az alkalmazás melletti fájlokba íródnak. Tárolóban a fájlnak írhatónak kell lennie arra a felhasználóra nézve, amelyként a tároló fut, ezért a `frontend.json` fájlt (és minden más szerkeszteni kívánt fájlt) írható gazdagép-útvonalról csatolja, mint a `security.json` fájlt a példa compose fájlban. Legyen óvatos az olyan beállításokkal, mint az adatbázis-kapcsolat: egy hibás érték megakadályozhatja az alkalmazás indulását.

## Továbbított klienscímek

Közvetlen klienskapcsolatoknál hagyja kikapcsolva a továbbítást. Caddy mögött vegye fel azt a címet, amelyről a Kestrel a Caddy kapcsolatát fogadja, és állítsa az ugrások számát 1-re. Lehetőleg pontos címeket adjon meg. Változó címeknél kizárólag a proxyknak fenntartott, lehető legszűkebb alhálózatot használja (IPv4: /24 vagy szűkebb, IPv6: /64 vagy szűkebb).

CDN → Caddy → Behind esetén a Caddy csak a saját CDN-jétől fogadjon el klienscímet. Ha a Caddy egyetlen ellenőrzött címet küld, maradjon az 1-es korlát. Ha hozzáfűzi a CDN címét, mindkét proxyt vegye fel, és állítsa a korlátot 2-re. IP-alapú korlátozás előtt ellenőrizze a kapott klienscímet. A továbbítás kikapcsolásával a lista megmarad, a rendszer újra a közvetlen kapcsolat címét használja.
