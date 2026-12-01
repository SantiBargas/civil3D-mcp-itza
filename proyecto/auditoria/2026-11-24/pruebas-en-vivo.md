# Pruebas en vivo de las 4 tandas (2026-11-25)

Civil 3D 2026, plugin 1.2.2. Dibujo métrico nuevo + copia `pruebas/corredores/calle3-semana2-pruebas.dwg`.

| Área | Prueba | Resultado |
|---|---|---|
| Núcleo TS | `request_approval` con clave ajena (`bogusKey`) | ✅ token + `warnings`; la llamada real sin la clave usa el mismo token |
| Núcleo plugin | `alignment create` con estilo inexistente | ✅ `OBJECT_NOT_FOUND` + «Available: …» |
| Núcleo plugin | `standards style_get` | ✅ resumen (componentes visibles y capas), sin volcado .NET |
| Perfiles | `create_layout` con `curveLength` 40 en el PVI 100 | ✅ K = 11,43 (40/3,5), `pvis` en la respuesta |
| Perfiles | `sample_elevations` con `interval: 0` | ✅ rechazo de validación (antes colgaba Civil 3D) |
| Perfiles | `check_k_values` V = 60 | ✅ A en %, K 11,43 ≥ 11 (tabla AASHTO, falta DNV con Joaco) |
| Perfiles | `delete_pvi` en 150 sin PVI | ✅ error con las estaciones de los PVI |
| Corredores | `surface_edit` borde Daylight + `overhangCorrection` | ✅ corte 596,38 → 377,42 m³; sin superficies temporales |
| Corredores | `style_set` code set inexistente / existente | ✅ error con lista / aplicado |
| Corredores | `target_mapping_get` región 99, `region_add` solapada | ✅ errores claros, sin tocar el dibujo |
| Corredores | `region_edit` con `rebuild:false` + `rebuild` | ✅ `out_of_date` → `built` |
| Corredores | `baseline_add` (Calle 3B) / `baseline_delete` | ✅ |
| Corredores | `feature_lines_export` Daylight | ✅ 2 polilíneas 3D |
| Secciones | `create_sample_lines` cada 20 m ±20 m | ✅ 8 líneas |
| Secciones | `material_list_create` CutFill (default) | ❌ → **arreglado**: CutFill no acepta superficies Base/Compare; default `Earthwork` (falta Reconnect para el default TS) |
| Secciones | `material_volumes` (Earthwork, TN vs Calle 3 - Datum) | ✅ corte 374,15 / relleno 25,03 m³ (TIN: 377,42 / 24,09) |
| Ensamblajes | `catalog_get Channel` + `create_subassembly Channel` sin `side` | ✅ centrado, clase `Subassembly.Channel`, parámetros reales |
| Superficies | `extract_contours` 0,25/1 con capas | ❌ 0 maestras (arrancaba en la cota mínima 96,41) → **arreglado** con `ExtractContours(low, high, interval)`: 3 maestras + 12 menores |
| Superficies | `add_boundary` desde polilínea (handle) + `boundary_list` / `boundary_remove` | ✅ 38.400 → 14.000 m² → 38.400 m² |
| Superficies | `volume_surface_create` con factores 1,25 / 0,9 + `get` | ✅ 468,33 / 22,53 m³; `get` de superficie de volumen no falla |

## Pendientes que salieron de las pruebas
- ✅ `civil3d.ps1`: el cierre preguntaba «¿Guardar cambios?» y forzaba → aviso de recuperación. Arreglado con `quitApplication` en el plugin (ver `CAMBIOS_ITZA.md` 11-24/25): cierre en ~6 s, sin cuadros, probado 2 veces.
- ✅ `region_edit` devolvía en `unassignedTargets` todos los objetivos opcionales de offset/elevación (8 en la Calle 3): ahora solo los de superficie (ver abajo).
- La huella del dibujo no cambia con ediciones de corredor (siempre `a1253de…`): no afecta, pero el control «el dibujo cambió después de la aprobación» no las detecta.

## Re-auditoría: arreglos de bugs medios/altos (2026-11-25)

