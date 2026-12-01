# Re-auditoría 2026-11-25: calidad de respuestas y errores

Solo lectura y verificado en el código del working tree, sin probar en vivo. Base: `../respuestas-errores.md` (31 hallazgos) y `../cambios/*.md`.
Rutas relativas a la raíz del repo. En la columna «¿Recompilar?»: «Plugin» = recompilar `Civil3D-MCP-Plugin`; «TS» = `npm run build` + Reconnect.

## 1. Verificación de los hallazgos de ayer

| # | Estado | Evidencia / qué falta |
|---|---|---|
| 1 JSON compacto | Resuelto | `domainRuntime.ts:193` `JSON.stringify(validatedResponse)`. |
| 2 Excepciones genéricas | Resuelto | `ResponseShapes.DescribeUnexpected` + `PluginRuntime.cs:155-159`. Ver riesgos en §3. |
| 3 `profile sample_elevations` cuelga | Resuelto | `.positive()` en TS y `MaxProfileSamples = 2000` (`ProfileCommands.cs:140`). |
| 4 `surface get` nullable | Resuelto | `surfaceDomain.ts:45-48,103-106`. |
| 5 Muestreo de superficie sin tope | Parcial | Grilla, `points` y `numSamples` con tope de 5000 (`SurfaceCommands.cs:897-975`). **`get_elevation_along` con `stepDistance` chico no tiene tope** (`SurfaceCommands.cs:130-136`): 0,01 m sobre 5 km da 500 mil muestras. |
| 6 Estación fuera de rango | Resuelto | `AlignmentProfileHelpers.EnsureStationInRange`, usado en `AlignmentCommands.cs:155,197` y en perfiles. |
| 7 `point list` sin límite | **No** | `PointCommands.cs:12` sigue con `?? int.MaxValue`. |
| 8 `style_get` verboso | Resuelto | `ResponseShapes.StyleSummary`; se borró `GetReadableScalarProperties`. |
| 9 assembly `className` | Resuelto | `MacroOrClassName`; se sacó `type`. |
| 10 `usedByCorridors = []` | Resuelto | `AssemblyCreationCommands.cs:26,49`. |
| 11 Campos hardcodeados | Resuelto | Surface: se quitaron los `dependent*`. Alignment: `dependentCorridors` real (`AlignmentCommands.cs:54`). `profile list.style` real. Se eliminó `lastBuildTime`. |
| 12 Ruido numérico y NaN | Resuelto (con riesgos, §3) | `RoundingDoubleConverter` en `JsonRpcProtocol.cs:68`. |
| 13 Unidades inconsistentes | **No; empeoró** | Ahora hay 5 formatos: `meters^3` (`SurfaceCommands.cs:475`, `SurfaceItzaCommands.cs:729`), `cubic meters` (`CivilObjectUtils.cs:227`, corridor), `meters²` (`ParcelEditingCommands.cs:105`), `meters2`/`meters3` (**nuevo** `SectionMaterialCommands.cs:134-135`) y `"other"` (`CivilObjectUtils.cs:117`). Sigue sin existir un helper `Units`. |
| 14 Not found sin disponibles | Parcial | Ya listan lo disponible: estilos/label sets (`LookupUtils`), PVI, sample line, material list y códigos de feature line. **Los lookups base siguen pelados**: `CivilObjectUtils.cs:143,157,171` («Alignment/Profile/Surface 'X' was not found.»), que son los más usados. |
| 15 `get_elevation` fuera de rango | Parcial | Perfil: validado con el rango. Superficie: sigue `API_ERROR` + mensaje crudo de Autodesk, sin extents (`SurfaceCommands.cs:1104-1110`). |
| 16 ZodError multilínea / bug de schema | **No** | `domainRuntime.ts` no formatea los issues de zod ni distingue un fallo del `responseSchema`. |
| 17 feature_line `get`/`list` sin tope | **No** | `GradingCommands.cs:641` sin `maxVertices`. |
| 18 `invertNote` por caño | **No** | `PipeNetworkCommands.cs:643`. |
| 19 Puntos descartados en silencio | Resuelto | `elevation:null`. |
| 20 alignment `get` con pérdida | Casi | Entidades con su enum real, radio y puntos. `MapAlignmentType` sigue mapeando «Utility» → `centerline` (`AlignmentCommands.cs:472-490`). |
| 21 Nombres inconsistentes | **No** | `stationStart` sigue en section (11), profile (3), slope (4) y sight (4). `create_sample_lines.groupName` (`sectionDomain.ts:43,177`). Las acciones nuevas suman más: `volume_surface_create` responde `name`, `raise_lower`/`boundary_list` responden `surfaceName`. |
| 22 Doble payload en reportes grandes | **No** | `domainRuntime.ts:193-212`: va todo inline + `resource_link` + `structuredContent`. |
| 23 Campos descartados por schema | Parcial | assembly con `.passthrough()`. Corridor sigue con `surfaceId` = handle (`CorridorCommands.cs:240`). |
| 24 Código de error invisible | **No** | Texto `«… failed: msg»` (`domainRuntime.ts:105`); el código va solo en `errorCode`. |
| 25 Códigos mezclados | **No** | 18 `TRANSACTION_FAILED` para casos que no son de transacción (`HydrologyCommands.cs:260,441,718…`, `SurfaceCommands.cs:866`). `NO_ACTIVE_DRAWING` vs `NO_DRAWING`. Suma uno nuevo: `raise_lower` con un tipo no soportado → `API_ERROR` (`SurfaceItzaCommands.cs:795`). |
| 26 `units`/`offset` por muestra | Resuelto | Ahora van a nivel raíz. |
| 27 `get_statistics` duplicada | No (decisión de producto) | Sigue `analysisType` sin uso (`surfaceDomain.ts:374`). |
| 28 parcel/section sin paginar | **No** | — |
| 29 `frequency` incompleta / `source` | Parcial | Se agregó `frequencyAtCurves`. `source:"TinVolumeSurface…"` sigue (`CorridorCommands.cs:306`). |
| 30 Campos con semántica errónea | **No** | `DrawingCommands.cs:87` (DIMSCALE) y `:95`; `CoordinateSystemCommands.cs:47-50` siempre `null`. |
| 31 `sourcePath` | **No verificado** | `SurfaceCommands.cs:29` sigue leyendo `ReferencePath`. |

