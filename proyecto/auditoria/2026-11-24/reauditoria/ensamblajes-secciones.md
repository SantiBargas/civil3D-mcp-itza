# Re-auditoría — Ensamblajes y secciones (2026-11-25)

Base: [`../ensamblajes-secciones.md`](../ensamblajes-secciones.md) y [`../cambios/ensamblajes-secciones.md`](../cambios/ensamblajes-secciones.md).
Solo lectura. Firmas verificadas en la metadata de `C_References\AeccDbMgd.dll` (2026) y `C_References\2027\AeccDbMgd.dll`
(QTO y rango de vistas existen en las dos). `vitest` de los 4 archivos tocados: 40/40.

## Verificación de lo hecho / parcial

| # | Veredicto | Nota |
|---|---|---|
| 2 | OK (falta el signo en vivo) | `UseUserSpecifiedOffset=true` + `SetOffsetRange(-abs,+abs)` + fallback por vista. TS y C# exigen el par. Firma `SetOffsetRange(Double,Double)` confirmada; el signo no se puede ver en metadata. |
| 3 | OK | `.passthrough()` y `side: z.string()`. |
| 4 | OK | Mapa `AssemblyId → corredores` en una pasada (`GetCorridorsByAssembly`). |
| 5 | OK | `GeometryGenerator.MacroOrClassName`, `HasSide/Side` existen. |
| 6 | OK (parcial, como dice) | `SubassemblyHookTo` existe; el chequeo de hijos antes de `Erase` está bien. |
| 7 | OK | `get`/`delete` mandan `name ?? assemblyName`; `edit` rechaza `name`. |
| 8 | OK | TS (catálogo) + C# (`HasSide`) coinciden; error antes del commit. |
| 9 | OK | Fuentes inexistentes → error con disponibles; `ReadStringSet` es case-insensitive. |
| 10 | OK | Validación en zod y C#; dedup a 1 mm; `CONFLICT` por nombre de grupo. |
| 11 | OK | `station`/`stations`/todas; `tolerance`; cast seguro a `Section`. |
| 13, 14 | OK | `{groups:[], count:0}`. **Ningún consumidor** de la forma vieja (`sectionViews[]`) en `src/`, tests, scripts, `docs/` ni workflows. |
| 15 | OK con reparos | Parser probado contra el catálogo instalado (`esp`, 2026): 114 clases métricas, todas con parámetros. Ver bugs #3–#5. |
| 17 | OK en API, a verificar en vivo | Existen todas: `MaterialLists.Add(name)`, `QTOMaterialList.Add(name)`, `QTOMaterial.Add(ObjectId surfaceId)`, `IsConditionApplicable`, `Condition`, `GetQTOMappingNames/GetMappingGuid`, `GetTotalVolumeResultDataForMaterialList(Guid mappingGuid)`, `GetResultsAlongSampleLines()`. `MaterialQuantityType {Cut,Fill,CutFill,Earthwork,Structure}` = el `z.enum` de TS. El parámetro se llama `mappingGuid`: usar `GetMappingGuid(nombre)` con fallback a `list.Guid` es razonable. Ver bug #1. |
| 18 | OK | `UseProductionPlacement(path, layout)` + `GetAvailableLayoutNames(path)`; existencia del archivo validada. |
| 19 | OK | Las dos rutas llaman a `CreateSectionViewsCoreAsync`; mismo payload TS. |
| 20–25 | OK | Contrato TS↔C# coincide parámetro por parámetro (revisé los 11 `sendCommand` de sección y los 6 de ensamblaje). |
| 28 | OK (parcial) | Ruta `deleteSampleLineGroup` en el dispatcher; capability `delete` → exige aprobación. |
| Dispatcher | OK | Las 3 rutas nuevas existen y apuntan a métodos públicos correctos. |