Civil 3D 2026, `proyecto/pruebas/corredores/calle3-semana2-pruebas.dwg`, plugin recompilado 2 veces (2026 y 2027) +
`/mcp` → Reconnect. Detalle de cada arreglo en [`cambios-2/`](cambios-2/).

| Dominio | Prueba | Resultado |
|---|---|---|
| Geometría | `create_3dpolyline` con Z por `civil3d_geometry` | ✅ crea (antes «points.0.z Required») |
| Orchestrate | «list alignments» con `surfaceName` y `alignmentName` de más | ✅ ejecuta sin claves ajenas |
| Workflow | `grading_surface_volume` con `method: prismoidal` / con `cutFactor: 1.2` | ✅ rechazo de schema / corte ajustado 449,60 m³ |
| Secciones | `get_section_data` sin estaciones | ✅ solo resumen: 8 estaciones y 8 fuentes |
| Secciones | `get_section_data` `maxSections:2, startIndex:6`, `surfaces:["Terreno Natural"]` | ✅ 120 y 136,5, `nextStartIndex: null` |
| Secciones | `surfaces` `TN` / `Tn` / `TNN` | ✅ `OBJECT_NOT_FOUND` con las fuentes |
| Secciones | estación 50 sin sample line | ✅ «Nearest: 40; range 0 to 136.5 (8 stations)» |
| Secciones | `material_list_create` con «Vol Calle 3» (no muestreada) | ❌ **Civil 3D se cayó** (`eNotOpenForWrite` en `GetSectionSources` con el grupo en lectura) → arreglado: ✅ `INVALID_INPUT` con las fuentes muestreadas |
| Secciones | `material_list_create` TN vs «Calle 3 - Datum» (fuente «Calle 3 Calle 3 - Datum») | ✅ creada (coincide por `SourceId`) |
| Secciones | `material_volumes` con lista inexistente | ✅ error con las 2 listas |
| Corredores | `surface_edit` Daylight con `rebuild:false` | ✅ `rebuilt:false`, `out_of_date`, sin rearmar |
| Corredores | `surface_edit` `extents` sobre Daylight | ❌ error de Civil 3D (setter de `BoundaryType` en el borde de extensión; preexistente) → arreglado: ✅ `removedBoundaries: ["Boundary - Daylight"]` |
| Corredores | `surface_edit` Daylight con `replaceBoundary:false` | ✅ quedan «Corridor extents» y «Boundary - Daylight» |
| Corredores | `surface_add` con `rebuild:false` y el corredor desactualizado | ✅ sin rearmar |
| Corredores | `region_edit` `rebuild:false` | ✅ `unassignedTargets: []` (antes 8 opcionales) |
| Superficies | `get_elevation_along` 5 km cada 0,01 m | ✅ error con `stepDistance >= 1.001` |
| Perfiles | `create_layout` con curva 80 m y otra K 20 que se pisan | ✅ «half-lengths add 127.736», sin crear |
| Perfiles | `edit_pvi` mover el PVI 110 a 75 / `k: 10` | ✅ los dos rechazados por solape |
| Alineamientos | `station_to_point` 136,6 | ✅ fuera de rango raw 0–136,5 |

**Sin probar en vivo:** accesos directos (el dibujo no tiene DREF: `style_set`/`delete`/`analysis_generate` sobre una DREF y
`add_points` que tiene que fallar), estaciones con una ecuación activa, Civil 3D 2027.
El dibujo de pruebas quedó con: lista «Prueba 11-25 b», perfil «Prueba solape», superficie de corredor «Calle 3 - Prueba» y
2 bordes en «Calle 3 - Top».

## Pruebas 11-25 (agente Civil): kit, 2027, DEM, accesos directos, ecuaciones, ensamblaje nuevo

Plugin 1.2.2 recompilado (2026 y 2027) con el arreglo de accesos directos (ver `CAMBIOS_ITZA.md` 11-24/25). Sin cambios en
`src/` (no hace falta Reconnect).