**Balance:** 13 resueltos · 7 parciales · 11 sin tocar (#7, 13, 16, 17, 18, 21, 22, 24, 25, 28, 30, más #31 sin verificar). Los que faltan en TS (#16, #22, #24) son baratos y no piden recompilar.

## 2. Problemas nuevos (acciones nuevas y cambios de hoy)

| # | Severidad | Archivo:línea | Qué pasa | Arreglo | ¿Recompilar? |
|---|---|---|---|---|---|
| N1 | Alta | `SectionCommands.cs:150-158,204` | `get_section_data` sin `station`/`stations` devuelve **todas** las estaciones × todas las fuentes × todos los puntos, sin tope. 100 estaciones × 3 fuentes × 200 puntos da ~1 MB. | Si no se pasa ninguna estación: solo el resumen (estaciones y fuentes). `maxSections` (default 20) + `nextOffset`. | Plugin |
| N2 | Media | `SectionCommands.cs:204` | En `get_section_data`, un `surfaces` mal escrito filtra en silencio y devuelve `surfaces: []`. El changelog (#9) dice que da error, pero eso vale para otra acción. | Si un nombre pedido no aparece en ninguna sample line → `OBJECT_NOT_FOUND` con las fuentes disponibles. | Plugin |
| N3 | Media | `AlignmentProfileHelpers.cs:47,160,163`; `ProfileEditCommands.cs:728,747`; `SurfaceCommands.cs:901`; `CorridorEditingCommands.cs:185,214,262` | Los números interpolados (`{station:0.###}`, `{x:F3}`, `ToString("0.###")` sin cultura) usan la cultura del hilo de acad. El plugin no fija `InvariantCulture`, así que con Windows es-AR saldría «PVI stations: 0, 120,5, 240», que no se puede parsear porque la coma separa la lista y también los decimales. Los nombres automáticos de región (`F2`) también dependen de la cultura. `SectionCommands.FormatStation` sí usa invariante. | Fijar `CultureInfo.DefaultThreadCurrentCulture = InvariantCulture` al iniciar el plugin, o usar `FormattableString.Invariant` en los mensajes. Verificar en vivo con un error de PVI. | Plugin |
| N4 | Media | `SectionMaterialCommands.cs:134`; `SurfaceItzaCommands.cs:729` | Las acciones nuevas suman formatos de unidad (`meters3`, `meters^3`). Es el #13 creciendo. | Helper `ResponseShapes.Units(db)` → `{length:"m", area:"m2", volume:"m3"}` y reemplazo mecánico. | Plugin |
| N5 | Media | `AlignmentProfileHelpers.cs:160`; `SectionCommands.cs:191`; `CorridorEditingCommands.cs:617`; `SectionMaterialCommands.cs:94` | Los mensajes nuevos arman su propia lista con `string.Join` y **sin tope**. Un grupo de 500 sample lines mete las 500 estaciones en el error. No usan `ResponseShapes.FormatAvailable`, que corta en 20. | Usar `FormatAvailable`. Para estaciones, mejor la más cercana + rango + conteo. | Plugin |
| N6 | Media | `SurfaceCommands.cs:130-136` | `get_elevation_along` sin tope de muestras (resto del #5). | Aplicar `MaxSampleCount` al largo/`stepDistance` estimado antes de muestrear, con un error que diga el `stepDistance` mínimo. | Plugin |
| N7 | Baja | `ProfileCommands.cs:52-55` + `AlignmentProfileHelpers.cs:111` | `profile get` mezcla `entities[].grade` en fracción con `pvis[].gradeInPercent` en %, y deja un `gradeUnits:"fraction"` raíz que no vale para `pvis`. Además, `entities` y `pvis` repiten la misma geometría. | Pasar todo a %, o renombrar a `entities[].gradeFraction`. Que `entities` sea opcional (`includeEntities`). | Plugin + TS |
| N8 | Baja | `SurfaceItzaCommands.cs:795`; `CorridorEditingCommands.cs:617` | Códigos inconsistentes en las acciones nuevas. Tipo de superficie no soportado → `API_ERROR` (debería ser `NOT_SUPPORTED`/`INVALID_INPUT`). Código de feature line inexistente → `INVALID_INPUT`, mientras que los demás inexistentes dan `OBJECT_NOT_FOUND`. | Alinear con la tabla del #25. | Plugin |
| N9 | Baja | `parameterNormalization.ts:120` | La advertencia por defecto («Ignored unknown parameter(s)…») no dice cuáles son válidas; el modo estricto sí. Por eso el agente gasta otra llamada para corregir. Además, la advertencia va dos veces (texto + `structuredContent.warnings`). | Agregar «Valid: …» (máx. 20) también en la advertencia. | TS |
| N10 | Baja | `assemblyDomain.ts:246-250` | `catalog_list` sin `query` devuelve el catálogo entero y repite los nombres en `withoutSide`, además de `directory` (ruta completa). | Sin `query`: solo los nombres de catálogo con sus conteos. `withoutSide` como bandera por ítem. | TS |
| N11 | Baja | `CorridorEditingCommands.cs:656` | `feature_lines_export` repite `type` (= `exportAs`, ya en la raíz) y `layer` en cada ítem. | Pasar a la raíz (`layer` solo si difiere). | Plugin |
| N12 | Baja | `SectionMaterialCommands.cs:113-114` | Sin estaciones, `totalCut`/`totalFill` valen `0`: el agente lee «no hay corte» cuando en realidad no hay datos. Tampoco hay tope de estaciones (~150 B c/u, tolerable). | `null` + `warning` «sin resultados: ¿reconstruir sample lines?». | Plugin |

## 3. Riesgos del converter global y del manejo de excepciones

| # | Severidad | Archivo:línea | Riesgo | Arreglo | ¿Recompilar? |
|---|---|---|---|---|---|
| R1 | Media | `CoordinateSystemCommands.cs:140-142` + `ResponseShapes.cs:180-189` | La transformación de coordenadas devuelve `x`/`y`, que pueden ser **lat/long en grados**. Con 6 decimales el redondeo es ~0,11 m, demasiado para mensura y georreferenciación. Lo mismo vale para ángulos en radianes (`SurfaceItzaCommands.cs:139`, direcciones de pendiente): 1e-6 rad ≈ 0,2″, aceptable pero al límite. | Excepción por campo: emitir lat/long como `JsonValue` ya armado (el converter no lo toca) o pasarlos a 9 decimales. Alternativa: el converter redondea a 6 decimales **significativos fraccionarios** solo si \|v\| ≥ 1, y a 9 si \|v\| < 1. | Plugin |
| R2 | Baja | ídem | Valores < 5e-7 salen `0`: tolerancias (`EnsureStationInRange` usa 1e-6 internamente, pero no lo devuelve), errores de cierre microscópicos y pendientes casi nulas. Las pendientes en fracción con 6 decimales tienen precisión de 0,0001 %, así que están bien. Factores de escala de cuadrícula (típico 0,99961234): hoy son `null` (#30); cuando se calculen, van a necesitar 8 decimales. | Dejarlo anotado: cualquier campo nuevo de factor o tolerancia va por `JsonValue` con su propia precisión. | — |
| R3 | Baja | `ResponseShapes.cs:177` | `Read` convierte `null` → `NaN`. Hoy no se usa (las entradas se leen como `JsonNode` y `SerializerOptions` es privado), pero si mañana se deserializa un DTO con esas opciones, un parámetro `null` entraría como NaN sin error. | `Read` → `reader.GetDouble()` a secas (que lance con `null`). | Plugin |
| R4 | Baja | `ResponseShapes.cs:57-59` | La rama `_` incluye `ex.Message`. En `IOException`/`UnauthorizedAccessException`/`FileNotFoundException` eso trae la ruta absoluta (`C:\Users\<usuario>\…`), que viaja al proveedor del modelo. El riesgo es bajo porque es un MCP local y el bridge HTTP es loopback, pero es la única fuga posible. No se filtran stack traces (van solo a plugin.log). | Mapear `IOException` → `FILE_IO_ERROR` con `Path.GetFileName` en lugar de la ruta completa. | Plugin |
| R5 | Baja | `ResponseShapes.cs:51-53` | `ArgumentException`/`InvalidCastException` → `INVALID_INPUT` sin «See plugin.log». La API de Civil 3D también lanza `ArgumentException` por fallas internas, así que el agente va a reintentar cambiando los args cuando no es su culpa. | Mantener `INVALID_INPUT` solo si el stack viene de `PluginRuntime.Get*`/lectura de parámetros; si no, `API_ERROR` + plugin.log. | Plugin |
| R6 | Baja | `JsonRpcProtocol.cs:14` | El converter no actúa sobre los `JsonNode` armados a mano. Un NaN ahí sigue lanzando al serializar; ahora el error sale descriptivo, pero la respuesta se pierde igual. | Buscar `JsonValue.Create(` con `double` y pasarlos por un `SafeNumber()`. | Plugin |

## 4. Consistencia de mensajes

- **Idioma:** está bien. Todos los mensajes de error del plugin y del TS están en inglés; no se encontraron frases en castellano (grep de acentos en `Exception(`/`Error(`/`refine(`).
- **Códigos:** hay 26 en uso. Los mal usados: `TRANSACTION_FAILED` (18 usos, casi ninguno de transacción), `API_ERROR` para «no soportado» y `INVALID_INPUT` vs `OBJECT_NOT_FOUND` para nombres inexistentes (N8). Además, `UNKNOWN_ERROR` (solo en `SocketClient`) y `NO_ACTIVE_DRAWING` (solo en `approvalPolicy`) duplican a `INTERNAL_ERROR`/`NO_DRAWING`.
- **Visibilidad:** el agente sigue sin ver el código en el texto (#24). Prefijar `[CIVIL3D.X]` en `domainRuntime.ts:105` lo resuelve para todos los casos.

## Top 5 sugerido

1. **N1** tope en `get_section_data` (Alta).
2. **#24 + #16** código visible y zod en una línea (solo TS, 2 cambios chicos).
3. **N3** cultura invariante en el plugin (1 línea al iniciar) y verificarlo en vivo.
4. **#13/N4** helper `Units` (es lo que más se degradó).
5. **R1** precisión de lat/long, antes de usar `coordinate_system transform` en mensura.
