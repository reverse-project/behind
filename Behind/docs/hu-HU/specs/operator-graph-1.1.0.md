# Operator gráfok és végrehajtás 1.1.0

Állapot: Aktuális. Ez a verzió az opcionális vászonelrendezéssel bővíti az
Operator gráfcsomag-szerződését; nem módosítja az alkalmazás kiadási verzióját. JSON-séma:
[operator-graph-1.1.0](../../schemas/operator-graph-1.1.0.schema.json).

Ez a séma a belső `OperatorGraphDocument` feloldott tartományi csomagját és a
jelentésekben használt gráfdefiníciókat írja le. Nem a tárolt gráfverzió vagy a
gráf API-útvonalak formátuma; ezek
[operator-gráftérképeket](./operator-graph-map-1.0.0.md) használnak.

## Csomag és verziózás

A dokumentum pontosan `schemaVersion`, `graph` és `childGraphs` mezőt tartalmaz.
A verzió `1.1.0`, ha a gyökér- vagy bármely gyermekgráfban van `layout`;
egyébként a szerializáció továbbra is `1.0.0` verziót ír. Az olvasók mindkét
verziót elfogadják, és feldolgozás előtt a megfelelő sémát választják.
A változatlan 1.0.0 szerződés nem engedélyezi a `layout` mezőt; az 1.1.0
szerződés igen.
A `graph` önállóan futtatható gyökérdefiníció. A `childGraphs` minden
közvetetten is hivatkozott gyermekverziót egyszer tartalmaz, a gyökér nélkül.
A hívások `{ "key": "<uuid>", "version": <nemnegatív egész> }` hivatkozást őriznek.
Az import/export nem cserél azonosítót vagy helyettesít újabb verzióval.

Az `OperatorGraphDocument.Create(root, availableGraphs)` összegyűjti a teljes
hivatkozási lezárást, a beágyazott hívásokhoz és azok definíció-újrafelhasználásához
szükséges gyermekekkel együtt. A szerializáció `JsonConverterFactory` alapú;
a `TypeDescriptor.GetConverter(typeof(OperatorGraphDocument))` JSON-szöveget kezel.
Az import ellenőrzi a sémát és a csomag lezárását. Hiányzó/ütköző verzió,
rekurzív hivatkozás, nem hivatkozott többletgráf, ismeretlen verzió,
tulajdonság vagy diszkriminátor kifejezett hibát okoz.

Az import a gyökeret és gyermekeket együtt, memóriában állítja helyre; nem
ment adatbázisba és nem telepít képességeket. A teljes port-, entitáshivatkozás-,
szakasz- és képességellenőrzés a végrehajtás előtti `Resolve` feladata.

Az 1.0.0 szerződés változatlanul elérhető az elrendezés nélküli dokumentumokhoz.
A dokumentumokat érvényesítő fogyasztóknak a `schemaVersion` alapján kell
kiválasztaniuk a megfelelő sémát. Elrendezést tartalmazó dokumentum
1.0.0-kizárólagos fogyasztónak küldéséhez törölni kell a `layout` mezőt a
gyökérből és minden gyermekgráfból, majd 1.0.0-ként exportálni. Verzió nélküli
és jövőbeli verziójú dokumentumhoz nincs automatikus felismerés vagy migráció.
A további szerződésváltozásokhoz új szemantikus verzió, specifikáció és séma
szükséges, a korábbi verziók megtartásával.

## Gráfalak

Az opcionális `layout` a vászonelemek kulcsaihoz -1000000 és 1000000
közötti egész `x` és `y` koordinátákat rendel. Az elrendezés verziózott,
de a végrehajtást nem befolyásolja.