| Tema | Prueba | Resultado |
|---|---|---|
| Kit | `scripts\build-kit.ps1` completo | ✅ `dist\kit\civil3D-mcp-itza-kit-1.2.2.zip` (5,2 MB): DLL 2026 y 2027 (+ deps/runtimeconfig), `PackageContents.xml` con `AppVersion="1.2.2"` y `SeriesMin` R25.1 / R26.0, `.mcpb` 1.2.2, `LEEME.txt`. Civil 3D puede quedar abierto |
| 2027 | `civil3d.ps1 -Abrir -Version 2027` con una copia del dwg de pruebas | ✅ `health`: `civil3dVersion 26.0s (LMS Tech)`, plugin 1.2.2.0 |
| 2027 | `drawing info`; `surface list/get/get_statistics/get_elevation`; `alignment list/get/report`; `profile list/get/report/get_elevation`; `corridor list/get/get_surfaces`; `section list_sample_lines`, `get_section_data` (resumen y `maxSections:2`); `qc check_surface/check_alignment` | ✅ mismos valores que en 2026 (TN 35 puntos / 48 triángulos, rasante −1,2 %, 8 sample lines, `nextStartIndex: 2`) |
| 2027 | `corridor surface_edit` `extents` sobre «Calle 3 - Prueba» | ✅ `removedBoundaries: ["Boundary - Daylight"]`, rearmado |
| 2027 | `profile create_layout` con curva de 30 m (Calle 3B) | ✅ K 17,12 convexa; cota en el PVI 98,634 (= 98,7 − A·L/800) |
| 2027 | `corridor rebuild` (job) / `assembly catalog_list version:2027` | ✅ 0,37 s / lee `C3D 2027\esp\Tool Catalogs` |
| 2027 | Diferencias con 2026 | Ninguna funcional. Al abrir el dwg en 2027 los 3 corredores figuran `out_of_date` (también en 2026 al reabrir) |
| DEM | `create_from_dem` con `proyecto/pruebas/superficies/dem-sintetico-50x50-2m.asc` (50×50 celdas de 2 m, z = 100 + 0,02·dx + 0,01·dy) en dibujo métrico nuevo | ✅ 2.500 puntos, 4.802 triángulos, 9.604 m² (centros de celda), 100,03–102,97 |
| DEM | Cotas en (7050,10050) / (7011,10087) / (7090,3;10012,7) | ✅ 101,5 / 101,09 / 101,933 (esperado 101,5 / 101,09 / 101,933; float32 ±1e-5). Dibujo en `superficies/dem-sintetico.dwg` |
| Accesos directos | `data_shortcut_create` (antes solo abría el diálogo) | ❌ → **arreglado**: ✅ `status: published`, crea `ProyectoDS\_Shortcuts\Surfaces\DEM Sintetico_….xml` |
| Accesos directos | `data_shortcut_create_reference` (antes `manual_step_required`) en dibujo nuevo | ❌ → **arreglado**: ✅ DREF «DEM Sintetico», `isReference: true`, cota 101,5 |
| Accesos directos | `surface style_set` / `analysis_generate slopes` sobre la DREF | ✅ / ✅ pendiente 0,02236 (= √(0,02²+0,01²)) |
| Accesos directos | `surface add_points` sobre la DREF | ✅ falla «is a data-shortcut reference; edit it in its source drawing» |
| Accesos directos | `surface delete` sobre la DREF | ✅ `deleted: true` |
| Accesos directos | `surface list` / `data_shortcut_list` de la DREF | ⚠️ `sourcePath: null` / `sourceFilePath: ""` (no lee la ruta de la fuente) |
| Ecuaciones | Eje nuevo «Eje Ecuacion» (3 PIs, R 60) + `set_station_equation` raw 50 → 1000 | ✅ 143,263 m; `stationEquations` con back 50 / ahead 1000 |
| Ecuaciones | `station_to_point` 40 y 100 / 1050 | ✅ raw (100 cae 19,265 m dentro de la 2.ª tangente) / ❌ esperado: «outside … Stations are raw» |
| Ecuaciones | `point_to_station` en el fin de curva | Devuelve raw 80,735 (sin la nominal) |
| Ecuaciones | `profile create_layout` + `add_pvi` 40 y 100 / 1050; `get_elevation` 20 y 70 / 1020 | ✅ raw (pendiente 40→100 = 0,7/60 = 1,1667 %) / rechazo «Stations are raw» |
| Ecuaciones | `set_design_speed` 0, 30, 90 / 1040 | ✅ guardadas en raw / rechazo |
| Ecuaciones | Conclusión | Todas las acciones toman y devuelven estación **raw**; ninguna convierte nominal ↔ raw (`get` da `startStation/endStation` raw 0–143,263 aunque la nominal final sea 1093,263). El error lo dice explícito |
| Ensamblaje | «Calle urbana 11-25»: `BasicLane` 3,25 m (−2,5 %) + `UrbanCurbGutterGeneral` en ETW (punto 1) + `UrbanSidewalk` 0,5/2/0,5 en Back_Curb (punto 3) + `DaylightGeneral` en el borde de vereda (punto 3), por lado | ✅ 8 subensamblajes encadenados con `attachPointIndex` |
| Ensamblaje | `assembly get` justo después de agregar el cordón izquierdo | ⚠️ los puntos del último subensamblaje salen con offset positivo (sin espejar); en el `get` siguiente ya salen negativos |
| Ensamblaje | `corridor create` «Eje Ecuacion» con `targetSurface: Terreno Natural` + superficie Top con borde Daylight | ✅ `surfaceTargetsAssigned: 2`, built; Top 255 puntos, 2.970 m²; `qc check_corridor` sin hallazgos |
| Ensamblaje | `create_sample_lines` (20/45/70/100/130, ±25) + `get_section_data` 20 y 100 | ✅ calle completa: corona 98,40 en 20, cordones, veredas y taludes a TN (daylight −21,1 / +11,2 en 20) |
| Secciones | Fuentes que no cruzan la sample line (Calle 3 / 3B en las secciones del Eje Ecuacion) y fuera del borde Daylight | ❌ **bug abierto**: `get_section_data` devuelve cotas inventadas (0 o ~98 donde `get_elevation` da «Point Outside Surface»; 89,142 a +25 m en la estación 20 de «Eje Ecuacion - Top», cuyo mínimo es 96,96). Probable: `SectionPoints` incluye puntos sin datos; mirar `SectionPoint.SegmentTo` o filtrar con `Section.LeftOffset/RightOffset` |
| Ciclo | Reabrir 2026 después de cerrar con dibujos nuevos sin guardar | ❌ salió el cuadro modal «Recuperación del dibujo»: el plugin responde `health` pero toda acción da «did not become idle within 90 s» y `civil3d.ps1` informa «listo». Se cerró con `BM_CLICK` al botón «Cerrar». Falta que el script lo detecte |

