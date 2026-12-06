# Operator jelentésmegőrzés 1.0.0

A [séma](../../schemas/operator-report-retention-1.0.0.schema.json) az
`operator.json` opcionális `OperatorReportRetention` szakaszát írja le.
Alapértékek: `RetentionDays: 0` (kikapcsolva), `MaxGroupsPerSweep: 100`.
Az első érték 0–36500, a második 1–10000 lehet. A beállítások újratöltődnek;
az érvénytelen induló beállítás hibát okoz. Nincs pillanatkép-migráció.

Bekapcsolva, elérhető Operator modul mellett a törlés induláskor és óránként
fut. Az auditált gyökér-létrehozási időt használja, nem a futás óráját. Csak
a lejárt, befejezett védett csoportok törölhetők. A futó gyökerek és
gyermekek, ismétlődő hívási útvonalak és létrehozási idő nélküli gyökerek
megmaradnak. A csoport törlése sorosítható tranzakcióban atomikus; hiba,
például olvashatatlan pillanatkép esetén a rendszer naplóz és nem véglegesíti
a tranzakciót.