Minden gráf mezői: `id`, `name`, `nodes`, `dependencies`, `fixtures`, `triggers`,
`errorPolicy`, `classification`, `inputs`, `outputs`, `subgraphs`, `reusedNodes`.
A gyűjtemények kötelezőek; null helyett üres tömböt/objektumot használnak.
A hiányzó osztályozás és csomópont-/hívási hibafelülírás null.
Az enumok a séma pontos camel-case szövegei; számmal nem adhatók meg.
A nevek/térképkulcsok nem üresek, az UUID-azonosítók nem lehetnek nullazonosítók.

- Képességhivatkozás: modulelőtagos `key` és szöveges `version`.
- Port: `name`, `type`, `required`. Gráfkimenet: `name`, `type`, kötött `value`.
- Csomópont: `id`, `name`, `capability`, `inputs`, opcionális `errorPolicy`.
- Részgráfhívás: `id`, `name`, `childGraphId`, `inputs`, `outputMappings`
  (szülői álnév a gyermekkimenet nevéhez), opcionális `errorPolicy`.
- Újrafelhasznált csomópont: `id`, `name`, `definition`, bemenetfelülírások és
  opcionális `errorPolicy`. A forrás csomópontdefiníció, nem érték.
- Kifejezett függőség: az adott gráf `source` és `target` azonosítója.
- Készlet: `id`, `name`, típusos `value`.
- Indító: `id`, `kind`, típusos `parameters`. A gyermek meghívása nem indítja
  el külön annak kézi/eseményes/ütemezett/infrastruktúra-indítóit.

A bemeneti `kind`: `literal`, `fixture`, `output`, `graphInput`, `entity`.
További mezőik rendre: `value`, `fixtureId`, `nodeId`/`port`, `port`, `reference`.
Az entitáshivatkozás rendezett hívási UUID-kból álló `invocationPath` és `entity`.
Entitásfajták: `fixture`, `node`, `nodeInput`, `nodeOutput`, `graphInput`,
`graphOutput`, a séma szerinti azonossági/portmezőkkel. Az üres útvonal az
aktuális gráfot, a beágyazott útvonal egy konkrét hívást azonosít, nem globális
közös gyermekvégrehajtást.

Értékfajták: `text`, `textList`, `secret`, `number`, `boolean`, `date`, `time`,
`dateTime`, `list`, `object`. Skalárnál `value`, gyűjteménynél `values` a mező.
Az objektum neveket köt típusos értékekhez. A titok kizárólag `provider` és
`key` hivatkozás, sosem nyílt hitelesítő adat. Dátum: `yyyy-MM-dd`; idő:
`HH:mm:ss`, opcionális másodperctörttel; dátumidő: eltolással.

A csomag privát szöveget és védett titokazonosítót tartalmazhat. Jogosultsághoz
kötött export, nem nyilvános dokumentum; tartalma nem kerülhet naplóba.

## Motorszerződés

Az `OperatorExecutionEngine` hosztfüggetlen tartományi viselkedés, nem webes
háttérszolgáltatás. A hoszt `IOperatorNodeExecutor` adaptereket, élő
`IOperatorExecutionAuthorization` ellenőrzést és naplózót ad. Ezek jelenleg
hosztadapter-felületek; a közös modulközreműködő-regisztráció külön integráció.

Az `ExecuteAsync` verziózott futásazonosítót, gyökér-/gyermekdefiníciókat,
végrehajtóazonosságot, korrelációt/órát, gyökérbemeneteket, hosztfajtát és
megszakítást fogad. Érvénytelen futásazonosító `Validation` hibát ad.
Elfogadott futásnál ellenőrizni kell a `Run.Status` mezőt: érvényes eredmény
hibás futást is leírhat. Az eredmény gyökér- és hívási hatókörű gyermekfutásokat,
csomópontdiagnosztikát, osztályozást és elérhető deklarált kimeneteket tartalmaz.

1. A feloldás rögzíti a definíciókat, ellenőrzi a teljes szakaszos tervet és
   gyökérbemeneteket, és adapterhívás előtt jogosultságot ellenőriz.