**Arreglado y probado en vivo:** `data_shortcut_create` y `data_shortcut_create_reference` (ver arriba). Después del último
cambio (`projectFolder` devuelto como ruta completa en vez de «ProyectoDS») no se volvió a publicar.
**Quedó en el dibujo de pruebas:** eje «Eje Ecuacion» (ecuación 50 → 1000, velocidades 40/50/30), perfil «Eje Ecuacion -
Rasante», ensamblaje «Calle urbana 11-25», corredor «Eje Ecuacion» con superficie «Eje Ecuacion - Top» y sample lines
«SL-EjeEcuacion». En la copia 2027 (borrada) se probó el perfil «Prueba 2027».

## Integración de los parches de los agentes (2026-11-25, tarde)

Civil 3D 2026, `calle3-semana2-pruebas.dwg`, después de integrar estilos, `civil3d_batch` y los bajos + `/mcp` → Reconnect.

| Área | Prueba | Resultado |
|---|---|---|
| Estilos | `style_get surface` | ✅ `display` completo: 12 componentes en planta y modelo + sección |
| Estilos + batch | `civil3d_batch` (1 aprobación): `style_create` «ITZA Curvas 1-5» (maestras rojo 0,50 mm, menores gris 0,18 mm, capas nuevas con `createLayers`) → `surface style_set` Terreno Natural → `style_get` | ✅ los 3 pasos; capas `ITZA-CN-MAESTRA`/`ITZA-CN-MENOR` creadas |
| Batch | paquete con un paso que falla en el medio (componente `NoExiste`) | ✅ corta en el paso 2, el 1 queda aplicado, el 3 en `notExecuted`; error con los componentes válidos |
| Batch | aprobar sin `action` dentro de `parameters` de cada paso | ❌ «Parameters do not resolve…»: hay que repetir `action` dentro de `parameters` (mejora: completarlo solo) |
| Estilos | `style_import` «ITZA Lote» (etiqueta de área de parcela) desde `loteo-…-etapa6.dwg` | ✅ `added`, sin cuelgue (era el riesgo principal); `label_style_get` muestra el componente «Área» |
| Estilos | `style_import` con un nombre inexistente | ✅ `OBJECT_NOT_FOUND` con los 7 estilos del dibujo de origen, nada importado |
| Estilos | `label_style_edit` «ITZA Lote»: texto color 5, grosor 0,25 mm | ✅ |
| Aprobaciones | token inválido | ⚠️ sale `CIVIL3D.INTERNAL_ERROR`; debería ser un código de aprobación |
| Bajos | `alignment get` de Calle 3 (recta hacia el norte) | ✅ `angleDegrees: 90`, `azimuthDegrees: 0` |
| Bajos | `point list limit:2` | ✅ `totalCount 35`, `nextOffset 2` |
| Bajos | `section view_list` con grupo inexistente | ✅ `OBJECT_NOT_FOUND` |
| Bajos | `orchestrate` directo a `civil3d_health` | ✅ (antes «not found in the tool catalog») |
| Bajos | `comparison_workflow` contra «Vol Calle 3» | ✅ `INVALID_INPUT` claro |
| Kit | `build-kit.ps1` 1.2.3 | ✅ zip 5,0 MB, DLL 2026 y 2027, `AppVersion="1.2.3"`, `.mcpb` 1.2.3 |

