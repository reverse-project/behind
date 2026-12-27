# Konfigurációs JSON és beállítások 1.4.0

Ez a szerződés a [konfiguráció 1.3.0](./configuration-json-1.3.0.md) változatát
egészíti ki. A teljes [séma](../../schemas/configuration-1.4.0.schema.json) új
`OpenTelemetry.Logging.Filter` beállítást tartalmaz:

```json
{
  "OpenTelemetry": {
    "Logging": {
      "Filter": {
        "Default": "Warning",
        "Overrides": [
          { "Source": "Example.Component", "Level": "Error" }
        ]
      }
    }
  }
}
```

A `Default` lehet null; hiányzó szűrő vagy alapérték nem állít be további
minimumot. A szintek: `Trace`, `Debug`, `Information`, `Warning`, `Error`,
`Critical` és `None`. A felülírások kis- és nagybetűtől függetlenül,
ponttal határolt kategória-előtagra illeszkednek; a leghosszabb egyezés
érvényes. A `None` elnyomja a naplózást. A meglévő Serilog- és
szolgáltatói szintek továbbra is érvényesek, más kimeneteket nem érint a szűrő.

Az összes OpenTelemetry-beállítás újraindítás nélkül újratöltődik, amikor egy
elfogadott `appsettings.json` módosítás érvénybe lép. Ide tartoznak az
engedélyezési jelölők, exportőrök, végpontok, protokollok, a szolgáltatás neve,
az instrumentációk, a naplóbeállítások és ez a szűrő. A szolgáltatók cseréjekor
a gyűjtés rövid ideig átfedhető, és a folyamatban lévő telemetria megszakadhat.
Sikertelen újrakonfigurálás esetén az előző szolgáltató marad aktív, a hiba pedig
naplóba kerül. A mentés nem garantálja, hogy minden szolgáltatóváltozás azonnal
befejeződik. Az ellenőrzést a [beállításmódosítás szerződése](./settings-1.1.0.md)
írja le. A meglévő konfiguráció nem igényel migrációt. A régebbi verziók nem
támogatják a szűrőt; a háttér- és előtéralkalmazást együtt frissítse.
