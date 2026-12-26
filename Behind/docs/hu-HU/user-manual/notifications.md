# Értesítések

Bejelentkezés után a menü harangja mutatja az olvasatlan értesítések számát.
A harang előnézete vagy az **Értesítések** oldal nyitja meg a listát.
Egy elem megnyitása olvasottnak jelöli és a forrásához visz; külön is
olvasottnak jelölhető vagy archiválható. Az **Archivált** mappából visszaállítható.
Ezek csak a saját értesítési listát módosítják, az eredeti üzenetet vagy feladatot nem.

Privát üzenetek/válaszok, jelentések, regisztráció jóváhagyása, fórummoderáció
és elbírálási eredményei, FanSub csapatregisztrációs, fiók-összekapcsolási és
kiadásbeküldési kérelmek, valamint azok döntései, kapcsolatkérelmek és
befejezett ütemezett futások adnak értesítést. A FanSub mű vagy olvasó oldalán
feliratkozva a kiadások közzétételéről és azok új változatairól érkezik
értesítés. A wiki módosításai nem küldenek ilyen
értesítést; leiratkozás után újabb jelzés nem érkezik.
A fiókkapcsolások moderátorai a **Csapattagsági fiókok elbírálása**
fülén bírálhatják el az összekapcsolási és eltávolítási kérelmeket a FanSub adminisztrációban.
Csak az aktuálisan elérhető tartalomról láthat jelzést. A meglévő e-mail-értesítések
függetlenül működnek. A frissítés előtti események nem kerülnek át.

## Eszközértesítések

Az Értesítések oldalon válassza az **Értesítések engedélyezése ezen az eszközön**
lehetőséget, és fogadja el a böngésző engedélykérését. Opcionális, HTTPS és
adminisztrátor által beállított Web Push szükséges. Asztali és Android-böngészőkben
támogatott; iOS/iPadOS 16.4 vagy újabb rendszeren előbb adja a webhelyet
a Kezdőképernyőhöz, majd a telepített alkalmazásból engedélyezze.

A jelzés csak új értesítést jelez: privát üzenetszöveg és személyazonosság nem
jelenik meg a zárolási képernyőn. Megnyitáskor a listához jut, ahol továbbra is
az aktuális fiókjogosultságok érvényesek.
A **Kikapcsolás ezen az eszközön** leiratkoztatja a böngészőt.
Kijelentkezés és fiókváltás eltávolítja az eszközfeliratkozást; új bejelentkezés
után ismét engedélyezni kell. Lejárt vagy visszavont munkamenet nem kap push-t,
de a rövid hozzáférési token lejárata nem akadály, ha a frissítési munkamenet érvényes.
A böngésző vagy operációs rendszer is tilthatja a jelzést; a kézbesítés késhet.

Az adminisztrátor a Beállítások `Backend.Notifications` szakaszát használja.
A `backend.json` → `Backend › Notifications › WebPush` szakaszban a
`PrivateKey` melletti **Generálás** mindkét VAPID-kulcsot létrehozza és menti.
Adjon meg kapcsolati URI-t, például `mailto:admin@example.com`, kapcsolja be
a Web Push-t, majd mentse a beállítást. Generálás előtt mentse vagy vesse el
a többi módosítást. A privát kulcs maszkolt. Kulcscsere után a felhasználóknak
minden eszközön ki és újra be kell kapcsolniuk az értesítéseket.
A Web Push alapból kikapcsolt.
A korlátokat és szolgáltatókat a [konfiguráció](../specs/configuration-json-1.2.0.md)
ismerteti. Az alkalmazáson belüli lista Web Push nélkül is működik.
