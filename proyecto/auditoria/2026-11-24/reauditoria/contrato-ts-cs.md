# Re-auditoría del contrato TS↔C# (2026-11-25)

Solo lectura, sobre el código de hoy (después de los 7 agentes). Medí con los mismos scripts de ayer (`contract.audit.ts` + `compare.mjs`) y con dos nuevos: `fp.audit.ts`, que compara la huella de aprobación con la de la llamada real simulando el parseo del SDK y cruza el catálogo de `civil3d_orchestrate`, y `routes.mjs`/`routes2.mjs`, que cruzan `CommandDispatcher.cs` con TS. Están en `C:\Users\santi\AppData\Local\Temp\claude\6beb3628086df012\e292849d-cc70-4ac7-b84c-da8ec242cd86\scratchpad\audit\`.

**Base:** 317 rutas en el dispatcher, todas con su handler C#. Ningún método que TS envía o declara en `pluginMethods` falta en el dispatcher. `npx vitest run` da 48/48 archivos y 556 tests en verde, y con `CIVIL3D_STRICT_PARAMS=true` da lo mismo.

## 1. Estado de lo de ayer

| # ayer | Estado |
|---|---|
| 1 huella sistémica | **Resuelto** con `parameterNormalization.ts` (ver §4) |
| 2 alignment `create.type` | Resuelto: se sacó del schema |
| 3 corridor `region_edit.targetSurface` | Resuelto: está en el schema, el envío y el handler |
| 4 profile `view_create.bandSetName` | Resuelto: se acepta como alias, con refine (`profileDomain.ts:266-278`) |
| 6 qty `export_to_csv` | Resuelto: se mapean los nombres y se rechazan los volúmenes (`quantityTakeoffDomain.ts:23-36`). Queda un resto en la fila 9 |
| 9 `frequencyAtKneePoints` | Resuelto: el `.describe` dice que se ignora (`corridorDomain.ts:314`) |
| 11 alignment `passThroughX/Y`, `radius` | Resuelto: se sacaron del canónico |
| 12 section `rows`/`gap*`/`includeMaterials` | Resuelto: C# ya no los lee (`CreateSectionViewsCoreAsync`), y las 13 claves enviadas coinciden con las 13 leídas |
| 5, 7, 8, 13, 14, 15, 16, 17, 19 | **Siguen abiertos** y están en KNOWN_GAPS |
| 10 point canónico `easting/northing/…` | Sigue abierto (`pointDomain.ts:83-86`) y el test no lo ve |
| 18 alias | Parcial: `subassemblyName` ya llega, quedan otras claves (fila 6) |

## 2. Discrepancias actuales

| # | Severidad | Dominio/acción | Clave | Dónde | Efecto | Arreglo | ¿Recompilar? |
|---|---|---|---|---|---|---|---|
| 1 | **Alta** | geometry `create_3dpolyline` (por `civil3d_geometry`) | `points[].z` | El canónico declara `points: z.union([Point2DSchema, Point3DSchema])` (`geometryDomain.ts:46`). Gana `Point2DSchema` y el SDK borra la `z` | La llamada real falla siempre con «points.0.z Required». `preview`/`request_approval` dan OK porque no pasan por el SDK | Invertir el orden: `z.union([Point3DSchema, Point2DSchema])`, como en `surfaceDomain.ts:16` | No |
| 2 | Media | `civil3d_orchestrate`, rutas *derived* (193 de las que existen) con `CIVIL3D_STRICT_PARAMS=true` | `alignmentName`, `surfaceName`, `name` | `buildDerivedToolArgs` pasa todos los `ROUTE_PARAM_FIELDS` (`ToolCatalog.ts:708-713`). `SelectionResolver.ts:49-71` los completa con lo que hay seleccionado | En modo strict, pedir algo en lenguaje natural con un objeto seleccionado da «Unknown parameter(s)». Sin strict solo genera un warning | Filtrar `buildToolArgs` por `exposure.inputShape` (o por `validKeysForAction`) antes de ejecutar | No |
| 3 | Baja | orchestrate directo a `civil3d_sight_distance_calculate` (catálogo `calculate`) | `action` | `buildExactToolParameters` agrega `action` aunque la tool no lo tenga en el shape (`civil3d_orchestrate.ts:290-299`) | En strict, error «Unknown parameter(s): action» | No agregar `action` si no está en el shape | No |
| 4 | Baja | orchestrate directo con `request` y `toolName` a la vez | claves extraídas del texto | `buildDirectParams` mezcla `routeIntent(request).extractedParams` (`civil3d_orchestrate.ts:180-184`) | Si la clave existe en la acción, cambia los args y el token ya no coincide. Si no existe, warning (o error en strict) | En modo directo, no mezclar lo extraído cuando vienen `toolParameters` | No |
| 5 | Media | sight_distance `standard` · plan_production `paperSize`/`plotStyleTable` · qty `surface_volume.region` | ídem ayer #7, #8 y #5 | KNOWN_GAPS | Opción ignorada sin aviso | Ídem ayer | Según el arreglo |
| 6 | Baja | alias (fuera del default, pero **orchestrate los llama**: `captureDomainToolHandlers` registra todos) | `civil3d_label`: `objectName`, `labelType` (obligatorias), `labelStyle`, `station`, `point` · `civil3d_data_shortcut` sync: `projectFolder`, `shortcutNames`, `dryRun` · `create_cogo_point.startNumber` · `civil3d_subassembly_create.version` · `civil3d_corridor_region_add.frequencyOptions` · `civil3d_surface_edit` (6 claves) · `civil3d_profile_view_create`/`_band_set` (8) · `civil3d_alignment_offset_create` (`startStation`, `endStation`) · `civil3d_alignment_set_station_equation.direction` · HGL/hydraulic `perPipeDesignFlows` | El `resolveAction`/`inputShape` de cada alias no las tiene | `civil3d_label add`/`list` por orchestrate (rutas derived `civil3d_label.add`/`.list`) no funcionan nunca | Generar el shape de los alias a partir del schema de la acción, o sacar los alias del catálogo derived | No |
| 7 | Baja | point canónico | `easting`, `northing`, `elevation`, `rawDescription` | `pointDomain.ts:83-86`. Ninguna acción de `civil3d_point` las consume | Se descartan (warning) | Sacarlas del canónico | No |
| 8 | Baja | hydrology `open_storm_sanitary_analysis` | `filePath` | Está en el schema (`hydrologyDomain.ts:352-355`) y no se envía (`:741`) | Se ignora sin aviso | Sacarla, o rechazarla como en STM | No |
| 9 | Baja | qty `export_to_csv` | `corridorName`, `baseSurface`, `comparisonSurface` | Están en el schema (`quantityTakeoffDomain.ts:16`) y el payload no las envía (`:27-36`) | Se aceptan y se descartan | Sacarlas del schema | No |
| 10 | Baja | pipe `automate_profile_view` | `offset`, `layer`, `style`, `labelSet` (createProfileFromSurface) · `stationStart/End`, `elevationMin/Max`, `bandProfiles` (profileViewCreate) | C# las lee (`ProfileCommands.cs:154-162`, `ProfileEditCommands.cs:717-771`) y TS no las expone | Opciones a las que no se llega | Exponerlas, o dejarlas en la allowlist con un motivo real | No |
| 11 | Baja | ayer #13-#17, #19 (watershed, grading group, earthwork, workflow `feature_line_to_grading.surfaceName`, detention `surfaceName`, survey stubs, geometry `layer`, qc `includeDrawingStandards`, workflow `cut/fillFactor`) | — | KNOWN_GAPS | Sin cambios | Los de 1 línea: #16 (`workflowDomain.ts:231`, agregar al canónico), #17, #15 y `layer` | No |
| 12 | Baja | rutas del dispatcher sin acción TS | `alignmentAddCurve`, `alignmentAddSpiral`, `alignmentGetStationOffset`, `alignmentWidenTransition`, `profileSetGrade`, `profileGetElevation`, `qtyCorridorVolumes`, `qtyMaterialListGet`, `checkSlopeStability`, `createIntersection`, `addSurfaceWatersheds` (duplicado de `addSurfaceWatershed`) | `CommandDispatcher.cs:79,151,232-247,286,294,318` | Código muerto alcanzable por TCP directo | Borrarlas junto con los handlers cuando se toque C# | Sí |
| 13 | Baja | catálogo de orchestrate | `civil3d_slope_analysis.geometry_calculate`, `civil3d_health.health` | No tienen entrada en `TOOL_CATALOG` (`findToolCatalogEntry`) | Por orchestrate directo dan «not found in the tool catalog» | Agregar las operaciones a `tool_catalog.ts` | No |

Falsos positivos descartados: `K corridor.rebuild` (la palabra «rebuild» del `.describe` de la clave `rebuild`), los renombres (`name`→`*Name`, `insertionPoint`→`insertionX/Y`), `assembly edit.name` (declarada solo para rechazarla) y las claves que se usan solo del lado TS (`report`, `*_workflow`, `pipe_network_design`).

## 3. KNOWN_GAPS (`tests/ts_cs_contract.test.ts:25-84`)

- **No sobra ninguna entrada:** 58 entradas, y el test «has no stale known-gap entries» pasa, así que todas siguen siendo hallazgos reales. Los motivos sí envejecieron. Las 6 de `pipe.automate_profile_view` (`:78-83`) dicen «in progress by the domain agents» y ya no es cierto: hay que reemplazarlo por el motivo real (fila 10). Las 4 «TODO» de pipe (`:74-77`) no tienen motivo. Las referencias «contrato #N» apuntan a la numeración del informe de ayer.
- **Se podrían sacar con arreglos de 1 línea** (son todos de TS): `#16 surfaceName`, `#17`, `#15` (2 entradas), `geometry layer` y `cut/fillFactor`.
- **Lo que el test no ve:**
  1. Si el sample falla antes de llegar a `sendCommand`, la acción no se chequea (`executeWithMock` traga el error). Hoy pasa con `assembly create_subassembly` (valida contra el catálogo) y con `qty export_to_csv` (el sample pone `includeCorridorVolumes=true`). A mano están bien. Conviene exigir que toda acción con `pluginMethods` envíe al menos un comando, o dejarla en una allowlist.
  2. Si TS envía un método que no está en el dispatcher, el test lo saltea en silencio (`if (!route) continue;`, `:312`). Debería fallar.
  3. Los handlers de cuerpo expresión (`=> CreateSectionViewsCoreAsync(parameters)`, `SectionCommands.cs:229,231`) devuelven `iteratesParameters=true` y ninguna lectura, así que se saltean los dos chequeos. A mano coinciden.
  4. Solo revisa el canónico. Los alias, que orchestrate y el HTTP bridge sí llaman, quedan afuera (fila 6).
  5. No detecta claves del schema que nunca se envían (filas 8 y 9) ni claves del canónico que ninguna acción consume (fila 7).
  6. No simula el parseo del SDK sobre `inputShape`, así que no ve la fila 1, ni compara la huella de aprobación con la de la llamada para todas las acciones. `parameter_normalization.test.ts:85` cubre un solo caso.
  7. No revisa rutas del dispatcher sin acción TS (fila 12), ni `pluginMethods` declarados contra los métodos que se envían de verdad. Hoy no hay diferencias en esto último.
  8. No compara tipos: por ejemplo `closed` va como 0/1 y C# lo lee con `GetOptionalInt`, y hoy está bien, pero un cambio así no se detecta.

