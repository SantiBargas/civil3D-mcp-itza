# Re-auditoría — dominio Corredores (2026-11-25)

Base: [`../corredores.md`](../corredores.md) y [`../cambios/corredores.md`](../cambios/corredores.md). Solo lectura de código.
Corrí `vitest` de `corridor_editing`, `corridor_create` y `ts_cs_contract`: 38/38 en verde; `KNOWN_GAPS` ya no tiene entradas de corridor.
TS↔C#: las 21 acciones tienen `pluginMethods` y ruta (`CommandDispatcher.cs:130-149`); las claves que manda TS coinciden con las que lee C#.
Las transacciones se deshacen bien si algo falla: `RunInTransaction` solo hace `Commit` cuando la escritura termina sin error (`CivilExecution.cs:142-147`).
`target_mapping_set` con `subassemblyName` (probado en vivo) quedó igual: sigue filtrando por «contiene» (`CorridorEditingCommands.cs:1265`).

## Verificación de lo implementado

| # | Estado declarado | Verificado | Nota |
|---|---|---|---|
| 1 | Hecho | OK con salvedad | El borde, las líneas características, la corrección de voladizo y el estilo se aplican y se validan antes de crear. Ver bug N1: queda más de un borde exterior. |
| 2 | Hecho | OK con salvedad | Busca `polyline`/`featureline` por handle y `featureline` por nombre (con error si el nombre se repite). Ver N4: acepta polilínea 2D como objetivo de elevación. |
| 3 | Hecho | OK con salvedad | El chequeo de tipo `IsCompatibleTarget` está bien. Ver N3: cuando el objetivo se busca por nombre de subensamblaje, ahora falla. |
| 4 | Hecho | OK | `ResolveProfileTarget` filtra por `alignmentName` y, si el nombre es ambiguo, da error listando las alineaciones. |
| 5 | Hecho | OK | `ValidateRegionRange` corre antes de `BaselineRegions.Add`. Se permite que dos regiones se toquen en el borde (tolerancia 1e-6). |
| 6 | Hecho | OK | Excluye la región que se edita. El orden de los setters (l. 395-396) evita que el inicio quede pasado del fin. |
| 7 | Hecho | OK (a verificar) | Falta confirmar en vivo que `GetTargets()`, justo después de cambiar `AssemblyId` y sin rearmar, ya trae los objetivos del ensamblaje nuevo. |
| 8 | Hecho | OK | `style_set` y los `style`/`codeSetStyle` de `create` se resuelven antes de crear el corredor. |
| 9 | Hecho | OK (a verificar) | Valida los códigos contra el baseline y la capa. Falta probar en vivo `ExportAsGradingFeatureLine` sin sitio, en contexto `Idle`. |
| 10 | Hecho | OK | `baseline_add` valida el nombre duplicado y el rango (solo si viene `assemblyName`). `baseline_delete` no deja borrar el único baseline. |
| 11 | Hecho | **Incompleto** | `rebuild:false` funciona en 8 acciones, pero `surface_add`/`surface_edit` rearman igual si el corredor está desactualizado (N2). No se pasó a job. |
| 12 | No hecho | Sigue abierto | Es del dominio QC (`QcCommands.cs:297-360`): sigue tal cual. |
| 13 | Hecho | OK | `ReadName` chequea `IsNull` y se agregó `baselineType`. |
| 14 | No hecho | Sigue abierto | Fuera de alcance (standards). |
| 15 | Hecho | OK | El alias no pasa `frequencyOptions` (N6, latente). |
| 16 | Hecho | OK | `warnings` + `.describe()`. |
| 17 | Hecho | OK | Las 6 opciones `AppliedAt*` compilan. M-ordenada: no. |
| 18 | Hecho | OK | `ValidateRegionIndex` en `get` (l. 36-37). |
| 19 | Parcial | OK | Se sacaron `cutArea`/`fillArea`. Los factores y las unidades siguen pendientes. |
| 20 | No hecho | Razonamiento correcto | Es una transacción de lectura que nunca hace `Commit`, así que la superficie temporal se descarta. Confirmar en vivo (prueba 19). |
| 21 | Hecho | OK | `frequencyAtCurves` en el `get`. |
| 22 | Hecho | OK | `lastBuildTime` desapareció de C#, del schema y de las referencias. |
| 23 | No hecho | Sigue abierto | — |
| 24 | Hecho | OK | `allRegions`: da error solo si un objetivo no coincide en ninguna región. |
| 25 | Hecho | OK | `finally` → `Dispose`, sin anular antes. |

## Bugs nuevos