Notas: `style_create`/`style_edit` devuelven el `display` entero (largo); alcanzaría con `changes`. El dibujo de pruebas quedó con
«ITZA Curvas 1-5» asignado a Terreno Natural (borde en verde) y «ITZA Lote» importado y editado.

## Pruebas 11-25 noche (agente Civil 2): tuberías, etiquetado, ensayo general

Civil 3D 2026, plugin 1.2.3 recompilado 4 veces con los arreglos de abajo (ver `CAMBIOS_ITZA.md` 11-24/25). Sin cambios en
`src/` (lo que falta en TS está al final). Dibujos: `pruebas/tuberias/loteo-tuberias-pruebas.dwg` (copia de la etapa 4),
`pruebas/etiquetado/loteo-hmk-etiquetado-pruebas.dwg` (copia de HMK etapa 5), `pruebas/ensayo/calle-ensayo-pruebas.dwg`
(+ `calle-ensayo.pdf`), todos ficticios.

### Tuberías (Semana 5)

| Prueba | Resultado |
|---|---|
| `civil3d_batch`: `create` «Cloaca Calle 3» (Sanitary Sewer, TN, eje Calle 3) + `add_many` 4 bocas + 3 caños PVC 160 al 1 % | ✅ 1 aprobación |
| `add_many`: estructuras en la respuesta | ❌ `connectedPipes: []` y fondo = tapa (se serializaban antes de los caños) → **arreglado**: ✅ caños y fondo reales |
| `get` / `get_pipe`: `invertIn`/`invertOut` | ❌ siempre `null` + un `invertNote` por caño → **arreglado**: ✅ eje − altura interior/2 (CL-3: 96,70 / 96,35) |
| `hydraulic_analysis` Q 5 l/s, n 0,011, tapada 1 m, pend. mín. 0,5 % | ✅ v 0,87 m/s; CL-3 FAIL tapada 0,99 < 1 |
| `calculate_hgl` | ✅ lámina libre, descarga encontrada |
| `qc check_pipe_network` `minSlope: 0.5` | ⚠️ lo toma como fracción (50 %) mientras `hydraulic_analysis` lo toma en %; con 0.005 ✅ (solo tapada) |
| `check_interference` cloaca vs «Pluvial» | ❌ **era un stub**: siempre 0 conflictos → **implementado**: ✅ 9 cruces (caño-caño, caño-sumidero, boca-caño) con `gap` y punto; Pluvial vs sí misma 0; contra superficie TN 0 (tapadas ≥ 0,99) |
| `quantity_takeoff pipe_network_lengths` por tamaño/material | ❌ «PVC Ø0mm» (diámetro en m formateado como mm) → **arreglado**: ✅ «PVC Ø160mm» 125,0 m |
| `size_network` Q 30 l/s al 1 % | ❌ **bug TS abierto**: elige 450 mm (requerido 0,431) cuando corresponde ~0,18 m → 200 mm: pasa `pipe.slope` (fracción) como `%` a `solveRequiredDiameter` |
| `hydrology estimate_runoff` racional C 0,7, i 90 mm/h, 0,45 ha | ✅ 0,07875 m³/s (= CiA/360) |
| `delineate_watershed` en la descarga | ✅ aproximada por grilla (6.000 m²) |
| `runoff_pipe_workflow` 2,5 ha sobre «Pluvial» | ❌ pasaba 15,3 **cfs** como m³/s y mínimos imperiales (v 2/10, tapada 2) → todo FAIL con v 121 m/s → **arreglado**: ✅ 0,0035 m³/s y mínimos métricos del plugin |
| Caudal por tramo (racional acumulado por cuencas) | ⚠️ no hay cuencas (no se pueden crear catchments) ni acumulación: el workflow aplica el mismo Q a todos los caños; usar `perPipeDesignFlows` calculado a mano |
| `automate_profile_view` | ⚠️ crea la vista con el perfil de TN, pero **no dibuja los caños** (falta `Part.AddToProfileView`) y el rango de cotas no los incluye → C# listo (`addPipeNetworkToProfileView`), falta TS |
| `label_add_many` pipe/structure (estilos de plantilla) | ✅ 3 + 4 etiquetas |
| Red a presión «Agua Calle 3» (lista Water): crear, 2 caños FD 150, T, válvula sobre caño | ✅ (con nombres de piezas sacados de los errores) |
| `create_pressure_network` / `add_pressure_*` con nombre inexistente | ❌ error sin opciones → **arreglado**: ✅ «Available: Water, Estándar» / lista de piezas por tipo |
| `get_pressure_network` | ❌ cada pieza 2 veces, `length`/`coverDepth` `null`, material «ByLayer» → **arreglado**: ✅ 2 caños 60,0 m, tapada 0,94/0,92, descripción de la pieza |
| `pressure_network_lengths` | ❌ fallaba leyendo la longitud → **arreglado**: ✅ Ø150mm 120,0 m |
| `validate_pressure_network` | ⚠️ `API_ERROR` a propósito (no implementado) |
| Caños a presión conectados entre sí / con la T | ⚠️ quedan sueltos (la API `AddLinePipe` no conecta); no hay `name` para piezas a presión |

