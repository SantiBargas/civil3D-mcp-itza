# Auditoría de cierre Semana 1 y 2 (2026-11-24)

> **Estado al 11-25:** las tandas A–D están implementadas (registros en [`cambios/`](cambios/)), re-auditadas
> ([`reauditoria/`](reauditoria/)) y probadas en vivo en Civil 3D 2026 ([`pruebas-en-vivo.md`](pruebas-en-vivo.md)).
> Las casillas de abajo quedan como plan original; el detalle de qué se hizo de cada punto está en `cambios/<dominio>.md`.
> Lo que no se hizo: corredores #12, #14, #20, #23; superficies #15, #22; perfiles #6, #7, #29 y parte de #28;
> ensamblajes #12, #16, #27. **11-25:** bugs medios/altos de `reauditoria/` arreglados y probados en vivo
> ([`cambios-2/`](cambios-2/), pruebas al final de `pruebas-en-vivo.md`). Diferido: unificar formatos de unidades
> (`meters3`, `meters^3`, `cubic meters`…: 42 sitios en 16 archivos + schemas TS; riesgo alto, beneficio cosmético).

7 agentes, solo lectura de código (nada probado en vivo; lo marcado «a verificar» en cada informe falta
confirmarlo contra la metadata de la API). 165 hallazgos en los 6 informes de dominio + los de build.

| Informe | Alta | Media | Baja |
|---|---|---|---|
| [superficies.md](superficies.md) | 2 | 13 | 13 |
| [corredores.md](corredores.md) | 2 | 11 | 12 |
| [alineamientos-perfiles.md](alineamientos-perfiles.md) | 7 | 16 | 11 |
| [ensamblajes-secciones.md](ensamblajes-secciones.md) | 4 | 13 | 11 |
| [contrato-ts-cs.md](contrato-ts-cs.md) | 2 | 6 | 11 |
| [respuestas-errores.md](respuestas-errores.md) | 7 | 15 | 9 |
| [build-tests-versiones.md](build-tests-versiones.md) | ver informe | | |

Lo que repiten varios informes (prioridad real): **parámetros descartados en silencio** (superficies, contrato),
**estilo inexistente → cae al primero** (`LookupUtils.GetStyleId`: superficies, perfiles, secciones),
**`sample_elevations` con `interval` ≤ 0 cuelga Civil 3D** (perfiles, respuestas).

## Plan por tandas

Cada tanda = una compilación. Marcar `[x]` y anotar en `CAMBIOS_ITZA.md` al cerrar cada punto.

### Tanda A — solo TS (sin recompilar plugin; `npm run build` + Reconnect)
- [ ] Huella de aprobación calculada sobre los parámetros normalizados con el `inputShape` (contrato #1): corta el «token does not match».
- [ ] Claves desconocidas: advertir y, con flag `strict`, rechazar (`domainRuntime.ts:151`; superficies #1, contrato). Arregla `surface create` con `points` → superficie vacía.
- [ ] `interval`/`maximumSamples` con `.positive()` y tope en todos los muestreos (perfiles #1, respuestas #3).
- [ ] Schemas de `surface get`/`statistics_get`/`comparison_workflow` con `.nullable()` (Grid/volumen) (superficies #2).
- [ ] JSON compacto en las respuestas (`domainRuntime.ts:182`; −30-40 % tokens) (respuestas #1).
- [ ] `quantity_takeoff export_to_csv`: nombres de flags alineados con C# (contrato #2).
- [ ] `profile view_create`: aceptar `bandSetName` como alias de `bandSet` (contrato).
- [ ] `assembly catalog_list`/`catalog_get` leyendo los `.atc` métricos (~125 clases, incluye `Channel`/`Ditch`) (ensamblajes #15).
- [ ] Tests: regex de `security_boundary` (falso positivo `LasReader.cs:40`), test de contrato TS↔C# por parámetros, tests de los fixes 11-20/11-24 y `surface_domain.test.ts` mínimo (build #3, #13, #14).

### Tanda B — plugin, robustez (una recompilación)
- [ ] `GetStyleId`/label set/band set inexistente → error con «Disponibles: …» (no el primero).
- [ ] Converter global de `double` (6 decimales, NaN/∞ → null) y excepciones genéricas con tipo + mensaje (`PluginRuntime.cs:155`) (respuestas #12, #2).
- [ ] `sample_elevations`: validar `interval` > 0 y tope también en C# (`ProfileCommands.cs:102`).
- [ ] `check_k_values`: pendientes en % (hoy K ×100) y K mínimos configurables (DNV) (perfiles #2-3).
- [ ] `delete_pvi`/`add_curve`: tolerancia de estación, error si no hay PVI ahí (perfiles #4-5).
- [ ] `extract_contours`: curvas maestras duplicadas + parámetro `layer` (superficies #3).
- [ ] Corredor: `targetSurface` en `region_edit`, validación de regiones (rango, solapes); `target_mapping_set` con polilínea/feature line, tipo de objetivo y perfil ambiguo (corredores #2-7).
- [ ] `section view_create`: offsets simétricos (±20 m) (ensamblajes #2).
- [ ] `standards style_get`: resumen útil en vez de `GetReadableScalarProperties` (y borrar ese helper).
- [ ] Nombres duplicados al crear superficies (superficies #7).

### Tanda C — build y versiones
- [ ] `civil3d.ps1`: parámetro `-Version 2026|2027`; `-Compilar` compila y copia las dos DLL (hoy la de 2027 en el bundle es del 11-20) y compila a temporal **antes** de cerrar Civil 3D (build #1, #2, #4).
- [ ] Subir versión, correr `build-kit.ps1` entero y reescribir la sección 8 de `investigacion.md` (build #9, #16).

### Tanda D — funcionalidad (más grande; priorizar con Joaco)
- [ ] Superficies del corredor con bordes + líneas de rotura + voladizo (volúmenes confiables en curvas) (corredores #1).
- [ ] `corridor style_set` (estilo + code set style) → destraba Semana 4 (corredores #8).
- [ ] `create_layout` con curva vertical por PVI (L o K) y PVIs en `profile get` (perfiles #25-26).
- [ ] Eje con radios por PI (perfiles #8); bandas de la guitarra (#30).
- [ ] Material lists / volúmenes por sección (caso de Joaco: canal + excavación) (ensamblajes #17).
- [ ] Rebuild opcional/diferido en escrituras de corredor (evita timeouts en corredores largos) (corredores #11).
- [ ] Export de feature lines y `baseline_add` (bocacalles) (corredores #9-10).
- [ ] Superficies: breaklines/límites desde entidades, superficie de volumen persistente (superficies #11-14).
