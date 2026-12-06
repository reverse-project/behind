# Operator entitásdokumentumok 1.0.0

A [séma](../../schemas/operator-entity-1.0.0.schema.json) `schemaVersion`,
verziózott `id`, `name` és `definition` mezőt határoz meg. A definíció lehet
csomópont, rögzített érték, port, indító vagy adatmodell. Az adatmodell mezői
`name`, `type`, `required` és `identifier` értéket tartalmaznak; a nevek nem
üresek és egyediek, és legalább egy kötelező mezőnek azonosítónak kell lennie.
Az egyedi neveket a doménellenőrzés is kikényszeríti.

A mentés új verziót ad hozzá, az aktiválás külön művelet. Az adatrekordokat az
[adathalmaz-tárolás](./operator-data-storage-1.0.0.md) írja le.