### Etiquetado de un dibujo hecho por otro (Semana 4, caso inverso)

Copia de `hmk-loteo/loteo-prueba-hmk-etapa5.dwg` (78 parcelas, eje «Calle A», red «Pluvial Loteo» 14 caños/15 estructuras).

| Prueba | Resultado |
|---|---|
| Listar estilos ITZA de `etapa6.dwg` | ✅ con `label_list_styles` por tipo (`parcel_area`: ITZA Lote / Lote alto / Superficie; `parcel_line`: ITZA Lado; `pipe`: ITZA Caño / Colector; `structure`: ITZA Cámara / Descarga). `objectType: parcel` daba `[]` sin aviso → **arreglado**: error con los tipos válidos |
| `style_import` por `kind` (4 pasos en 1 `civil3d_batch`) | ✅ 8 estilos `added` |
| `label_add_many` parcel_area «ITZA Lote» / parcel_segment «ITZA Lado» / pipe «ITZA Caño» / structure «ITZA Cámara» | ✅ 78 + 215 + 14 + 15 etiquetas sobre objetos de HMK (incluye la parcela «CALLES»: filtrar con `namePattern`) |
| Eje: `alignment edit labelSet` «Major Minor and Geometry Points» | ✅ |
| Curvas de nivel (`surface label_add contour`) y cotas puntuales | ✅ 1 línea de etiquetas, 2 cotas |
| Perfil: conjunto de etiquetas (`label_add objectType profile`) | ❌ hueco: «does not expose a writable label set» (las etiquetas de perfil viven en la vista; no hay acción) |
| `style_create` parcela «ITZA Lote Planta» (rojo 0,35) + `style_edit` (0,50 + relleno gris) + `parcel edit style` | ✅ |
| `label_style_edit` «ITZA Lado»: texto verde 0,18 mm | ✅ |
| `check_labels` | ✅ sin hallazgos |
| `drawing save` como último paso del `civil3d_batch` | ✅ (evita una aprobación aparte) |

