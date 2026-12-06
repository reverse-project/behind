# Operator

Az API a nem mentett gráftérképek ellenőrzését is támogatja a
`POST /operator/graph-maps/validate` útvonalon. Ez nem menti és nem futtatja a
térképet; az aktív újrahasználható entitásokat, a rögzített gyermekverziókat és
a hívó számára jelenleg elérhető képességeket ellenőrzi. Lásd az
[API 1.0.0](../specs/operator-api-1.0.0.md) leírását.

Nyissa meg az **Adminisztráció > Operator** oldalt (`#/manage/operator`).
A szokásos webhoszton futtatni kell az adatbázis-migrációkat, és engedélyezni
kell az Operator modult.

| Művelet | Engedély |
|---|---|
| Gráfok listázása és megnyitása | `Operator.Read` |
| Létrehozás, szerkesztés, ellenőrzés és futtatás | `Operator.Write` és `Operator.Read` |
| Törlés | `Operator.Delete` |
| Töröltek listázása, visszaállítása és végleges törlése | `RawDatabase.Manage` és `Operator.Read` |

Válassza az **Új gráf** gombot. A vászon palettája kategóriánként felsorolja az
elérhető képességeket, köztük a generátorokat és átalakítókat. Egy képesség
kiválasztása entitáspiszkozatot ad a gráfhoz. Az erőforrásgomb üres szöveges
értéket hoz létre. Az új entitások csak a gráffal együtt mentődnek; a gráf
elvetése vagy az entitás mentés előtti eltávolítása nem hoz létre entitást. Meglévő entitások a
palettáról is hozzáadhatók. A **Gráf interfésze (opcionális)** portjai a teljes
gráfba vagy abból kifelé továbbítanak értékeket. A kötelező bemenetekhez az ellenőrzés előtt értéket
vagy kapcsolatot kell megadni. A gráf hivatkozásokat és helyi kapcsolatokat tárol, nem a
definíciók másolatát.
Az elérhetetlen szolgáltató csomópontjai nem jelennek meg a palettán. Az
elérhetőséget a futtatás előtt és az érintett csomópontok előtt újra ellenőrzi;
ha futás közben megszűnik, az érintett hatókör meghiúsul, a korábbi
mellékhatásokat nem vonja vissza.

A **Vászon** a vizuális szerkesztő. Keressen a palettán, majd kattintson vagy
húzzon onnan újrahasználható csomópontot, rögzített értéket vagy portot, húzza a csomópontokat az áthelyezéshez, és a
kimeneti portot egy kiemelt kompatibilis bemenethez az összekötéshez. Az összekötés cseréjét meg kell
erősíteni; a látható kapcsolatokkal ciklus nem
hozható létre. Csomópont vagy
részgráf bemeneti kapcsolatát kijelölés után a Delete billentyű törli; a
vásznon kijelölt csomópont a Delete billentyűvel vagy a **Kijelölt törlése**
gombbal távolítható el a gráfból; a rá mutató hivatkozásokat szükség esetén
frissíteni kell. A
gráfkimenet kapcsolata a részleteknél módosítható. A háttér húzásával a nézet
eltolható, a görgővel és gombokkal nagyítható, az **Illesztés** gombbal
visszaállítható. Válasszon csomópontot, rögzített értéket, portot vagy indítót
az újrahasználható definíció jobb oldali szerkesztéséhez. Az **Értékek és
kapcsolatok** alatt kompatibilis rögzített érték vagy másik entitás kimenete
választható ki az **Összekötés** gombbal, húzás és gráfport nélkül. Meglévő entitásnál a mentés új
entitásverziót hoz létre; egy verzió betöltésével és aktiválásával változtatható
meg a gráfok által használt aktív definíció. A vászon az aktív verziót mutatja,
nem az inaktív piszkozatot. A gráfon belüli beállítások csak
a kiválasztott elhelyezésre hatnak. Az új entitás módosításai a gráffal együtt
mentődnek; meglévő entitás mentetlen módosításainak elvetésére a szerkesztő rákérdez.
A pozíciók a
gráffal együtt, más felhasználók számára is láthatóan mentődnek. A részleteknél
a bemenethez érték adható meg vagy a vásznon összeköthető; a gráfbeli bemenetek
felülírják az újrahasználható csomópont alapértékeit. A részletek fejléce
mutatja a kijelölt elem típusát, és törlés, illetve bezárás gombot kínál. Minden
bemenet külön kártya: kék szél jelzi a kapcsolatot, zöld a megadott értéket,
borostyánszín a hiányzó kötelező értéket. Az újrahasználható definíció a
**Definíció és alapértékek** szakaszban található.

