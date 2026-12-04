# ADR-0067 — Arquitectura de servicio central único con un clon por repositorio

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#24 (histórico) |
| Sustituye a | — |
| Requisitos derivados | ARQ-001, ARQ-004, ARQ-005, ARQ-006, ARQ-011, ARQ-012 |

## Contexto
El borrador (§4.3, §4.4) da a cada consumidor su propio clon, con un único escritor: el MCP. ADR-0002 hace la web de escritura, así que habría dos escritores. La issue Gitea \#24 (histórico) plantea tres opciones: un servicio central único (A), clones independientes con dos escritores (B) o un híbrido con clon de lectura en el MCP (C). ADR-0055 ya establece que el servidor MCP corre en la máquina del propietario sin clon ni lógica propios y accede al sistema por LAN/VPN. DEP-010 exige un núcleo común a todos los canales.

## Opciones consideradas
1. **A. Servicio central único**: un servicio en el servidor con un único clon por repositorio y una API. La web y el MCP pasan por él.
2. **B. Clones independientes**: la web y el MCP tienen cada uno su clon y publican en Gitea por separado.
3. **C. Híbrido**: el MCP mantiene un clon de lectura para trabajar sin conexión, y las escrituras pasan por el servicio.

## Criterios de evaluación

| Criterio | A. Central | B. Clones independientes | C. Híbrido |
|---|---|---|---|
| Conflictos entre escritores del propio sistema | Ninguno: un escritor por repositorio | Entre la web y el MCP | Ninguno en escritura |
| Índices, validación y estados calculados | Una sola copia | Duplicados | Duplicados para lectura |
| Coherencia con ADR-0055 | Total | La contradice | La contradice |
| Lectura sin conexión con el servidor | No | Sí | Sí |
| Credenciales de Gitea | Solo en el servidor | También en la máquina del propietario | También en la máquina del propietario |
| Futuros conectores (MCP remoto, REST) | Otro adaptador sobre la API | Otro clon | Otro adaptador |

## Decisión
Se adopta la **opción A**. Cada instalación tiene **un único servicio** que mantiene **un clon por repositorio** configurado y es el único escritor del sistema sobre esos repositorios. La web y el proceso MCP local acceden al contenido solo a través del servicio. El proceso MCP no funciona sin conexión con el servicio. La «seguridad por arquitectura» del borrador (un agente invitado que nunca clona el repositorio privado) se sustituye, cuando haya agentes invitados, por control de acceso en la API.

## Consecuencias
- **Positivas:** no hay conflictos entre la web y el MCP. Los índices y la validación existen una sola vez. Las credenciales de Gitea solo están en el servidor.
- **Negativas / costes asumidos:** sin conexión con el servidor, Claude Code no puede usar S-Brain. El servicio es un punto único de fallo, aceptable para un sistema mono-usuario (ADR-0006).
- **Impacto en otras secciones o issues:** §8.1 (API), §11 (Gitea \#17 (histórico): la sincronización se reduce a servicio ↔ Gitea más los commits externos), §10 (Gitea \#18 (histórico)), §12 (Gitea \#19 (histórico)), §14 (Gitea \#22 (histórico)).