| # | Severidad | Archivo:línea | Qué pasa | Arreglo | ¿Recompilar? |
|---|---|---|---|---|---|
| N1 | Media | CorridorEditingCommands.cs:1053-1059 | `boundary` solo reemplaza el borde **del mismo nombre**. Pasar `"Daylight"` y después `"extents"` (prueba 5 del registro) deja dos `OutsideBoundary` («Boundary - Daylight» y «Corridor extents»): la superficie y los volúmenes salen distintos de lo esperado, sin aviso. | Antes de agregar, borrar los demás bordes exteriores (o flag `replaceBoundary`, default true) y devolver cuáles se borraron. | Sí |
| N2 | Media | CorridorEditingCommands.cs:713-714, 747-748 | `surface_add`/`surface_edit` llaman a `RebuildCorridorAndSurfaces` si `IsOutOfDate`, aunque venga `rebuild:false`. En una cadena `region_edit{rebuild:false}` → `surface_edit{rebuild:false}` se rearma igual (puede pasar el timeout de 120 s, que es lo que #11 buscaba evitar) y la respuesta dice `rebuilt:false`. | Con `rebuild:false` y el corredor desactualizado, dar error («rebuild primero») o saltear la validación de códigos. Devolver `rebuilt` según lo que realmente pasó. | Sí |
| N3 | Baja | CorridorEditingCommands.cs:1268-1274 | Si `parameterName` coincide con el **nombre del subensamblaje**, el objetivo se aplica a todos los objetivos de ese subensamblaje. Con el chequeo de tipo nuevo, si ese subensamblaje tiene objetivos de varios tipos (ancho + elevación), ahora **lanza error** (antes asignaba a todos). | Si la coincidencia es solo por nombre de subensamblaje, saltear los tipos incompatibles y dar error solo si no queda ninguno compatible. | Sí |
| N4 | Baja | CorridorEditingCommands.cs:1243, 1248 | `polyline` agrupa `Polyline`/`Polyline2d`/`Polyline3d`, y `VerticalTargetKinds` acepta polilíneas 2D como objetivo de elevación. Civil 3D necesita una 3D (o una feature line): el resultado es un error críptico o que se ignore sin aviso. | Para objetivos `Elevation`/`Profile`, aceptar solo `Polyline3d` (clasificarla como `polyline3d`). | Sí |
| N5 | Baja | CorridorEditingCommands.cs:1120 | `ReadTargetMappings` hace `info.TargetIds.Cast` sin chequear null (`IsUnassigned`, en cambio, lo contempla). Si la API devuelve null en un objetivo sin asignar, `target_mapping_get` revienta. Viene de antes. | `info.TargetIds?.Cast<ObjectId>() ?? Enumerable.Empty<ObjectId>()`. | Sí |
| N6 | Baja | CorridorEditingCommands.cs:1150 | `targetHandle: ""` (o solo espacios) no es null: `??` no cae a `targetName` → «No object with handle ''». | Usar `IsNullOrWhiteSpace` en vez de `??`. | Sí |
| N7 | Baja | corridorDomain.ts:926-953 | El alias `civil3d_corridor_region_add` no tiene `frequencyOptions` en el shape ni lo pasa en `resolveAction`. Latente: los alias están apagados por defecto. | Agregarlo (o borrar los alias de corredor). | No |
| N8 | Baja | docs/tools.generated.md | No se regeneró: faltan las 5 acciones nuevas y los campos nuevos. | `npm run docs:generate`. | No |

## Pruebas en vivo

Las 20 del registro sirven. Además de la recompilación y de `/mcp` → Reconnect, faltan estas:

1. **Regresión**: la misma llamada `target_mapping_set` con `subassemblyName` que ya se había probado (una región, sin `allRegions`). Tiene que dar el mismo resultado.
2. Prueba 5 del registro: después de `boundary:"extents"`, mirar `boundaries`. Hoy van a aparecer 2 (N1). Comparar los volúmenes con cada borde.
3. `region_edit{frequency:5, rebuild:false}` → `surface_edit{featureLineCodes:[…], rebuild:false}`: hoy rearma igual (N2). Ver además si `state` da `out_of_date` sin `Commit` (pruebas 16 y 7: `IsOutOfDate` puede no cambiar dentro de la transacción).
4. `create` con `style`, `codeSetStyle`, `frequencyOptions` y `rebuild:false` (sin superficies) → `rebuilt:false`. Después `rebuild` (job) y `get`.
5. `target_mapping_set` con `targetType:"featureline"` por **nombre** (la prueba 13 cubre solo la polilínea por handle) y, como objetivo de elevación, una polilínea 2D (N4).
6. `baseline_add` sin `assemblyName` → `region_add{baselineIndex:1}` → `rebuild`.
7. `region_edit` corriendo la región entera hacia adelante (fin nuevo > fin viejo) y metiéndola en la región vecina → error de solape.
8. `feature_lines_export` con `layer` y `dynamic:false`. Contar que salga una polilínea 3D por tramo (`pieces`).
9. `compute_volumes`: confirmar el signo (corte = el corredor queda por debajo del TN) contra un cálculo a mano o contra HMK.
10. `region_edit` cambiando `assemblyName` **con** `rebuild:false` y `targetSurface` → `surfaceTargetsAssigned` > 0 (confirma #7 sin rearmar).