HTTP-kéréshez adja hozzá a **HTTP-kérés** elemet, majd adja meg vagy kapcsolja
össze az `url` és `method` értékét. Nincs szükség célengedélyezési listára.
Az elem `status`, `headers` és `body` értékeket ad vissza; a törzs a válasz
karakterkészletével (ennek hiányában UTF-8-cal) dekódolt egyszerű szöveg. A kérések
belső szolgáltatásokat is elérhetnek, ezért az `Operator.Write` jogosultságot
csak megbízható felhasználók kapják meg, és szükség esetén a hálózati
hozzáférést az alkalmazáson kívül kell korlátozni.

Szöveg kódolásához vagy dekódolásához adja hozzá az **Átalakítás** elemet, és
válassza ki a `format` (`base64`, `base64url`, `hex`, `url`, `form-url`, `html`
vagy `json-string`) és a `direction` (`encode` vagy `decode`) értékét. Egy
szöveghez a `value`, szöveglistához a `values` bemenetet kösse be.

A **Számítás** a kifejezés feldolgozása, a listaparaméterek kibontása és az
aggregátumbemenetek átalakítása közben, valamint kiértékeléskor is figyeli a
megszakítást.

Szövegből osztályozható rekordok készítéséhez használja a **Szövegművelet**
elemet `split` művelettel, adja meg a `separator` elválasztót, és kösse a
`texts` kimenetét a **Szöveges rekordok** elemhez. A `field` bemenet a rekord
nem üres, pont nélküli mezőnevét adja meg (alapértéke `value`); ezt a nevet használja az osztályozás
illesztési kulcsaiban és feltételeiben. Az illesztési kulcsoknak egyedinek kell
lenniük; a felbontás nem távolítja el az ismétlődéseket.

A **Listaelem lekérése** a nulla alapú `index` alapján választ egy `value`
listából vagy `texts` szöveglistából. Az **Objektummező lekérése** a `value`
objektum `field` mezőjét választja ki, a kis- és nagybetűk megkülönböztetésével.
Csak a kiválasztott típus kimenete jelenik meg (`text`, `texts`, `secret`,
`number`, `boolean`, `date`, `time`, `dateTime`, `list` vagy `object`); a
`secret` hivatkozás, nem feloldott titok. Hiányzó mező vagy érvénytelen,
határon kívüli index hibát okoz.
A **Rekord keresése** a `value` listából azt az objektumot választja ki, amelynek
szöveges `field` mezője megegyezik a `match` értékkel, a kis- és nagybetűk
megkülönböztetésével. A mező nélküli rekordokat kihagyja; nem objektum rekord,
nem szöveges mező, hiányzó vagy többszörös találat esetén hibát jelez. Az
`object` kimenet az **Objektummező lekérése** elemre köthető, például egy
fájllista `id` mezőjének lekéréséhez. A keresést és a kiválasztott értékeket
a beállított elem-, szöveg- és strukturális mélységkorlát határolja.

A **Nyelvfüggetlen oldalverzió olvasása** elem az oldal GUID-ját az `id`,
pozitív egész verzióját a `version` bemeneten várja. A `result` objektum
`id`, `version`, `title`, `slug` és `content` mezőket tartalmaz. Operator és
Site olvasási jogosultság kell hozzá; a korhatárt a futtató azonosítója
alapján ellenőrzi. Nyelvhez rendelt, nem hozzáférhető vagy hiányzó verzió
esetén hibát jelez; az eredményre a beállított szövegkorlát érvényes.

A **Listaelem hozzáadása** listát készít vagy az opcionális `source` listához
fűz. Az **Objektummező hozzáadása** objektumot készít vagy az opcionális
`source` objektumhoz ad egy `field` mezőt. Pontosan egy típusos bemenetet
adjon meg (`text`, `texts`, `secret`, `number`, `boolean`, `date`, `time`,
`dateTime`, `list` vagy `object`), és a `list` vagy `object` kimenetet kösse
a következő elemhez. A meglévő bemenetek nem módosulnak; az ismétlődő
mezőneveket a kis- és nagybetűk megkülönböztetésével elutasítja. A titkos
bemenetek hivatkozások maradnak, nem feloldott értékek. Ugyanazok az elem-,
szöveg- és mélységkorlátok érvényesek.

