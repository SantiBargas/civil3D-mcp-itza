# Arreglos de la re-auditoría — hallazgos de severidad baja (2026-11-25)

Base: el pie «No hecho» de cada archivo de esta carpeta y las tablas de bugs nuevos de
[`../reauditoria/`](../reauditoria/). Los medios y altos ya estaban hechos (ver los otros archivos de `cambios-2/`).

**Verificación:** `npx tsc --noEmit` limpio; `npx vitest run` **50 archivos / 550 tests** (antes 49 / 543), también con
`CIVIL3D_STRICT_PARAMS=true`; `dotnet build` del plugin (net8, a una carpeta temporal) con 0 errores y 0 advertencias;
`npm run docs:generate` + `--check` al día (202 entradas). Tests nuevos: `tests/audit_fixes_2026_11_25_bajos.test.ts`.

## Hechos

| Hallazgo | Arreglo | Archivo | ¿En vivo? |
|---|---|---|---|
| Corredores N3: objetivo por nombre de subensamblaje con tipos mezclados | Si `parameterName` coincide solo con el nombre del subensamblaje, se saltean los objetivos de tipo incompatible; error solo si no queda ninguno compatible. Si coincide con el nombre lógico/visible, sigue el error de tipo | `CorridorEditingCommands.cs` | Sí: `target_mapping_set` con `parameterName` = subensamblaje con ancho + elevación |
| Corredores N4: polilínea 2D como objetivo de elevación | Se clasifica la `Polyline3d` como `polyline3d`; los objetivos `Elevation`/`Profile` aceptan solo perfil, feature line o polilínea 3D. El error dice «2D polyline (elevation targets need a 3D polyline or a feature line)». Ancho/desfase siguen aceptando 2D y 3D | ídem | Sí: polilínea 2D como objetivo de elevación → `INVALID_INPUT`; 3D → asigna |
| Corredores N7: alias `civil3d_corridor_region_add` sin `frequencyOptions` | Agregado al shape y al `resolveAction` | `corridorDomain.ts` | No |
| Superficies N3: recorte de LAS lento | El polígono se copia a dos `double[]` antes del `Task.Run` y se prefiltra por caja envolvente (`BuildPolygonClip`); ya no se toca un `Point2dCollection` desde el hilo de trabajo | `SurfaceCommands.cs`, `SurfaceItzaCommands.cs` | Sí: medir `create_from_las` con `boundary` sobre un LAS grande |
| Superficies N4: superficie de volumen como entrada | `FindVolumeInputSurface`: `volume_calculate`, `volume_by_region`, `volume_report`, `compute_volume` (y por eso `comparison_workflow`) y `volume_surface_create` rechazan `TinVolumeSurface`/`GridVolumeSurface` con `INVALID_INPUT`. Se corrigió la prueba 12 de [`../cambios/superficies.md`](../cambios/superficies.md), que esperaba «no falla» | `SurfaceCommands.cs`, `SurfaceItzaCommands.cs` | Sí: prueba 12 corregida |
| Superficies N5: `CONFLICT` después de leer el LAS | Chequeo previo del nombre con `ReadAsync` antes del `Task.Run` (el de adentro de la escritura queda) | `SurfaceItzaCommands.cs` | Sí: nombre duplicado → `CONFLICT` inmediato |
| Superficies N6: capa de `volume_surface_create` | Usa `ApplySurfaceLayer` como las demás creaciones. La metadata de `SettingsObjectLayerType` **no tiene** `TinVolumeSurface`: se usa la capa configurada para `TinSurface` | `SurfaceItzaCommands.cs` | Sí: sin `layer`, ver que quede en la capa de superficies del dibujo |
| Superficies N8: alias `civil3d_surface_edit` sin 6 claves | Agregadas `midOrdinateDistance`, `boundaryName`, `nonDestructive`, `layer`, `majorLayer`, `includeHandles` (solo el shape del alias; no se tocó `extract_contours`) | `surfaceDomain.ts` | No |
| Alineamientos N4: espirales asimétricas | Tangente atrás `R·tan(Δ/2) + Ls_in/2`, adelante `R·tan(Δ/2) + Ls_out/2`, y error si `(Ls_in + Ls_out)/(2R) ≥ Δ` (las espirales giran más que la deflexión). Números invariantes. Se reemplazó el comentario que tenía mojibake | `AlignmentCommands.cs` | Sí: `spiralIn:0, spiralOut:40` en una tangente justa; espirales largas en un Δ chico |
| Alineamientos N5: PIs mezclados con y sin radio | Documentado en el `.describe()` de `points`: si algunos PIs tienen radio, los interiores sin radio quedan como vértice sin curva | `alignmentDomain.ts` | No |
| Alineamientos N7: `bearing` no era rumbo ni azimut | **Cambio de respuesta:** `bearing` → `angleDegrees` (antihorario desde +X, el valor de antes) + `azimuthDegrees` (horario desde el norte, 0–360) | `AlignmentCommands.cs`, `alignmentDomain.ts` | Sí: `alignment get` de una recta al norte → `azimuthDegrees: 0` |
| Alineamientos N8: `polylineHandle` aceptaba cualquier `Curve` | Solo `Polyline`/`Polyline2d`; si no, `INVALID_INPUT` con el tipo real | `AlignmentCommands.cs` | Sí: handle de una línea o una 3D → error |
| Alineamientos N9: `delete_station_equation` devolvía la estación pedida | `deletedRawStation` = `RawStationBack` real, leído antes de `Remove` | `AlignmentEditCommands.cs` | Sí, con `tolerance` amplia |
| Alineamientos N10: `bandsUpdated` contaba bandas sin cambios | Solo cuenta las bandas a las que se asignó algo; geometría vertical sin perfil ya no recibe un id nulo | `ProfileEditCommands.cs` | Sí: `view_band_set` solo con `profile2` |
| Secciones #6: `view_list` con grupo inexistente | Si vino `sampleLineGroupName` y ningún eje lo tiene → `OBJECT_NOT_FOUND` | `SectionCommands.cs` | Sí |
| Ensamblajes #3: clase fuera del catálogo métrico sin escape | `skipCatalogValidation` en `create_subassembly` (canónico y alias): no se valida contra el catálogo, `side` es obligatorio y las Keys no se chequean (el plugin valida la clase) | `assemblyDomain.ts` | Sí: una clase de DLL propia |
| Ensamblajes #5: alias `civil3d_subassembly_create` sin `version` | Agregados `version` y `skipCatalogValidation` | ídem | No |
| Ensamblajes #8 (cosmética): rutas muertas de QTO | Los mensajes de `qtyCorridorVolumes`/`qtyMaterialListGet` nombran `civil3d_section material_list_create` + `material_volumes` (solo texto; no se tocó `material_list_create`) | `QuantityCommands.cs` | No |
| Contrato #6: alias con claves faltantes | Agregadas: `data_shortcut` sync (`projectFolder`, `shortcutNames`, `dryRun`), `create_cogo_point.startNumber`, `alignment_offset_create` (`startStation`, `endStation`), `alignment_set_station_equation.direction`, `profile_view_create` (`stationStart/End`, `elevationMin/Max`, `bandProfiles`), `profile_view_band_set` (`bandProfiles`, `bandSetName` opcional), HGL/hidráulico `perPipeDesignFlows`. Ver «No hecho» para `civil3d_label` | `projectDomain.ts`, `pointDomain.ts`, `alignmentDomain.ts`, `profileDomain.ts`, `pipeDomain.ts` | No |
| Contrato #7: claves del canónico de point sin uso | Sacadas `easting`, `northing`, `elevation`, `rawDescription` (el alias `create_cogo_point` las conserva) | `pointDomain.ts` | No |
| Contrato #8: `open_storm_sanitary_analysis.filePath` ignorado | Sacado del schema | `hydrologyDomain.ts` | No |
| Contrato #9: `export_to_csv` aceptaba y descartaba claves | Sacadas `corridorName`, `baseSurface`, `comparisonSurface` (acción y alias); test actualizado | `quantityTakeoffDomain.ts`, `tests/quantity_takeoff_export.test.ts` | No |
| Contrato #13: orchestrate no encontraba `slope_analysis.geometry_calculate` ni `health.health` | Las tools de una sola acción que igual tienen `action` en el shape listan su operación en el catálogo; `findToolCatalogEntry` acepta la acción con la que termina el nombre de la tool cuando está catalogada como `execute` (`civil3d_health` + `health`). Test de manifiesto actualizado | `domainRuntime.ts`, `ToolCatalog.ts`, `tests/domain_manifest.test.ts` | Sí: `orchestrate {toolName:"civil3d_health", action:"health"}` |
| `KNOWN_GAPS` de 1 línea (#15, #16, #17, `layer`) | #15: `earthwork_summary` sin `alignmentName`/`stationInterval` (TS) y el C# ya no lee `alignmentName` (sigue rechazando `startStation`/`endStation`); #16: `surfaceName` en el canónico de workflow; #17: `basin_size_calculate` sin `surfaceName` (el C# no lo usa); `layer` en `create_line_segment` (acción y alias). 5 entradas menos | `quantityTakeoffDomain.ts`, `QuantityCommands.cs`, `workflowDomain.ts`, `detentionDomain.ts`, `geometryDomain.ts`, `tests/ts_cs_contract.test.ts` | Sí: `create_line_segment` con `layer` |
| Build N2: `--check` siempre falla en Windows | `.gitattributes` (`docs/tools.generated.md text eol=lf`) y el `--check` normaliza `\r\n` | `.gitattributes`, `scripts/generate-tool-docs.mjs` | No |
| Build N3: `-Compilar` no copiaba `PackageContents.xml` | Se escribe en el bundle con `__VERSION__` reemplazado, igual que `build-kit.ps1` | `scripts/civil3d.ps1` | Sí: próximo `-Compilar` → `AppVersion` del bundle = 1.2.2 |
| Build N4: dueño del 8080 no visible = «listo» | El connect ya funcionó, así que se sigue dando por bueno pero con **un aviso** (`Write-Warning`) en vez de en silencio. Devolver `false` dejaría a `-Abrir` esperando hasta el timeout si `Get-NetTCPConnection` falla | ídem | No |
| Build N5: `dotnet`/`npm` con `Stop` | `Invoke-Native` (copiada de `build-kit.ps1`) para `dotnet` y `npm.cmd` | ídem | Sí: próximo `-Compilar -Ts` |
| Build N6: `-Versiones 2026,2027` con `-File` | Sin `ValidateSet`: se separa por comas y se valida a mano | ídem | No (parseo verificado con el parser de PS) |
| Build N7: mensaje de refs decía «2026» | «Civil 3D managed references for $(PluginTfm)…» | `Civil3DMcpPlugin.csproj` | No |
| Build N8: patrón de escritura directa incompleto | Suma `File.WriteAllBytes/Lines`, `AppendAll*`, `AppendText`, `Create(Text)`, `OpenWrite`; `FileStream` con `FileAccess.Read` como último argumento ya no es falso positivo | `tests/security_boundary.test.ts` | No |
| Build N10: acciones mudas en el contrato | Test nuevo: toda acción con `pluginMethods` tiene que enviar un comando con su muestra (`MUTE_ACTIONS` vacío). Muestras a mano (`MANUAL_SAMPLES`) para `create_subassembly` (con `skipCatalogValidation`, así no depende del catálogo instalado) y `export_to_csv`; las dos quedan chequeadas | `tests/ts_cs_contract.test.ts` | No |
| Build N13: ejemplos viejos en DEPLOYMENT | Nombre `civil3d-mcp-itza` (paquete, bin, `.mcpb`/`.dxt`) y marcadores `<package.json version>` / `<version>.0` | `docs/DEPLOYMENT.md` | No |
| Build N14: kit sin `docs:generate` | Paso 5 de B.5: `npm run docs:generate` y `npm run kit` | `proyecto/investigacion.md` | No |
| Respuestas #16: ZodError multilínea / bug de schema | Los `ZodError` de argumentos salen en una línea (`path: msg; …`, tope 10) con `INVALID_INPUT`. Una respuesta que no cumple su `responseSchema` da `INTERNAL_ERROR` «tool bug, not your arguments» | `domainRuntime.ts` | No |
| Respuestas #24: código de error invisible | Texto «… failed [CIVIL3D.X]: msg» (el `errorCode` estructurado sigue igual) | ídem | No |
| Respuestas #7: `point list` sin límite | **Cambio de comportamiento:** default 500, máximo 5000 (zod y C#), `offset` ≥ 0 y `nextOffset` en la respuesta | `PointCommands.cs`, `pointDomain.ts` | Sí: dibujo con > 500 puntos |
| Respuestas #17: `feature_line get` sin tope | `maxVertices` (default 1000, máx. 10000); `vertexCount` sigue siendo el total y `verticesTruncated` avisa. `list` ya era resumen sin vértices | `GradingCommands.cs`, `gradingDomain.ts` | Sí |
| R3: `Read` del converter convertía `null` en NaN | `reader.GetDouble()`/`GetSingle()` a secas (lanza con `null`) | `ResponseShapes.cs` | No |
| R4: rutas absolutas en errores de archivo | `IOException`/`UnauthorizedAccessException` → `CIVIL3D.FILE_IO_ERROR`, el mensaje conserva el nombre del archivo y saca los directorios | `ResponseShapes.cs` | Sí: un import con ruta inexistente dentro de la carpeta permitida |

## No hecho

| Hallazgo | Motivo |
|---|---|
| Ensamblajes #4: versión del catálogo por defecto = la del plugin conectado | El TS no conoce la versión de Civil 3D sin una llamada al plugin antes de validar; cambia el flujo de `create_subassembly` y `catalog_*`. Hoy no hay diferencia de clases entre 2026 y 2027; `skipCatalogValidation` cubre el caso raro |
| Contrato #6: `civil3d_label add/list` por las rutas *derived* de orchestrate | El alias sí tiene las claves; lo que falla es que `labelType`/`labelStyle`/`point` no están en `ROUTE_PARAM_FIELDS` y la acción del catálogo (`add`) no es la del dominio (`label_add`). Es rediseño del enrutado (generar los shapes de alias desde el schema o sacar los alias del catálogo derived), no un arreglo chico |
| Alineamientos N6: `edit_pvi {gradeOut}`, `add_curve` asimétrica y borrar handlers muertos | Es backlog (acciones nuevas) |
| Rutas C# muertas del dispatcher (`alignmentAddSpiral`, `profileSetGrade`, …) | No se borraron: no era trivial verificar que ningún flujo interno las use, y el pedido era no tocarlas salvo que fuera seguro |
| Build N4 «devolver false» | Ver tabla: se eligió el aviso para no colgar `-Abrir` |
| Fuera de la lista pedida | Contrato #5/#10, build N11/N12, respuestas N7–N11, R1, R2, R5, R6, unidades (diferido), `extract_contours`, `material_list_create`, `Close-Civil3D`/`Send-PluginQuit`, `QuitApplicationAsync` |

## Cambios visibles para el agente (ojo al probar)

- `alignment get`: `entities[].bearing` ya no existe; ahora `angleDegrees` y `azimuthDegrees`.
- `point list`: sin `limit` devuelve 500 (antes todos); paginar con `nextOffset`.
- `feature_line_get`: devuelve hasta 1000 vértices salvo `maxVertices`.
- Texto de error: `«tool action 'x' failed [CIVIL3D.CODE]: …»`.
- Errores de archivo: código nuevo `CIVIL3D.FILE_IO_ERROR`.
- `earthwork_summary`, `export_to_csv`, `basin_size_calculate`, `open_storm_sanitary_analysis`: claves que se ignoraban ahora dan aviso de parámetro desconocido (o error con `CIVIL3D_STRICT_PARAMS`).
