# Arreglos de la re-auditoría — núcleo TS, contrato y docs (2026-11-25)

Base: [`../reauditoria/contrato-ts-cs.md`](../reauditoria/contrato-ts-cs.md),
[`../reauditoria/build-tests-versiones.md`](../reauditoria/build-tests-versiones.md) y
[`../reauditoria/alineamientos-perfiles.md`](../reauditoria/alineamientos-perfiles.md). Pruebas en vivo en
[`../pruebas-en-vivo.md`](../pruebas-en-vivo.md) (sección «Re-auditoría»).

| Hallazgo | Arreglo | Archivo | En vivo |
|---|---|---|---|
| Contrato #1 (alta): `create_3dpolyline` pierde la Z | `z.union([Point3DSchema, Point2DSchema])`: el SDK probaba primero el 2D y borraba la `z`. Busqué el patrón en todo `src/`: era el único caso (`surfaceDomain` ya estaba bien, `planProduction` es solo 2D) | `geometryDomain.ts` | ✅ crea (antes «points.0.z Required») |
| Contrato #2 (media): `CIVIL3D_STRICT_PARAMS` rompe ~193 rutas de orchestrate | `pickArgsForTool(toolName, args)` en `toolManifest.ts` deja solo las claves que acepta la acción (`validKeysForAction` + `action` si está en el shape + `approvalToken`/`idempotencyKey`). Se aplica a las rutas por pedido en lenguaje natural y a los parámetros derivados del modo directo (los `toolParameters` explícitos no se tocan) | `toolManifest.ts`, `civil3d_orchestrate.ts` | ✅ `list alignments` con `surfaceName` de más |
| Contrato #3 (baja): orchestrate agrega `action` a tools sin `action` | Cubierto por el mismo filtro | ídem | — |
| Contrato #4 (baja): modo directo mezcla lo extraído del texto | Si vienen `toolParameters`, no se mezcla lo extraído de `request` (es lo que firmó la aprobación) | `civil3d_orchestrate.ts` | — |
| Superficies N1 (media): `workflow grading_surface_volume` acepta métodos que no usa | `method` = `z.literal("tin_volume")`; se exponen `cutFactor`/`fillFactor` (cierra 2 `KNOWN_GAPS`) | `workflowDomain.ts` | ✅ `prismoidal` rechazado por el schema; `cutFactor 1.2` aplicado |
| Superficies N7 (baja): `rename` marcado como reintentable | `safeForRetry: false` | `surfaceDomain.ts` | — |
| Build N9 (media): el contrato mezcla obligatorios y opcionales | `required-not-sent` (sin excepciones: la llamada fallaría siempre) separado de `optional-not-sent` (con `KNOWN_GAPS`). Hoy no hay ningún obligatorio sin enviar. Se reemplazaron los motivos «TODO … in progress» de `pipe.automate_profile_view` por el real | `tests/ts_cs_contract.test.ts` | — |
| Alineamientos #11 / contrato §5: tests muertos | `tests/alignment_editing.test.ts` reescrito contra los schemas reales del dominio (antes copiaba zod a mano y probaba `add_spiral`, `get_station_offset`, `widen_transition`) + test de que las 4 acciones sacadas no vuelven | `tests/alignment_editing.test.ts` | — |
| Build N1 (media): `docs/tools.generated.md` viejo, CI en rojo | `npm run docs:generate` (1.2.2, 202 entradas, 29 dominios). Limpié a mano `docs/tools.md` (secciones `set_grade`/`add_spiral`) y `README.md` (5 filas y conteos) | docs | — |

Tests nuevos: `tests/audit_fixes_2026_11_25.test.ts` (filtro de orchestrate, Z por el shape canónico, método del workflow).
Se actualizaron `orchestrate_execution` (ya no se espera `networkName`, que la tool no acepta), `corridor_create` y
`corridor_editing` (payloads con `rebuild` y `replaceBoundary`).

**Resultado:** `tsc` limpio; vitest 49 archivos / 543 tests, también con `CIVIL3D_STRICT_PARAMS=true` (bajó de 556
porque `alignment_editing` tenía tests de schemas copiados que no probaban nada).

**No hecho (bajo):** alias con claves faltantes (contrato #6, `civil3d_label` por orchestrate), `KNOWN_GAPS` de 1 línea
(#15, #16, #17, `layer`), acciones mudas del contrato (build N10), `.gitattributes` para `tools.generated.md` (build N2).
