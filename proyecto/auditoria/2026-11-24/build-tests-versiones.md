# Auditoría 2026-11-24 — build, tests, versiones y scripts

Solo lectura. Builds a `scratchpad\audit-build-2026|2027` con `obj` también en scratch (repo, `bin/` y bundle sin tocar).

## Resultados

| Chequeo | Resultado |
|---|---|
| `npx vitest run` (desde `C:\` mayúscula) | 472/473 — falla `security_boundary` › «keeps generated artifact writes behind FileBoundary» por `LasReader.cs:40` |
| `npx tsc --noEmit` | OK, 0 errores |
| Plugin 2026 (`net8.0-windows`, `C_References`) | OK, **0 warnings** / 0 errores |
| Plugin 2027 (`-p:PluginTfm=net10.0-windows -p:Civil3DReferencesPath=…\C_References\2027`) | OK, **0 warnings** / 0 errores. Sin `#nullable disable` ni `#pragma` en el plugin; ninguna API obsoleta reportada |
| Bundle instalado | `Contents\2026\Civil3DMcpPlugin.dll` = 11-24 16:17 (785 920 B, igual al build de hoy). **`Contents\2027\…dll` = 11-20 12:01 (775 680 B): desactualizada**, no tiene los fixes del 11-20 tarde ni del 11-24 |

**`security_boundary` vs `LasReader.cs:40`: falso positivo.** La línea es
`new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20)`: solo lectura, y `path` ya
pasó por `FileBoundary.ResolveImportPath(..., ".las")` (`SurfaceItzaCommands.cs:275`). El test quiere atrapar
*escrituras* fuera de `FileBoundary`, pero la regex marca cualquier `new FileStream`. Arreglo correcto: en el
test, no contar como violación las líneas con `FileStream` que tengan `FileAccess.Read` (y no `ReadWrite`/`Write`).
Alternativa sin tocar el test: `new BufferedStream(File.OpenRead(path), 1 << 20)` (mismo buffer y `FileShare.Read`).
Preferible el test: el criterio «lecturas validadas por `ResolveImportPath`» es el que importa.

## Hallazgos

| # | Severidad | Tipo | Archivo:línea | Qué pasa | Arreglo propuesto | Esfuerzo |
|---|---|---|---|---|---|---|
| 1 | Alta | Versiones | `scripts/civil3d.ps1:18-23,81,96-98` | `-Compilar` solo compila net8 y copia a `Contents\2026`. Todo fijo a 2026: `acad.exe`, `AecBase.dbx`, plantilla `C3D 2026`, `R25.1\ACAD-9100:40A`, `bin\Release\net8.0-windows`. Por eso la DLL 2027 del bundle quedó del 11-20 | Parámetro `-Version 2026\|2027` (default 2026) con tabla: ruta AutoCAD, plantilla `C3D <año>`, clave `R25.1\ACAD-9100:40A` / `R26.0\ACAD-A100:40A`, TFM, refs, `obj-<año>`. `-Compilar` debería compilar **las dos** DLL (como `build-kit`) y copiar a ambas carpetas; `-Abrir` usa la versión pedida | M |
| 2 | Alta | Versiones | bundle `Contents\2027\Civil3DMcpPlugin.dll` | DLL 2027 desactualizada (5 días, 10 KB menos): en 2027 no están `create_subassembly`+`subassemblyName`, `create_layout` con `pvis`, `target_mapping_set` por lado, etc. Cualquier prueba en 2027 hoy da resultados viejos | Recompilar 2027 y copiar (con #1 o con `build-kit` + copiar `Contents\2027`). Pendiente «check_surface/check_alignment en 2027» recién después | S |
| 3 | Media | Test | `tests/security_boundary.test.ts:9,16` | Falso positivo con `LasReader.cs:40` (ver arriba); deja la suite en rojo y tapa fallos reales | Excluir `FileStream` con `FileAccess.Read` en la regex | S |
| 4 | Media | Script | `scripts/civil3d.ps1:93-98` | `Build-Plugin` cierra Civil 3D **antes** de compilar: si falla el C#, se perdió la sesión para nada (CLAUDE.md lo esquiva a mano compilando antes a scratch) | Compilar primero a carpeta temporal (`-o`, `obj` aparte, Civil 3D abierto); solo si compila, cerrar y copiar al bundle | S |
| 5 | Media | Script | `scripts/civil3d.ps1:25-44` | Fix de cierre forzado OK en lógica (re-consulta `acad` cada vuelta, tope 600 s). Pero `Close-Civil3D` mata **todo** `acad.exe` (2026 y 2027 a la vez) y el mensaje final cuenta solo `$procs` iniciales | Filtrar por `Path` de la versión pedida cuando exista #1; contar los realmente cerrados. Probarlo 2-3 veces más como dice tareas.md | S |
| 6 | Baja | Script | `scripts/civil3d.ps1` (todo) | Quedó con finales **LF** (git avisa «LF will be replaced by CRLF»); el repo es CRLF. BOM UTF-8 OK (PS 5.1 lee bien los acentos) | Normalizar a CRLF al próximo cambio | S |
| 7 | Baja | Script | `scripts/civil3d.ps1:98` | Si `Contents\2026` no existe (máquina nueva), `Copy-Item` crea un **archivo** llamado `2026` | `New-Item -ItemType Directory -Force $bundleContents` antes de copiar | S |
| 8 | Baja | Script | `scripts/civil3d.ps1:70` | «Listo» = algo escucha en 8080 + título con `.dwg`; otro proceso en 8080 (o el otro Civil 3D) da falso listo | Verificar que el dueño del puerto es el PID de `acad` (`Get-NetTCPConnection -LocalPort 8080`) | S |
| 9 | Media | Build-kit | `scripts/build-kit.ps1:7-8,57` | Versión del kit sale de `package.json` = 1.2.1, la misma del kit del 11-20 (`dist\kit\…-1.2.1.zip`): el kit nuevo pisa al viejo con el mismo nombre y la DLL dice 1.2.1 → imposible saber cuál tiene Joaquín | Subir versión (`npm version patch` + `scripts/sync-version.mjs` → `GeneratedVersion.props`) antes de cada kit que salga de la máquina | S |
| 10 | Baja | Build-kit | `scripts/build-kit.ps1:30-31` | Usa `../obj-2026/` y `../obj-2027/`; CAMBIOS 11-20 documenta `../obj-net10/` (quedó la carpeta `obj-net10/` huérfana en la raíz). No es bug (todas ignoradas por `obj-*/`) pero confunde | Borrar `obj-net10/` y alinear CAMBIOS con `obj-<año>` | S |
| 11 | Baja | Build-kit | `scripts/build-kit.ps1` (análisis estático) | Lógica correcta: dos TFM, refs por año, `obj` separado, chequeo anti-DLL de Autodesk, manifiesto `R25.1`/`R26.0`. Falta: no mete instrucciones en el zip (solo bundle + `.mcpb`) y en PS 5.1 el `npm warn` corta el script (por eso se corre desde bash) | Agregar un `LEEME.txt` corto al kit (dónde copiar el bundle, TRUSTEDPATHS/«Cargar siempre», instalar `.mcpb`). Para PS 5.1: `$ErrorActionPreference='Continue'` alrededor de `npm` y chequear solo `$LASTEXITCODE` | S |
| 12 | Baja | Script legado | `scripts/build-with-vs-msbuild.ps1:20`, `scripts/package-deliverables.ps1:8` | Upstream: usa `?.` (no parsea en PS 5.1); el otro apunta a `Civil3D-AI-CoPilot-master` (no existe). Ninguno conoce 2027 | No usarlos; borrarlos o marcarlos como upstream en `CAMBIOS_ITZA.md` | S |
| 13 | Media | Tests | `src/tools/domains/surfaceDomain.ts` | **Ningún test** del dominio superficie (Semana 1). Sin cobertura (20/30 acciones): `get_elevation(_along)`, `get_statistics`, `add_points/breakline/boundary`, `extract_contours`, `volume_report`, `volume_by_region`, `analyze_slope/elevation/directions`, `watershed_add`, `contour_interval_set`, `statistics_get`, `add_point_group`, `style_set`, `analysis_generate`, `label_add`, `create_from_las` | Un `surface_domain.test.ts` al estilo de `corridor_create.test.ts`: schema (rechazos), aprobación en acciones de escritura y mapeo de parámetros a `sendCommand` (mock). Prioridad: `create_from_las`, volúmenes, `label_add` | M |
| 14 | Media | Tests | `profileDomain.ts`, `corridorDomain.ts`, `sectionDomain.ts`, `assemblyDomain.ts` | Sin test: perfil `create_layout` (**con el cambio de `pvis` del 11-24 sin commitear**), `create_from_surface`, `get_elevation`, `delete_pvi`, `add_curve`, `set_grade`; corredor `rebuild`, `get_surfaces`, `get_feature_lines`, `compute_volumes`; sección `get_section_data` (arreglado 11-20), `view_list`, `view_update_style`. Ensamblaje: solo `create_subassembly` (encadenado); `get`/`edit`/`delete` sin test propio, y nada de `subassemblyName` | Agregar casos de mapeo para los fixes del 11-20/11-24 (`pvis`, `subassemblyName`, `target_mapping_set` por lado, `get_section_data`) para que no vuelvan a romperse | M |
| 15 | Media | Contrato TS↔C# | `tests/manifest_dispatcher_parity.test.ts` | Existe contrato **solo de nombres de método** (todo `pluginMethods` está en `CommandDispatcher.cs`; para los 5 dominios Semana 1/2, cada `sendCommand` está declarado y despachado — verificado). **No hay contrato de parámetros**: si TS manda `regionIndex` y C# lee `RegionIndex`/otro nombre, nada lo detecta (fue la causa de varios bugs del upstream) | Test que, por método, extraiga las claves que TS pasa a `sendCommand` y las que el handler C# lee con `PluginRuntime.Get*(parameters, "x")`, y falle si TS manda algo que C# nunca lee (o C# exige un `GetRequired*` que TS no manda) | L |
| 16 | Media | Guía | `proyecto/investigacion.md:361-447` (sección 8) | Desactualizada: clona **Sacred-G** en `Civil3D-mcp`, solo Civil 3D 2026/.NET 8, `NETLOAD` y dice «No hay auto-carga por bundle», no menciona `C_References\2027`, .NET 10, bundle, TRUSTEDPATHS, `build-kit`/kit, ni `civil3d.ps1`; nombra «sacred-g-itza» | Reescribir en dos caminos: (a) **usuario** = kit (zip → bundle a `%APPDATA%\…\ApplicationPlugins`, «Cargar siempre», `.mcpb`), (b) **desarrollador** = clonar `SantiBargas/civil3D-mcp-itza`, refs por año, `build-kit`/`civil3d.ps1`. Remitir a `docs/DEPLOYMENT.md` para el detalle | M |
| 17 | Baja | Guía | `CAMBIOS_ITZA.md:170`, `docs/DEPLOYMENT.md:29-30,205-233` | CAMBIOS dice que `DEPLOYMENT.md` «sigue diciendo 2026», pero **ya está actualizado** a 2026/2027 (.NET 8/10, `Contents\<año>`, R25.1/R26.0). Solo falta lo de `civil3d.ps1` (línea 233: «does it for 2026») | Corregir la nota de CAMBIOS; actualizar `DEPLOYMENT.md:233` cuando exista #1 | S |
| 18 | Baja | Tests/entorno | `vitest` | Con la ruta `c:` minúscula falla todo («reading 'config'»); está documentado solo en CLAUDE.md | Opcional: en `package.json` `"test"` hacer `cd` normalizado o documentarlo en `DEPLOYMENT.md`/README | S |

## Top 5 para hacer primero

1. **#2 + #1** — Recompilar y copiar la DLL 2027 al bundle, y darle a `civil3d.ps1 -Compilar` las dos versiones (`-Version` para abrir). Sin esto toda prueba en 2027 usa código del 11-20.
2. **#3** — Arreglar la regex de `security_boundary` (falso positivo): suite en verde.
3. **#4** — `Build-Plugin`: compilar a temporal antes de cerrar Civil 3D.
4. **#14 (y #13)** — Tests de mapeo para los fixes del 11-20/11-24 (`pvis`, `subassemblyName`, `target_mapping_set`, `get_section_data`) y un `surface_domain.test.ts` mínimo (`create_from_las`, volúmenes).
5. **#9 + #16** — Subir versión antes del próximo kit, correr `build-kit` entero y reescribir la sección 8 de `investigacion.md` (kit para usuario + camino de desarrollador).
