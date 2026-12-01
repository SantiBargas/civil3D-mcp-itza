# Auditoría — dominio Corredores (2026-11-24)

Alcance: `src/tools/domains/corridorDomain.ts`, `Civil3D-MCP-Plugin/CorridorCommands.cs`,
`CorridorEditingCommands.cs`, rutas en `CommandDispatcher.cs:119-133` y, de pasada, `QcCommands.cs` (corredor).
Solo lectura de código; nada probado en vivo. «a verificar» = depende de API no confirmada.

Rutas TS ↔ C#: las 16 acciones tienen `pluginMethods` y ruta en el dispatcher; nombres de parámetros
coinciden (`name`→`corridorName` en las de edición, bien mapeado). El shape canónico de `civil3d_corridor`
incluye todos los campos de los schemas por acción. Respuestas compactas: el dominio no usa
`GetReadableScalarProperties` (sí `standards style_get`, ver #14).

| # | Sev. | Tipo | Acción | Archivo:línea | Qué pasa | Arreglo propuesto | Esf. | ¿Plugin? |
|---|---|---|---|---|---|---|---|---|
| 1 | Alta | faltante | surface_add / create | CorridorEditingCommands.cs:497-537 | Las superficies del corredor se arman solo con códigos de vínculo: sin contorno (borde) ni líneas características como líneas de rotura ni corrección de voladizo. En curvas la TIN puentea el interior → `compute_volumes` sobre `Datum` puede dar mal. | Agregar a `corridorSurfaces[]`: `boundary: "extents"` (`Boundaries.AddCorridorExtentsBoundary`, a verificar), `featureLineCodes[]` (`AddFeatureLineCode`, a verificar), `overhangCorrection: "top"\|"bottom"`, `style`. | M | Sí |
| 2 | Alta | bug | target_mapping_set | corridorDomain.ts:157,269,673 + CorridorEditingCommands.cs:587-620 | zod acepta `targetType: "polyline"` pero `ResolveTargetObjectId` no tiene ese caso → siempre «not found». Tampoco hay feature line / 3D polyline como objetivo de desfase/elevación (lo usual para anchos variables y cordones). | Caso `polyline`/`featureline` buscando por handle o capa+nombre en ModelSpace (las polilíneas no tienen nombre: pedir `targetHandle`). Si no, sacar `polyline` del enum. | M | Sí |
| 3 | Media | validación | target_mapping_set | CorridorEditingCommands.cs:624-642 | `ApplyTargetMapping` no compara `info.TargetType` con el tipo del objeto: se puede mandar una alineación a un objetivo de superficie; el error (si hay) sale de Civil 3D al `SetTargets`, críptico o silencioso (a verificar). | Rechazar si `targetType` ≠ `info.TargetType` (Surface / Offset / Elevation) con mensaje claro. | S | Sí |
| 4 | Media | bug | target_mapping_set | CorridorEditingCommands.cs:607-616 | `profile` se busca por nombre en **todas** las alineaciones y toma el primero. Con nombres repetidos («Rasante» en cada calle) apunta al perfil equivocado sin avisar. | Aceptar `alignmentName` opcional en el target; si el nombre es ambiguo y no viene, error listando las alineaciones. | S | Sí |
| 5 | Media | validación | region_add | CorridorEditingCommands.cs:132-160 | No valida estaciones dentro de la alineación ni solape con regiones existentes (`create` sí valida rango, l. 210). Lo que haga `BaselineRegions.Add` con solape es a verificar (recorte o excepción). | Mismo chequeo que `create` + rechazar solape con las regiones del baseline (listar las ocupadas). | S | Sí |
| 6 | Media | validación | region_edit | CorridorEditingCommands.cs:320-328 | Solo chequea start<end: sin rango de alineación ni solape con regiones vecinas. | Igual que #5, excluyendo la región editada. | S | Sí |
| 7 | Media | silencioso | region_edit | CorridorEditingCommands.cs:330-331 | Cambiar `assemblyName` probablemente deja los objetivos del ensamblaje nuevo sin asignar (taludes sin TN, misma trampa que `region_add` sin `targetSurface`); no hay `targetSurface` en `region_edit` ni aviso. A verificar. | Agregar `targetSurface` opcional a `region_edit` y devolver `unassignedTargets` (objetivos sin `TargetIds`). | S | Sí (+TS) |
| 8 | Media | faltante | (nueva) style_set | — | No se puede asignar estilo del corredor ni **code set style** (lo que define cómo se ve el corredor y las secciones). Pendiente ya anotado (Semana 4). | Acción `style_set {name, style?, codeSetStyle?}` → `Corridor.StyleId` / `CodeSetStyleId` (a verificar nombre exacto en `AeccDbMgd.dll`). También `style`/`codeSetStyle` opcionales en `create`. | S | Sí |
| 9 | Media | faltante | (nueva) feature_lines_export | CorridorCommands.cs:246-255 | `get_feature_lines` solo lista nombres de código (`FeatureLineCodeInfos`), sin estaciones/geometría y sin exportar. Para cordones, rasantes de cuneta y nivelación hace falta exportar a feature line/polilínea 3D. | Acción `feature_lines_export {name, codes[], baselineIndex?, site?}` (API a verificar: `CorridorFeatureLine.ExportAsGradingFeatureLine` / `ExportAsPolyline3dCollection`). | M | Sí |
| 10 | Media | faltante | (nuevas) baseline_add / baseline_delete | CorridorEditingCommands.cs:218-220 | `create` arma un solo baseline; todas las acciones aceptan `baselineIndex` pero no hay forma de agregar otro (bocacalles, colectoras, carriles separados) ni baselines de desfase. `get` no lista offset baselines. | `baseline_add {name, alignmentName, profileName}` (`Corridor.Baselines.Add`, a verificar firma) y `baseline_delete`. Offset baselines: después. | M | Sí |
| 11 | Media | validación | create / region_* / target_mapping_set | CorridorEditingCommands.cs:115,160,226,276,345 + src/utils/SocketClient.ts:6 | Estas acciones reconstruyen en forma **sincrónica** dentro del pedido (solo `rebuild` va por job). En un corredor largo con frecuencia chica se pasan los 120 s del `CIVIL3D_COMMAND_TIMEOUT`: TS reporta error mientras Civil 3D sigue y termina el cambio. | Parámetro `rebuild: false` para encadenar cambios y rearmar una vez con `rebuild` (job); o devolver job también acá. | M | Sí (+TS) |
| 12 | Media | silencioso | qc (qcCheckCorridor) | QcCommands.cs:297-360 | El QC de corredor lee `IsValid` por reflexión (si no existe → «válido»), y solo revisa regiones de largo cero y sin ensamblaje. No ve `IsOutOfDate`, solapes/huecos entre regiones, objetivos sin asignar ni superficies de corredor vacías. | Sumar esos 4 chequeos (son los errores reales que vimos en la etapa 3). | S | Sí |
| 13 | Media | bug | get | CorridorCommands.cs:54-55 | `transaction.GetObject(baseline.AlignmentId/ProfileId)` sin chequear `IsNull`: un baseline por feature line (o sin perfil) haría fallar todo `get` y `summary`. A verificar. | Chequear `IsNull` y devolver `alignmentName: null` + `baselineType`. | S | Sí |
| 14 | Baja | verboso | standards style_get (corredor) | StyleCommands.cs:78 | Vuelca todas las propiedades .NET escalares del estilo (mismo problema que tenía `assembly get`). | Para `corridor`: devolver solo nombre, descripción y, si se agrega, code set (códigos → estilo). | S | Sí |
| 15 | Baja | bug | region_add (tool suelto) | corridorDomain.ts:694-718 | El alias `civil3d_corridor_region_add` no tiene `targetSurface` en su `inputShape` ni lo pasa en `resolveAction` → se descarta. Hoy latente: los alias solo se registran con `CIVIL3D_ENABLE_TOOL_ALIASES=true`. | Agregar `targetSurface` al shape y al `resolveAction` (o borrar los alias de corredor). | S | No |
| 16 | Baja | silencioso | region_add | corridorDomain.ts:226 + CorridorEditingCommands.cs:140 | `frequencyAtKneePoints` se acepta y se ignora sin avisar. | Sacarlo del schema o devolver `warnings`. | S | No / Sí |
| 17 | Baja | faltante | create / region_add / region_edit | CorridorEditingCommands.cs:469-476 | Frecuencia: `frequencyAtCurves` se aplica igual a curvas, espirales y curvas verticales; no hay control de «en puntos de geometría horizontal / vertical / peralte / desfase de objetivo» ni M-ordenada. | Exponer los booleanos de `AppliedAssemblySetting` (`AppliedAtHorizontalGeometryPoints`, etc., a verificar nombres). | S | Sí |
| 18 | Baja | silencioso | target_mapping_get | CorridorEditingCommands.cs:43-45 | `regionIndex` fuera de rango → `regions: []` en vez de error. | Validar como en `set`. | S | Sí |
| 19 | Baja | verboso/schema | compute_volumes | corridorDomain.ts:78-79 + CorridorCommands.cs:283-293 | Schema declara `cutArea`/`fillArea` que el plugin nunca manda; sin factores de esponjamiento/compactación. Unidades por `Insunits` (si el dibujo tiene INSUNITS sin definir → «cubic units»). | Sacar áreas del schema; `cutFactor`/`fillFactor` opcionales (multiplicar en TS); unidades desde la configuración Civil del dibujo. | S | Sí |
| 20 | Baja | validación | compute_volumes | CorridorCommands.cs:279-280 | Crea `MCP_TMP_CORRIDOR_VOLUME_*` dentro de una transacción de lectura que no se confirma: se asume que se deshace. A verificar con `surface list` tras un cálculo. | Si queda, borrarla explícitamente (`Erase`) en `finally`. | S | Sí |
| 21 | Baja | bug | get | CorridorCommands.cs:47 | Solo informa frecuencia en tangentes (`region_edit` sí devuelve `frequencyAtCurves`). | Agregar `frequencyAtCurves` y objetivos sin asignar por región. | S | Sí (+TS schema) |
| 22 | Baja | faltante | list | CorridorCommands.cs:229 | `lastBuildTime` por reflexión de `RebuildDate`: si no existe la propiedad sale siempre `null`. A verificar. | Confirmar en metadata o quitar el campo. | S | Sí |
| 23 | Baja | faltante | (nueva) export_solids | — | Sin exportar corredor a sólidos (para Navisworks/Revit/cómputo por capa). | `Corridor.ExportSolids(...)` (a verificar en 2026/2027). | M | Sí |
| 24 | Baja | faltante | target_mapping_set | corridorDomain.ts:150-162 | Aplica a una sola región (default 0). Con varias regiones hay que repetir la llamada (y la aprobación) por región. | `regionIndex: "all"` o `regionIndexes[]`. | S | Sí (+TS) |
| 25 | Baja | bug | rebuild | CorridorCommands.cs:150 | En falla pone `job.CancellationSource = null` antes del `finally` → el `CancellationTokenSource` no se libera. | Quitar esa línea. | S | Sí |

Conteo: **Alta 2 · Media 11 · Baja 12** (25 ítems).

## Top 5 para hacer primero

1. **#1 Bordes + líneas de rotura en superficies del corredor** — sin esto los volúmenes en calles con curvas
   no son confiables para uso real.
2. **#8 `style_set` (estilo + code set style)** — chico, y destraba la presentación (Semana 4).
3. **#2 + #3 + #4 objetivos de `target_mapping_set`** (polyline/feature line, tipo correcto, perfil ambiguo) —
   un solo cambio en `ResolveTargetObjectId`/`ApplyTargetMapping`.
4. **#5 + #6 + #7 validación de regiones** (rango, solapes, `targetSurface` en `region_edit`) — mismo helper.
5. **#11 rebuild opcional / por job** en las escrituras — evita timeouts falsos en corredores largos y deja
   encadenar varias ediciones con una sola reconstrucción.

Siguen: #9 export de feature lines y #10 `baseline_add` (necesarios para bocacalles/intersecciones reales).
