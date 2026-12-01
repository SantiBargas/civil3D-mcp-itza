# Comandos mínimos — propuesta (2026-11-25, v1.2.2)

> **Propuesta para validar con Joaco.** Pedido de la reunión del 11-05
> ([resumen](../reuniones/2026-11-05/RESUMEN.md), punto 2): la «lista de comandos mínimos generales que sí o sí
> tienen que andar» para el trabajo diario de ITZA (loteos, calles, mensura, canales). Es la base de la Semana 3 del
> [plan](../plan-de-trabajo.md): agrupar estos comandos para que una orden se resuelva con una sola aprobación.
> Joaco tiene que confirmar qué sobra, qué falta y el orden de prioridad.

Cada fila es una acción real del servidor (`tool` + `action`, tal como están en `src/tools/domains/*Domain.ts` y
[`docs/tools.generated.md`](../../docs/tools.generated.md)).

**Estado:** ✅ probado en vivo en Civil 3D · 🟡 implementado, sin probar en vivo (o probado solo en parte) ·
❌ falta o no es viable con la API de Civil 3D.

**Fuentes:** **PV** = [`auditoria/2026-11-24/pruebas-en-vivo.md`](../auditoria/2026-11-24/pruebas-en-vivo.md) ·
**C mm-dd** = sección de esa fecha en [`CAMBIOS_ITZA.md`](../../CAMBIOS_ITZA.md) ·
**L-n** = etapa n del loteo ([`investigacion.md`](../investigacion.md), sección 9) ·
**2027** = barrido en Civil 3D 2027 del 11-20 (`CAMBIOS_ITZA.md`, sección 10-26).

## 0. Control del dibujo

| # | Tool · action | Qué hace | Estado | Fuente |
|---|---|---|---|---|
| 1 | `civil3d_health` | Verifica que Civil 3D y el plugin respondan | ✅ | investigación §6, 2027 |
| 2 | `civil3d_drawing info` | Dibujo activo, unidades, cambios sin guardar | ✅ | CLAUDE.md, L-1…6 |
| 3 | `civil3d_drawing new` | Dibujo nuevo desde plantilla (`templatePath`) | ✅ | C 11-16 |
| 4 | `civil3d_drawing save` | Guarda (`saveAs` para copia) | ✅ | L-1…6 (siempre con `saveAs` en dibujos nuevos) |
| 5 | `civil3d_drawing undo` | Deshacer | ❌ no deshace lo que hizo el plugin | C 10-13, Pendientes |

## 1. Terreno (superficies)

| # | Tool · action | Qué hace | Estado | Fuente |
|---|---|---|---|---|
| 6 | `civil3d_point import` | Importa puntos PNEZD/PENZ/XYZ a un grupo | ✅ | C 11-16, L-1 |
| 7 | `civil3d_surface create` | Crea la superficie TIN vacía | ✅ | C 11-16 |
| 8 | `civil3d_surface add_point_group` | Vincula un grupo de puntos a la superficie | ✅ | C 11-16 |
| 9 | `civil3d_surface add_points` | Agrega puntos sueltos (x, y, z) | ✅ | C 11-16 |
| 10 | `civil3d_surface add_breakline` | Línea de quiebre por puntos o desde polilíneas (`entityHandles`) | ✅ por puntos y desde entidades (11-26) | C 11-16 |
| 11 | `civil3d_surface add_boundary` | Límite exterior/ocultar, por puntos o desde polilínea | ✅ | C 11-16, PV |
| 12 | `civil3d_surface add_contours` | Superficie desde curvas de nivel dibujadas (polilíneas con cota) | ✅ (11-26; arreglado: default de `maximumDistance`) | auditoría `cambios/superficies.md` |
| 13 | `civil3d_surface create_from_las` | Superficie desde nube de puntos `.las` (filtra suelo, ralea) | ✅ probado con `.las` sintético (LAZ no se lee) | C 11-16 |
| 14 | `civil3d_surface create_from_dem` | Superficie desde DEM | ✅ `.asc` 50×50 y GeoTIFF ficticios (11-26); Civil 3D rechaza grillas `.asc` muy chicas | C 11-16 |
| 15 | `civil3d_surface extract_contours` | Dibuja curvas de nivel (menores/maestras, capas) | ✅ | PV (arreglado 11-25) |
| 16 | `civil3d_surface contour_interval_set` | Cambia el intervalo de curvas del estilo | ✅ | C 11-16 |
| 17 | `civil3d_surface style_set` | Cambia el estilo de la superficie | ✅ | C 11-16 |
| 18 | `civil3d_surface analysis_generate` | Análisis de cotas, pendientes u orientaciones | ✅ | C 11-16 |
| 19 | `civil3d_surface get_elevation` · `get_statistics` | Cota en un punto, estadísticas | ✅ | C 11-16 |
| 20 | `civil3d_surface label_add` | Etiquetas de cota, pendiente y curvas de nivel | ✅ | C 11-16 |

