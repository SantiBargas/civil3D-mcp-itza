# Cambios — dominio Corredores (2026-11-24)

Base: [`../corredores.md`](../corredores.md) + filas de corridor de [`../contrato-ts-cs.md`](../contrato-ts-cs.md) (#3, #9, #18).
Nada probado en vivo: compila (plugin a scratch, 0 errores con el árbol actual), `tsc --noEmit` limpio y tests de mapeo en verde.

Archivos:
- `Civil3D-MCP-Plugin/CorridorEditingCommands.cs` (reescrito: mismos handlers + 5 nuevos y helpers)
- `Civil3D-MCP-Plugin/CorridorCommands.cs`
- `Civil3D-MCP-Plugin/CommandDispatcher.cs` (solo 5 rutas nuevas: `editCorridorSurface`, `addCorridorBaseline`,
  `deleteCorridorBaseline`, `setCorridorStyle`, `exportCorridorFeatureLines`)
- `src/tools/domains/corridorDomain.ts`
- `tests/corridor_create.test.ts` (payloads con los campos nuevos), `tests/corridor_editing.test.ts` (nuevo)
- `tests/ts_cs_contract.test.ts` (de otro agente): borré solo las 12 entradas `read-not-sent:corridor.*` de `KNOWN_GAPS`,
  ya resueltas (el test de «stale entries» las exigía).

API verificada en metadata de `C_References\AeccDbMgd.dll` (2026): `CorridorSurface.Boundaries.AddCorridorExtentsBoundary(name)`,
`Boundaries.Add(name, featureLineCode)`, `CorridorSurfaceBoundary.BoundaryType = OutsideBoundary`,
`CorridorSurface.AddFeatureLineCode/FeatureLineCodes/OverhangCorrection (None|TopLinks|BottomLinks)/SurfaceStyleId`,
`Corridor.StyleId/CodeSetStyleId/CodeSetStyleName`, `Styles.CorridorStyles/CodeSetStyles`,
`BaselineCollection.Add(name, alignmentId, profileId)/RemoveAt`, `Baseline.IsFeatureLineBased()/MainBaselineFeatureLines.FeatureLineCollectionMap`,
`CorridorFeatureLine.ExportAsPolyline3dCollection()/ExportAsGradingFeatureLine(siteId, isDynamic)`,
`AppliedAssemblySetting.AppliedAt*`, `SubassemblyLogicalNameType` (Surface/Alignment/Profile/Offset/Elevation/…). `Corridor` no tiene `RebuildDate`.

## Por hallazgo

| # | Estado | Qué se hizo |
|---|---|---|
| 1 | **Hecho** | `corridorSurfaces[]` (create/surface_add) acepta `boundary` (`"extents"` o un código de feature line, p.ej. `"Daylight"`, como borde exterior), `featureLineCodes[]` (líneas de rotura), `overhangCorrection` (`none`/`top_links`/`bottom_links`) y `style` (estilo de superficie, error si no existe). Valida códigos contra el corredor. Nueva acción **`surface_edit`** para aplicar lo mismo a superficies existentes (agrega link codes, breaklines, reemplaza el borde del mismo nombre). `get_surfaces`/`get` devuelven `linkCodes`, `featureLineCodes`, `overhangCorrection`. Default sin borde (compatibilidad); la descripción lo recomienda. |
| 2 | **Hecho** | `targetType` acepta `polyline` (por `targetHandle`, o el handle en `targetName`; Polyline/2d/3d) y `featureline` (por nombre en ModelSpace, o `targetHandle`; si el nombre se repite → error). Cualquier tipo acepta `targetHandle`. |
| 3 | **Hecho** | Antes de asignar se compara el tipo del objetivo con `info.TargetType`: Surface→superficie; Offset/Alignment→alineación/polilínea/feature line; Elevation/Profile→perfil/polilínea/feature line. Error claro si no coincide. |
| 4 | **Hecho** | `profile`: `alignmentName` opcional por target; si el nombre existe en varias alineaciones y no viene → error listándolas. |
| 5 | **Hecho** | `region_add`: rango dentro de la alineación (salvo baseline por feature line) y sin solape con otras regiones del baseline (error con regiones ocupadas). Validación antes de modificar. |
| 6 | **Hecho** | `region_edit`: misma validación, excluyendo la región editada (solo si cambian estaciones). |
| 7 | **Hecho** | `region_edit` acepta `targetSurface` (asigna a todos los objetivos de superficie). `region_add`/`region_edit` devuelven `unassignedTargets` y `warnings` si quedan objetivos de superficie sin asignar (también `create`, `baseline_add`). |
| 8 | **Hecho** | Nueva acción **`style_set {name, style?, codeSetStyle?}`** con `LookupUtils.GetRequiredNamedStyleId` (error con lista si no existe). `create` acepta `style`/`codeSetStyle`. |
| 9 | **Hecho** | Nueva acción **`feature_lines_export {name, codes[], baselineIndex?, exportAs: polyline3d\|feature_line, siteName?, dynamic?, layer?}`**. `get_feature_lines` ahora informa `pieces` por código. |
| 10 | **Hecho** | Nuevas **`baseline_add {name, alignmentName, profileName, baselineName?, assemblyName?, startStation?, endStation?, frequency…, targetSurface?}`** (con región opcional) y **`baseline_delete {name, baselineIndex}`** (rechaza borrar el único baseline). Offset baselines: no. |
| 11 | **Hecho** | `rebuild: false` en create, region_add/edit/delete, target_mapping_set, surface_edit, baseline_add/delete. Respuestas con `rebuilt` y `state`. `create` con `rebuild:false` + `corridorSurfaces` → error (zod y C#). No se pasó a job. |
| 12 | No hecho | QC de corredor vive en `QcCommands.cs` (dominio QC, otro agente). |
| 13 | **Hecho** | `get`: `alignmentName`/`profileName` `null` si el id es nulo + `baselineType` (`alignment`/`feature_line`). |
| 14 | No hecho | `StyleCommands.cs` (standards), fuera de alcance. |
| 15 | **Hecho** | Alias `civil3d_corridor_region_add`: `targetSurface` y `rebuild` en shape y `resolveAction`. Alias `target_mapping_set`/`region_delete` pasan `allRegions`/`rebuild`. |
| 16 | **Hecho** | `frequencyAtKneePoints` documentado como ignorado + `warnings` en la respuesta de `region_add`. |
| 17 | **Hecho** | `frequencyOptions {atHorizontalGeometryPoints, atSuperelevationCriticalPoints, atProfileGeometryPoints, atProfileHighLowPoints, atOffsetTargetGeometryPoints, adjacentToOffsetTargetStartEnd}` en create/region_add/region_edit/baseline_add. M-ordenada: no. |
| 18 | **Hecho** | `target_mapping_get` con `regionIndex` fuera de rango → error. |
| 19 | Parcial | Sacados `cutArea`/`fillArea` del schema. Factores de esponjamiento y unidades: no. |
| 20 | No hecho | La superficie temporal se crea en la transacción de lectura, que nunca se confirma (`RunInTransaction` solo hace `Commit` en escritura) → se descarta. Confirmar en vivo (abajo). |
| 21 | **Hecho** | `get` devuelve `frequencyAtCurves` por región. |
| 22 | **Hecho** | `RebuildDate` no existe en la API: `lastBuildTime` eliminado (C# y schema). |
| 23 | No hecho | `export_solids`: API existe (`Corridor.ExportSolids(ExportCorridorSolidsParams, Database)`), queda para después. |
| 24 | **Hecho** | `target_mapping_set` con `allRegions: true` (error solo si un target no coincide en ninguna región). |
| 25 | **Hecho** | Quitado `job.CancellationSource = null` en el catch de `rebuild`. |

`subassemblyName` por target: se mantiene igual (filtro por «contiene», en `ApplyTargetMapping`); con test en canónico y alias.

## Notas para el coordinador

- Tras compilar, hace falta `/mcp` → Reconnect (schema nuevo) y regenerar `docs/tools.generated.md` (`npm run docs:generate`): no lo hice.
- Falla `tests/corridor_create.test.ts > civil3d_assembly create_subassembly chaining` (espera `UrbanCurbGutterGeneral`, recibe
  `Subassembly.UrbanCurbGutterGeneral`): lo causa el cambio del agente de ensamblajes, no corredores.
- Los otros fallos de `ts_cs_contract`/`manifest_dispatcher_parity` son de surface/profile/workflow (en curso por otros agentes).
- «a verificar» en vivo: `Boundaries.Add(name, "Daylight")` con daylight a ambos lados; `ExportAsGradingFeatureLine` con
  `siteId` nulo (sin `siteName`); que `BaselineRegions.Add` no recorte solo (ya no llega: validamos antes).

## Probar en vivo

Sobre una copia de `proyecto\pruebas\corredores\calle3-semana2.dwg` (corredores «Calle 3» y «Calle 3B», superficie «Terreno Natural»).
Cada escritura con su `civil3d_request_approval` (mismo `parameters`, con `action`).

1. `civil3d_corridor {action:"get", name:"Calle 3"}` → baselines con `baselineType:"alignment"`, regiones con `frequencyAtCurves`; sin `lastBuildTime`.
2. `civil3d_corridor {action:"get_feature_lines", name:"Calle 3"}` → códigos con `pieces` > 0 (anotar uno, p.ej. `Daylight`, `ETW`, `Back_Curb`).
3. `civil3d_corridor {action:"get_surfaces", name:"Calle 3"}` → anotar la superficie (p.ej. «Calle 3 - Datum»); `boundaries` vacío.
4. `civil3d_corridor {action:"compute_volumes", name:"Calle 3", corridorSurface:"<sup>", referenceSurface:"Terreno Natural"}` → anotar corte/relleno (antes).
5. `civil3d_corridor {action:"surface_edit", name:"Calle 3", corridorSurface:"<sup>", boundary:"Daylight", overhangCorrection:"bottom_links"}` →
   `boundaries:["Boundary - Daylight"]`, `overhangCorrection:"BottomLinks"`. Repetir paso 4: volúmenes distintos (sin puentes en curvas). Repetir con `boundary:"extents"` → `"Corridor extents"`.
6. `surface_edit` con `featureLineCodes:["<código del paso 2>"]` → aparece en `featureLineCodes`. Con `boundary:"NoExiste"` → error con lista de códigos.
7. `civil3d_corridor {action:"surface_add", name:"Calle 3B", corridorSurfaces:[{name:"Calle 3B - Top", linkCodes:["Top"], boundary:"extents", featureLineCodes:["<código>"], style:"<estilo de superficie existente>"}]}` → creada con borde y estilo. Con `style:"NoExiste"` → error con estilos disponibles, sin crear nada.
8. `civil3d_standards` o `get` para ver estilos; `civil3d_corridor {action:"style_set", name:"Calle 3", codeSetStyle:"<code set existente>"}` → `codeSetStyle` nuevo, visible en el dibujo/secciones. Con `style:"NoExiste"` → error con lista.
9. `civil3d_corridor {action:"target_mapping_get", name:"Calle 3", regionIndex:99}` → error de rango.
10. `civil3d_corridor {action:"target_mapping_set", name:"Calle 3", allRegions:true, targets:[{parameterName:"<objetivo de superficie>", targetType:"surface", targetName:"Terreno Natural", subassemblyName:"Right"}]}` → `regionsChanged` = todas, solo el lado derecho (ver `target_mapping_get`).
11. Mismo, pero `targetType:"alignment", targetName:"Calle 3B"` sobre un objetivo de superficie → error «expects a Surface target».
12. Objetivo de elevación con `targetType:"profile", targetName:"<nombre de perfil que exista en ambas calles>"` sin `alignmentName` → error listando alineaciones; con `alignmentName` → aplica.
13. Dibujar una polilínea, anotar handle (`civil3d_drawing`/selección) → `target_mapping_set` con `{parameterName:"<objetivo de ancho/offset>", targetType:"polyline", targetHandle:"<hex>"}` → aplica y el corredor sigue la polilínea.
14. `civil3d_corridor {action:"region_add", name:"Calle 3", assemblyName:"<ensamblaje>", startStation:<dentro de una región existente>, endStation:<…>}` → error «overlap region(s)…» con lista; con `endStation` > fin de alineación → error de rango. Ninguno modifica el dibujo.
15. `region_edit {name:"Calle 3", regionIndex:0, assemblyName:"<otro ensamblaje>"}` sin `targetSurface` → `warnings` de objetivos de superficie sin asignar; repetir con `targetSurface:"Terreno Natural"` → `surfaceTargetsAssigned` > 0, sin warning, taludes llegan al TN.
16. `region_edit {name:"Calle 3", regionIndex:0, frequency:5, rebuild:false}` → `rebuilt:false`, `state:"out_of_date"`; después `rebuild` (job) → `built`.
17. `civil3d_corridor {action:"baseline_add", name:"Calle 3", alignmentName:"Calle 3B", profileName:"<rasante 3B>", assemblyName:"<ensamblaje>", targetSurface:"Terreno Natural"}` → nuevo `baselineIndex` 1 con 1 región; `get` muestra 2 baselines. Luego `baseline_delete {name:"Calle 3", baselineIndex:1}` → vuelve a 1. `baseline_delete` con `baselineIndex:0` en un corredor de 1 baseline → error.
18. `civil3d_corridor {action:"feature_lines_export", name:"Calle 3", codes:["<código>"]}` → `exported` con handles de polilíneas 3D (una por tramo). Con `exportAs:"feature_line"` sin `siteName` → anotar si funciona (siteless) o error; con `siteName:"<sitio>"` → feature lines dinámicas.
19. Tras un `compute_volumes`: `civil3d_surface list` → no debe quedar ninguna `MCP_TMP_CORRIDOR_VOLUME_*` (#20).
20. `region_add` con `frequencyAtKneePoints:2` → `warnings` lo informa como ignorado.