Az **CSV feldolgozása** és **TSV feldolgozása** a `value` bemenet szövegét
olvassa a CsvHelper használatával, beleértve az idézett mezőket, az idézőjel-escape-et és a mezőn belüli
sortöréseket. A `header` igaz értéke az első sort használja mezőnévként;
helyette a `columns` szöveglistában is megadhatók nevek. Nevek nélkül minden
sor szövegértékek listája, nevekkel pedig osztályozható objektum. A sorok
oszlopszáma egyezzen, a nevek nem lehetnek üresek vagy ismétlődők. A beolvasott
sor cellakorlátját a mezők előállítása előtt ellenőrzi; korlát feletti sornál
erőforráshiba előzheti meg a hibás mező jelzését. A **Fix
hosszúságú rekordok feldolgozása** pozitív egész szélességek `widths` listáját
és opcionális `columns` neveket használ. A szélesség UTF-16-kódegységekben
értendő; minden sor pontosan a szélességek összegének feleljen meg, és a
mezőhatár nem vághat ketté Unicode-helyettesítőpárt. Minden feldolgozott érték
szöveg marad; a beállított szöveg- és elemszámkorlátok érvényesek.

A **HTML feldolgozása** HTML5 dokumentumként értelmezi a bemenetet, és az
`html` gyökerelemet `name`, opcionális `namespace`, `attributes` (`name`/`value` objektumok listája)
és rendezett `children` (elemobjektumok, szövegek vagy `comment` mezős
objektumok) mezőkkel adja vissza. A sablonok tartalma is szerepel. A HTML
hibajavítása elemeket, például `html`, `head` és `body` elemet szúrhat be
vagy rendezhet át; a doctype és a gyökéren kívüli megjegyzések kimaradnak.
Szkriptek nem futnak, külső erőforrások nem töltődnek le. Ez feldolgozó,
nem tisztító: az eredmény veszélyes HTML-adatot is tartalmazhat. A beállított
szöveghossz-, strukturáltmélység- és elemszámkorlát érvényes; az elemszám
a feldolgozott tokeneket is korlátozza. A mélység- és faelemkorlátot az
AngleSharp DOM felépítése után ellenőrzi; az átalakítás a gyermekek sorba
állítása előtt vizsgálja az elemkeretet.

A **JSON eszköz** és az **XML eszköz** `function` bemenetén választható a
`validate`, `validate-schema`, `parse`, `minify` vagy `beautify` művelet.
Az XML a `validate-dtd` és `validate-standalone-dtd` műveletet is támogatja.
A megfelelő ellenőrzéshez `schema` vagy `dtd` bemenet szükséges. Az ellenőrzés
`valid`, a formázás `result`, a feldolgozás XML esetén `object`, JSON esetén
a megfelelő típusú kimenetet adja. Csak a kiválasztott művelet kimenete készül el.

A **Tömörítő eszköz** és a **Kitömörítő eszköz** `format` bemenetén a `zip`,
`tar`, `gzip`, `tar-gz`, `xz` vagy `tar-xz` formátum választható. Tömörítéskor
a ZIP, TAR, TAR.GZ és TAR.XZ `entries` listát, a GZIP és XZ base64 `value`
értéket fogad; a kimenet base64 `result`. Kitömörítéskor a bemenet base64
`value`, a kimenet archívum esetén `entries`, GZIP és XZ esetén base64
`result`. A régi egyedi képességek a meglévő gráfok és újrafelhasználható
entitások számára továbbra is rendelkezésre állnak.

A **JSON-szintaxis ellenőrzése** logikai értéket ad vissza. A **JSON
feldolgozása** a gyökérérték típusának megfelelő `object`, `list`, `text`,
`number` vagy `boolean` kimenetet adja. A feldolgozás elutasítja a null
értékeket, az ismétlődő objektumneveket és az Operator decimális számaként
pontosan nem ábrázolható számokat. A **JSON tömörítése** és **JSON formázása**
megőrzi a JSON-értékeket, beleértve a null értékeket is. A strukturált adatok
mélységét az `operator.json` fájl `OperatorExecution:MaximumStructuredDataDepth`
beállítása korlátozza. A **JSON ellenőrzése sémával** egy 2020-12-es verziójú
`schema` alapján logikai eredményt ad a `value` értékre; érvénytelen séma
esetén hibát jelez. A ciklusmentes helyi JSON Pointer és horgony `$ref`
hivatkozásokat támogatja. A `pattern` és `patternProperties` korlátozott,
literálokat, karakterosztályokat, `.`-ot és horgonyokat tartalmazó mintákat fogad el;
a `\d`, `\s`, `\w`, ezek nagybetűs komplementerei, az escape-elt írásjelek,
valamint a `\b` és `\B` szóhatárolók használhatók.
A mintában egy `*`, `+`, `?`, `{n}`, `{n,}` vagy `{n,m}` kvantor
szerepelhet. A horgony nélküli, további mintaszöveggel követett ismétlésre
konzervatív négyzetes munkabecslés vonatkozik, ezért hamarabb elérheti a
munkakorlátot. A megadott darabszámok nem haladhatják meg az
`OperatorExecution:MaximumTextCharacters` értékét. A `|` rögzített szélességű
alternatívái támogatottak, ha a minta nem tartalmaz kvantort. A többi kvantort,
a csoportokat, az alternáció és ismétlés kombinációját, valamint a
visszahivatkozásokat elutasítja.
Külső, ciklikus, dinamikus és rekurzív hivatkozásokat és beágyazott `$id`-t nem
támogat; külső sémát nem tölt le. A `format` a verzió alapértelmezett
szókincsének megfelelően annotáció marad. A kiértékelést az
`OperatorExecution:MaximumJsonSchemaEvaluations` beállítás becsült munkakorlátja
határolja; a mintákat az `OperatorExecution:MaximumRegexPatternCharacters` is korlátozza.
A JSON Schema könyvtár a mintaillesztéshez saját öt másodperces időkorlátot
használ; ezt az `OperatorExecution:RegexTimeoutMilliseconds` nem állítja be.