## 2. Eje (alineamiento)

| # | Tool · action | Qué hace | Estado | Fuente |
|---|---|---|---|---|
| 21 | `civil3d_alignment create` (`points`) | Eje por vértices; curva automática entre tangentes | ✅ | investigación §6, C 11-20, 2027 |
| 22 | `civil3d_alignment create` (`points[].radius`, `spiralIn/Out`) | Eje con radio y clotoides por PI | ✅ R 80 + clotoides 20/20 (11-26) | auditoría `cambios/alineamientos-perfiles.md` |
| 23 | `civil3d_alignment create` (`polylineHandle`) | Eje desde una polilínea existente | ✅ (11-26) | ídem |
| 24 | `civil3d_alignment offset_create` | Eje desplazado (línea municipal, borde) | ✅ negativo = izquierda (11-26) | ídem |
| 25 | `civil3d_alignment get` · `station_to_point` · `point_to_station` | Geometría, progresivas ↔ coordenadas | ✅ | PV, 2027 |

## 3. Rasante (perfil)

| # | Tool · action | Qué hace | Estado | Fuente |
|---|---|---|---|---|
| 26 | `civil3d_profile create_from_surface` | Perfil de terreno a lo largo del eje | ✅ | C 11-20, L-3 |
| 27 | `civil3d_profile create_layout` (`pvis` con `curveLength`/`k`) | Rasante completa en una llamada, con curvas verticales | ✅ | PV |
| 28 | `civil3d_profile add_pvi` · `edit_pvi` · `delete_pvi` · `add_curve` | Editar la rasante | ✅ (11-26) | C 11-20, PV |
| 29 | `civil3d_profile check_k_values` | Controla K mínimos por velocidad | ✅ con tabla AASHTO (falta DNV) | PV |
| 30 | `civil3d_profile view_create` · `view_move` | Vista de perfil, ubicada sin pisar el dibujo | ✅ | C 10-13 |

## 4. Sección tipo (ensamblaje)

| # | Tool · action | Qué hace | Estado | Fuente |
|---|---|---|---|---|
| 31 | `civil3d_assembly catalog_list` · `catalog_get` | Busca subensamblajes del catálogo y sus parámetros | ✅ (11-26) | PV |
| 32 | `civil3d_assembly create` | Crea el ensamblaje | ✅ | C 11-20 |
| 33 | `civil3d_assembly create_subassembly` | Agrega carril, cordón, vereda, talud, canal… encadenados | ✅ | C 11-20, C 11-24, PV (`Channel`) |
| 34 | `civil3d_assembly get` · `edit` | Lee puntos/parámetros; cambia parámetros | ✅ (11-26) | C 11-24 |

## 5. Obra lineal (corredor)

| # | Tool · action | Qué hace | Estado | Fuente |
|---|---|---|---|---|
| 35 | `civil3d_corridor create` | Corredor con eje + rasante + ensamblaje, taludes al TN y superficies | ✅ | C 10-13, C 11-20, L-3 |
| 36 | `civil3d_corridor surface_add` · `surface_edit` | Superficies Top/Datum, borde Daylight, voladizo | ✅ | PV |
| 37 | `civil3d_corridor region_add` · `region_edit` · `region_delete` | Tramos con distinto ensamblaje o frecuencia | ✅ | C 11-20, PV |
| 38 | `civil3d_corridor target_mapping_get` · `target_mapping_set` | Objetivos de los taludes (por lado) | ✅ | C 11-20, C 11-24 |
| 39 | `civil3d_corridor rebuild` | Reconstruye corredor y sus superficies | ✅ | PV |
| 40 | `civil3d_corridor compute_volumes` | Desmonte/terraplén corredor vs. TN | ✅ | C 10-13, C 11-20 |
| 41 | `civil3d_corridor style_set` | Estilo de corredor y de código | ✅ | PV |
| 42 | `civil3d_corridor feature_lines_export` | Exporta bordes (Daylight, cordón) como polilíneas 3D | ✅ | PV |
| 43 | — | Intersecciones de calles (crear) | ❌ solo `civil3d_intersection list/get` | investigación §9 |

