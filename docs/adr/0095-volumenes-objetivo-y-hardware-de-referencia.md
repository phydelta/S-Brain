# ADR-0095 — Volúmenes objetivo de 5 000 páginas por vault y 20 000 por instalación, medidos en un mini PC x86 de 4 núcleos y 8 GB

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#21 (histórico) |
| Sustituye a | — |
| Requisitos derivados | NFR-001 a NFR-003 |

## Contexto
Varios requisitos ya citan un volumen y un «hardware de referencia (§13)» que no estaban definidos: el tiempo de búsqueda sobre un vault de 5 000 páginas (SRCH-026), el tiempo de carga de una página en la web (UI-012) y el límite de 2 000 nodos del grafo (UI-028). Sin volúmenes y sin equipo de referencia, ningún tiempo es verificable. El sistema es mono-usuario (ADR-0006) y el servicio corre en un servidor del propietario, en la LAN (ADR-0004, ADR-0067). El borrador (§11) describe cómo escalar «cuando aparezca la señal», sin cifras.

## Opciones consideradas
Volúmenes:
1. **Pequeño**: 2 000 páginas por vault; 5 000 páginas, 10 vaults y 20 GB en `raw/` por instalación.
2. **Medio**: 5 000 páginas y 2 000 fuentes por vault; 20 000 páginas, 20 vaults, 10 repositorios y 50 GB en `raw/` por instalación.
3. **Grande**: 20 000 páginas por vault; 100 000 páginas y 200 GB en `raw/` por instalación.

Hardware:
- **a.** Mini PC o NAS x86-64: 4 núcleos, 8 GB de RAM, SSD, Linux con Docker.
- **b.** ARM tipo Raspberry Pi 5: 4 núcleos ARM64, 8 GB, SSD.
- **c.** Servidor holgado: 8 núcleos, 16 GB o más, SSD NVMe.

## Criterios de evaluación

| Criterio | 1. Pequeño | 2. Medio | 3. Grande |
|---|---|---|---|
| Coherencia con SRCH-026 (5 000 páginas) | Holgada | Exacta | Obliga a revisarlo |
| Margen para 2-3 años de uso personal | Escaso | Suficiente | Sobrado |
| SQLite y FTS5 (ADR-0070, ADR-0083) | Sí | Sí | Sí, con más cuidado |
| Coste de las pruebas de rendimiento | Bajo | Moderado | Alto |

| Criterio | a. Mini PC x86 | b. ARM | c. Servidor |
|---|---|---|---|
| Equipo doméstico habitual | Sí | Sí | Menos |
| Imágenes y auxiliares (Node para Mermaid) | Sin problema | Exige arm64 | Sin problema |
| Las metas se cumplen también en equipos modestos | Sí | Sí, con metas más holgadas | No siempre |

## Decisión
Se adoptan la **opción 2** y la **a**. Los volúmenes objetivo son los mismos para v1 y para los dos o tres años siguientes: son volúmenes de diseño, no límites. Todos los tiempos de la especificación se miden en el hardware de referencia (a), con Gitea en la misma LAN a 1 Gbit/s, con un solo usuario y un agente a la vez, y con los volúmenes objetivo cargados.

## Consecuencias
- **Positivas:** SRCH-026, UI-012 y UI-028 pasan a ser verificables. Las pruebas de rendimiento tienen un escenario fijo.
- **Negativas / costes asumidos:** hay que generar vaults sintéticos del tamaño objetivo para las pruebas (NFR-050). Superar los volúmenes no está prohibido, pero los tiempos dejan de estar garantizados.
- **Impacto en otras secciones o issues:** §12.5 (SRCH-026), §8.3 (UI-012), §13.4 (señales de escala), §14 (Gitea \#22 (histórico): arquitectura de las imágenes, x86-64).