A YAML-szintaxisellenőrző és a formázók dokumentumfolyamokat fogadnak. A
**YAML feldolgozása** egy dokumentumot vár, és `object`, `list`, `text`,
`number` vagy `boolean` kimenetet ad. A feldolgozás elutasítja a null
értékeket, a nem szöveges vagy ismétlődő kulcsokat, az összevonási kulcsokat,
a nem támogatott tageket, a ciklikus aliasokat és a pontosan nem ábrázolható
számokat. A formázás megőrzi az aliasokat és a dokumentumok értékeit, de a
megjegyzéseket nem. A szöveg-, elemszám- és mélységkorlát YAML-ra is érvényes.

Az **XML-szintaxis ellenőrzése**, az **XML ellenőrzése DTD-vel** és az
**XML ellenőrzése XSD-vel** logikai értéket ad vissza. A DTD-ellenőrző a
dokumentum belső DTD-jét vagy az opcionális `dtd` bemenet belső deklarációit
használja; megadott DTD mellett a dokumentumban nem lehet DOCTYPE, a DTD-ben
pedig `]>`. Az **XML ellenőrzése önálló DTD-vel** kötelező `dtd` bemenete
külső részhalmaz dokumentumát fogadja, feltételes szakaszokkal és opcionális
szövegdeklarációval. Az XML nem tartalmazhat DOCTYPE-ot. A `dtd` bemenet már
dekódolt szöveg, ezért a kódolási deklarációja nem alakítja át azt.
Külső entitást, más DTD-t vagy XSD importot/include-ot nem tölt le.
Az érvénytelen vagy külső sémák hibát okoznak. Az XSD `pattern` ASCII betűket,
számjegyeket, szóközt, aláhúzást, kötőjelet, alternációt, helyettesítő
karaktert, tagadó és egyszerű karakterosztályokat támogat, legfeljebb egy,
a minta végén álló `*`, `+` vagy `?` kvantorral, valamint `{n}`, `{n,}` és
`{n,m}` darabszámú ismétléssel.
Támogatja a `\d`, `\D`, `\s`, `\S`, `\w`, `\W`, `\i`, `\I`, `\c` és `\C`
karakterosztály-escape-eket, a Unicode-kategória és -blokk escape-eket
(`\p{...}` és `\P{...}`), a `\n`, `\r`, `\t` escape-eket és az escape-elt
mintabeli írásjeleket.
A darabszámok nem haladhatják meg az `OperatorExecution:MaximumTextCharacters`
értékét. A többi mintaszerkezetet elutasítja. A minta hosszát az
`OperatorExecution:MaximumRegexPatternCharacters`, az XSD ellenőrzés becsült
munkáját az `OperatorExecution:MaximumXmlSchemaEvaluations` korlátozza.

Az **XML feldolgozása** a gyökérelemet `name`, `attributes` és rendezett
`children` mezős objektumként adja vissza; a bővített nevek alakja
`{névtér}helyi-név`. Az attribútumok `name` és `value` mezős objektumok,
a gyermekek szöveget, elemeket, megjegyzéseket és feldolgozási utasításokat
tartalmazhatnak. A CDATA szöveggé alakul; a deklaráció és a DOCTYPE nem része
az eredménynek. Az **XML tömörítése** eltávolítja a gyermekelemek körüli
csupa üres karakteres szöveget vegyes szöveg hiányában, kivéve az
`xml:space="preserve"` esetét; az **XML formázása** ahol lehet, behúz.
A szöveg-, elemszám- és mélységkorlát XML-re is érvényes.

