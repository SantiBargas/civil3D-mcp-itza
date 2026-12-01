# Cambios 2026-11-24/25 — Alineamientos y perfiles

Base: [`../alineamientos-perfiles.md`](../alineamientos-perfiles.md) + contrato #2/#4/#11 + respuestas #3/#6/#11/#20/#26.
Hay que **recompilar el plugin** y hacer `npm run build` + `/mcp` → Reconnect. Las firmas de la API se leyeron de la metadata de
`C_References\AeccDbMgd.dll` (proyecto de consola en scratch), no se adivinaron.

**Verificación (sin Civil 3D):** el plugin compila a scratch con 0 errores y sin warnings en mis archivos (`--no-incremental`).
`npx tsc --noEmit` pasa limpio y `npx vitest run` da 48 archivos y 556 tests OK. Agregué `tests/alignment_profile_params.test.ts`
(17 casos de mapeo, incluido `pvis`). Ajusté `tests/domain_manifest.test.ts` (ya no se espera `widen_transition`) y saqué 17
entradas ya resueltas de `KNOWN_GAPS` en `tests/ts_cs_contract.test.ts`. **Nada de esto se probó en vivo.**

**Incidente:** al sacar esas entradas de `tests/ts_cs_contract.test.ts` vacié el archivo por error: estaba en LF y lo partí por
CRLF. El archivo no está en git. Lo reconstruí reproduciendo en orden, desde los transcripts de los agentes, el Write original
del agente núcleo TS y las 5 ediciones posteriores (núcleo ×2, corredores, secciones, superficies). Después saqué mis 17
entradas. Los 6 tests del archivo pasan y quedó en CRLF. Conviene que alguien revise el diff de ese archivo.

Archivos: `src/tools/domains/profileDomain.ts`, `src/tools/domains/alignmentDomain.ts`, `Civil3D-MCP-Plugin/ProfileCommands.cs`,
`ProfileEditCommands.cs`, `AlignmentCommands.cs`, `AlignmentEditCommands.cs`, **nuevo** `AlignmentProfileHelpers.cs`.
`CommandDispatcher.cs` tiene 6 rutas nuevas (`profileEditPvi`, `profileViewList`, `profileViewDelete`,
`alignmentDeleteStationEquation`, `alignmentEdit`, `alignmentSetDesignSpeed`). Otro agente las pisó una vez y las volví a poner.

## Por hallazgo