2. Az adatgyűjtés a regisztrált gyűjtési képességeket futtatja.
3. A végrehajtás a végrehajtási képességeket és újrafelhasznált csomópontokat futtatja.
4. Az opcionális osztályozás szabályokat futtat és értékeket hasonlít össze.

Az első motor sorosan, a determinisztikus összetett sorrendben fut.
A gyökér/gyermek közös azonosságot, korrelációt, megszakítást és rögzített UTC
órát használ, de saját futásazonosítója/eredménye van. A kötelező függőségnek
sikerülnie kell; opcionális adatbemenet hiba után elhagyható. A kifejezett
függőség kötelező marad. A hatókörök közti kötés a tényleges termelőre mutat;
végrehajtási kimenetnek nem kell a gyermek osztályozására várnia.

A motor adapterhívás előtt újra ellenőrzi a jogosultságot, kihagyási szabály
ezt nem kerülheti meg. Az adapter típusos bemeneteket és futásonként,
hívásonként, csomópontonként stabil idempotenciakulcsot kap. Az engedélyezett
titokhivatkozást privát módon oldja fel; hitelesítő adatot nem adhat vissza
szokásos kimenetként. A kimenet nevének/típusának egyeznie kell a deklarációval,
és a kötelező portokat tartalmaznia kell.

Az adapter `Validation` hibája és `OperatorExecutionException` a csomópont/gráf
kihagyási/leállítási szabályát követi. Kihagyásnál hibás csomópont és kihagyott
kötelező függők maradnak; a futás csökkentett sikerű, hamis kimenet nincs.
A leállt gyermeket a szülői hívás szabálya kezeli. Osztályozási/exporthiba a
saját gráf szabályát követi. Váratlan programozási kivétel a hosztfelügyelethez
jut, nem nyelődik el. Megszakításkor megszakított futás keletkezik.
A napló futást/csomópontot/kódot tartalmaz, nem adatot vagy diagnosztikatörzset.

E verzióban nincs automatikus újrapróbálás, tartós ellenőrzőpont, elosztott
foglalás vagy kész mellékhatások automatikus visszagörgetése. A produkciós hoszt
külön ad tárolást, befogadást/foglalást, szolgáltatóadaptert és életciklust.
A motor önmagában nem ad táblát, HTTP-végpontot, konzolalkalmazást vagy
infrastruktúra-vezérlőt.

## Osztályozás

Az elvárt/megfigyelt érték objektumlista. A `matchingKeys` skalármezőket nevez
meg; hiányzó/nem skalár kulcs, ismétlődő kulcs vagy hibás rekord kifejezett
osztályozási hiba. A `MatchKey` típuselőtagos invariáns szövegek JSON-tömbjét
adja; dátumidőnél UTC-re normalizál. Az `a` szöveges azonosító: `["text:a"]`.
Titok nem lehet illesztési kulcs.

A szabály `result` kimenete minden elemre érvényes logikai érték vagy
kanonikus kulcsokat logikai értékekhez kötő objektum. A figyelmen kívül hagyó
csomópont is ezt használja; hiányzó ignore-bejegyzés nem kihagyott elemet
jelent. Egyező elem hiányzó predikátumbejegyzése értékelési hiba.

A kifejezett ignore a hiány/többlet összehasonlítása előtt érvényesül.
Csak elvárt elem: hiányzó; csak megfigyelt: többlet. Minden predikátumnak
megfelelő egyező elem sikeres. Hamis predikátum szabálysértés, nem sikeres,
hiányzó vagy többletelem. Hiánnyal/többlettel/szabálysértéssel végzett sikeres
értékelés végrehajtási siker, de nem kielégítő jelentés.

Hibás/kihagyott szabály nem teljes jelentést ad (`IsComplete = false`), nem
sikeres/figyelmen kívül hagyott elemet. Az `IsSatisfied` teljes, érvényes,
szabálysértés/hiány/többlet nélküli jelentést követel. Kihagyott osztályozási
hiba szintén nem teljes jelentést és csökkentett sikerű futást hagy.
