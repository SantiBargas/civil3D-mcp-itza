# Cambios 2026-11-24 — dominio Superficies (tandas A, B y D)

Base: [`../superficies.md`](../superficies.md). Todo compila (plugin 2026 y 2027 a scratch, 0 errores, 0
advertencias en los archivos tocados), `npx tsc --noEmit` limpio y `tests/surface_domain.test.ts` (11 tests) pasa.
**Nada probado en vivo**: ver «Probar en vivo» al final. Hace falta recompilar el plugin + Reconnect.

Las firmas de la API se verificaron en la metadata de `C_References\AeccDbMgd.dll` (lector de consola en
scratch): `SurfaceDefinitionBreaklines.AddStandard/AddProximity/AddNonDestructiveBreaklines(ObjectIdCollection|Point3dCollection, …)`,
`SurfaceDefinitionBoundaries.AddBoundaries(ObjectIdCollection|Point2dCollection, midOrdinate, SurfaceBoundaryType, nonDestructive)`
y su base `SurfaceDefinitionBase<T>` (`Count`, indexador, `RemoveAt`), `SurfaceOperationAddBoundary.Name`,
`SurfaceDefinitionContours.AddContours(ObjectIdCollection, midOrdinate, maxDist, weedDist, weedAngle)`,
`Surface.BuildOptions` (`UseMaximumTriangleLength`, `MaximumTriangleLength`, `ExecludeMinimumElevation`… — sic),
`Surface.GetBoundedVolumes(Point3dCollection)` → `SurfaceVolumeInfo{Cut,Fill,Net}`, `TinVolumeSurface.Create(…, styleId)`,
`CutFactor`/`FillFactor`, `VolumeSurfaceProperties.Adjusted*`, `GridVolumeSurface : Surface`,
`TinSurface.PasteSurface(ObjectId)`, `TinSurface/GridSurface.RaiseSurface(double)`, `Entity.Name` con setter.

## Por hallazgo