| # | Estado | Qué se hizo |
|---|---|---|
| 1 | Hecho | `sample_elevations`: `interval` con `.positive()` en TS (acción y canónico). En C#, `interval > 0` y tope de 2000 muestras, con error que dice el intervalo mínimo a usar. |
| 2 | Hecho | `check_k_values`: lee las curvas tipadas (`ProfileParabolaSymmetric/Asymmetric/Circular`). Calcula A = \|gOut − gIn\| × 100 y K = L / A%. Devuelve las pendientes en %, `minimumLength` y `kDefinition`. |
| 3 | Hecho (a verificar) | `kCrestMin`/`kSagMin` son parámetros y `designSpeed` pasa a ser opcional si vienen los dos. La tabla por defecto se reemplazó por AASHTO 2011 métrica de parada (p. ej. 80 km/h: cresta 26, cóncava 30). La respuesta lo marca en `defaultTable`: **no es DNV, a verificar con Joaco**. Con los valores DNV, pasarlos por parámetro o reemplazar la tabla en `BuildDefaultKTable`. |
| 4 | Hecho | `delete_pvi`: `tolerance` (por defecto 0,01). Si no hay PVI dentro de la tolerancia → `OBJECT_NOT_FOUND` con la lista de estaciones de PVI. Devuelve `deletedStation`/`deletedElevation` reales. Solo actúa sobre perfiles layout. |
| 5 | Hecho | `add_curve`: misma tolerancia. Error si el PVI es el primero o el último, si ya tiene curva, o si L/2 no entra (descuenta las medias curvas vecinas e informa el L máximo). Acepta `k` como alternativa a `length`. Se sacó `asymmetric_parabola` del enum porque siempre fallaba. |
| 6 | No (fuera de alcance) | Lo hace el agente núcleo plugin en `LookupUtils.GetStyleId`. |
| 7 | No | También está en `LookupUtils` (el fallback cuando no se pasa nombre). Queda para el agente núcleo. |
| 8 | Hecho | `create`: `points[i].radius` y `spiralIn/spiralOut` (largo, clotoide) en los PI interiores. Con algún radio se crea un eje vacío: `AddFixedLine` por tramo, luego `AddFreeCurve(…, Radius, …, Compound)` o `AddFreeSCS(…, Length, R, …, Clothoid)`. Antes de abrir la transacción se valida T = R·tan(Δ/2) + Ls/2 contra el largo de cada tangente y se informan el PI y el espacio que hay. Sin radios se mantiene el comportamiento anterior (radio por defecto). |
| 9 | Hecho | `create` con `polylineHandle` (no borra la polilínea; `addCurvesBetweenTangents` opcional, por defecto false). |
| 10 | Hecho | `offset_create`: llamada tipada `CreateOffsetAlignment(name, parentId, offset, styleId[, start, end])`; `startStation`/`endStation` opcionales; `layer` y `labelSet` se aplican después. Signo: negativo = izquierda (**a verificar en vivo**). |
| 11 | Hecho | Se sacaron del enum `add_spiral`, `widen_transition` (alineamiento) y `set_grade` (perfil), con sus tools sueltas. `set_grade` se reemplaza por `edit_pvi`. Los handlers C# quedan pero no se llegan a llamar. |
| 12 | Hecho | Se borró el código muerto de alignment `add_curve` (y del canónico `passThroughX/Y`, `radius`, `spiralType`, …). |
| 13 | Hecho | `set_station_equation`: `direction` (`increasing` por defecto). Ya no se deduce comparando adelante con atrás. Valida que la estación cruda esté en rango y nueva acción `delete_station_equation`. |
| 14 | Hecho | `get.dependentCorridors` recorre los baselines (`Baseline.AlignmentId`). |
| 15 | Hecho | `get` lee las entidades tipadas por subentidades: inicio/fin, largo y `entityType` con el nombre real del enum (`SpiralCurveSpiral`…). `type` suma `spiral_curve`. |
| 16 | Hecho | Por entidad: `start/end {x,y}`, `bearing` (rectas), `radius`, `deltaDegrees`, `direction` izq/der, `center`, `piStation`, `pi`, `spiralLengths`. |
| 17 | Hecho (parcial) | Acción `edit` (`newName`, `style`, `labelSet`, `layer`, `startStation` = `ReferencePointStation`), `delete_station_equation`; `get` devuelve `stationEquations`. Sin invertir sentido. |
| 18 | Hecho | `set_design_speed` (`designSpeeds: [{station, speed}]`, `replace`); `get` devuelve `designSpeeds`. |
| 19 | Hecho | `delete` de alineamiento y de perfil: error si lo usa un corredor (baseline), salvo `force: true`. |
| 20 | Hecho | Rango de estación en `station_to_point`, `sample_stations`, `get_elevation`, `add_pvi`, `edit_pvi` y `offset_create` → `INVALID_INPUT` con el rango. `add_pvi` además rechaza PVI duplicado y perfiles que no son layout. `point_to_station` no se tocó. |
| 21 | Hecho | Tipo de perfil por enum (`EG`→surface, `FG`→layout, `CorridorFeature`, `File`, `OffsetProfile`, `CurbReturnProfile`). |
| 22 | Hecho | Tipo de entidad por enum `ProfileEntityType` (`Circular` → `circular_curve`). |
| 23 | Hecho | `list.style` real. |
| 24 | Hecho | `type` fuera del schema de `create`. |
| 25 | Hecho | `create_layout`: `pvis[i].curveLength` o `pvis[i].k` (parábola simétrica). Las curvas se agregan después de todos los PVIs, en la misma transacción. Antes de abrirla se valida: estaciones estrictamente crecientes, sin curva en el primer ni el último PVI, L/2 menor o igual a la distancia a los vecinos, y no pasar L y K juntos. `pvis` sin curvas funciona igual que antes. |
| 26 | Hecho | `get` devuelve `pvis[]`: estación, cota, `gradeInPercent`/`gradeOutPercent`, `curveLength`, `k`, `curveType`. `create_layout` y `edit_pvi` también los devuelven. |
| 27 | Hecho | Nueva acción `edit_pvi {station, tolerance?, newStation?, elevation?, curveLength?, k?}`. `newStation` tiene que quedar entre los PVIs vecinos. No permite borrar la curva. |
| 28 | Parcial | Perfil: `gradeUnits: "fraction"` en `get`/`sample`/`get_elevation`, y las pendientes nuevas (PVIs, K) salen en %. El peralte no se tocó (otro dominio). |
| 29 | No | Superelevación: fuera de mi alcance. |
| 30 | Hecho (a verificar) | `view_create`: `stationStart/End` y `elevationMin/Max` (modo `UserSpecified`), y `bandProfiles {profile1, profile2}`. En las bandas `ProfileData`, profile1 y profile2 se asignan vía `Get/SetTop/BottomBandItems`; en `VerticalGeometry` se asigna solo profile1. Lo mismo en `view_band_set`, donde `bandSetName` pasa a ser opcional. Nuevas `view_list` (con bandas y perfiles asignados) y `view_delete`. Sin `bandSet`, ahora también se aplica el juego de bandas cuando no hay `style`; antes se ignoraba. No se agregó elegir qué perfiles se dibujan. |
| 31 | Hecho | `create_from_surface` con `offset` (overload con offset/sampleStart/sampleEnd). |
| 32 | Hecho | Muestreo por `from + i·interval` y la estación final se agrega aunque no sea múltiplo. |
| 33 | Hecho | `get_station_offset` fuera del enum (es igual a `point_to_station`). |
| 34 | Hecho | `sample_stations`/`report`: `units` y `offset` una sola vez, a nivel raíz. |
| contrato #4 | Hecho | `view_create` acepta `bandSetName` como alias de `bandSet` (error si vienen los dos y son distintos). |