A ZIP, TAR, TAR.GZ és TAR.XZ tömörítés `name` és base64-kódolt `data` mezőket
tartalmazó objektumok listáját fogadja; a kibontás ugyanilyen listát ad vissza.
A **Archívumbejegyzés hozzáadása** a relatív `name` és base64 `data` értékből
listát készít, vagy a `value` bemeneten megadott listához fűz. Több fájlhoz
fűzze egymás után az elemeket, majd a `result` kimenetet kösse egy archívumot
készítő tömörítőhöz. Minden bejegyzést ellenőriz, és ugyanazokat a név-, adat-
és méretkorlátokat alkalmazza, mint a tömörítés; fájlt nem ír.
A **Archívumbejegyzés kiválasztása** ezt a listát a `value` bemeneten és a pontos,
kis- és nagybetűt megkülönböztető `name` nevet várja; a `result` a bejegyzés
base64-adatát adja. Hiányzó bejegyzés, ismétlődő vagy nem biztonságos név,
hibás bejegyzés vagy érvénytelen base64 esetén hibát jelez. UTF-8 szöveg
feldolgozásához kösse az eredményt az **Átalakítás** elemhez `base64` formátummal
és `decode` iránnyal, majd annak eredményét a feldolgozóhoz.
Az **Átalakítás** az UTF-8 BOM-ot kezdő karakterként megtartja; távolítsa el,
ha a következő feldolgozónak nem szabad látnia.
A GZIP és XZ tömörítés és kibontás bemenete és kimenete base64 szöveg. Csak egyedi,
relatív nevű normál fájlok támogatottak; hivatkozások és könyvtárak nem.
A GZIP és TAR.GZ kibontás támogatja az összefűzött GZIP-tagokat, a .NET
GZipDecoder használatával ellenőrzi a tagokat, és elutasítja a követő vagy
hiányos adatokat. A ZIP-bejegyzések ellenőrzőösszegét a SharpZipLib ellenőrzi.
Az archívumokra
és kibontott adataikra a szöveg- és elemszámkorlát vonatkozik. Az
`OperatorExecution:XzCompressionPreset` beállítás 0 és 9 között választja ki az
XZ tömörítési szintjét (alapértelmezés: 0); a nagyobb érték több erőforrást igényel.
A **Bináris adat hash-elése** a base64 `value` dekódolt bájtjainak hash-ét
számítja, például fájlolvasás vagy kibontás kimenetéből. Az opcionális
`algorithm` és a hash `encoding` értékei és alapértelmezései megegyeznek a
**Hash** elemével; a beállított szövegkorlát a bemenetre és a kimenetre is érvényes.
Az algoritmusok: MD5, SHA1, SHA256, SHA384, SHA512 és a kiszolgáló által
támogatott SHA3-256/384/512; a hash kódolása `hex`, `hex-upper`, `base64`
vagy `base64url`. Az MD5 és SHA1 biztonságkritikus integritásellenőrzésre nem alkalmas.

A **Gráf fájljainak listázása** és a **Feladat fájljainak listázása** a
`result` listában fájlmetaadatokat (`id`, `version`, `name`, `contentType`,
`length`), a `total` mezőben teljes darabszámot ad vissza. A `page` és a
`pageSize` pozitív egész; az oldal méretét az
`OperatorExecution:MaximumFileEntriesPerPage` és a listakorlát határozza meg.
A gráffájlok mindig az aktuálisan futó gráfhoz, az algráfokban is ahhoz
tartoznak; a feladat fájljai a teljes gyökérfeladathoz tartoznak.
A szülő elérhetőségét futáskor ellenőrzi.

A **Gráffájl metaadatainak lekérése** és a **Feladatfájl metaadatainak
lekérése** `id` azonosítót fogad, és a listázással azonos metaadatokat egy
`result` objektumban adja vissza; hiányzó fájlnál hibát jelez. A **Létezik a
gráffájl** és a **Létezik a feladatfájl** logikai értéket ad vissza. A
létezésvizsgálat csak a metaadatot ellenőrzi, a tárolt bájtok elérhetőségét
nem. Mind a négy csomópont ugyanazt a szülőhatókört és az `Operator.Read`
jogosultságot használja.

A **Gráf fájljának olvasása** és a **Feladat fájljának olvasása** egy `id`
fájlazonosítót fogad, majd a fájl base64-kódolt bájtjait a `result`, típusát
pedig a `contentType` mezőben adja vissza. A listázással azonos gráf- és
gyökérfeladat-hatókört, valamint szülőellenőrzést használ, `Operator.Read`
jogosultságot igényel, és hibát jelez, ha a fájl vagy tartalma nem elérhető.
A kódolt tartalom és a tartalomtípus együtt nem lépheti túl az
`OperatorExecution:MaximumTextCharacters` korlátot. A csomópont kimenete a
védett futási jelentésben is megmarad, így a jelentés olvasói a fájl tartalmát
is láthatják. A **Gráffájl olvasása szövegként** és a **Feladatfájl olvasása
szövegként** ugyanilyen hatókörrel, jogosultsággal és kimenetekkel közvetlenül
UTF-8 szöveget ad a feldolgozó csomópontoknak. Az opcionális UTF-8 BOM-ot
eltávolítják, az érvénytelen UTF-8-at elutasítják. Mind a nyers bájtszámnak,
mind a szöveg és a tartalomtípus együttes karakterszámának bele kell férnie az
`OperatorExecution:MaximumTextCharacters` korlátba; a tartalomtípus nem választ
karakterkódolást.