**¿La validación de `create_subassembly` contra el catálogo rompe algo?** Poco: el catálogo métrico tiene 114 de las 115
clases del imperial (solo falta `Subassembly.LinkToLaneMarker`). Los `.pkt` (Subassembly Composer) igual no se pueden crear
con `ImportStockSubassembly`, así que no se pierde nada que antes anduviera. Sí se pierden clases .NET propias (otra DLL) y
cualquier stock fuera del `.atc` métrico: no hay forma de saltear la validación (bug #3).

## Bugs nuevos

| # | Severidad | Archivo:línea | Qué pasa | Arreglo | ¿Recompilar? |
|---|---|---|---|---|---|
| 1 | Media | `Civil3D-MCP-Plugin/SectionMaterialCommands.cs:38-53` | `material_list_create` no verifica que `baseSurface`/`compareSurface` sean fuentes **muestreadas** del grupo (`group.GetSectionSources()` + `IsSampled`). Si no lo son (p.ej. `create_sample_lines` con `surfaces:["TN"]` y compare = datum del corredor), Civil 3D puede tirar una excepción sin traducir o dejar áreas en 0, y `material_volumes` devolvería 0 sin avisar. | Antes de `lists.Add`, buscar la fuente con `SourceId == surface.ObjectId`; si falta o no está muestreada → `INVALID_INPUT` con las muestreadas (o activar `IsSampled` y avisarlo en la respuesta). | Sí |
| 2 | Baja | `Civil3D-MCP-Plugin/SectionCommands.cs:268` | `view_create` rechaza `stationStart == stationEnd` (`start > end - 1e-6`): no se puede crear la vista de **una sola** estación (lámina tipo). | `start > end + 1e-6`. | Sí |
| 3 | Baja | `src/tools/domains/assemblyDomain.ts:202-210` | Clase fuera del catálogo métrico → error duro, sin escape (DLL propias, `LinkToLaneMarker`, catálogo de otra versión/idioma). | `skipCatalogValidation?: boolean`, o si no está en catálogo dejar pasar al plugin (ya devuelve `INVALID_INPUT` claro de `ImportStockSubassembly`). | No (TS) |
| 4 | Baja | `src/tools/subassemblyCatalog.ts:29,126-129` | Sin `version` usa 2026 aunque corra Civil 3D 2027, y el primer idioma con `Road Catalog`. Hoy da igual (mismas clases), pero puede validar Keys de otra versión. | Default = versión del plugin conectado, o preferir la del idioma instalado. | No (TS) |
| 5 | Baja | `src/tools/domains/assemblyDomain.ts:~441` | El alias `civil3d_subassembly_create` no expone `version` (el canónico sí). | Agregarlo a `inputShape` y `resolveAction`. | No (TS) |
| 6 | Baja | `Civil3D-MCP-Plugin/SectionCommands.cs:362` | `view_list` con `sampleLineGroupName` inexistente devuelve `{groups:[],count:0}`: indistinguible de «no hay vistas». | Si vino el nombre y ningún eje tiene ese grupo → `OBJECT_NOT_FOUND`. | Sí |
| 7 | Baja | `docs/tools.generated.md:27,165` | Desactualizado: faltan `assembly delete/catalog_list/catalog_get` y `section sample_line_group_delete/material_list_create/material_volumes`. `npm run docs:check` debería fallar. | `npm run docs:generate`. | No |
| 8 | Cosmética | `Civil3D-MCP-Plugin/QuantityCommands.cs:22-27,485-490` | `qtyCorridorVolumes`/`qtyMaterialListGet` no nombran la acción nueva. | Mensaje: «usá `civil3d_section material_list_create` + `material_volumes`». | Sí |

Sin conflictos con otros agentes: `quantityTakeoffDomain.ts` (otro agente) no toca material lists; `corridorDomain` y los
workflows no llaman a `createSubassembly` ni a `listSectionViews`.

## Pruebas en vivo que faltan

La lista del registro (15 pasos) está bien y cubre lo que la metadata no muestra (signo del offset, guid de mapping, cálculo
de secciones de material al agregar la lista por API). Agregar:

- **Antes del 12:** `create_sample_lines` con `surfaces:["TN"]` (sin el datum) y `material_list_create` con compare = datum →
  ver qué pasa (bug #1). Repetir con todas las fuentes muestreadas.
- **12 bis:** `material_volumes` justo después de crear la lista **y** tras `corridor rebuild` → que no queden números viejos
  (se lee en `ReadAsync`, sin forzar recálculo). Comparar `totalCut` con el informe de volúmenes de Civil 3D.
- **`quantityType:"Structure"`** → error «does not take base/compare» y la lista **no** debe quedar creada (confirma que el
  abort de `WriteAsync` deshace `MaterialLists.Add`).
- **14 bis:** tras `sample_line_group_delete`, `view_list` + `drawing audit`: sin vistas ni listas huérfanas.
- **9 bis:** `view_create` con `stationStart = stationEnd` (hoy falla, bug #2) y con `leftOffset:0, rightOffset:20`.
- **Catálogo ilegible** (`CIVIL3D_ROAD_CATALOG_DIR` a carpeta vacía): `create_subassembly` sin `side` → TS lo exige; con
  `side:"Left"` en clase centrada debe pasar sin tocar `Side`.
- **6 bis:** `assembly edit {parameters:{Side:1}}` no está bloqueado en `edit` (solo en `create`): ver si cambiar el lado por
  `ParamsLong` queda coherente con `Subassembly.Side`.
