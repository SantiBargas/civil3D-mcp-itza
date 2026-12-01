# Re-auditoría 2026-11-25 — build, tests, versiones y scripts

Solo lectura: no se corrió `civil3d.ps1` ni `build-kit.ps1`, ni se tocó el bundle (solo se leyeron fechas y versiones).
Corridas: `npx vitest run` 48 archivos / **556/556**; `npx tsc --noEmit` OK; `node scripts/generate-tool-docs.mjs --check` (solo
lee) → **stale**. Se corrió una copia del contrato TS↔C# en scratch para listar las acciones que no envían nada.

## 1. Verificación de los hallazgos de ayer

| # | Estado | Evidencia hoy |
|---|---|---|
| 1 | Hecho | `civil3d.ps1`: tabla por versión, `-Version`/`-Versiones`, compila las dos |
| 2 | Hecho | Bundle `Contents\2026` y `\2027` = 11-25 11:10, 897 536 B, FileVersion 1.2.2.0; `runtimeconfig` 2027 = `net10.0` |
| 3 | Hecho | Regex con `(?![^;]*FileAccess\.Read\s*,)`; no excluye `ReadWrite`. Ver #N8 |
| 4 | Hecho | Compila antes de cerrar; si falla, `throw` sin cerrar |
| 5 | Hecho | Filtra por carpeta de AutoCAD y cuenta los cerrados. **Falta probar el cierre forzado en vivo** (2-3 veces) |
| 6 | Parcial | `civil3d.ps1` CRLF + BOM OK. `build-kit.ps1` sigue **LF sin BOM** (solo ASCII, así que PS 5.1 no se rompe) |
| 7 | Hecho | `New-Item -ItemType Directory -Force` antes de copiar |
| 8 | Hecho, con hueco | Verifica dueño del 8080, pero si `Get-NetTCPConnection` no devuelve nada lo da por bueno (ver #N4) |
| 9 | Parcial | Versión 1.2.2 en `package.json`/props/manifest. **El kit 1.2.2 nunca se completó**: `dist\kit\civil3D-mcp-itza-kit-1.2.2\` (11-25 10:52) tiene solo carpetas vacías y quedó `dist\kit\plugin-build\2026` vacío → la corrida de hoy falló en el `dotnet build` 2026 |
| 10 | Hecho | `obj-net10\` ya no existe; DEPLOYMENT usa `obj-2027` |
| 11 | Hecho | `Invoke-Native`, `LEEME.txt`, un solo `npm run package:claude` |
| 12 | Pendiente | `build-with-vs-msbuild.ps1` y `package-deliverables.ps1` siguen ahí |
| 13 | Parcial | `surface_domain.test.ts` (11 tests: `create_from_las`, volúmenes, breaklines, `build_options_set`, `style_set`). Sin test propio: `label_add`, `add_point_group`, `analysis_generate` y las nuevas `boundary_list`, `boundary_remove`, `paste_surface`, `raise_lower`, `rename`, `add_contours` |
| 14 | Mayormente hecho | Hay mapeo para `pvis`, `subassemblyName`, `target_mapping_set`, `get_section_data`, `create_from_surface`, `rebuild`. Sin test: corredor `compute_volumes` |
| 15 | Hecho | `tests/ts_cs_contract.test.ts` (ver §3) |
| 16 | Hecho | Sección 8 reescrita (kit + desarrollador). Detalles en §5 |
| 17 | Hecho | CAMBIOS corregido; DEPLOYMENT:222-236 habla de `civil3d.ps1` para las dos versiones |
| 18 | Pendiente | `"test": "vitest run"` sin cambios; lo de la `c:` minúscula sigue documentado solo en CLAUDE.md y en la sección 8 B.6 |

## 2. Problemas nuevos

| # | Severidad | Archivo:línea | Qué pasa | Arreglo | Esfuerzo |
|---|---|---|---|---|---|
| N1 | Media | `docs/tools.generated.md:3` + CI `ci.yml` | `--check` falla: dice 1.2.1 y 206 entradas; lo generado hoy da 1.2.2 y **202** (36 líneas distintas: salen los alias `add_spiral`, `get_station_offset`, `widen_transition`, `set_grade` y `watershed_add`, que se sacaron a propósito; entran unas 58 acciones nuevas). El CI de ubuntu queda en rojo | Ver §4 | S |
| N2 | Baja | `docs/tools.generated.md` (git `i/lf w/crlf`) | El generador escribe y compara con `\n`; en Windows la copia de trabajo está en CRLF → `--check` **siempre** falla en local aunque el archivo esté al día (en el CI no) | `.gitattributes`: `docs/tools.generated.md text eol=lf`, o normalizar `\r\n` en el `--check` | S |
| N3 | Baja | `scripts/civil3d.ps1:146-152` | `-Compilar` copia DLL, deps y runtimeconfig pero **no** `PackageContents.xml`: el bundle instalado sigue con `AppVersion="1.2.1"` (fecha 11-20) y la DLL dice 1.2.2. Si cambia el manifiesto (componentes, series), el bundle de desarrollo no se entera | Copiar también `packaging\civil3d-bundle\PackageContents.xml` reemplazando `__VERSION__`, igual que `build-kit.ps1:52-54` | S |
| N4 | Baja | `scripts/civil3d.ps1:84-85` | `$duenos.Count -eq 0` cuenta como «es nuestro»: si `Get-NetTCPConnection` falla o no ve el listener (p. ej. 8080 en IPv6 o un servicio de otro usuario), vuelve el falso listo del #8 | Si no hay dueño visible, devolver `false` y seguir esperando (o escribir un aviso) | S |
| N5 | Baja | `scripts/civil3d.ps1:137,143` | `dotnet` y `npm` corren con `$ErrorActionPreference="Stop"` sin el `Invoke-Native` de `build-kit`: en PS 5.1 con la salida redirigida, un `npm warn` o un aviso de `dotnet` por stderr puede cortar el script (es justo lo que se arregló en build-kit). Hoy anduvo, pero depende de cómo se lo llame | Reusar `Invoke-Native` (copiar la función) para `dotnet` y `npm` | S |
| N6 | Baja | `scripts/civil3d.ps1:16` | Con `powershell -File ... -Versiones 2026,2027` el valor llega como **una** cadena `"2026,2027"` y `ValidateSet` lo rechaza (limitación de `-File`). Desde una sesión de PS (`& .\scripts\civil3d.ps1`) anda bien | Documentarlo en el encabezado, o aceptar `[string]` y hacer `-split ','` | S |
| N7 | Baja | `Civil3D-MCP-Plugin/Civil3DMcpPlugin.csproj:20`, `.github/workflows/civil3d-plugin-ci.yml` | El error de refs dice «Civil 3D 2026 managed references…» también al compilar 2027; el CI del plugin solo compila net8 | Texto genérico con `$(PluginTfm)`; si hay runner 2027, un segundo paso con `-p:PluginTfm=net10.0-windows` | S |
| N8 | Baja | `tests/security_boundary.test.ts:9` | El patrón de «escritura directa» no ve `File.WriteAllBytes`, `File.AppendAllText`, `File.Create`, `File.OpenWrite`; `FileStream(..., FileAccess.Read)` con `Read` como último argumento sigue dando falso positivo | Agregar esas APIs al patrón; aceptar `FileAccess\.Read\b(?!Write)` | S |
| N9 | Media | `tests/ts_cs_contract.test.ts:208-236,321-323` | Se guarda `required` (`GetRequired*`) pero **no se usa**: «C# lo lee y TS no lo manda» mezcla parámetros opcionales (falta de exposición) con obligatorios (bug seguro, la llamada falla siempre). Por eso hay 13 entradas `read-not-sent` en `KNOWN_GAPS` sin distinguir | Separar `required-not-sent` (sin lista de excepciones, falla siempre) de `optional-not-sent` | S |
| N10 | Media | `tests/ts_cs_contract.test.ts:286,336` | Con argumentos de muestra, **7 de 318 acciones no envían nada** y no se chequean: `assembly.create_subassembly` (la más tocada esta semana), `quantity_takeoff.export_to_csv` (la muestra pone todos los booleanos en `true` y el rechazo a propósito de `includeCorridorVolumes` corta antes), `standards.lookup`, `assembly.catalog_list/catalog_get`, `docs.list_tool_capabilities`, `docs.orchestrate` (estas cinco son locales, está bien). El umbral `>150` lo tapa | Lista explícita `LOCAL_ACTIONS` y que falle cualquier otra acción que no envíe nada; muestras a mano para `create_subassembly` y `export_to_csv` | S |
| N11 | Baja | `tests/ts_cs_contract.test.ts:78-83` | 6 entradas «TODO 2026-11-24: in progress by the domain agents» (`pipe.automate_profile_view`: `offset`, `bandProfiles`, `elevationMin/Max`, `stationStart/End`). Ya terminaron todas las tandas: o es un hueco real o hay que sacarlas | Decidir: exponer esos parámetros en `automate_profile_view` o dejarlos como gap con motivo real | S |
| N12 | Baja | `tests/ts_cs_contract.test.ts:112-147` | La muestra toma siempre la primera opción de cada enum/unión: solo se recorre una rama por acción (p. ej. un `mode`). Claves que se mandan solo en otras ramas no se chequean | Para las acciones con enum de modo, recorrer cada opción (es barato: ya son 2 s) | M |
| N13 | Baja | `docs/DEPLOYMENT.md:157,385` | Ejemplos con `"version": "1.2.1"`, `"pluginVersion": "1.2.1.0"` y `"name": "civil3d-mcp"` (el paquete se llama `civil3d-mcp-itza`) | Poner 1.2.2 y el nombre real, o un marcador `<versión>` para que no vuelva a quedar viejo | S |
| N14 | Baja | `proyecto/investigacion.md:442-445` (B.5) | Para armar un kit no menciona `npm run docs:generate` después de subir la versión: el CI falla (justo lo que pasó con N1). Tampoco que existe `npm run kit` | Agregar «`npm run docs:generate`» al paso 5 | S |

## 3. Calidad de los tests nuevos

- **`ts_cs_contract.test.ts`: tiene sentido y es el test más valioso de la tanda.** No es eco del mock: ejecuta las 318 acciones
  con un mock que solo registra, extrae qué claves llegan a `sendCommand` y las cruza con lo que el handler C# lee de verdad
  (`PluginRuntime.Get*`, `parameters["x"]`, `TryGetPropertyValue`, siguiendo helpers que reciben el `JsonObject`). Además
  controla que cada clave del schema llegue por la tool canónica (`resolveAction`) y que las formas canónicas no tengan
  `default` (romperían la huella de aprobación). El test «no stale entries» obliga a limpiar `KNOWN_GAPS`. Límites: N9–N12; no
  compara tipos (string vs número) ni nombres de C# fuera de la clase del handler sin prefijo.
- **Tests de mapeo por dominio** (`surface_domain`, `alignment_profile_params`, `assembly_section_domain`, `corridor_editing`,
  `corridor_create`, `quantity_takeoff_export`): prueban algo real del lado TS —el objeto exacto que va a `sendCommand`
  (normalización de alias, defaults, claves que se dejan de mandar) y los rechazos del schema (~70 casos)—. Llaman a
  `actions[x].execute` directo, sin pasar por la tool pública ni por la aprobación; eso lo cubren `ts_cs_contract` y
  `domain_manifest`. No dicen nada del lado C#: «verde» acá no prueba que el plugin haga lo correcto (eso solo se ve en vivo).
- `parameter_normalization` y `subassembly_catalog`: unitarios de funciones puras; correctos y útiles.
- **Acciones nuevas sin test de mapeo** (sí las cubre el contrato por nombres de clave): `grading.criteria_create`,
  `grading.criteria_set_create`, `parcel.create_site`, `section.sample_line_group_delete`, y en superficie `add_contours`,
  `boundary_list`, `boundary_remove`, `paste_surface`, `raise_lower`, `rename`, `label_add`, `add_point_group`,
  `analysis_generate`. Prioridad: `rename` (chequeo de duplicado) y `boundary_remove` (por nombre o índice), que tienen lógica
  propia.

## 4. `npm run docs:generate` (pendiente, no se corrió)

1. Correr `npm run docs:generate` al final (hace `npm run build` → `prebuild` borra `build\` mientras el MCP corre desde ahí;
   después hacer `/mcp` → Reconnect por las dudas).
2. Resultado esperado: encabezado 1.2.2, «Catalog entries: 202», 29 dominios, sin los alias sacados a propósito.
3. Commitear `docs/tools.generated.md` (el CI corre `generate-tool-docs.mjs --check`).
4. Para que `--check` también sirva en Windows: N2. Si no, tras el próximo checkout local vuelve a dar «stale» aunque esté bien.

## 5. Sección 8 de `investigacion.md` y `DEPLOYMENT.md` vs. realidad

- Coinciden con la realidad: dos DLL (net8 R25.1 / net10 R26.0), un bundle con `Contents\<año>`, puerto 8080 compartido,
  refs (6 DLL en 3 carpetas; `C_References\` y `C_References\2027\` existen con las 6), `claude-bootstrap-and-run.ps1`,
  `.mcp.json` y `.claude/settings.json` versionados, Node `>=18.17`, tabla de `civil3d.ps1` (coincide con el script).
- Discrepancias: N13 (ejemplos 1.2.1 y nombre del paquete), N14 (falta `docs:generate`), y A.1 / B.5 prometen un kit 1.2.2
  que todavía no existe (#9). La afirmación «agrega el bundle a `TRUSTEDPATHS`» vale solo si el perfil ya existe en el
  registro (Civil 3D abierto alguna vez); en una máquina nueva aparece el aviso la primera vez.

## Orden sugerido

1. **N1 + N14**: `docs:generate` y agregarlo al paso de versión. 2. **#9**: correr `build-kit` completo con el plugin que
ya compila y verificar el zip. 3. **N10 + N9**: endurecer el contrato (acciones mudas y obligatorios). 4. **N3**: copiar el
manifiesto en `-Compilar`. 5. Probar en vivo el cierre forzado y `-Abrir -Version 2027` (#5).