**Pendiente de otros:** el dominio pipe (`automate_profile_view`) no manda a `profileViewCreate` las claves nuevas
(`stationStart/End`, `elevationMin/Max`, `bandProfiles`) ni `offset` a `createProfileFromSurface`. Por eso quedan 6 entradas
«in progress» en `KNOWN_GAPS` que no son mías.

## Probar en vivo

Dibujo métrico de prueba (`civil3d_drawing new`). Antes de cada escritura, pedir aprobación.

1. `civil3d_alignment create {name:"Eje P", points:[{x:0,y:0},{x:200,y:0,radius:80},{x:350,y:120,radius:60,spiralIn:20,spiralOut:20},{x:500,y:120}]}`
   → `source:"pis"` y entidades: recta, arco de R=80, SCS con `radius:60` y `spiralLengths:[20,20]`, recta.
2. Igual con `radius:500` en el PI 1 → `INVALID_INPUT` «Tangent between points … needs …» y no se crea nada.
3. `civil3d_alignment get {name:"Eje P"}` → `radius`, `deltaDegrees`, `direction`, `pi`, `start/end` por entidad, y `dependentCorridors:[]`.
4. `civil3d_alignment create {name:"Eje PL", polylineHandle:"<handle de una polilínea>"}` → alineamiento creado y la polilínea sigue en el dibujo.
5. `civil3d_alignment offset_create {name:"Eje P", offsetName:"LM izq", offset:-10}` → `side:"left"`. **Verificar en pantalla que quede a la izquierda.** Después probar con `startStation:50, endStation:150`.
6. `civil3d_alignment edit {name:"Eje P", startStation:1000}` → `startStation:1000`. Después `set_station_equation {name:"Eje P", rawStation:1100, nominalStation:1200}` → `direction:"increasing"`, y `delete_station_equation {name:"Eje P", rawStation:1100}`. Ojo: la estación cruda vuelve al rango nuevo; verificar si `rawStation` se mide desde 0 o desde 1000.
7. `civil3d_alignment set_design_speed {name:"Eje P", designSpeeds:[{station:1000,speed:60}]}` → aparece en `get.designSpeeds`.
8. `civil3d_profile create_from_surface {alignmentName:"Eje P", profileName:"TN", surfaceName:"TN"}` (y otra vez con `offset:-7.5`) → `list` dice `type:"surface"` y muestra el estilo real.
9. `civil3d_profile create_layout {alignmentName:"Eje P", profileName:"Rasante", pvis:[{station:0,elevation:100},{station:150,elevation:104,curveLength:60},{station:300,elevation:101,k:15},{station:480,elevation:102}]}`
   → `pvis` con dos curvas: L=60 y K≈15 (L = 15·A%). Después `get` → `pvis[1].k` = 60 / A%.
10. `create_layout` con `curveLength:400` en un PVI → `INVALID_INPUT` antes de crear el perfil.
11. `civil3d_profile sample_elevations {…, interval:0}` → error de zod. Con `interval:0.01` en un eje largo → `INVALID_INPUT` «needs N samples (max 2000)». Con `interval:25` → incluye la estación final.
12. `civil3d_profile check_k_values {…, profileName:"Rasante", designSpeed:60}` → `kCrestMinimum:11`, `kSagMinimum:18`, K en el orden de 10-20 (no 1000+). Con `kCrestMin:30, kSagMin:30` → `kSource:"parameters"`.
13. `civil3d_profile delete_pvi {…, station:1000}` → `OBJECT_NOT_FOUND` con la lista de PVIs. Con `station:300` → `deletedStation:300`.
14. `civil3d_profile add_curve {…, pviStation:0, length:20}` → error «first or last PVI». `edit_pvi {…, station:150, k:25}` → la curva cambia. `edit_pvi {…, station:150, newStation:500}` → error «between the neighbouring PVIs».
15. `civil3d_profile view_create {alignmentName:"Eje P", profileViewName:"PV1", bandSetName:"<juego con banda de datos de perfil>", stationStart:0, stationEnd:300, elevationMin:95, elevationMax:110, bandProfiles:{profile1:"TN", profile2:"Rasante"}}`
    → `stationRange`/`elevationRange` como se pidieron y `bandsUpdated` > 0. **Verificar en la guitarra que salgan la cota de terreno, la de rasante y el desmonte/terraplén.**
16. `civil3d_profile view_list {}` → PV1 con `bands[].profile1/profile2`. `view_delete {profileViewName:"PV1"}` → borrada.
17. Si existe un corredor sobre "Eje P": `civil3d_profile delete {…, profileName:"Rasante"}` → error que nombra el corredor. Con `force:true` → borra. Lo mismo con `civil3d_alignment delete`.