A **Gráffájl írása** és a **Feladatfájl írása** új fájlt hoz létre base64
`value` alapján; a szöveges változatok UTF-8-at írnak. A `name` és
`contentType` megadandó; a `result` az új fájl azonosítója. A névből
biztonságos fájlnév lesz, a médiatípus paraméterei nem tárolódnak. A bemeneti
szöveget, metaadatokat és fájlbájtokat az
`OperatorExecution:MaximumTextCharacters` korlátozza. Ezek a végrehajtási
csomópontok `Operator.Read` és `Operator.Write` engedélyt igényelnek,
ellenőrzik az élő szülőt, és nem próbálhatók automatikusan újra: minden
végrehajtás új fájlt hoz létre. A bemenetek a védett futási jelentésben is
megmaradnak. A fájlok egyedi törlésükig vagy a gráf, illetve gyökérfeladat végleges törléséig megmaradnak;
az árva fizikai tartalmat a külön ütemezett VFS-takarítás távolítja el.
A fájlok tartalma maga a beállított VFS-könyvtárban van, nem a titkosított
jelentésben.
A **Feltöltések** oldalon a jogosult felhasználó beállított oldalt és több
fájlt választhat. Egy beküldés a teljes köteghez egy futást indít. További
típusos bemenetek JSON-objektumban adhatók meg; az oldal fájlbemenetét ne
adja meg. Az adminisztrátor a **Beállítások > operator.json** alatt állítja be az oldalakat
az [API 1.0.0](../specs/operator-api-1.0.0.md) szerint.

A **Gráffájl törlése** és a **Feladatfájl törlése** az aktuális gráfhoz vagy
gyökérfeladathoz tartozó `id` fájl metaadatait végleg törli, és a `result`
mezőben `true` értéket ad. `Operator.Read`, `Operator.Write` és
`Operator.Delete` jogosultság szükséges; ellenőrzik az élő szülőt, és hibát
jeleznek hiányzó vagy más hatókörű fájl esetén. Ezek a végrehajtási
csomópontok nem próbálhatók automatikusan újra. A fizikai tartalmat később
az ütemezett VFS-takarítás távolítja el; a törlés nem állítható vissza.

Az **Időbélyeg** a futás idejét `text` (a `format` szerint), `unix` másodperc,
valamint típusos UTC `dateTime`, `date` és `time` értékként adja vissza.

A kapcsolatok és titkok a gráfszerkesztő saját fülein is kezelhetők a
gráfpiszkozat bezárása nélkül. A Snowflake-csomópontnál külön **Kapcsolatok
kezelése** gomb is található.

Snowflake-hez a **Titkok** fülön hozzon létre titkot, kivéve `ExternalBrowser`
hitelesítésnél. A **Kapcsolatok** fülön
válassza az **Új kapcsolat** lehetőséget és a **Snowflake** típust, töltse ki
az adatokat és mentse a kapcsolatot. A meglévő kapcsolatok a listából szerkeszthetők.
Ezután adjon hozzá **Snowflake-lekérdezés** elemet, válassza ki a
kapcsolatot és írja be az SQL-t. Az `ExternalBrowser` interaktív böngészőt
igényel az Operator szerverén, nem a távoli felhasználó gépén, ezért felügyelet
nélküli futtatásra nem alkalmas. A titok kiválasztott felhasználókra vagy
szerepkörökre korlátozható; üres tulajdonoslista minden jogosultnak hozzáférést
ad. Szerkesztéssel az érték a kapcsolatok módosítása nélkül cserélhető. RSA
kulcs generálható vagy importálható. Az érték megjelenítéséhez az Operator
olvasási és írási jogosultság mellett `OperatorFixtureSecrets.Read` is szükséges.
A `{{name}}` helyőrzőhöz az opcionális
`parameters` objektumban adható érték. Lásd a
[Snowflake útmutatót](../developer/operator-snowflake.md).

Az **Indítók metaadatai** nem indítják el a gráfot és nem figyelnek eseményeket.
A kézi futtatás és az ütemezés külön működik; a levélolvasóhoz hasonló
eseményforrások még nem valósultak meg.

