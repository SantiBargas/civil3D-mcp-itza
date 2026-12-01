# Auditoría del contrato TS↔C# (2026-11-24)

Solo lectura. Alcance: los 30 `*Domain.ts` (299 acciones) contra `CommandDispatcher.cs` y los handlers C#. Prioridad: Semana 1-2 (surface, alignment, profile, assembly, corridor, section, drawing, point, grading).

**Cómo se midió:** un test vitest **fuera del repo** importa cada `*_DOMAIN_DEFINITION` desde `src/`, genera argumentos de ejemplo a partir de cada schema zod, corre `resolveAction` de cada exposure y `execute` de cada acción con `withApplicationConnection` simulado (captura método y claves reales de `sendCommand`). Después, un script Node cruza eso con las claves que leen los handlers C# (`PluginRuntime.Get*(parameters, "x")`, `parameters["x"]` y helpers a los que se les pasa `parameters`, ruteados vía `CommandDispatcher.cs`).

**Cómo fluyen los datos (importa para el token):**
- Una llamada a una tool: el SDK MCP 1.29 hace `z.object(inputShape).parse()` → **descarta (strip) las claves que no están en el shape canónico** antes del handler (`node_modules/@modelcontextprotocol/sdk/dist/esm/server/mcp.js:166-180`).
- `domainRuntime.ts:151` hace `inputSchema.parse()` sobre el schema de la acción → **descarta (strip) las claves que la acción no declara**.
- La huella de aprobación (`approvalPolicy.ts:64-68`) se calcula sobre `rawArgs`, o sea **después** del strip del SDK, pero `civil3d_request_approval` recibe `parameters: z.record(z.unknown())` (`approvalTool.ts:12`), que **no** se filtra. Resultado: cualquier clave que no está en el shape canónico entra en la huella de la aprobación y no en la de la llamada, y el error es «Approval token does not match…» (no dice qué clave sobra). Las claves que están en el shape canónico pero no en la acción **no** rompen la huella: se descartan sin aviso.
- `civil3d_orchestrate` llama a los handlers directo (`toolHandlerRegistry.executeRegisteredTool`), sin el strip del SDK: ahí las claves desconocidas sí llegan a `rawArgs` (y a la huella).

## 1. Discrepancias

Severidad: **Alta** = se pierde una opción que el usuario pidió y el resultado sale mal sin error · **Media** = opción ignorada sin aviso con efecto visible · **Baja** = el handler es un stub que lanza error igual, la clave no hace nada o solo se llega por un alias desactivado.

Los alias (`create_cogo_point`, `civil3d_subassembly_create`, etc.) solo se registran con `CIVIL3D_ENABLE_TOOL_ALIASES=true` (`toolManifest.ts:99`). Por defecto solo se publica `exposures[0]`.

