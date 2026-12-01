# Contexto ITZA — por qué este repo está acá

Este repo **no es un proyecto propio de ITZA construido desde cero** — es un **fork/clon de
[Sacred-G/Civil3D-mcp](https://github.com/Sacred-G/Civil3D-mcp)**, un servidor MCP open source
(MIT) que conecta clientes de IA (Claude, Cursor, Cline) a una sesión real y abierta de Civil 3D
vía un plugin C# + un servidor Node/TypeScript. ITZA lo adoptó como base para su estrategia de
automatización de Civil 3D con IA, en vez de pagar la alternativa comercial (HMK CAD Pilot,
$99/año) o construir algo propio desde cero.

## Documentación ITZA — todo vive en `proyecto/`

Desde el 11-05 toda la investigación, decisiones, pruebas y tareas viven en este repo (antes
estaban en `app-itza2026/docs/itza360-agentica/`). `docs/` es del upstream: no mezclar.

- [`proyecto/tareas.md`](proyecto/tareas.md) — **estado actual y «Qué hacer ahora»** (leer primero).
- [`proyecto/investigacion.md`](proyecto/investigacion.md) — doc
  principal: por qué MCP y no computer-use/Dynamo, comparación HMK vs. este fork (sección 9),
  instalación reproducible (sección 8).
- [`proyecto/reuniones/`](proyecto/reuniones/) — reuniones con Joaco. **Regla:** una carpeta por reunión
  `aaaa-mm-dd/` con `TRANSCRIPCION.md` (texto textual) y, si hay, `RESUMEN.md`.
- [`proyecto/informes/`](proyecto/informes/) — informes LaTeX/PDF enviados a Joaco.
- [`proyecto/pruebas/`](proyecto/pruebas/) — datos de prueba: `loteo/` (dibujos en
  `mcpitza-loteo/` y `hmk-loteo/`), `mensura/`, `demo-mcp/`.
- [`CAMBIOS_ITZA.md`](CAMBIOS_ITZA.md) — cambios de código respecto del upstream.

`app-itza2026` (`C:\Users\santi\Documents\GitHub\app-itza2026`) solo conserva un puntero en su
`docs/tareas.md`; no hay que abrirlo para trabajar acá.

## Objetivo de por qué se clonó este repo específicamente (2026-09-21)

1. Se probó primero otra alternativa gratis (hjlrosales/Civil3D_MCP, 35 tools) — funcionaba pero
   necesitó arreglar 4 bugs de código reales a mano para lograr crear una sola red de tuberías. El
   fix se mandó como [PR #1](https://github.com/hjlrosales/Civil3D_MCP/pull/1) al repo original,
   pero se descartó como base para seguir construyendo.
2. Se encontró este repo (Sacred-G) después — **219 operaciones** (34 tools públicas por default,
   cada una agrupando varias acciones), cubre mucho más que el anterior: alineaciones (con
   creación real), superficies, parcelas, puntos COGO, redes de tuberías a gravedad **y a
   presión**, hidrología, QC, producción de planos y **estilos de etiqueta** (el dolor puntual que
   citó Joaco en la reunión "9-15 Itza Multiagentica" — "horas y horas solo en etiquetas").
3. Conectó y creó geometría real (un alineamiento con curva) **a la primera, sin ningún bug** —
   muy distinto a la experiencia con el repo anterior.

## Decisión de estrategia (ITZA, 2026-09-21)

ITZA no va a pagar HMK. Se mantiene este fork (**civil3D-mcp-itza**; se llamó «sacred-g-itza» del 10-07 al 10-13) y se le agrega funcionalidad de a poco, priorizada
por casos de uso reales de ITZA (mensura/plano reglamentario, estilos de etiqueta) — no se intenta
replicar HMK entero de una. No se cuenta con que la comunidad del proyecto original (Sacred-G)
contribuya activamente — se trata como que lo mantiene ITZA, cualquier aporte externo es bonus.

## Instalación real ya hecha en esta máquina (referencia rápida)

- Clonado en `C:\Users\santi\Documents\GitHub\civil3D-mcp-itza` (esta carpeta; se llamaba
  `Civil3D-mcp` hasta el 10-07 y `sacred-g-itza` hasta el 10-13). Remotes: `origin` = [SantiBargas/civil3D-mcp-itza](https://github.com/SantiBargas/civil3D-mcp-itza)
  (privado), `upstream` = Sacred-G (para traer novedades del original).
- `npm install && npm run build` — sin errores.
- Plugin compilado con `dotnet build .\Civil3D-MCP-Plugin\Civil3DMcpPlugin.csproj -c Release`,
  usando una carpeta local `C_References\` armada a mano con 6 DLL de Civil 3D repartidas en 3
  carpetas distintas de la instalación (no se commitea, es local — ver detalle exacto en el doc
  principal, sección 8).
- Se carga solo al abrir Civil 3D desde el bundle de autocarga
  `%APPDATA%\Autodesk\ApplicationPlugins\CivilMcpItza.bundle` (no hace falta `NETLOAD`; ojo: el bundle
  tiene una **copia** de la DLL, que `scripts\civil3d.ps1 -Compilar` actualiza).
- Registrado en Claude Code con `claude mcp add --scope user --transport stdio civil3d-mcp -- ...`
  (scope `user` = config global, disponible en cualquier sesión de Claude Code, no solo acá).

## Kit de instalación

**Cada kit que sale = versión nueva** (`npm version <x.y.z> --no-git-tag-version` + `npm run version:sync`, después
`scripts\build-kit.ps1`) **+ entrada en [`proyecto/kit/VERSIONES.md`](proyecto/kit/VERSIONES.md)** (qué trae, probado en,
a quién se entregó). Nunca rearmar un kit con el mismo número y otro contenido: `build-kit.ps1` frena si ya existe el
zip de esa versión (`-Forzar` solo para un kit que nunca se entregó).

## Registro de cambios ITZA

**Todo cambio respecto del upstream se documenta en [`CAMBIOS_ITZA.md`](CAMBIOS_ITZA.md)** (qué,
por qué, estado de verificación), en el mismo turno en que se hace el cambio. Ese archivo es la
fuente de verdad del estado de fixes y bugs abiertos — no duplicarlo acá.

## Cómo trabajar en este repo

- **Dos mitades:** plugin C# .NET 8 (`Civil3D-MCP-Plugin/`, corre dentro de `acad.exe`, escucha
  JSON-RPC en TCP `localhost:8080`) + servidor MCP Node/TypeScript (`src/`, habla stdio con Claude
  y reenvía al plugin). Una acción nueva necesita las dos: handler C# + ruta en
  `CommandDispatcher.cs`, y acción en `src/tools/domains/<dominio>Domain.ts` (`pluginMethods` +
  `sendCommand` con el mismo nombre de método).
- **Abrir / cerrar / recompilar Civil 3D: lo hace Claude con [`scripts/civil3d.ps1`](scripts/civil3d.ps1)**
  (no pedirle a Santi pasos a mano): `-Abrir [-Dibujo x.dwg]`, `-Cerrar`, `-Compilar [-Ts] [-Abrir]`
  (cierra, compila, copia al bundle, reabre y espera al plugin). Detalle en `CAMBIOS_ITZA.md` 11-16.
- **Servidor TS:** `npm run build`; tests `npx vitest run` (**desde un shell con la ruta `C:\...` en
  mayúscula**; con `c:` minúscula vitest falla en todos los archivos con «reading 'config'»). Después de cambiar `src/`, reconectar
  el MCP en Claude Code (`/mcp` → civil3d-mcp → Reconnect) para que tome el schema nuevo.
- **Probar en dibujo métrico** (`_Autodesk Civil 3D (Metric) NCS.dwt`) — la plantilla por defecto
  es Imperial (pies).
- **Aprobaciones:** acciones `create`/`edit`/destructivas exigen `civil3d_request_approval` antes;
  su objeto `parameters` **debe incluir `action`** y ser idéntico al de la llamada real.
- **Log del plugin:** `%LOCALAPPDATA%\Civil3DMcpPlugin\plugin.log`.
- **Archivos con CRLF** — al editar con scripts, preservar los finales de línea. Ojo: `sed -i` de Git Bash los pasa
  a LF sin avisar; preferir la herramienta Edit o correr `unix2dos -q <archivo>` después. No hay Python en esta máquina.
- **API de Civil 3D:** varias operaciones de creación no existen en la API .NET (ej. parcelas) y
  solo están en COM (`obj.AcadObject` + `dynamic`). Antes de asumir que un método existe,
  verificarlo leyendo la metadata de `C_References\AeccDbMgd.dll` (`System.Reflection.Metadata`),
  no por prueba y error con reflexión. Para COM, la metadata está en
  `C:\Program Files\Autodesk\AutoCAD 2026\C3D\Autodesk.AECC.Interop.*.dll` (ej. `...Land.dll`:
  parcelas, loops, segmentos). En PowerShell 5.1 no se puede (falta `System.Reflection.Metadata`):
  usar un proyecto de consola chico con `dotnet run` en una carpeta temporal.
- **Contexto de ejecución:** `ReadAsync`/`WriteAsync` corren por `Application.Idle`, no por
  `ExecuteInCommandContextAsync` (los armados diferidos de Civil 3D dejaban el contexto de comando
  abierto y colgaban todo — ver `CAMBIOS_ITZA.md` 10-13). En ese contexto `Corridor.Rebuild()` no
  arma las TIN de las superficies del corredor: usar `RebuildCorridorAndSurfaces`. Comandos de línea
  (`SendStringToExecute`) → `CivilExecution.RunCommandAsync`, que espera a que terminen. Si una tool
  se cuelga: `dotnet-stack report -p <pid de acad>` muestra si hay código del plugin en ejecución.
- **Subensamblajes:** `subassemblyType` = clase .NET completa (`Subassembly.BasicLane`) y parámetros
  por `Key`; ambos están en los `.atc` de `C:\ProgramData\Autodesk\C3D 2026\esp\Tool Catalogs\Road
  Catalog`. Para encadenar, leer los puntos con `civil3d_assembly get` y pasar `attachPointIndex`.
- **Permiso permanente de Santi (11-16): cerrar Civil 3D sin preguntar** (incluso con ventana)
  cuando el plugin esté colgado o haya que recompilar. Antes, si el plugin responde, guardar el
  dibujo con `civil3d_drawing save`; lo no guardado se pierde.
- **Ciclo de recompilación:** guardar el dibujo → `scripts\civil3d.ps1 -Compilar [-Ts] -Abrir -Dibujo
  <dwg>` → si cambió `src/`, pedirle a Santi `/mcp` → Reconnect (lo único manual). Para no perder
  vueltas: compilar antes a una carpeta temporal (`-o <scratch>`) con Civil 3D abierto para detectar
  errores de C#, y juntar varios cambios por compilación.
- **Probar fixes sin tocar los dibujos de la prueba:** `civil3d_drawing new` con la plantilla
  métrica, o `civil3d_drawing save` con `saveAs` a una copia `…-pruebas.dwg` (el dibujo activo pasa
  a ser la copia; borrarla al terminar).
- **Aprobaciones en la práctica:** el token es de un solo uso y queda atado a la huella del dibujo →
  si entre el pedido y la llamada se modificó el dibujo (otra acción), falla con "The active drawing
  changed after approval": pedir un token nuevo justo antes de cada llamada.
- **Trampas de la API encontradas en vivo (11-25):** `SampleLineGroup.GetSectionSources()` con el grupo abierto en
  lectura da un error interno fatal (`eNotOpenForWrite`) que tumba Civil 3D → `UpgradeOpen()` antes; asignar
  `BoundaryType` a un borde `extents` de superficie de corredor lanza (`IsCorridorExtents` → no tocarlo); las estaciones
  de la API son raw (sin ecuaciones) y `EndingStation` es nominal → rango válido `StartingStation … StartingStation + Length`.
- **Trampas de tools ya conocidas (10-13):** `drawing undo` no deshace operaciones del plugin; en
  `create_subassembly` pasar siempre `attachPointIndex` para cordones (leer los puntos con
  `assembly get`); `region_add` sin `targetSurface` deja la región nueva sin TN en los taludes;
  modificar un ensamblaje ya usado y hacer `rebuild` no siempre actualiza el corredor → borrar y
  recrear el corredor con `corridor create`. Lista completa en Pendientes de `CAMBIOS_ITZA.md`.
- **Claude Desktop es más estricto que Claude Code (11-27):** valida los schemas con JSON Schema 2020-12 y descarta
  la tool entera si hay tuplas de draft-07 → nunca `z.tuple`, usar `XyPointSchema` (`src/tools/xyPoint.ts`); lo
  vigila `tests/tool_schema_compat.test.ts`. Los cambios que afectan al usuario final se prueban también instalando
  el `.mcpb` del kit en Desktop y tirándole prompts (tarea 2 de «Retomar acá» en `proyecto/tareas.md`).
- **HMK CAD Pilot es comercial:** se documenta su comportamiento y se reimplementa; nunca copiar ni
  descompilar sus DLLs.

## Tareas / ClickUp

Las tareas se escriben en [`proyecto/tareas.md`](proyecto/tareas.md). En ClickUp no tiene lista
propia — se trackea bajo la lista de `app-itza2026` (convención de ITZA: cada repo sincroniza solo contra su lista
correspondiente; esto es un sub-tema de la de `app-itza2026`, no un repo independiente). Workspace
ClickUp `90171542241`, lista **"ITZA App"** (dentro del space "ITZA Dev"):

- [Investigar "Agéntica": IA conectada a Civil 3D/Revit vía Dynamo/MCP](https://app.clickup.com/t/86e39meu0)
  — la tarea madre de toda esta investigación.
- [Definir casos de uso concretos para Agéntica](https://app.clickup.com/t/86e39meu9) — para el
  caso de uso de mensura (generar plano reglamentario) y el de estilos de etiqueta, ninguno
  probado todavía a fondo.

## Próximos pasos

- **Qué hacer en la próxima sesión:** «Qué hacer ahora» de
  [`proyecto/tareas.md`](proyecto/tareas.md) (y el último punto de la sección 7 del doc
  principal). A 10-13: **etapas 1–6 del loteo hechas** (3 = obra lineal de la Calle 3; 4 = red
  pluvial con `civil3d_pipe`; 5 = alumbrado y arbolado con bloques; 6 = entregables: etiquetas con
  estilos propios + 4 láminas A3 + PDF). Lo que sigue: pulir los pendientes abiertos de la etapa 6
  (al final de `CAMBIOS_ITZA.md`) y el caso real de Joaco. **Tras cada reapertura de Civil 3D,
  `civil3d_drawing info` antes de la primera escritura** (el 10-13 se abrió por error el dwg de HMK), y
  **guardar después de cada paso** (Civil 3D se cerró solo 2 veces en la etapa 6). Datos en
  `proyecto\pruebas\loteo\` (dibujos en `mcpitza-loteo\` y `hmk-loteo\`),
  resultados etapa por etapa en la sección 9 del doc principal (columna sacred-g-itza = este fork, vs. HMK).
- **Pendientes técnicos del fork:** al final de [`CAMBIOS_ITZA.md`](CAMBIOS_ITZA.md).
- El estado vive en `proyecto/tareas.md` y `CAMBIOS_ITZA.md`; acá solo el resumen, para no duplicar.