Az **Elemek** fülön a csomópontok, rögzített értékek, gráfportok, részgráfok
és eseményindítók újrahasználható definíciói és gráfon belüli beállításai
választhatók ki szerkesztésre.
A gráfbeállítások között a függőségek és az osztályozás is szerepelnek. A
speciális hivatkozások azonosítókat és portneveket használnak. Törlés után a
megmaradó hivatkozásokat szükség lehet módosítani; szerkesztés után ellenőrizze
a gráfot. A titkos érték szolgáltató- és kulcshivatkozást, nem magát a titkot
tartalmazza.
A számértékek és verziószámok mentéskor megőrzik teljes pontosságukat.

Egy mentett gráf mellett válassza a **Hozzáadás részgráfként** gombot az aktív
verzió és tranzitív gyermekei hozzáadásához. A gráfverzió rögzített marad, de
az azon belüli entitáshivatkozások továbbra is az aktív verziót követik. A
hívások az elemmezőkben távolíthatók el.

Az **Ellenőrzés** futtatás nélkül ellenőrzi a képességeket, típusokat és
függőségeket. A **Mentés** nem végrehajtható piszkozatot is tárol. Meglévő gráf
mentése a megnyitáskor megfigyelt legújabb verziót használja; ütközéskor a
módosítások a szerkesztőben maradnak, ezért az újranyitás előtt másolja ki a szükséges
értékeket. Másik vagy új gráf megnyitása, illetve a szerkesztő Vissza és Mégse
gombja rákérdez a módosítások elvetésére.

A gráfverzió-választóval betölthetők a mentett verziók; az **Aktiválás** a
megjelenített, módosítatlan verziót teszi aktívvá. A gráf megnyitásakor az
aktív verzió töltődik be. Kifejezett aktiválás után az új mentés nem aktiválódik.
Korábbi, választás nélküli gráfoknál a legújabb verzió az aktív. Az ütemezés és
a részgráf a kiválasztáskori aktív gráfverziót rögzíti. A futás az entitások
aktív verzióit oldja fel és rögzíti. A szerkesztő megnyitáskor tölti be az
entitásverziókat; más felhasználó aktiválása után az előnézet frissítéséhez
nyissa meg újra az oldalt.

A **Futtatás** a mentett verziót hajtja végre, nem a mentetlen módosításokat.
Adja meg a kötelező bemeneteket, majd válassza a **Futtatás** gombot; a gráf
külső műveleteket is végezhet. Az összefoglaló állapotokat és diagnosztikai
kódokat tartalmaz, bemeneti vagy kimeneti értékeket nem.
Az új kézi és ütemezett futásokhoz tanúsítvánnyal védett Data Protection
szükséges; hiányában a futtatás nem indul el. A meglévő nyílt szövegű
pillanatképek változatlanok. Az adminisztrátornak mentenie kell a közös
kulcstárat és tanúsítványt.

Gráf ütemezéséhez engedélyezze a szolgáltatásfiókokat, és az `operator.json`
`OperatorSchedule:ServiceUserId` beállításában adja meg egy engedélyezett
szolgáltatásfiók azonosítóját. A fióknak `Operator.Write` és a gráf
képességeihez szükséges engedélyek kellenek. Az **Ütemezések** oldalon válassza
az **Operator gráf futtatása** műveletet, egy mentett verziót, majd adja meg a
bemeneteket típusos JSON-objektumként, például
`{"message":{"kind":"text","value":"hello"}}`. Az ütemezés ehhez a verzióhoz
kötődik; új verzió mentése nem módosítja. Az ütemező minden futáskor ellenőrzi
a szolgáltatásfiókot és aktuális jogosultságait. Ne adjon meg hitelesítő adatot
az ütemezés bemeneteiben.

A **Törlés** elrejti a gráfot. Fejlesztők megjeleníthetik és visszaállíthatják
vagy véglegesen törölhetik a törölt gráfokat. A végleges törlés nem lehetséges,
ha megőrzött szülőgráf vagy futás hivatkozik rá.

## Újrahasználható entitások

A vászon palettáján az **Adatkészletek** alatt válassza az **Új adatmodell**
gombot. Ez írási csomópontot ad hozzá és megnyitja a modellt a részleteknél.
Nevezze el, adjon hozzá típusos mezőket, és jelöljön ki legalább egy
azonosítómezőt. Az entitásszerkesztő mentésével frissülnek a csomópont portjai;
ezután kapcsolja össze vagy adja meg a kötelező értékeket. Az új modell csak a
gráffal együtt mentődik. A modell szerkesztéséhez válassza ki az adatkészlet
csomópontját; a mentett verziók előzménye és aktiválása a többi entitáshoz hasonló.

