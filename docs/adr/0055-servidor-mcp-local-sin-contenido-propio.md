# ADR-0055 — El servidor MCP corre en la máquina del propietario, por stdio, y no guarda contenido

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#15 (histórico) |
| Sustituye a | — |
| Requisitos derivados | MCP-001 a MCP-003, MCP-034, MCP-035 |

## Contexto
El borrador (§4.3, §12) deja abierto dónde corre el MCP y si tiene su propio clon. ADR-0003 limita v1 a Claude Code local por MCP y deja resuelto en parte que el servidor MCP corre junto a Claude Code. ADR-0002 hace la web de escritura, así que la validación y la lógica no pueden vivir solo en el MCP (ALC-026), y DEP-010 exige que la lógica del dominio esté en un núcleo común. En la issue Gitea \#15 (histórico), el propietario fijó que el MCP corre en su máquina y trabaja contra el servidor por LAN/VPN (ADR-0004). El reparto de componentes lo decide Gitea \#24 (histórico).

## Opciones consideradas
1. **Local, por stdio, sin contenido propio**: Claude Code lanza el servidor MCP como proceso local, y este accede al contenido a través del sistema, que corre en el servidor.
2. **Local, con su propio clon**: el proceso MCP mantiene un clon de cada repositorio y sincroniza con Gitea por su cuenta (borrador §4.3).
3. **En el servidor, por HTTP**: el MCP corre en el servidor y Claude Code se conecta por HTTP *streamable*.

## Criterios de evaluación

| Criterio | 1. Local sin contenido | 2. Local con clon | 3. En el servidor por HTTP |
|---|---|---|---|
| Una sola copia de la lógica y de los datos derivados | Sí | No: índices y validación duplicados | Sí |
| Conflictos entre clones | No añade ninguno | Uno más por cada máquina | No añade ninguno |
| Autenticación del cliente MCP | La del proceso local frente al sistema (Gitea \#18 (histórico)) | La de Gitea | OAuth o similar en el endpoint MCP |
| Acceso a ficheros de la máquina del propietario (registrar fuentes grandes, guardar originales) | Sí | Sí | No |
| Coherencia con ADR-0003 (stdio) | Total | Total | Adelanta un transporte que está fuera de v1 |

## Decisión
En v1, Claude Code lanza el servidor MCP como **proceso local en la máquina del propietario**, con transporte **stdio**. El servidor MCP **no mantiene un clon propio** ni reimplementa lógica del dominio: atiende cada herramienta a través del sistema, al que accede por LAN/VPN. Cómo se comunica con él (por ejemplo, con la API de §8.1) lo decide Gitea \#24 (histórico). Como corre en local, el servidor MCP **puede** leer y escribir ficheros de la máquina del propietario cuando una herramienta lo pide de forma explícita (registrar una fuente desde un fichero, guardar el original de una fuente).

## Consecuencias
- **Positivas:** una sola fuente de verdad, sin clones que reconciliar. El agente puede registrar fuentes grandes sin pasar su contenido por el modelo.
- **Negativas / costes asumidos:** sin conexión con el servidor, el MCP no sirve nada. Las herramientas que usan ficheros locales no tendrán equivalente en un futuro transporte remoto.
- **Impacto en otras secciones o issues:** Gitea \#24 (histórico) (el sistema necesita una vía de acceso para el proceso MCP), §10 (Gitea \#18 (histórico): credencial del proceso MCP frente al sistema), §14 (Gitea \#22 (histórico): instalación del servidor MCP en la máquina del propietario).
