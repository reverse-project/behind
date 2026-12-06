# Operator gráftérképek 1.0.0

A [séma](../../schemas/operator-graph-map-1.0.0.schema.json) olyan gráfverziót
ír le, amely az újrafelhasználható Operator-entitások definícióinak beágyazása
helyett azok állandó `entityId` azonosítójára hivatkozik. A csomópontok és
értékkészletek elhelyezése saját azonosítót, a portok gráfon belüli nevet
kapnak. A bemenetek, függőségek, részgráf-hívások, osztályozás, hibakezelési
szabályok és elrendezés a gráftérkép részei. A csomópont bemeneti kötései
felülírják a hivatkozott entitás alapértelmezett értékeit.

Ellenőrzéskor és végrehajtáskor minden hivatkozás az entitás aktuális aktív
verziójára oldódik fel. A nem elérhető vagy törölt entitás feloldási hibát okoz.
A futás rögzíti a kiválasztott entitásverziókat, és végig ugyanazt a feloldott
pillanatképet használja. Az ütemezett feladatok a gráf verzióját rögzítik, az
entitásokét azonban minden futáskor újra feloldják; a rendszer végrehajtás
előtt ellenőrzi az aktuális jogosultságokat és képességeket. A részgráf-hívások
a gyermekgráf verzióját rögzítik.

A csomópont `datasetOperation` mezője `read` vagy `write` lehet; az `entityId`
adatmodellre hivatkozik. Az aktív modellverzió ellenőrzéskor vagy futtatáskor
rögzül. Az olvasáshoz `Operator.Read`, az íráshoz emellett `Operator.Write`
jogosultság kell. Hiányzó rekord, érvénytelen érték vagy ütközés hibát okoz.

A tárolt gráfverziók és a gráfolvasások kizárólag gráftérképeket használnak.
A `POST /operator/graph-maps` gráftérképet ment, a
`POST /operator/graph-maps/validate` pedig nem mentett gráftérképet ellenőriz.
A gráftérképek nem alakulnak át tárolt gráfcsomagokból.