| # | Sev. | Dominio/acción | Clave | Dónde está / dónde falta | Efecto | Arreglo | ¿Recompilar plugin? |
|---|---|---|---|---|---|---|---|
| 1 | **Alta** (sistémica) | todas las acciones con aprobación | cualquier clave que no esté en el shape canónico (typo, nombre de otra acción, alias) | La huella de `request_approval` la incluye (`approvalTool.ts:12`, `approvalPolicy.ts:64`); el SDK la saca de la llamada real | «Approval token does not match» sin decir qué clave sobra. Es la causa de la clase (a) de hoy | Antes de calcular la huella en `requestHandler`, pasar `parameters` por `z.object(exposure.inputShape)` y rechazar las claves desconocidas con un mensaje que las nombre (ver §2) | No |
| 2 | Media | alignment `create` | `type` (`centerline`/`offset`) | Schema `alignmentDomain.ts:174-181`, enviado en `:365`; `AlignmentCommands.cs:167` no lo lee | Pedir `offset` crea igual una centerline, sin aviso | Leer `type` en C#, o sacarlo del schema y avisarlo en la descripción | Sí (si se implementa) |
| 3 | Media | corridor `region_edit` | `targetSurface` | Está en el canónico (`corridorDomain.ts:261`) y en `region_add` (`:227`); falta en `CorridorRegionEditArgsSchema` (`:200-209`) y en `EditCorridorRegionAsync` (`CorridorEditingCommands.cs:297-304`) | Cambiar el ensamblaje de una región deja los taludes sin TN (la misma trampa de `region_add`), y la clave se descarta sin aviso | Agregar `targetSurface` al schema, al envío y al handler (reusar la lógica de `region_add`) | Sí |
| 4 | Media | profile `view_create` | `bandSetName` (y `layer`) | `view_create` usa `bandSet` (`profileDomain.ts:215`) y `view_band_set` usa `bandSetName` (`:235`); las dos están en el canónico (`:281-282`) | Con `bandSetName` en `view_create` la vista sale sin el juego de bandas, sin error (clase (b), nombre distinto) | En TS: aceptar `bandSetName` como alias de `bandSet` (`bandSet: args.bandSet ?? args.bandSetName`), o unificar el nombre | No |
| 5 | Media | quantity_takeoff `surface_volume` | `region` | Validado y enviado (`quantityTakeoffDomain.ts:8,53`); `QtySurfaceVolumeAsync` (`QuantityCommands.cs:34`) no lo lee | Pide el volumen recortado a un polígono y devuelve el de toda la superficie | Implementar el recorte en C#, o rechazar `region` en TS | Sí (si se implementa) |
| 6 | **Alta** | quantity_takeoff `export_to_csv` | `includeAlignmentLengths`, `includeSurfaceVolumes`, `includeCorridorVolumes`, `includePressureNetworks`, `corridorName`, `baseSurface`, `comparisonSurface` | TS envía esos nombres (`quantityTakeoffDomain.ts:55`); C# lee `includeAlignments` (por defecto **true**), `includeSurfaces`, `includePointGroups` y `filterNames` (`QuantityCommands.cs:354-363`) | Los flags se ignoran: siempre exporta las alineaciones y nunca las superficies ni los volúmenes pedidos | Mapear los nombres en TS (`includeAlignments: args.includeAlignmentLengths`, …) y decidir qué hacer con los volúmenes | No (si se mapea en TS) |
| 7 | Media | sight_distance `calculate` / `stopping_distance_check` | `standard` (AASHTO/FHWA/HCM) | `sightDistanceDomain.ts:7-8,13-14`; `SightDistanceCommands.cs:34,129` no lo lee (siempre devuelve «AASHTO Green Book», `:96`) | Elegir FHWA/HCM no cambia nada | Sacar los valores que no son AASHTO del enum, o implementarlos | No / Sí |
| 8 | Media | plan_production `sheet_publish_pdf` / `sheet_set_export` | `paperSize`, `plotStyleTable` | `planProductionDomain.ts:118-119,200-201`; `LayoutCommands.cs:448` (`PublishPdfAsync`) no los lee | El PDF sale con el tamaño y el estilo de trazado del layout, no con los pedidos | Implementarlo en C#, o sacarlos del schema | Sí (si se implementa) |
| 9 | Baja | corridor `region_add` | `frequencyAtKneePoints` | Enviado; `CorridorEditingCommands.cs:140` dice explícitamente «accepted but ignored» | Ninguno (ya está documentado en C#) | Ponerlo en el `.describe()` del schema | No |
| 10 | Baja | point (canónico `civil3d_point`) | `easting`, `northing`, `elevation`, `rawDescription`, y `targetSurface`/`description` en `create` | Canónico `pointDomain.ts:83-86`; ninguna acción de `civil3d_point` las declara (vienen del alias `create_cogo_point`, `:361-375`) | `create` con un punto suelto falla con «points required», y si además se pasa `points`, el resto se descarta sin aviso | Sacarlas del canónico, o que `create` arme `points` desde `easting/northing` | No |
| 11 | Baja | alignment (canónico) | `passThroughX`, `passThroughY`, `radius` | Canónico `alignmentDomain.ts:133-135`; `add_curve` existe (`:464`) pero el upstream lo sacó del enum y de `supportedActions` (commit f5ded9e) | Claves muertas: se aceptan y se descartan | Sacarlas del canónico, o volver a exponer `add_curve` (el handler `alignmentAddCurve` existe) | No |
| 12 | Baja | section `view_create` / `view_group_create` / `view_export` | `rows`, `gapBetweenViews`; `rows`, `columns`, `gapX`, `gapY`; `includeMaterials` | C# los lee (`SectionCommands.cs:214-215, 360-363, 420`); faltan en los schemas TS (`sectionDomain.ts:68,96,105`) | Opciones del plugin a las que no se llega (la grilla de vistas no se puede configurar) | Agregarlas al schema, al canónico y al envío | No |
| 13 | Baja | surface `watershed_add` | `depthThreshold`, `mergeAdjacentWatersheds` | Enviados (`surfaceDomain.ts:794`); el handler lanza NOT_SUPPORTED (`SurfaceCommands.cs:698`) | Ninguno (la acción falla igual) | Marcar la acción como no soportada en la descripción, o sacarla | No |
| 14 | Baja | grading `group_create` | `description`, `useProjection` | Enviados (`gradingDomain.ts:230-231`); el handler lanza API_ERROR (`GradingCommands.cs:63`) | Ninguno (stub) | Idem #13 | No |
| 15 | Baja | quantity_takeoff `earthwork_summary` | `alignmentName` (no está en el canónico, se descarta); `stationInterval` (no se lee) | Canónico `quantityTakeoffDomain.ts:19`; `QuantityCommands.cs:497-502` | Ninguno práctico: C# lanza error si viene `alignmentName` o una estación | Sacarlas del schema | No |
| 16 | Baja | workflow `feature_line_to_grading` | `surfaceName` | En el schema y leída por C# (`WorkflowCommands.cs:398`), pero falta en `canonicalWorkflowInputShape` (`workflowDomain.ts:67`) | Por `civil3d_workflow` no se puede pasar la superficie objetivo | Agregarla al canónico | No |
| 17 | Baja | detention `basin_size_calculate` | `surfaceName` | `detentionDomain.ts:7`; `DetentionCommands.cs:17` no la lee | Se ignora | Sacarla del schema | No |
| 18 | Baja | alias `civil3d_subassembly_create` / `civil3d_corridor_region_add` / `create_cogo_point` | `subassemblyName` / `targetSurface` / `startNumber` | `resolveAction` no las copia (`assemblyDomain.ts:260-270`; alias de corridor; `pointDomain.ts:368-377`) | Solo con los alias activados: la misma pérdida que se arregló hoy en el canónico | Copiar las claves en el `resolveAction` (o generar los alias a partir del schema) | No |
| 19 | Baja | otros (resto) | survey `database_create`/`network_adjust`/`figure_create`/`landxml_import` y `plan_profile_sheet_create`: muchas claves enviadas sin leer | Handlers stub que lanzan API_ERROR (`CogoCommands.cs:258,466,479,498`; `PlanProductionCommands.cs:165`) | Ninguno (fallan igual); `geometry create_line_segment` no expone `layer` (`AcadCommands.cs:182`); `qc generate_report` no expone `includeDrawingStandards` (`QcCommands.cs:757`) | Limpiar cuando se toquen | No |

**Lo que no apareció en el canónico de Semana 1-2** (los casos de hoy ya están arreglados): no quedó ninguna clave de un schema de acción que el shape canónico no deje pasar, ni campos con `.default()` en los shapes canónicos (que también romperían la huella). `profile create_layout` ya envía `pvis`, y `assembly create_subassembly` acepta `name` y `subassemblyName` (`assemblyDomain.ts:171`).

**Falsos positivos descartados a mano:** las claves que se usan solo del lado TS (`report` de alignment y profile: `interval`, `maximumSamples`; `drainage_workflow`; `comparison_workflow`; `corridor summary`), los renombres (`name`→`alignmentName`/`corridorName`, `insertionPoint`→`insertX/insertY`) y `filePath` de STM, que se rechaza a propósito.

## 2. Propuesta de mejora sistémica

**A. Validar claves desconocidas en el runtime (≈2-3 h, sin recompilar el plugin).**
1. En `registerSelectedDomainTools` (`domainRuntime.ts:340-352`), registrar `inputSchema` como `z.object({...shape, approvalToken, idempotencyKey}).passthrough()` (el SDK 1.29 acepta un `ZodObject`). Así el handler ve **todas** las claves que mandó el cliente.
2. En `executeExposure` calcular:
   - `unknownToTool` = claves que no están en `inputShape` → **rechazar** con `CIVIL3D.INVALID_INPUT: claves desconocidas X; válidas para '<acción>': …`;
   - `ignoredByAction` = claves válidas para la tool que, después de `resolveAction`, no están en el schema de la acción → empezar **advirtiendo** (`structuredContent.ignoredParameters`) y pasar a rechazar con `CIVIL3D_STRICT_PARAMS=true` cuando el test (B) quede en verde.
3. En `approvalTool.resolveApprovalTarget` aplicar **la misma** función y calcular la huella sobre los parámetros normalizados. Así la aprobación y la llamada siempre hashean lo mismo, y el error sale al pedir el token, con el nombre de la clave, en vez de «token does not match» al ejecutar.
   - **Efecto en el token:** desaparece la clase (a). Una clave mal escrita hoy produce un token que nunca va a coincidir; con esto se rechaza en `request_approval`. Sin riesgo para los tokens que ya funcionan, porque los parámetros válidos no cambian.
   - **Riesgo:** `civil3d_orchestrate` y los workflows llaman a los handlers con objetos armados a mano; correr la suite completa con el modo de advertencia antes de activar `strict`.

**B. Test de contrato en vitest (≈3-4 h).** Llevar el script de esta auditoría a `tests/contract/tsCsContract.test.ts`:
- (1) cada clave del schema de una acción tiene que pasar por el shape canónico y por `resolveAction` de cada exposure;
- (2) cada clave que llega a `sendCommand` (con la conexión simulada) tiene que leerla el handler C# (con regex sobre `.cs`, ruteado por `CommandDispatcher.cs`);
- (3) cada clave que el handler lee como `GetRequired*` tiene que enviarse.

Las excepciones conocidas van en una allowlist con motivo, por ejemplo `frequencyAtKneePoints: "ignorada a propósito"` o «handler stub». Corre en `npx vitest run` y rompe en CI cuando alguien agrega un campo de un solo lado. El costo extra es mantener la allowlist (las 19 filas de arriba).

**Orden sugerido:** primero B (detecta los casos), después A en modo advertencia, y `strict` cuando la allowlist quede chica.

## 3. Script usado

Fuera del repo (scratchpad de la sesión, temporal):
- `C:\Users\santi\AppData\Local\Temp\claude\6beb3628086df012\e292849d-cc70-4ac7-b84c-da8ec242cd86\scratchpad\audit\contract.audit.ts`: extracción del lado TS, con mock de conexión. Se corre desde `C:\Users\santi\Documents\GitHub\civil3D-mcp-itza` con `npx vitest run --config <scratch>\audit\vitest.config.mjs` y genera `ts-contract.json`.
- `C:\Users\santi\AppData\Local\Temp\claude\6beb3628086df012\e292849d-cc70-4ac7-b84c-da8ec242cd86\scratchpad\audit\compare.mjs`: cruce con los handlers C# (`node compare.mjs`), que genera `discrepancies.json`.
