# ADR-0101 — El servicio corre en Linux x86-64 en contenedor; el proceso MCP, en Windows, macOS y Linux

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#21 (histórico) |
| Sustituye a | — |
| Requisitos derivados | NFR-043, NFR-044 |

## Contexto
El servicio corre en el servidor del propietario y el proceso MCP en la máquina donde trabaja con Claude Code (ADR-0055, ARQ-004). El hardware de referencia es x86-64 con Linux y Docker (ADR-0095). El borrador (§8) plantea la UI «100 % Docker». El backend es .NET (ADR-0013), que corre en Windows, macOS y Linux, pero el servicio depende además de git, de git-lfs y de un auxiliar Node para Mermaid (DEP-008).

## Opciones consideradas
Servicio:
1. **Solo Linux x86-64 en contenedor** en v1.
2. **Linux x86-64 y arm64** en contenedor.
3. **Además, Windows** sin contenedor.

Proceso MCP:
- **a.** Windows, macOS y Linux, en x86-64 y arm64.
- **b.** Solo la plataforma del propietario.

## Criterios de evaluación

| Criterio | 1. Linux x86-64 | 2. + arm64 | 3. + Windows |
|---|---|---|---|
| Cubre el hardware de referencia | Sí | Sí | Sí |
| Coste de construir y probar | Bajo | Moderado | Alto (rutas, git, permisos) |

| Criterio | a. Tres sistemas | b. Uno |
|---|---|---|
| Sigue a Claude Code, que corre en los tres | Sí | No |
| Coste: el proceso MCP es un adaptador sin dependencias nativas | Bajo | Mínimo |

## Decisión
Se adoptan la **opción 1** y la **a**. El servicio se soporta en Linux x86-64 dentro de un contenedor; arm64 queda como **PUEDE**. El proceso MCP se soporta en Windows 11, macOS y Linux, en x86-64 y en arm64 donde el sistema lo tenga, en las versiones con soporte de su fabricante y de .NET.

## Consecuencias
- **Positivas:** una sola plataforma de servidor que probar; el proceso MCP funciona donde funcione Claude Code.
- **Negativas / costes asumidos:** quien tenga un servidor ARM necesita imágenes arm64, que no se garantizan en v1.
- **Impacto en otras secciones o issues:** §14 (Gitea \#22 (histórico): imágenes e instalación del proceso MCP), §13.9 (pruebas del proceso MCP en los tres sistemas).
