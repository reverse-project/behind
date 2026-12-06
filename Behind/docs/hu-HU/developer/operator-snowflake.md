# Operator Snowflake

A szabványos Operator hoszt regisztrálja a Snowflake-lekérdezést és a védett
titoktárolót. Nincs szükség külső titokszolgáltatásra vagy konfigurált
lekérdezéskötésekre. A tanúsítvánnyal védett Data Protection beállítása
szükséges; a tanúsítványt és a kulcstárat együtt kell menteni.

Hitelesítőadatot használó kapcsolathoz a **Titkok** fülön hozzon létre
titkos értéket. RSA esetén 2048 bites kulcs generálható vagy privát kulcs
importálható, szükség esetén jelszóval; a nyilvános kulcs metaadatként látható.
Többsoros privát kulcshoz használja a fájlválasztót. A **Kapcsolatok** fülön
válassza az **Új kapcsolat** lehetőséget és a **Snowflake** típust, majd adja meg
a fiókazonosítót, felhasználót, csak olvasható
szerepkört, opcionális warehouse-t, adatbázist, sémát, hitelesítést
és titkos értéket. Az `ExternalBrowser` nem igényel titkot.
Kulcspár esetén opcionális jelszó is választható külön
titkos értékként. A titkok titkosítva kerülnek az adatbázisba; a szokásos
válaszok csak a metaadataikat tartalmazzák. Írási és `OperatorFixtureSecrets.Read` jogosultsággal az
érték külön megjeleníthető, csak olvasható formában. Az érték szerkesztéssel
helyben cserélhető, a kapcsolat hivatkozása változatlan marad. A csere és a
tulajdonosok módosítása növeli a hitelesítő adat verzióját; a régi érték nem marad meg.

Üres tulajdonoslista esetén minden jogosult felhasználó használhatja a titkot;
egyébként csak a megadott felhasználók és szerepkörtagok. Ütemezett futtatáshoz
engedélyezett szolgáltatásfelhasználó is lehet tulajdonos vagy szerepkörtag.
A futtató identitásnak hozzá kell férnie minden használt titokhoz.

Adja hozzá a **Snowflake-lekérdezés** csomópontot, válassza ki a kapcsolatot és
írja be az SQL-t. Az opcionális `parameters` objektum értékeit a `{{name}}`
helyőrzők kötik a lekérdezéshez. A hiányzó vagy fel nem használt paraméter
hiba. A kapcsolat mentése nem ellenőrzi az elérhetőséget; a hitelesítési,
hálózati és szerepkörhibák a futtatáskor jelennek meg.

Az `ExternalBrowser` a böngészőt az **Operator szerverén** nyitja meg, nem a
távoli felhasználó gépén. Helyi interaktív grafikus munkamenet és
böngészőindító szükséges (Linuxon `xdg-open`, macOS-en `open`). Minden futtatás
új kapcsolatot nyit, hitelesítőadat-gyorsítótárazás nélkül, így minden alkalommal
szükség lehet bejelentkezésre. Felügyelet nélküli vagy grafikus felület nélküli
futtatásra ez a mód nem alkalmas. A bejelentkezésnek a beállított Snowflake
időkorláton belül kell befejeződnie.

A kapcsolat csak olvasó SQL-t fogad el, TLS-t használ, letiltja a másodlagos
szerepköröket és ellenőrzi a kiválasztott szerepkört. A Snowflake-szerepkör
tényleges jogosultságai is legyenek minimálisak és csak olvashatók. Az
`OperatorExecution:Snowflake` beállításai korlátozzák az időt, eredményt és
lekérdezést. A hibák nem tartalmaznak SQL-t vagy hitelesítőadatot. A Snowflake
NULL és összetett értékei nem támogatottak; a dátum és idő szövegként jelenik meg.

A futtatáshoz aktuális `Operator.Write` jogosultság kell. Az ilyen jogosultságú
felhasználó HTTP-csomóponttal HTTPS-célra küldhet hozzáférhető titkot, ezért csak megbízható
felhasználó kapja meg. A célzott tesztek hamis kapcsolatot használnak, nem élő
Snowflake-fiókot.