## 6. Secciones y volúmenes

| # | Tool · action | Qué hace | Estado | Fuente |
|---|---|---|---|---|
| 44 | `civil3d_section create_sample_lines` | Líneas de muestreo cada N m (incluye la final) | ✅ | C 11-20, PV |
| 45 | `civil3d_section view_create` · `view_group_create` | Vistas de sección | ✅ (11-26) | C 11-20 |
| 46 | `civil3d_section get_section_data` | Cotas/offsets de cada sección (paginado) | ✅ | PV |
| 47 | `civil3d_section material_list_create` · `material_volumes` | Volúmenes por áreas medias (lista de materiales) | ✅ | PV |
| 48 | `civil3d_surface compute_volume` · `volume_by_region` · `volume_report` | Volumen TIN entre superficies, por zona, reporte | ✅ | C 11-16 |
| 49 | `civil3d_surface volume_surface_create` | Superficie de volumen con factores de esponjamiento | ✅ | PV |
| 50 | `civil3d_quantity_takeoff earthwork_summary` · `export_to_csv` | Resumen de movimiento de suelo / planilla CSV | ✅ (11-26) | — |

## 7. Etiquetas, estilos y láminas

| # | Tool · action | Qué hace | Estado | Fuente |
|---|---|---|---|---|
| 51 | `civil3d_standards style_list` · `style_get` | Lista y resume estilos de objeto | ✅ | PV |
| 52 | `civil3d_standards label_list_styles` · `label_style_get` | Estilos de etiqueta y sus componentes | ✅ | C 10-13 (etapa 6) |
| 53 | `civil3d_standards label_style_create` · `label_style_edit` | Crea/edita estilos de etiqueta (texto, altura, coma decimal) — solo parcelas, caños y cámaras | ✅ | C 10-13 (etapa 6), 2027 |
| 54 | `civil3d_standards label_add_many` · `label_delete_many` | Etiqueta en lote parcelas, lados, caños, cámaras | ✅ | C 10-13 (etapa 6) |
| 55 | `civil3d_standards label_add` | Etiquetas de alineamiento/perfil | ✅ eje y perfil (11-26: `profile_label_add`, conjuntos) | 2027 («sin probar») |
| 56 | `civil3d_standards style_*` · `band_style_*` · `label_set_*` | Crear/editar estilos de objeto (superficie, eje, perfil, corredor), mover etiquetas, bandas del perfil | ✅ estilos, bandas y conjuntos (11-25); mover etiquetas con `label_move` (11-26) | C 11-25, `semana4-estilos.md` |
| 57 | `civil3d_plan_production layout_create` | Lámina A3/A1 con ventanas a escala 1:N y escala de anotación | ✅ | C 10-13 (etapa 6) |
| 58 | `civil3d_plan_production layout_add_entities` | Marco, rótulo (tablas), norte, notas en la lámina | ✅ | ídem |
| 59 | `civil3d_plan_production layout_viewport_scale` · `layout_viewport_freeze` | Escala y capas congeladas por ventana | ✅ | ídem |
| 60 | `civil3d_plan_production sheet_publish_pdf` | Exporta láminas a un PDF | ✅ | ídem, 2027 |
| 61 | `civil3d_plan_production plan_profile_sheets_create` | Láminas planta-perfil automáticas (marcos de vista, sheet sets) | ✅ serie planta + perfil por tramos (11-25) · ❌ marcos de vista / sheet sets (sin API) | `semana4-laminas.md` |

## 8. Tuberías e hidráulica