## 4. Huella de aprobación: veredicto

**Coincide.** `approvalTool.resolveApprovalTarget` (`approvalTool.ts:38-56`) y `executeExposure` (`domainRuntime.ts:141-189`) corren la misma `normalizeCallArguments`: filtran por `inputShape`, resuelven la acción y hashean el `parsedArgs` del schema de la acción (`approvalPolicy.ts:64`, que saca `approvalToken`/`idempotencyKey`). Las claves desconocidas no entran en ninguna de las dos huellas: con strict dan error en los dos lados, sin strict dan warning.

- **Medición:** simulé las 245 combinaciones (exposure, acción) que necesitan aprobación, alias incluidos, con una clave inventada y una clave anidada extra. En 216 el hash de `request_approval` es idéntico al de la llamada real con el parseo del SDK. Hay 1 divergencia (fila 1): no rompe el token, rompe la llamada. Las otras 28 no se pudieron comparar porque el sample sintético choca con refines (`points` u `entityHandles`, `curveLength` o `k`, etc.). Esas acciones usan los mismos objetos de schema en el shape y en la acción, así que el riesgo es bajo.
- **Defaults anidados** (`position.z`, `points.z`): están en el shape y en la acción con el mismo schema, así que la huella sale igual.
- **Alias:** `findManifestAction` busca en todos los exposures, y la aprobación funciona aunque los alias estén apagados.
- **`civil3d_orchestrate`:** el modo directo (`toolName` + `toolParameters` con `approvalToken`) arma `{action, ...toolParameters}` y llega al mismo `parsedArgs`, así que el token coincide. Las excepciones son las filas 3 y 4.
- **Workflows:** ninguna acción de dominio llama a otro handler. `executeRegisteredTool` solo se usa desde orchestrate y desde `httpBridge.ts:324`, y los dos pasan por la normalización. Strict no los afecta.
- **Strict:** la suite entera da verde con `CIVIL3D_STRICT_PARAMS=true`, pero ningún test cubre orchestrate con selección activa. Antes de activarlo por defecto hay que arreglar la fila 2.