### Ensayo general «como Joaquín» (calle ficticia de punta a punta)

| Paso | Resultado |
|---|---|
| `civil3d.ps1 -Abrir` sin dibujo | ⚠️ dice «listo: Dibujo1.dwg» pero queda en la pestaña Inicio (`NO_DRAWING`); se resolvió con `drawing new` + plantilla métrica |
| 45 puntos + superficie TN + grupo de puntos + `saveAs` (1 paquete) | ❌ al primer intento: el grupo se llama «_Todos los puntos» en la plantilla en castellano (el error lo dice) → ✅ |
| Eje con 2 curvas R 80 + velocidad 40 + perfil de TN | ✅ 183,31 m (las entidades salen ordenadas rectas primero, no por progresiva) |
| Rasante con 2 curvas verticales L 40 + `check_k_values` V 40 | ✅ K 53,3 convexa / 35,5 cóncava, pasan (tabla AASHTO) |
| Vista de perfil | ⚠️ en el punto que elegí pisaba la planta (`overlapsExisting: true`, 49 objetos); `view_move` ✅ |
| Ensamblaje: 2 carriles 3,5 m + cordón + vereda 1,5 m + talud por lado (8 subensamblajes, 2 paquetes) | ✅ con `attachPointIndex` 1/3/3; `assembly get` sigue sin espejar los offsets del lado izquierdo |
| Corredor con `targetSurface` + superficies Top (bordes ETW/Back_Curb) y Datum con borde Daylight | ✅ armado, `qc check_corridor` sin hallazgos |
| `create_sample_lines` cada 20 m | ❌ `PointNotOnEntity`: la última progresiva redondeada (183,309) caía fuera del eje → **arreglado** (clamp): ✅ 20 líneas cada 10 m |
| Material list TN vs Datum + `material_volumes` | ✅ corte 613,9 / relleno 14,9 m³ (TIN `compute_volumes`: 620,9 / 14,6) |
| Grupo de vistas de sección | ✅ 11 vistas |
| Estilo «ITZA Curvas 1-5» importado de `calle3-semana2-pruebas.dwg` + `style_set` TN + etiquetas de curvas + label set del eje | ✅ |
| 2 láminas A3 (planta 1:500 con marco y rótulo, perfil 1:1000) + `sheet_publish_pdf` | ✅ PDF de 2 hojas; **Civil 3D se cerró solo después de publicar** (1.ª vez; las láminas sin guardar se perdieron). Repetido con el dibujo guardado: ✅ sin cierre |
| Reabrir tras el cierre | ❌ cuadro «Recuperación del dibujo» bloquea (toda acción «did not become idle»); se cerró con `WM_CLOSE` a la ventana (más simple que `BM_CLICK`) |

**Fricciones para un usuario no programador:** nombres de parámetros que cambian entre acciones (`get` usa `name`,
`check_interference`/`add_*` `networkName`; `style_create` pide `baseStyle` + `newName`, `style_edit` `styleName`;
`label_list_styles` pide `objectType` pero acepta «kinds»); unidades de pendiente distintas entre `qc` (fracción) e
`hydraulic_analysis` (%); los nombres de piezas a presión y del grupo de puntos solo se descubren por el error; elegir a
mano dónde poner vistas de perfil/sección y láminas (el usuario no sabe coordenadas); `drawing save` pide aprobación
(ponerlo al final de cada paquete); respuestas muy largas (`pipe get` de 35 caños, `runoff_pipe_workflow`, `catalog_list`
repite `parts` + `pipeParts` + `structureParts`).

