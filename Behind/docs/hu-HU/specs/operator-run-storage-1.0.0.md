# Védett Operator futástárolás 1.0.0

A [séma](../../schemas/operator-run-storage-1.0.0.schema.json) az
`operator-run:v1:` előtagot és az azt követő Base64 kódolású ASP.NET Data
Protection titkosított adatot írja le. A védelem a futás és a gráf
azonosítójához és verziójához kötött. Az adat tartalmazza a gyökérbemeneteket,
a feloldott csomópontbemeneteket, a kimeneteket és a hatókörök kapcsolatait.
A hiányzó értékekre nem következtetünk.

A hoszton tanúsítvánnyal védett Data Protection szükséges. Az adatbázist
használó hosztok alkalmazásneve, kulcstára és tanúsítványa közös legyen.
A kulcstárat és a tanúsítványt együtt mentse; hiányukban az adat nem állítható
helyre. Új kézi vagy ütemezett futás védelem hiányában nem indul el.
A záró mentés hibája egyértelmű, de a futás futó állapotban maradhat.

Csak ez a formátum támogatott. A korábbi védett vagy nyílt szövegű
pillanatképeket a rendszer nem migrálja és nem olvassa. Az első kiadású
formátum használata előtt állítsa le a régi hosztokat, és törölje a korábbi
Operator-adatokat.
