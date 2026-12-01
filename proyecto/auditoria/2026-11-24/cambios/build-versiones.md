# Cambios 2026-11-24 — build, versiones y QTO (tanda C + fix A de quantity_takeoff)

Base: [`../build-tests-versiones.md`](../build-tests-versiones.md) (#1, #4–#11, #16, #17) y el
hallazgo #6 de [`../contrato-ts-cs.md`](../contrato-ts-cs.md).

## 1. `scripts/civil3d.ps1`: `-Version` / `-Versiones` (hallazgos #1, #4, #5, #6, #7, #8)

- **Qué:** tabla por versión (2026: `net8.0-windows`, `C_References`, `R25.1\ACAD-9100:40A`, obj
  normal; 2027: `net10.0-windows`, `C_References\2027`, `R26.0\ACAD-A100:40A`, `obj-2027\`) de la
  que salen `acad.exe`, `AecBase.dbx`, plantilla métrica `C3D <año>`, `Contents\<año>` y
  `bin\Release\<tfm>`.
  - `-Version 2026|2027` (default 2026): qué Civil 3D abre `-Abrir` y cierra `-Cerrar`.
    `-Cerrar` sin `-Version` sigue cerrando todo `acad.exe` (comportamiento anterior).
  - `-Versiones` (default `2026,2027`): qué DLL compila e instala `-Compilar`.
  - `-Compilar` **compila primero con Civil 3D abierto** (a `bin\Release\<tfm>`: acad carga la copia
    del bundle, no `bin`); si una compilación falla, no cierra nada. Después `-Ts` (si va), cierra
    solo el Civil 3D de esas versiones, agrega cada `Contents\<año>` a `TRUSTEDPATHS` de su versión,
    crea la carpeta si falta y copia.
  - Cierre: mismo bucle de cierre forzado que re-consulta `Get-Process acad` cada vuelta (tope
    600 s), ahora filtrado por la carpeta de AutoCAD de la versión; cuenta los procesos realmente
    cerrados.
  - Listo al abrir: además del título con `.dwg`, el dueño del puerto 8080 tiene que ser ese
    `acad.exe` (`Get-NetTCPConnection`).
  - Archivo en CRLF con BOM UTF-8.
- **Por qué:** la DLL 2027 del bundle quedó del 11-20 porque `-Compilar` solo conocía 2026, y un
  error de C# cerraba Civil 3D para nada.
- **Uso:**
  - `.\scripts\civil3d.ps1 -Compilar -Ts -Abrir`: compila 2026 y 2027, instala las dos y abre 2026.
  - `.\scripts\civil3d.ps1 -Compilar -Versiones 2027 -Abrir -Version 2027 -Dibujo x.dwg`
  - `.\scripts\civil3d.ps1 -Cerrar -Version 2027`
- **Verificación:** `Parser.ParseFile` sin errores; el filtro de procesos se probó aislado (sin
  procesos `acad` vivos). **No se ejecutó** (Civil 3D en uso por el coordinador). Falta probarlo en
  vivo: `-Compilar` con las dos versiones, el cierre forzado 2-3 veces y `-Abrir -Version 2027`.

## 2. `scripts/build-kit.ps1` (#9, #10, #11)

- `Invoke-Native`: corre `dotnet`/`npm` con `ErrorActionPreference=Continue` y juzga solo por
  `$LASTEXITCODE` → ya se puede correr desde PowerShell 5.1 (antes el `npm warn` cortaba el script).
- Ya no borra `dist\kit` entero: solo la carpeta/zip de **esta** versión y `plugin-build`; los kits
  de versiones anteriores quedan.
- Un solo `npm run package:claude` (ya incluye `npm run build`; antes compilaba dos veces).
- Agrega `LEEME.txt` al kit (copiar el bundle, «Cargar siempre»/`TRUSTEDPATHS`, instalar `.mcpb`,
  `civil3d_health`, un Civil 3D a la vez por el puerto 8080).
- Borrada la carpeta huérfana `obj-net10\` (ignorada por git); `docs/DEPLOYMENT.md` usa ahora
  `../obj-2027/`, igual que los scripts.
- **Verificación:** parsea OK. Corrida el 11-24 desde PowerShell 5.1: el manejo de errores funcionó
  (cortó con «dotnet build failed for Civil 3D 2026.»), pero la compilación falló por
  `SurfaceCommands.cs(248)` `FindSurfaceForWrite` (edición en curso de otro agente). **Falta correr
  el kit entero** cuando el plugin compile; quedó una carpeta parcial `dist\kit\civil3D-mcp-itza-kit-1.2.2\`
  (ignorada, la próxima corrida la reemplaza).

## 3. Versión 1.2.1 → 1.2.2 (#9)

- `npm version 1.2.2 --no-git-tag-version` + `npm run version:sync`: `package.json`,
  `package-lock.json`, `Civil3D-MCP-Plugin/GeneratedVersion.props` (1.2.2.0),
  `packaging/claude-desktop/manifest.json`. `npm run version:check` OK.
- `tests/http_bridge.test.ts` tenía `"1.2.1"` fijo: ahora lee la versión de `package.json`.
- **Pendiente (coordinador, al final de todas las tandas):** `npm run docs:generate`
  (`docs/tools.generated.md` dice 1.2.1 y el CI lo chequea con `--check`; también cambia por los
  schemas nuevos de QTO y de otros agentes). La DLL instalada sigue siendo la vieja hasta el próximo
  `civil3d.ps1 -Compilar`.

## 4. Documentación (#16, #17)

- `proyecto/investigacion.md` sección 8 reescrita: A = kit para usuario (bundle, «Cargar siempre»,
  `.mcpb`, `civil3d_health`); B = desarrollador (clonar `SantiBargas/civil3D-mcp-itza`, refs 2026 y
  2027, tabla de `civil3d.ps1`, `claude mcp add`, permisos, armar kit, tests). Remite a
  `docs/DEPLOYMENT.md`.
- `CAMBIOS_ITZA.md`: solo la frase «revisar `docs/DEPLOYMENT.md` (sigue diciendo 2026)» → ya está al día.
- `docs/DEPLOYMENT.md`: `obj-2027`, salida `bin\Release\<tfm>`, `civil3d.ps1 -Compilar` para las
  dos versiones y `TRUSTEDPATHS` por versión.

## 5. `quantity_takeoff export_to_csv` (contrato #6)

- **Qué:** TS mandaba `includeAlignmentLengths`/`includeSurfaceVolumes`/`includeCorridorVolumes`/
  `includePressureNetworks`/`corridorName`/`baseSurface`/`comparisonSurface`; `QtyExportToCsvAsync`
  lee `includeAlignments` (default true), `includeSurfaces`, `includePipeNetworks`,
  `includeParcelAreas`, `includePointGroups`, `filterNames`. Arreglado solo en TS (sin recompilar):
  `buildQtyExportToCsvPayload` en `src/tools/domains/quantityTakeoffDomain.ts` mapea
  `includeAlignmentLengths→includeAlignments`, `includeSurfaceVolumes→includeSurfaces` y pasa
  `includePipeNetworks`/`includeParcelAreas`.
  - Nuevos en el schema (canónico, acción y alias `civil3d_qty_export_to_csv`): `includePointGroups`
    y `filterNames`, que C# ya leía.
  - Sin ninguna bandera de sección se mantiene el default del plugin (solo alineaciones); con alguna,
    alineaciones solo si se piden.
  - `includeCorridorVolumes`/`includePressureNetworks: true` → error explícito (C# no tiene esas
    secciones; usar `surface_volume` / `pressure_network_lengths`). `corridorName`/`baseSurface`/
    `comparisonSurface` ya no se envían.
  - Ojo: la sección «surfaces» de C# exporta cotas mín/máx y cantidad de puntos, **no volúmenes**,
    aunque el parámetro TS se llame `includeSurfaceVolumes`.
- **Test:** `tests/quantity_takeoff_export.test.ts` (5 casos: mapeo exacto a `sendCommand`, default,
  no agrega alineaciones si se pide otra sección, no envía claves que C# ignora, rechazo de
  volúmenes de corredor/redes a presión).
- **Verificación:** test OK; `npx tsc --noEmit` OK. Suite completa al 11-24: los fallos que quedaron
  eran de archivos que estaban editando otros agentes (`corridor_create`, `manifest_dispatcher_parity`,
  `reflection_boundary`); `ts_cs_contract` pasó en la corrida siguiente. Sin probar en vivo.
