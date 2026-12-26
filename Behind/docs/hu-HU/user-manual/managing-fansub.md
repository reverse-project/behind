# FanSub

A FanSub egy közösségi fordításokat kezelő opcionális modul. Telepítése és
bekapcsolása esetén a főmenüben megjelenik a **Katalógus**, a
**Fordítócsapatok** és a **Wiki** oldal. Az egyes oldalakra és tartalmakra
továbbra is érvényesek a hozzáférési és tartalmi korlátozások.

## Böngészés és olvasás

A sorozatok és franchise-ok kereséséhez nyissa meg a **Katalógus** oldalt
(`#/fansub/catalog`). Az eredmények fordítócsapat, műfaj, formátum vagy
állapot szerint szűrhetők; a szűrés törléséhez válassza a **Szűrők törlése**
lehetőséget. A katalóguselemek az elérhető fordítási nyelveket és a közreműködő
csapatokat is megjelenítik. Egy elem megnyitása után böngészhet a művek, a
kapcsolódó művek, kötetek vagy évadok, illetve fejezetek vagy epizódok között.
A megfelelő műnél vagy résznél a közzétett fordítások is megnyithatók.
A nyilvános csapatlistában és -profilokon a csapat logója is megjelenik, ha van.

Nyisson meg egy közzétett kiadást az olvasó használatához. Választhat egyetlen
kép vagy kétoldalas nézet között, a képeket az elérhető szélességhez vagy a
képernyőhöz igazíthatja, és a vezérlőkkel lapozhat. A letölthető archívum és az
egyéb fájlok, illetve hivatkozások akkor jelennek meg, ha rendelkezésre állnak.
Bejelentkezve elmentheti az olvasó beállításait a fiókjába.

A kedvencjelölőkkel sorozatot vagy franchise-t, művet, illetve műrészt menthet
a profiljába. Egy mű vagy az olvasóoldala mellett válassza a
**Feliratkozás a kiadásokra** lehetőséget, ha alkalmazáson belüli értesítést
szeretne kapni új kiadás vagy módosítás közzétételekor. Az értesítéseket az
[Értesítések](./notifications.md) oldalon kezelheti.

## Fordítócsapatok

A **Fordítócsapatok** oldalon (`#/fansub/teams`) böngészheti a csapatok
profiljait és közzétett műveit. Új csapat javaslatához jelentkezzen be, majd a
katalógusból válassza a **Fordítócsapat regisztrálása** lehetőséget. Adja meg a
csapat nevét, rövid kódját és leírását; a névsor és a webhely opcionális. A
kérelmet a moderátorok bírálják el. Az űrlaphoz nem lehet csapatlogót csatolni;
azt később egy moderátor adhatja hozzá.

## Wiki

A közzétett oldalak kereséséhez és olvasásához nyissa meg a **Wiki** oldalt
(`#/fansub/wiki`). A Wiki oldalai más közzétett oldalakra és kapcsolódó
katalóguselemekre hivatkozhatnak.

## FanSub adminisztráció

A FanSub adminisztrációs oldalai csak akkor jelennek meg, ha a modul telepítve
van, és a fiókja rendelkezik a megfelelő engedélyekkel. Az
**Adminisztráció > FanSub adminisztráció** oldalon (`#/manage/fansub/admin`)
az Ön számára elérhető szakaszokat használhatja:

- A **Katalógus** és **Műfajok** szakasz a katalóguselemeket, műveket,
  részeket, aliasokat, kapcsolatokat és műfaj-hozzárendeléseket kezeli.
- A **Csapatok** szakasz kezeli a csapatprofilokat és a csapatregisztrációs
  kérelmeket.
- A **Fordítási kiadások** szakasz kiadásvázlatokat hoz létre és szerkeszt,
  beleértve az oldalakat, a részt vevő csapatokat és az ellenőrzőlistát.
  A beküldéshez kiválasztott csapatnak részt kell vennie a vázlatban. Ha a
  csapatnak van regisztrációs előzménye, a részt vevő profilverzióhoz függőben
  lévő vagy jóváhagyott regisztrációnak kell tartoznia. Az ellenőrzőlista a
  teljesítést és azt is jelzi, hogy a fiók közzéteheti-e azonnal a kiadást;
  ehhez moderátori engedély és egy részt vevő csapathoz tartozó tagság szükséges.
- Az azonnali közzétételre nem jogosult beküldők a **Feltöltés és beküldés vagy
  közzététel** lehetőséget választják; a szerkesztő feltölti a kiválasztott
  fájlokat, majd az adott verziót elbírálásra küldi. Jóváhagyás után tegye
  közzé a vázlatot. A részt vevő csapathoz tartozó, erre jogosult moderátor
  számára megjelenik a **Feltöltés és közzététel** lehetőség, amellyel egyetlen
  művelettel beküldheti, jóváhagyhatja és közzéteheti a kiadást. Az ilyen
  moderátor egy már függőben lévő beküldést is jóváhagyhat és közzétehet; az
  elutasított beküldés nem tehető közzé. Az átdolgozott vázlat jóváhagyásáig és
  közzétételéig a jelenlegi kiadás marad elérhető.
- Az **Elbírálás** szakasz kezeli a kiadásbeküldéseket és döntéseket.
- A **Csapattagsági fiókok elbírálása** szakasz a fiók-összekapcsolási és
  eltávolítási kérelmeket bírálja el.
- A **Wiki** szakasz szerkeszti és közzéteszi a Wiki oldalait.

Az oldal csak az engedélyezett szakaszokat jeleníti meg. Ha a modul telepítve
van, a Beállításokban érhetők el többek között a képekre és kiadásimportokra
vonatkozó FanSub-korlátok. A modul kikapcsolható a katalógus, csapatok, kiadások
és Wiki adatok törlése nélkül.
