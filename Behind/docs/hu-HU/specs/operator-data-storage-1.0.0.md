# Védett Operator adathalmaz-tárolás 1.0.0

A [séma](../../schemas/operator-data-storage-1.0.0.schema.json) a titkosított
kulcs- és rekordszöveget írja le. Az `operator-data-key:v1:` és
`operator-data-record:v1:` előtagot szabványos Base64 kódolású ASP.NET Data
Protection titkosított adat követi. A rekord olyan JSON objektumot titkosít,
amelynek tulajdonságai mezőnevek, értékei pedig típusos Operator gráfértékek.

Minden adatmodell-azonossághoz egy véletlenszerű 32 bájtos HMAC-kulcs tartozik.
A védett kulcs az `OperatorDataKeys` táblában egyszer szerepel és a modell
kulcsához kötött. A közös adatbázist használó hosztok tanúsítvánnyal védett
Data Protection alkalmazásneve, kulcstára és tanúsítványa legyen közös. A
kulcstárat és tanúsítványt együtt mentse. Elveszett vagy olvashatatlan kulcs
esetén a hozzáférés sikertelen, új kulcs nem keletkezik. Automatikus kulcscsere
és újraindexelés nincs.

Az `OperatorDataRecords` változtathatatlan rekordverziókat tartalmaz pontos
modellverzióval, kulcsos azonosság- és adatujjlenyomattal és titkosított
értékekkel. Az azonosság a modell kulcsát és az azonosítómezők nevét, típusát
és értékét használja. Az adatujjlenyomat minden jelen lévő típusos mezőt lefed.
Az objektummezők sorrendje egységesített, a listák sorrendje számít. Azonos
adat új modellverziónál sem hoz létre rekordverziót; a korábbi rekord megtartja
eredeti sémáját. Az azonosítómezők változása új azonosságot hoz létre. Az
értékek hitelesítése a rekord- és modellverzióhoz kötött; használat előtt mindkét
ujjlenyomat ellenőrzött. Egyedi index és szerializálható tranzakció védi az
egyidejű írásokat; ütközésnél a hívónak újra kell próbálkoznia.

Törölt rekord azonossága nem hozható létre újra, amíg megőrzött verziója van.
Megőrzött rekorddal rendelkező modell nem törölhető véglegesen; az üres modell
végleges törlése eltávolítja kulcsát. A nyers táblák csak olvashatók, a védett
értékek és ujjlenyomatok érzékenyek. Használat előtt futtassa az Operator
adatbázis-migrációkat. A rekordkezelő útvonalakat az
[API 1.0.0](./operator-api-1.0.0.md) írja le. Gráfos adathalmazcsomópont és
jelentésnézet még nincs.
