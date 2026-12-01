# Cambios — Ensamblajes/subensamblajes y secciones (2026-11-24)

Base: [`../ensamblajes-secciones.md`](../ensamblajes-secciones.md). Nada probado en vivo: el plugin compila a scratch
(0 errores con el árbol actual), `tsc --noEmit` limpio, tests nuevos en verde. Las fallas que quedan en la suite completa
(`ts_cs_contract`: perfiles/superficies/alineaciones; `manifest_dispatcher_parity`: `profileEditPvi`, `profileView*`) son de
otros agentes en curso.

Archivos:
- `src/tools/subassemblyCatalog.ts` (**nuevo**): parser de `.atc` + ubicación del Road Catalog.
- `src/tools/domains/assemblyDomain.ts`, `src/tools/domains/sectionDomain.ts`
- `Civil3D-MCP-Plugin/AssemblyCreationCommands.cs`, `Civil3D-MCP-Plugin/SectionCommands.cs` (reescrito),
  `Civil3D-MCP-Plugin/SectionMaterialCommands.cs` (**nuevo**)
- `Civil3D-MCP-Plugin/CommandDispatcher.cs`: solo 3 rutas nuevas (`deleteSampleLineGroup`, `createSectionMaterialList`,
  `getSectionMaterialVolumes`).