**Falta en TS (para integrar, requiere `/mcp` Reconnect):**
1. `size_network` (`src/tools/domains/pipeDomain.ts`, ~l. 644): `solveRequiredDiameter(resolvedDesignFlow, pipe.slope * 100, …)`
   (el plugin da la pendiente en fracción); revisar el mock de `tests/pipe_size_network.test.ts`. La fórmula usa `1/n` (SI): en
   dibujos imperiales haría falta 1,486.
2. `automate_profile_view`: después de `profileViewCreate`, llamar `addPipeNetworkToProfileView` `{ networkName, profileViewName }`
   (agregarlo a `pluginMethods`); el plugin agrega caños y estructuras a la vista y amplía el rango de cotas
   (`adjustElevationRange`, default true). Compilado, **sin probar en vivo** (no tiene ruta TS).
3. `check_interference`: exponer `clearance` (m, default 0) si se quiere distancia mínima; hoy el C# usa 0 fijo.
4. `qc check_pipe_network`: documentar `minSlope` como fracción (o pasarlo a % como `hydraulic_analysis`).

**Huecos (no existen):** crear cuencas (catchments) y acumular caudales por la red; etiquetas de perfil/vista de perfil
(conjuntos, bandas en castellano); conectar piezas a presión entre sí y nombrarlas; validar red a presión; láminas plan/perfil
automáticas por tramos (hoy viewport a mano); detectar y cerrar el cuadro de recuperación en `civil3d.ps1`.

## Integración de la segunda tanda (2026-11-25 noche)

Bugs, láminas y estilos 2 integrados sobre los arreglos del agente Civil 2; recompilado y `/mcp` → Reconnect. Civil 3D 2026.

| Área | Prueba | Resultado |
|---|---|---|
| Salud | `health` | ✅ `pluginVersion 1.2.3.0`, `hostIdle: true`, `modalDialogs: []` |
| Secciones | `get_section_data` Eje Ecuacion 100 | ❌ `InvalidOperationException` (leía `CorridorSurfaceId` en secciones que no son de superficie de corredor) → **arreglado**: ✅ superficies de Calle 3/3B con `noData`, «Eje Ecuacion - Top» sin los 5 puntos de afuera del borde |
| Batch | paquete sin repetir `action` en los pasos (`style_edit` + `drawing save`) | ✅ |
| Aprobaciones | token inventado | ✅ `CIVIL3D.APPROVAL_INVALID` con qué hacer |
| Guardar | `save` → `unsavedChanges:false`; `drawing info` inmediato | ⚠️ `info` sigue en `true` (el archivo se guarda bien) |
| Láminas | `plan_profile_sheets_create` Eje Ecuacion 1:500, `frameLayer` | ✅ 1 lámina, giro 274,09° (= 360° − 85,91° de la cuerda) |
| Láminas | `sheet_publish_pdf` a una carpeta inexistente | ❌ `ePageCancelled` → **arreglado** (crea la carpeta) |
| Láminas | `sheet_publish_pdf` `paperSize: A3` | ✅ PDF: eje horizontal, progresivas crecen a la derecha (signo del giro correcto) |
| Bandas | `band_style_get` «Elevations and Stations» | ✅ slots, componentes y display |
| Bandas | `band_style_create` con `title` y `decimalSeparator: comma` | ✅ campos `AP`→`AC` (6), estilos de etiqueta propios (no comparte con la base); ❌ el título visible seguía «Profile Data» → **arreglado** (`title` también cambia el texto de la etiqueta del título; sin reprobar) |
| Conjuntos de etiquetas | `civil3d_batch`: `label_set_create` (mayores 50, menores 10, puntos geométricos) + `label_set_apply` a Eje Ecuacion + `label_set_get` | ✅ |
| Tuberías | `size_network` Pluvial 30 l/s, sin aplicar | ✅ 200–225 mm (antes 450) |
| Tuberías | `automate_profile_view` Cloaca Calle 3 | ✅ vista nueva con 4 caños y 5 cámaras; avisa la superposición con otra vista |
| Kit | 1.2.4 | ✅ armado (`build-kit.ps1` frena si el zip de la versión ya existe) |