A palettán az adatmodell melletti kuka gombbal törölhető a modell. Csomópontjai
kikerülnek az aktuális gráfból, a tárolt rekordok megmaradnak; a még nem mentett
új modell egyszerűen elvetődik. A töröltek listázására jogosult felhasználók a
**Törölt adatmodellek megjelenítése** kapcsolóval és a **Visszaállítás** gombbal
állíthatják vissza. Végleges törlés az **Újrahasználható entitások** lapon érhető el.

További csomóponthoz az adatkészletnél válassza a **Rekord olvasása** vagy **Rekord írása**
műveletet, majd kapcsolja össze a típusos portokat. Olvasáshoz minden azonosító,
íráshoz minden kötelező mező szükséges. A hiányzó vagy a kiválasztott
modellverzióval nem kompatibilis rekord olvasása hibát jelez. Az írás létrehozza
vagy frissíti a rekordot. A futás kezdetén aktív modellverzió érvényes végig.

A mentett adatkészlet csomópontjának kiválasztásával vagy a modell
**Újrahasználható entitások** közötti megnyitásával kezelhetők az adatrekordok.
Új rekord típusos mezőkkel hozható létre; az
összetett objektumok és listák a részletes JSON-szerkesztőben adhatók meg.
Rekord szerkesztése előtt mentse a sémamódosításokat. A rekordelőzmény mutatja
az eredeti modellverziót; eltérő séma esetén a szerkesztéshez töltse be azt
a modellverziót. A módosítás a megfigyelt rekordverziót használja: ütközéskor
újranyitás előtt másolja ki a módosításokat. Azonosító nem változtatható meg
helyben, változatlan értékeknél nem keletkezik új verzió. A megtekintéshez
`Operator.Read`, a mentéshez `Operator.Write`, a törléshez `Operator.Delete`
szükséges; a töröltek listázása, visszaállítása és végleges törlése
`RawDatabase.Manage` engedélyt igényel. Megőrzött rekordok mellett a modell
nem törölhető véglegesen.

## Feladatjelentések

Az Operator szerkesztőben válassza a **Feladatjelentések** oldalt a védett
gyökérfutások és hívási hatóköreik megtekintéséhez. Az adatböngésző a
rögzített típusos értékeket, a tartalmazási kapcsolatokat és az egyező
értékű gráfkapcsolatokat mutatja. Az egyezés nem bizonyítja a futásidejű
eredetet. Kereséssel és kijelöléssel vizsgálhatók az elemek és kapcsolatok;
a gráf mozgatható, nagyítható és billentyűzettel is kezelhető. Az osztályozás
és a gráfdefiníció külön jelenik meg. A jelentések érzékeny adatokat
tartalmazhatnak; megtekintésükhöz `Operator.Read` szükséges. A régebbi v2
pillanatképekben hiányozhatnak a be- és kimenetek, a nyílt szövegű és v1
pillanatképek nem szerepelnek. Az automatikus megőrzés az `operator.json`
állományban állítható be: az `OperatorReportRetention.RetentionDays` pozitív
értéke bekapcsolja, a nulla kikapcsolja; a `MaxGroupsPerSweep` korlátozza az
óránként törölt futáscsoportok számát. A megfelelő lejárt védett csoportok
együtt, végleg törlődnek; a futó gyökeret vagy gyermeket, illetve régi/nyílt
szövegű verziót tartalmazó csoportok megmaradnak. Az életkort az auditált
létrehozási idő határozza meg.

## Entitásverziók kezelése

Az **Újrahasználható entitások** oldalon független csomópont-, rögzített érték-,
port- és indítódefiníciók kezelhetők. A csomóponthoz válasszon regisztrált,
engedélyezett képességet, és szerkessze a típusos bemeneti alapértékeket. A
rögzített érték szövegként vagy szöveglistaként szerkeszthető; más tárolt
értékek a részletes JSON-szerkesztőben maradnak elérhetők. Az indítók
paraméterei is típusos JSON-t használnak. A mentés a megnyitott verzió
alapján új verziót hoz létre. Ütközéskor a legújabb verzió újranyitása előtt
másolja ki a módosításokat. Az előzményválasztó mentett verziókat tölt be; a
korábbi verziók csak olvashatók. A legújabb és az aktív verzió külön látható.
Válasszon és töltsön be egy verziót, majd az **Aktiválás** gombbal tegye
aktívvá. Külön választás nélkül a legújabb az aktív; további mentések nem
módosítják a kifejezett választást. A törlés elrejti az összes verziót; a
fejlesztő megjelenítheti és visszaállíthatja vagy véglegesen törölheti a
törölteket. A végleges törlés minden verziót eltávolít, de nem lehetséges,
ha egy megőrzött gráfverzió (törölt gráfé is) vagy futás hivatkozik az entitásra.