- Tests: `tests/subassembly_catalog.test.ts` (nuevo, fixture chico + catálogo instalado si existe),
  `tests/assembly_section_domain.test.ts` (nuevo, mapeo de parámetros), `tests/corridor_create.test.ts` (clase completa en
  `subassemblyType`, ahora se normaliza), `tests/ts_cs_contract.test.ts` (de otro agente: borré solo las 7 entradas
  `read-not-sent:section.*` de `KNOWN_GAPS`, resueltas al borrar el código muerto #20).

API verificada en metadata de `C_References\AeccDbMgd.dll` (2026): `SectionViewGroupCreationRangeOptions.UseUserSpecifiedOffset`
/`SetOffsetRange(left,right)`, `SectionViewGroupCreationPlacementOptions.UseProductionPlacement(templateFilePath, layoutName)`
/`GetAvailableLayoutNames`, `SectionView.IsOffsetRangeAutomatic/OffsetLeft/OffsetRight/SampleLineId/Location`,
`SectionSource.SourceName`, `Subassembly.GeometryGenerator.MacroOrClassName/HasSide/Side (SubassemblySideType Left|Right)
/SubassemblyHookTo`, `SampleLineGroup.MaterialLists/GetQTOMappingNames/GetMappingGuid/GetTotalVolumeResultDataForMaterialList`,
`QTOMaterialListCollection.Add(name)/VolumeCalculationMethodType`, `QTOMaterialList.Add(name)`, `QTOMaterial.QuantityType/Add(surfaceId)`,
`QTOMaterialItem.Condition/IsConditionApplicable`, `MaterialConditionType.Base/Compare`,
`QuantityTakeoffResult.GetResultsAlongSampleLines()`, `QTOSectionalResult.Station/SampleLineName/AreaResult/VolumeResult`,
`QTOAreaResult.CutArea/FillArea`, `QTOVolumeResult.Incremental*/Cumulative*`.

**No verificable en metadata (probar en vivo):** el signo que espera `SetOffsetRange` (se manda izquierdo negativo); que
`GetTotalVolumeResultDataForMaterialList` reciba el guid de la lista (se usa `GetMappingGuid(nombre)` si el nombre está en
`GetQTOMappingNames`, si no `list.Guid`); que Civil 3D calcule las secciones de material al agregar la lista por API.

Pendiente de recompilar: todo lo de C# (tanda B/D). Lo de TS (catálogo, schemas, alias) anda con `npm run build` + Reconnect.

## Por hallazgo

| # | Estado | Qué se hizo |
|---|---|---|
| 1 | No (otro agente) | Lo hace núcleo plugin en `LookupUtils`. Mis llamadas ahora **solo** buscan estilo/band set/plot style si viene el nombre (sin nombre → `ObjectId.Null`, no se toca el default del dibujo). |
| 2 | **Hecho** | `leftOffset`/`rightOffset` = distancias (signo ignorado, 20/20 = ±20 m); zod sin `nonnegative`, exige el par. C#: `-abs(left)`, `+abs(right)`, **`UseUserSpecifiedOffset = true`** (antes nunca se activaba: el rango manual no se aplicaba) y, si la vista sigue automática, la fija por vista (`IsOffsetRangeAutomatic=false`, `OffsetLeft/Right`). La respuesta trae `offsetRange {automatic,left,right}` de la primera vista para confirmar el signo en vivo. |
| 3 | **Hecho** | Schemas de `list`/`get` con `.passthrough()`; `side: z.string()`. |
| 4 | **Hecho** | `list.usedByCorridors` real (mapa ensamblaje→corredores, una pasada). |
| 5 | **Hecho** | `className` = `GeometryGenerator.MacroOrClassName` (p.ej. `Subassembly.Channel`); `side` por `HasSide/Side` (`none` si no tiene). Se quitó `type` (siempre era "Subassembly"). |
| 6 | Parcial | `edit` devuelve `usedByCorridors` + `note` (reconstruir/recrear corredor). `delete` de un subensamblaje con hijos enganchados (`SubassemblyHookTo`) → error. Sin `rebuildCorridors` automático (no probado que sirva). |
| 7 | **Hecho** | `get`/`delete` aceptan `assemblyName` como alias de `name`; `edit` con `name` → error explícito. |
| 8 | **Hecho** | `side` opcional + `None`. TS (con catálogo): clase sin `Side` → `None`, `Both` rechazado; clase con `Side` exige Left/Right/Both. C#: `None` no toca Side; `HasSide` revalida (Both en centrado o None en lateral → error, sin commit). |
| 9 | **Hecho** | `surfaces` opcional (= todas); nombre inexistente → error con fuentes disponibles; respuesta con `sampledSources`. |
| 10 | **Hecho** | Anchos e `interval` `> 0` (zod y C#), estaciones fuera de rango → error con el rango, nombres `0.###` y estaciones deduplicadas a 1 mm, grupo con nombre repetido → `CONFLICT`. |
| 11 | **Hecho** | `get_section_data`: `station` (forma vieja), `stations[]` o nada (= todas), estación más cercana con `tolerance` (0,01); error lista estaciones; coordenadas a 3 decimales; `sourceType` por fuente; secciones que no son `Section` se saltean (antes un cast podía tirar). |
| 12 | No | Secciones del corredor código por código: queda para después. El volumen del canal se cubre con #17. |
| 13 | **Hecho** | `view_list` sin vistas → `{ groups: [], count: 0 }`. |
| 14 | **Hecho** | `view_list` agrupado por grupo; por vista `name`, `station`, `style`, `x`, `y`. (Cambia la forma: `groups[].views[]` en vez de `sectionViews[]`; nadie en `src/` la consumía.) |
| 15 | **Hecho** | `assembly catalog_list {query?, catalog?, version?}` y `catalog_get {subassemblyType, version?}` en TS, sin dibujo ni plugin. Lee `C3D Metric * Subassembly Catalog.atc` (saltea VBA e Imperial) de `C:\ProgramData\Autodesk\C3D <2026|2027>\<idioma>\Tool Catalogs\Road Catalog`; ruta configurable con `CIVIL3D_ROAD_CATALOG_DIR`; `version: "2027"` usa esa carpeta (existe en esta máquina). Devuelve clase .NET completa, `hasSide`, parámetros por `Key` con tipo, default y enum (p.ej. `Side {Right:0, Left:1}`); omite `Version`. Cache por mtime. `create_subassembly` valida contra el catálogo: clase inexistente → error con sugerencias, `Key` desconocida → error con las válidas, normaliza `Channel` → `Subassembly.Channel`. Sin catálogo legible no valida (pasa al plugin). |
| 16 | No | `.pkt` / `ImportSubassembly`: no investigado. |
| 17 | **Hecho (a verificar en vivo)** | Nuevas `section material_list_create {alignmentName, sampleLineGroupName, baseSurface, compareSurface, listName?, materialName?, quantityType? = CutFill}` (lista + material con base=TN y compare=diseño/datum; nombre de lista repetido → `CONFLICT`; si el tipo no admite base/compare → error sin commit) y `section material_volumes {alignmentName, sampleLineGroupName, listName?}` (por estación: área de corte/relleno, volumen incremental y acumulado; totales; método de cálculo). Superficies por `FindSurfaceByName` (las del corredor deberían estar en `GetSurfaceIds`, a verificar). No toqué `quantityTakeoffDomain`/`QuantityCommands` (sus errores de `qtyCorridorVolumes`/`qtyMaterialListGet` siguen; se podrían redirigir a estas acciones). |
| 18 | **Hecho** | `view_create`/`view_group_create` con `sheetTemplate` + `layoutName` → `UseProductionPlacement`; valida que el archivo exista y que el layout esté en `GetAvailableLayoutNames`. |
| 19 | **Hecho** | `view_group_create` = alias de `view_create`: mismo schema y la misma implementación C# (`CreateSectionViewsCoreAsync`); ambas aceptan `plotStyle` y `bandSetStyle`. |
| 20 | **Hecho** | Borrado `rows`, `gapBetweenViews`, `columns`, `gapX/Y`, `includeMaterials`. |
| 21 | **Hecho** | `view_update_style`: `applyToAll` reemplazado por `stations?[]` (sin estaciones = todas; estación sin vista → error con las disponibles). |
| 22 | **Hecho** | `edit` exige `subassemblyName` y exactamente uno de `parameters` / `delete` (zod y C#); se quitó el modo inspección (usar `get`) y la capability `inspect`. |
| 23 | **Hecho** | `Side` dentro de `parameters` → error (TS y C#). |
| 24 | **Hecho** | `create` con nombre repetido → `CONFLICT`; `ImportStockSubassembly` que falla → `INVALID_INPUT` con la clase y sugerencia de `catalog_list` (además de la validación TS de #15). |
| 25 | **Hecho** | `civil3d_subassembly_create` acepta y reenvía `subassemblyName`. |
| 26 | No (otro agente) | JSON compacto es de tanda A global (`domainRuntime.ts`); no lo toqué. |
| 27 | No | insert/replace/mirror/copy: firmas confirmadas (`Assembly.ReplaceSubassembly`, `InsertSubassemblyBefore/After`, `CopySubassembly`, `MirrorSubassembly`), sin implementar. |
| 28 | Parcial | Nueva `section sample_line_group_delete {alignmentName, sampleLineGroupName}` (borra el grupo; informa líneas y vistas que tenía). Sin etiquetas de sección ni tablas de volumen. |

## Probar en vivo (tras recompilar + Reconnect)

Dibujo de prueba métrico con eje `Canal`, superficie `TN` y corredor con superficie `Canal - Datum`.

1. `civil3d_assembly {action:"catalog_list", query:"channel"}` → incluye `Subassembly.Channel`, `ChannelParabolicBottom`,
   `TrenchPipe1-3` en `withoutSide`. `catalog_get {subassemblyType:"Channel"}` → `Depth 2, BottomWidth 2, Sideslope 1, LiningDepth 0.1…`.
2. `create_subassembly {assemblyName:"Canal", subassemblyType:"Channel", parameters:{Depth:1.5, BottomWidth:2}}` (sin `side`)
   → un solo subensamblaje centrado. Con `side:"Both"` → error «centered». Con `parameters:{Width:1}` → error con las Keys válidas.
3. `create_subassembly {…, subassemblyType:"Subassembly.BasicLane", side:"Left"}` → lado izquierdo; sin `side` → error.
4. `assembly get {assemblyName:"Canal"}` → `className: "Subassembly.Channel"`, `side: "none"`, `type`/`subassemblyCount` presentes.
5. `assembly list` → `usedByCorridors` con el corredor que usa el ensamblaje (antes siempre `[]`).
6. `assembly edit {assemblyName, subassemblyName, parameters:{Depth:1.8}}` → `usedByCorridors` + `note`. Sin parameters ni delete → error.
7. `assembly create {name:"Canal", …}` repetido → `CONFLICT`.
8. `section create_sample_lines {alignmentName:"Canal", groupName:"SL", interval:20, leftWidth:20, rightWidth:20}` →
   `sampledSources` = todas; con `surfaces:["TNx"]` → error con las disponibles; repetir `groupName` → `CONFLICT`.
9. `section view_create {alignmentName:"Canal", sampleLineGroupName:"SL", insertionPoint:[x,y], leftOffset:20, rightOffset:20}`
   → **`offsetRange: {automatic:false, left:-20, right:20}`** y vistas de 40 m de ancho. Si sale `left:20`/ancho raro, el API
   espera izquierdo positivo: cambiar `-Math.Abs(leftOffset)` en `SectionCommands.CreateSectionViewsCoreAsync`.
   Sin `style` → estilo default del dibujo (no «Land Desktop Sections»).
10. `section view_list` → `groups[].views[]` con `station`, `x`, `y`; en dibujo sin vistas → `{groups:[], count:0}`.
11. `section get_section_data {alignmentName:"Canal", sampleLineGroupName:"SL", stations:[0,20.004]}` → 2 secciones (20,004 cae
    en 20 por tolerancia), coordenadas con 3 decimales.
12. `section material_list_create {alignmentName:"Canal", sampleLineGroupName:"SL", baseSurface:"TN", compareSurface:"Canal - Datum"}`
    → `quantityType: CutFill`. Luego `section material_volumes {…}` → `stations[]` con `cutArea` > 0 en el canal y `totalCut` ≈
    volumen de excavación (comparar con `compute materials` + informe de volúmenes de Civil 3D). Si `stations` sale vacío o en 0:
    probar `quantityType:"Earthwork"` y/o revisar si hace falta recalcular (posible `group` desactualizado tras agregar por API).
13. `section view_update_style {…, style:"<estilo>", stations:[20]}` → `updated: 1`.
14. `section sample_line_group_delete {alignmentName:"Canal", sampleLineGroupName:"SL"}` → `deleted: true`; verificar que las
    vistas del grupo también desaparecen.
15. `section view_create {…, sheetTemplate:"C:\\…\\Civil 3D (Metric) Section.dwt", layoutName:"ARCH D Section 20 Scale"}` →
    `placement: "production (…)"`; layout inexistente → error con los disponibles.