| # | Estado | Qué se hizo / motivo | Archivos |
|---|---|---|---|
| 1 | Fuera de alcance | Lo hizo el agente núcleo TS (`parameterNormalization.ts`). Los schemas nuevos usan `.refine` y el runtime ya lee sus claves. | — |
| 2 | Hecho | `area2d`/`area3d`/`numberOfTriangles` `.nullable()` en `get`, `statistics_get` y `comparison_workflow` (deltas `null` si falta un lado); enum `type` + `"GridVolume"`; `MapSurfaceType` reconoce `GridVolumeSurface` (verificado: hereda de `Surface`, no de `GridSurface`). `numberOfTriangles` ahora también para `TinVolumeSurface` (`GetTinProperties`). | `surfaceDomain.ts`, `SurfaceCommands.cs` |
| 3 | Hecho | `extract_contours` extrae **una vez** al intervalo menor y clasifica maestras por cota (`z` múltiplo de `majorInterval`); `layer` (todas) y `majorLayer` (maestras); respuesta con `majorContourCount`/`minorContourCount`. | ídem |
| 4 | Hecho | `method` de `volume_calculate` solo acepta `tin_volume` (TS y C#); se sacó `average_end_area`/`prismoidal` del enum canónico. | ídem |
| 5 | Hecho | `analyze_slope/elevation/directions` ya no aceptan `ranges`/`numRanges` (TS ni alias); la descripción de los alias remite a `analysis_generate`; C# deja de devolver `requested*`. | ídem |
| 6 | Parcial (otro agente) | «Estilo inexistente → primero» lo hace el agente núcleo plugin en `LookupUtils`. No hecho: «sin estilo → default del comando» (API de settings no verificada). | — |
| 7 | Hecho | `EnsureSurfaceNameAvailable` → `CIVIL3D.CONFLICT` en `create`, `create_from_dem`, `create_from_las`, `volume_surface_create` y `rename`. | `SurfaceCommands.cs`, `SurfaceItzaCommands.cs` |
| 8 | Hecho (mejor opción) | `volume_by_region` usa `GetBoundedVolumes(polígono)` sobre la superficie de volumen temporal → resultado exacto de Civil 3D, `method:"tin_volume_bounded"`. `cutArea`/`fillArea` pasan a `null` (la API no las da; antes eran de la grilla aproximada). | `SurfaceCommands.cs` |
| 9 | Hecho | `slope_analysis geometry_calculate` exige `profileName` y `surfaceName` (zod y C#); perfil inexistente → `OBJECT_NOT_FOUND`. Se borraron `GetFirstProfile`/`GetFirstSurface`. El alineamiento sigue cayendo al primero si no se pasa (no estaba en el hallazgo). | `slopeAnalysisDomain.ts`, `SlopeAnalysisCommands.cs` |
| 10 | Hecho | `roadwayWidth` = ancho total (se divide por 2; `.describe` en el shape); `benchHeightInterval` sin default de 20 (pies): obligatorio si `benchWidth > 0`. | ídem |
| 11 | Hecho | `add_breakline`: tipos `standard`/`proximity`/`non_destructive` (se sacó `wall`: `WallBreaklineCreationData` no expone campos), `entityHandles` (polilíneas 3D, feature lines…) o `points` (exactamente uno, `.refine`), `midOrdinateDistance`; `description` va a la operación de breakline (antes pisaba la descripción de la superficie). | `surfaceDomain.ts`, `SurfaceCommands.cs` |
| 12 | Hecho | `add_boundary`: `entityHandles`, `boundaryName`, `nonDestructive`, `midOrdinateDistance`; devuelve `boundaryIndex`. Acciones nuevas `boundary_list` y `boundary_remove` (por nombre o índice; nombre repetido → `CONFLICT`). | ídem + `SurfaceItzaCommands.cs` |
| 13 | Hecho | `add_contours` (`ContoursDefinition.AddContours` con entidades; avisa si hay polilíneas en cota 0) y `build_options_set` (`maximumTriangleLength`, `excludeElevationsBelow/Above`; `null` apaga). Objetos de dibujo (`DrawingObjectsDefinition`): no hecho, no pedido en el Top. | ídem |
| 14 | Hecho | `volume_surface_create` (persistente: nombre, estilo, capa, descripción, `cutFactor`/`fillFactor`, `boundary` outer) y `cutFactor`/`fillFactor` en `volume_calculate` → `adjusted*Volume`. `cutArea`/`fillArea` siguen `null` (la API no las expone). | ídem |
| 15 | No hecho | Ocultar acciones duplicadas cambia el contrato público: decisión de producto, no robustez. | — |
| 16 | Hecho | Se quitaron `dependentAlignments`/`dependentCorridors` (siempre `[]`). | `surfaceDomain.ts`, `SurfaceCommands.cs` |
| 17 | Hecho | `sample_elevations`: tope 5.000 muestras (grilla estimada antes de muestrear, y la grilla se recorta al rectángulo del `boundary`), `points` con `elevation:null` en vez de descartar, `boundary` ≥ 3, `numSamples` ≤ 5.000. | ídem |
| 18 | Hecho | Handles de `extract_contours` solo con `includeHandles:true`; por defecto conteo + rango de cotas. | ídem |
| 19 | Hecho | `.positive()` + `.refine` mayor ≥ menor y múltiplo en `extract_contours` y `contour_interval_set` (también en C#); `contour_interval_set` devuelve `style` y `affectedSurfaces`. | ídem |
| 20 | Hecho | `drainage_workflow` arma el perfil desde `flowPath.points` (`buildDrainageElevationProfile`); ya no llama a `getSurfaceElevationsAlong`. | `surfaceDomain.ts` |
| 21 | Hecho | `FindSurfaceForWrite`: busca `ForRead`, error claro si `IsReferenceObject` (acceso directo), `UpgradeOpen()` solo la encontrada. Usado en todas las escrituras del dominio. | `SurfaceCommands.cs`, `SurfaceItzaCommands.cs` |
| 22 | No hecho | Listar dependientes antes de `delete`: no se encontró API directa verificada (habría que recorrer perfiles/corredores/secciones). | — |
| 23 | Hecho (parcial) | `coordinateSystem` fuera del schema (TS, alias y C#). No hecho: `surfaceType: grid` ni probar `.asc/.adf` (falta un DEM real). | ídem |
| 24 | Hecho | `LasReader.ReadThinned` recibe un filtro XY: el `boundary` recorta **antes** del raleo y del tope `maxPoints`; además se agrega como límite `outer` (`outerBoundaryAdded`). | `LasReader.cs`, `SurfaceItzaCommands.cs` |
| 25 | Hecho | `watershed_add` fuera del enum y de `supportedActions` de `civil3d_surface` (sigue en el alias `civil3d_surface_watershed_add`). | `surfaceDomain.ts` |
| 26 | Hecho | Superficie de volumen temporal con nombre `mcp_tmp_volume_<guid>`. | `SurfaceCommands.cs` |
| 27 | Parcial | Agregadas `paste_surface`, `raise_lower` (TIN y Grid) y `rename` (nombre/descr., con chequeo de duplicado). Faltan borrar puntos/líneas, girar arista, simplificar, máscaras, LandXML. | `SurfaceItzaCommands.cs` |
| 28 | Fuera de alcance | `grading group_surface_create` es del dominio grading. | — |

Otros archivos: `CommandDispatcher.cs` (8 rutas nuevas: `listSurfaceBoundaries`, `removeSurfaceBoundary`,
`addSurfaceContours`, `setSurfaceBuildOptions`, `createVolumeSurface`, `pasteSurface`, `raiseSurface`,
`renameSurface`); `tests/ts_cs_contract.test.ts`: se borraron las entradas temporales de superficies
(ya resueltas) y se agregó como brecha conocida `workflow.grading_surface_volume` → `cutFactor`/`fillFactor`
(opcionales en C#, el workflow no los expone).

Fallos de tests que quedan, todos de otros dominios en curso: `manifest_dispatcher_parity` (`profileEditPvi`,
`profileViewDelete`, `profileViewList`) y `ts_cs_contract` (entradas de perfiles/alineamientos).

## A verificar en vivo (dudas de comportamiento, no de firma)

- `CutFactor`/`FillFactor` sobre la superficie de volumen temporal (dentro de la transacción de lectura) y si
  `Adjusted*` se recalcula tras `Rebuild()`.
- `BoundariesDefinition.AddBoundaries` sobre una `TinVolumeSurface` (en la UI existe; en .NET no probado).
- `GetBoundedVolumes` con polígono cerrado de z=0 (se cierra solo si el usuario no repite el primer punto).
- Que `surface.BuildOptions` sea una vista viva (se escriben sus propiedades sin reasignar).
- Cota de las curvas extraídas leída con `Curve.StartPoint.Z` (polilíneas con elevación).

## Probar en vivo

Dibujo métrico nuevo (`civil3d_drawing new` con la plantilla métrica). Cada escritura con
`civil3d_request_approval` antes (mismo `parameters`, incluyendo `action`).

1. `civil3d_surface create {name:"TN", style:"<estilo con curvas>"}` → `created:true`. Repetir igual → `CIVIL3D.CONFLICT`.
2. `civil3d_surface add_points {name:"TN", points:[{x:0,y:0,z:100},{x:100,y:0,z:102},{x:100,y:100,z:110},{x:0,y:100,z:105},{x:50,y:50,z:103}]}` → `pointsAdded:5`.
3. `civil3d_surface get {name:"TN"}` → sin `dependentAlignments`; `type:"TIN"`, `numberOfTriangles` > 0.
4. Dibujar una polilínea 3D cruzando el TIN y anotar su handle → `civil3d_surface add_breakline {name:"TN", entityHandles:["<h>"]}` → `source:"entities"`, `breaklinesAdded` ≥ 1. Con `breaklineType:"wall"` → error de validación.
5. `civil3d_surface add_boundary {name:"TN", boundaryType:"outer", boundaryName:"Lim", points:[{x:5,y:5},{x:95,y:5},{x:95,y:95},{x:5,y:95}]}` → `boundaryName:"Lim"`, `boundaryIndex:0`.
6. `civil3d_surface boundary_list {name:"TN"}` → 1 límite `Outer`, `vertexCount` 4–5. `boundary_remove {name:"TN", boundaryName:"Lim"}` → `remainingBoundaries:0`.
7. `civil3d_surface build_options_set {name:"TN", maximumTriangleLength:40}` → devuelve 40 y menos triángulos; luego `{maximumTriangleLength:null}` → `null`.
8. `civil3d_surface extract_contours {name:"TN", minorInterval:1, majorInterval:5, layer:"C-CURVAS", majorLayer:"C-CURVAS-MAY"}` → `majorContourCount` = cantidad de cotas múltiplo de 5 (sin duplicadas: contar polilíneas en cota 105 en el dibujo = 1 por tramo), capas creadas. `majorInterval:2.5` con menor 1 → error de validación.
9. `civil3d_surface contour_interval_set {name:"TN", minorInterval:0.5, majorInterval:2.5}` → `affectedSurfaces` incluye "TN".
10. Crear "Rasante" (create + add_points con z = 104 en las 4 esquinas) → `civil3d_surface volume_calculate {baseSurface:"TN", comparisonSurface:"Rasante", cutFactor:1.2, fillFactor:0.9}` → `adjustedCutVolume` ≈ 1,2 × `cutVolume` y `adjustedFillVolume` ≈ 0,9 × `fillVolume`. Con `method:"prismoidal"` → error de validación. `civil3d_surface list` no debe mostrar `mcp_tmp_volume_*`.
11. `civil3d_surface volume_by_region {baseSurface:"TN", comparisonSurface:"Rasante", boundary:[{x:0,y:0},{x:100,y:0},{x:100,y:100},{x:0,y:100}]}` → `method:"tin_volume_bounded"`; los volúmenes ≈ los del punto 10 sin factores.
12. `civil3d_surface volume_surface_create {name:"Vol TN-Rasante", baseSurface:"TN", comparisonSurface:"Rasante", cutFactor:1.25}` → `created:true`, `type:"TINVolume"`; luego `get {name:"Vol TN-Rasante"}` y `statistics_get` responden sin error de validación (áreas `null`) y `comparison_workflow {baseSurface:"TN", comparisonSurface:"Vol TN-Rasante"}` da `INVALID_INPUT` («is a volume surface»; corregido el 11-25, ver `../cambios-2/bajos.md`).
13. Polilíneas 2D con elevación 101/102 (handles) → `civil3d_surface add_contours {name:"TN", entityHandles:[…]}` → `entitiesAtElevationZero:0`, `surfacePointCount` sube.
14. `civil3d_surface raise_lower {name:"Rasante", deltaElevation:-0.3}` → `minimumElevation` = antes − 0,3.
15. `civil3d_surface paste_surface {name:"TN", sourceSurface:"Rasante"}` → `pastedSurface:"Rasante"`; `maximumElevation` cambia.
16. `civil3d_surface rename {name:"Rasante", newName:"TN"}` → `CONFLICT`; `{newName:"Rasante v2", description:"prueba"}` → ok.
17. `civil3d_surface sample_elevations {name:"TN", method:"grid", gridSpacing:0.5}` → error de tope (≈40.000 > 5.000); `{method:"points", points:[{x:50,y:50},{x:5000,y:5000}]}` → 2 muestras, la segunda `elevation:null`.
18. `civil3d_surface drainage_workflow {name:"TN", x:90, y:90, drainageArea:1, runoffCoefficient:0.5, rainfallIntensity:50, areaUnits:"hectares", intensityUnits:"mm_per_hr"}` → `elevationProfile.sampleCount` = `flowPath.points.length`.
19. Con un `.las` en una carpeta permitida: `civil3d_surface create_from_las {filePath:"…", name:"TN-LAS", gridSpacing:2, boundary:[<polígono chico>]}` → `outerBoundaryAdded:true`, sin triángulos fuera del polígono; con `maxPoints` chico que antes fallaba por el archivo entero, ahora pasa si el recorte cabe.
20. `civil3d_slope_analysis geometry_calculate {alignmentName:"<alin>"}` sin `profileName` → error de validación; con `profileName:"NoExiste", surfaceName:"TN"` → `OBJECT_NOT_FOUND`; con `roadwayWidth:10` el `catchPointOffset` en terreno a nivel ≈ 5.
21. Superficie de acceso directo (si hay un dibujo con data shortcut): `add_points` → error «data-shortcut reference».
