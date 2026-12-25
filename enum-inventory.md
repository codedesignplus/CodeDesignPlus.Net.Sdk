# Inventario de enums

Una fila por cada `public enum` de este repositorio. El CI falla si un enum del código no tiene fila, o si una fila ya no
corresponde a ningún enum (`enum-inventory-guardrails.py`, en `codedesignplus/workflows`).

Antes de añadir una fila, el enum pasa tres pruebas. Si cumple una sola, no es un enum: es un catálogo, y se siembra.

1. Nada se bifurca sobre él.
2. La lista no es nuestra: la decide la ley, un país o un estándar.
3. Alguien de fuera del equipo podría necesitar añadir un valor.

Si sobrevive a las tres, la justificación nombra **la bifurcación concreta** que habría que escribir para añadir un valor.
Las filas `sin clasificar` son anteriores a esta regla y se revisan al trabajar en su módulo; una fila nueva no nace así.

| Enum | Solución | Clasificación | Justificación |
|---|---|---|---|
| AstType | CodeDesignPlus.Net.Criteria | sin clasificar | — |
| ChatRole | CodeDesignPlus.Net.AI | sin clasificar | — |
| ContractMismatchKind | CodeDesignPlus.Net.Microservice.Commons | enum | cada valor lo produce una comprobación de `OpenApiContractVerifier`; uno nuevo exige escribir la comprobación que lo detecta (pendings/812) |
| EnumFake | CodeDesignPlus.Net.xUnit.Microservice | sin clasificar | — |
| HangfireStorageType | CodeDesignPlus.Net.Hangfire | sin clasificar | — |
| Layer | CodeDesignPlus.Net.Exceptions | sin clasificar | — |
| LeaseKind | CodeDesignPlus.Net.Microservice.Commons | enum | tipo de ejemplo de las pruebas de OpenAPI (`SampleDocumented`): comprueba cómo se documenta un enum y no existe fuera de ellas (pendings/812) |
| LicenseStatus | CodeDesignPlus.Net.Security | enum | máquina de estado de la licencia calculada por `LicenseStanding.Evaluate` con la fecha de vencimiento y la gracia: `LicenseMiddleware` escribe la cabecera de gracia o de solo lectura y rechaza las escrituras en ReadOnly, y ms-licenses la traduce por nombre en `SubscriptionTimeline.StatusAt` y `ExpirationNotices`; empieza en 1 para que el valor por omisión no sea una licencia activa, y un estado nuevo exige su rama en el middleware (pendings/737 y 733) |
| MongoEngine | CodeDesignPlus.Net.Mongo | enum | el servidor que responde el protocolo de MongoDB (`Mongo:Engine`): `RepositoryBase` ordena por `_id` todo find sin orden cuando es AzureDocumentDb, por el defecto de lotes repetidos de DocumentDB; `MongoDb = 0` es el valor por omisión documentado en `MongoOptions` y el comportamiento sin arreglos; un motor nuevo exige su arreglo en el repositorio (pendings/733) |
| OrderStatus | CodeDesignPlus.Net.Criteria | sin clasificar | — |
| OrderStatus | CodeDesignPlus.Net.Criteria.Sample | sin clasificar | — |
| OrderStatus | CodeDesignPlus.Net.EventStore | sin clasificar | — |
| OrderStatus | CodeDesignPlus.Net.EventStore.PubSub | sin clasificar | — |
| OrderStatus | CodeDesignPlus.Net.Mongo | sin clasificar | — |
| OrderTypes | CodeDesignPlus.Net.Core | sin clasificar | — |
| SampleStatus | CodeDesignPlus.Net.Microservice.Commons | enum | tipo de ejemplo de las pruebas de OpenAPI (`SampleContract`): comprueba que un enum viaja como entero y no existe fuera de ellas (pendings/812) |
| TenantLookupStatus | CodeDesignPlus.Net.Security | enum | `Tenant.SetAsync` responde 400 a `NotFound` y trata `Unavailable` como caída; `TenantDirectory` recuerda `NotFound` un minuto y sirve la copia vencida con `Unavailable`; `SnapshotTenantFilter` descarta la foto solo con `NotFound` (pendings/028, 467) |
| TokenType | CodeDesignPlus.Net.Criteria | sin clasificar | — |
| TypeAuth | CodeDesignPlus.Net.Vault | sin clasificar | — |
| TypeProviders | CodeDesignPlus.Net.File.Storage | sin clasificar | — |
| WithholdingBasis | CodeDesignPlus.Net.ValueObjects | enum | `WithholdingDefinition.CalculateWithholdingAmount` bifurca: `Subtotal` multiplica la tarifa por el subtotal y `Tax` por el impuesto de las líneas de su base; la base mínima se compara siempre contra el subtotal. Una base nueva (por ejemplo el AIU) pide su rama ahí y en ms-invoicing, que acumula subtotal e IVA por retención (pendings/668) |