| # | Tool · action | Qué hace | Estado | Fuente |
|---|---|---|---|---|
| 62 | `civil3d_pipe catalog_list` | Listas de piezas y piezas (caños / cámaras) | ✅ | C 10-13 (etapa 4) |
| 63 | `civil3d_pipe create` | Red de gravedad con lista de piezas y superficie | ✅ | L-4 |
| 64 | `civil3d_pipe add_structure` · `add_pipe` · `add_many` | Cámaras, sumideros, caños (en lote con 1 aprobación) | ✅ | L-4 |
| 65 | `civil3d_pipe hydraulic_analysis` · `calculate_hgl` | Capacidad, velocidad, tapada, línea piezométrica | ✅ | L-4 |
| 66 | `civil3d_pipe size_network` | Dimensiona diámetros por caudal | ✅ (11-26; arreglado el redimensionado) | C 10-13 (etapa 4) |
| 67 | `civil3d_pipe check_interference` · `civil3d_qc check_pipe_network` | Interferencias y control de la red | ✅ | 2027 |
| 68 | `civil3d_pipe automate_profile_view` | Vista de perfil de la red | ✅ caños y estructuras en la vista (11-26) | — |
| 69 | `civil3d_pipe delete` · `delete_pipe` · `delete_structure` | Bajas | ✅ (11-26) | C 10-13 (etapa 4) |
| 70 | `civil3d_surface drainage_workflow` · `civil3d_hydrology estimate_runoff` | Recorrido del agua + caudal por método racional | ✅ | C 11-16, 2027 |
| 71 | `civil3d_pipe create_pressure_network` + `add_pressure_*` | Redes a presión (agua) | ✅ crear, piezas, conectar, renombrar, redimensionar (11-26) | 2027 |

## 9. Mensura, loteo y canales

| # | Tool · action | Qué hace | Estado | Fuente |
|---|---|---|---|---|
| 72 | `civil3d_parcel create_site` · `create_many` | Emplazamiento + parcelas en lote (1 aprobación) | ✅ | L-2 |
| 73 | `civil3d_parcel list` · `report` | Áreas, vértices, CSV con coma decimal | ✅ | L-2, C 10-08 |
| 73b | `civil3d_parcel delete` · `delete_site` | Bajas de parcela (sus lados exclusivos) y de sitio | ✅ (11-26) | C 11-26 |
| 74 | `civil3d_parcel lot_line_adjust` | Ajustar lote a un área objetivo | ❌ la API no lo trae (`NOT_SUPPORTED`) | C 10-08 |
| 75 | `civil3d_geometry cogo_inverse` · `cogo_traverse` · `cogo_direction_distance` | Rumbo/distancia, poligonal | ✅ | 2027 |
| 76 | `civil3d_geometry create_polyline` · `create_3dpolyline` · `create_text` | Dibujo auxiliar | ✅ | 2027, PV |
| 77 | `civil3d_geometry block_define` · `block_insert_many` · `block_list` | Bloques (columnas, árboles, mojones) en lote | ✅ | L-5 |
| 78 | `civil3d_detention stage_storage` | Cota–área–volumen de un reservorio/canal desde el TIN | ✅ | C 10-26 (11-20) |
| 79 | `civil3d_grading group_create` + `create` | Explanaciones (grading) | ❌ no viable: la API no expone grupos de explanación | C 10-26 (11-20) |
| 80 | `civil3d_hydrology delineate_watershed` | Cuenca aproximada por muestreo de la superficie | ✅ (aproximada; no crea cuencas de Civil 3D) | 2027, C 11-16 |

## Resumen

| | Filas |
|---|---|
| Total | 81 |
| ✅ probado en vivo (entero o en lo principal) | 77 |
| 🟡 sin probar en vivo (o solo en parte) | 0 |
| ❌ falta / no viable | 4 |

11-26: todas las filas 🟡 probadas en vivo con datos ficticios. La fila 61 («✅ · ❌») cuenta como ✅: lo que falta no tiene API.

## Empaquetado (Semana 3)

Ya existen acciones que hacen mucho con **una sola aprobación**: `parcel create_many`, `pipe add_many`,
`standards label_add_many`, `geometry block_insert_many`, `profile create_layout` con `pvis` y `corridor create` con
`corridorSurfaces`. Falta lo general: una tool `civil3d_batch` (lista de acciones de cualquier dominio con una
aprobación por paquete), descripta en Pendientes de `CAMBIOS_ITZA.md`. Propuesta de paquetes para discutir:

1. **Terreno:** `point import` → `surface create` → `add_point_group` → `add_boundary` → `extract_contours`.
2. **Calle:** `alignment create` → `profile create_from_surface` → `profile create_layout` → `assembly create` +
   `create_subassembly` ×N → `corridor create` → `compute_volumes`.
3. **Secciones:** `create_sample_lines` → `view_create` → `material_list_create` → `material_volumes`.
4. **Láminas:** `layout_create` → `layout_add_entities` → `sheet_publish_pdf`.