## 5. Acciones sacadas del enum (`set_grade`, `add_spiral`, `widen_transition`, `get_station_offset`)

No queda ninguna referencia en `src/`, ni en el catálogo de orchestrate, ni en `packaging/`. Quedan restos:

- **Rutas y handlers C#:** `CommandDispatcher.cs:233,236,238,246` y los bloques de `AlignmentEditCommands.cs:64,291,370` y `ProfileEditCommands.cs:273`, más los comentarios de cabecera (`AlignmentEditCommands.cs:10-12`, `ProfileEditCommands.cs:11`). Sacarlos obliga a recompilar.
- **Docs viejas:** `docs/tools.generated.md:10-18,133,140`, `docs/tools.md:2275-2281,2446-2452,3025,3030` y `README.md:490-511` las siguen anunciando. Hay que regenerar `tools.generated.md` y limpiar el README.
- **Tests muertos:** `tests/alignment_editing.test.ts:174-400` prueba schemas zod copiados localmente de `add_spiral`, `get_station_offset` y `widen_transition`. No importa nada de `src/`, así que pasa igual aunque las acciones ya no existan. Conviene borrarlos.
- `tests/alignment_profile_params.test.ts:133-136,205` y `tests/domain_manifest.test.ts:21` controlan que no vuelvan a aparecer, y están bien.
