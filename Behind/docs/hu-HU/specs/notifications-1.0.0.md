# Értesítések és Web Push 1.0.0

Állapot: aktuális. Új, bővítő API; [JSON Schema](../../schemas/notifications-1.0.0.schema.json).
A korábbi API-k és e-mail-várólisták változatlanok. A Core migráció
`Notifications`, `NotificationReceipts`, `WebPushSubscriptions` és
`WebPushDeliveries` táblákat hoz létre, csak bővülő Key/Version kulcsokkal.
Az időpontok az auditnaplóból származnak. A korábbi események nem kerülnek át.

## Értesítési lista

Minden művelet érvényes bejelentkezést igényel, a válasz `Cache-Control: no-store`.
A `GET /notifications?folder=inbox&page=1&pageSize=20` válasza
`{items,total,page,pageSize,pageCount,unreadCount}`. A mappa `inbox` vagy
`archived`; az első oldal 1. A lapméret alapértéke és maximuma a
`Backend.Notifications` szakaszban állítható.
Egy elem `{id,version,titleKey,link,createdAt,isRead,isArchived}`.
Az `id` UUID, a `version` a felhasználó olvasási állapotának verziója
(első művelet előtt 0), a `titleKey` fordítási kulcs, a `link` biztonságos
hash útvonal, a `createdAt` auditból származó ISO UTC időpont vagy null.
A sorrend létrehozási idő, majd UUID szerint csökkenő. A darabszámok csak
látható elemeket tartalmaznak; az olvasatlan szám nem tartalmazza az archiváltakat.

A `POST /notifications/{id}/read`, `/archive`, `/restore` törzse
`{"version":<megfigyelt állapotverzió>}`. Siker: 204, hiányzó vagy nem látható
elem: 404, elavult verzió: 409, hibás adat: 400. Az olvasás nem archivál,
az archiválás nem módosítja az olvasottságot, a visszaállítás az értesítési
listába teszi vissza az elemet. Az állapot a felhasználóé, nem a szerepköré.
Kikapcsolt lista: 404; hitelesítetlen kérés: 401.

Az értesítés felhasználónak vagy jogosultsággal rendelkezőknek szól.
A lista, darabszámok, műveletek és push újraellenőrzik az aktuális hozzáférést,
modulkapcsolókat és a modul saját láthatósági feltételeit.
Az olvasás és archiválás nem módosítja az eredeti üzenetet, jelentést,
moderációs feladatot vagy e-mail-várólistát. A törölt vagy nem elérhető
forrás eltűnik a nézetből, de az olvasási előzmény megmarad.

## Modulintegráció

A modul a Common.Database.Modules `IModuleNotifications` szolgáltatását használja:
`Raise(ModuleNotification,cancellationToken)` a tartalom tranzakcióján belül.
Mezők: `ModuleKey`, stabil `EventKey`, `TitleKey`, `Link`,
`Option<Guid> RecipientId`, `Option<string> RequiredGrant`.
Legalább egy célcsoport kötelező; mindkettő megadásakor mindkettőnek egyeznie kell.
Az azonos modul/esemény/címzett ismételt mentése idempotens.
Üzenettörzs, e-mail, privát résztvevői név vagy titok nem kerülhet a címbe vagy útvonalba.

A modul regisztrálja a Common.WebApi `IModuleNotificationAccess` adapterét.
A `CanRead(HttpContext,userId,notification,cancellationToken)` Core-függőség nélkül
ellenőrzi a forrást, szülőt, nyelvet, korhatárt és törlési állapotot.
A központ előtte ellenőrzi a modulkapcsolót és a célcsoport jogosultságait.
A verziózott parancsok `Saved` művelete a mentés tranzakciójában fut.

A Core privát üzenetről/válaszról, jelentésről, regisztráció jóváhagyásáról
és ütemezett futásról értesít. A Forum moderálandó tartalomról és döntésről,
a Contact új kérésről. A privát címzettek követik a rejtett címzettek,
aktuális szerepkörök és privát válaszok meglévő szabályait; e-mail nem szükséges.
Az ütemezett értesítések követik a Never/Always/Success/Failure szabályt,
és az aktív felhasználó résztvevőknek, illetve aktuális szerepkörtagoknak szólnak.
A külső, csak e-mailes címzettek nem kapnak postaláda-bejegyzést.
A közzététel a futás mentése után történik; hibája naplózott, és nem módosítja
a rögzített műveleti eredményt.

A háttérkézbesítéshez az adapternek külön meg kell valósítania a
`CanReadForUser` ellenőrzést; az alapértelmezés tilt.
Az aktuális hozzáférés, születési dátum és mentett nyelv alapján ideiglenes
láthatósági hatókör készül, majd visszaáll az eredeti állapot.
A hiányzó nyelv semleges, nem kapcsolja ki a nyelvi elkülönítést.

## Push-feliratkozások

Csak emberi munkamenet iratkozhat fel. Minden válasz no-store.
A `GET /notifications/push/config` válasza `{enabled,publicKey,pollIntervalSeconds}`.
A nyilvános kulcs üres, ha a kézbesítés nincs érvényes VAPID-adatokkal bekapcsolva.
A `GET /notifications/push/subscriptions` a saját aktív eszközöket adja:
`[{id,version,endpoint}]`; titkosítási titkot nem küld vissza.

A `POST /notifications/push/subscriptions` törzse
`{endpoint,keys:{p256dh,auth}}`. A végpont engedélyezett, nyilvános HTTPS
push-szolgáltatás. A base64url kulcsok tömörítetlen P-256 pontot és 16 bájtos
hitelesítési titkot tartalmaznak. Siker: 200 `{id,version}`, hibás adat: 400,
hitelesítetlen: 401, más tulajdonos: 409, kikapcsolt vagy hibás beállítás: 503.
Egy végpont kizárólag egy fiókhoz tartozik; ügyféltől kapott felhasználóazonosítóval
nem adható más fióknak. A saját eszköz `DELETE /notifications/push/subscriptions/{id}`
művelettel kikapcsolható: 204 vagy 404. Fiókváltáskor a böngésző leiratkozik.

A kézbesítés titkosított `aes128gcm` Web Push és VAPID:
`{"title":"Behind","body":"You have a new notification","link":"#/notifications"}`.
Nem tartalmaz forrásszöveget vagy személyazonosságot. Küldés előtt ellenőrzött
a munkamenet tulajdonosa, frissítési érvényessége, hozzáférése és a forrás.
A kézbesítés foglalása a hálózati küldés előtt tartós; a hibák az értesítési
állapottól függetlenül naplózódnak. Átmeneti hibák korlátozottan ismétlődnek;
a 404/410 megszünteti a feliratkozást. Bizonytalan megszakítás utáni ismétlés
dupla általános jelzést okozhat, de nem jelöl olvasottnak értesítést.

HTTPS és kifejezett böngészőengedély szükséges. Androidon böngészős Web Push,
iOS/iPadOS 16.4+ rendszeren Kezdőképernyőre telepített webalkalmazás kell.
Nincs natív APNs/FCM token API vagy privát offline gyorsítótár.
A gyökérben futó worker csak push-t, kattintást és helyi értesítéstörlést kezel.
A kattintás csak azonos eredetű hash útvonalat nyit, normál jogosultságellenőrzéssel.

Alapértékek, VAPID, engedélyezett szolgáltatók, korlátok és migráció:
[konfiguráció 1.9.0](./configuration-json-1.9.0.md).
