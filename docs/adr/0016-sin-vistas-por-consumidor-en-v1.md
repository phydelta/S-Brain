# ADR-0016 — Sin vistas de repositorios por consumidor en v1

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#4 (histórico) |
| Sustituye a | — |
| Requisitos derivados | REPO-022 |

## Contexto
El borrador (§4.3, §11.3, §12) proponía declarar por consumidor qué repositorios o vaults clona cada uno (sparse checkout) y con qué opciones (por ejemplo, sin descargar binarios de LFS). También incluía un campo `visibility` (`private` o `shared`) por repositorio. La issue Gitea \#4 (histórico) detecta un hueco: si la configuración global, con los remotos privados, se reparte a un consumidor invitado, este conoce la existencia y la URL de repositorios que no debería ver.

Desde entonces:
- ADR-0003: el único agente en v1 es Claude Code local, de confianza.
- ADR-0006: el único humano es el propietario.
- ADR-0007: los repositorios compartidos y el agente invitado quedan fuera de v1, y todos los repositorios están en el Gitea del propietario.

En v1, por tanto, ningún consumidor tiene por qué ver menos que el resto.

## Opciones consideradas
1. **Fuera de v1**: todos los canales del sistema ven todos los vaults configurados. `repos.yaml` no tiene sección de consumidores ni campo `visibility`. Las opciones de clon se deciden donde corresponde (Gitea \#24 (histórico), Gitea \#8 (histórico), Gitea \#21 (histórico)). El formato se versiona para poder añadir vistas más adelante.
2. **Vistas por consumidor ya en v1**: `repos.yaml` incluye una sección de consumidores con los repositorios o vaults que ve cada uno y sus opciones de clon.

## Criterios de evaluación

| Criterio | 1. Fuera de v1 | 2. En v1 |
|---|---|---|
| Caso de uso en v1 | Ninguno lo necesita | Ninguno lo necesita |
| Dependencia de decisiones abiertas | Ninguna | Gitea \#24 (histórico) (qué es un consumidor y si clona) y Gitea \#8 (histórico) (LFS) |
| Coste de especificación e implementación | Nulo | Medio |
| Riesgo de exponer repositorios privados a un invitado | No hay invitados en v1 | Mitigado, pero sin invitados que lo prueben |

## Decisión
En v1 **no hay vistas por consumidor**: todos los canales del sistema (web y MCP) acceden a todos los vaults configurados. `repos.yaml` **no** incluye sección de consumidores, campo `visibility` ni opciones de clon. Su formato lleva un número de versión para poder ampliarlo sin romper instalaciones existentes.

## Consecuencias
- **Positivas:** la configuración es mínima y no depende de Gitea \#24 (histórico). El hueco de seguridad detectado no se da en v1, porque no hay consumidores no confiables.
- **Negativas / costes asumidos:** cuando se reabra el ADR-0007 (agente invitado o repositorios compartidos), habrá que ampliar el formato de `repos.yaml` (versión 2) y la política de permisos (Gitea \#16 (histórico)).
- **Impacto en otras secciones o issues:**
  - Gitea \#16 (histórico) y una futura reapertura del ADR-0007: un consumidor no confiable **no debe recibir** la configuración global, sino una vista filtrada que no revele los repositorios que no ve.
  - Gitea \#24 (histórico) y Gitea \#21 (histórico): el sparse checkout y el partial clone, si hacen falta, son un detalle interno de cómo el sistema mantiene sus clones, no algo que se declara en la configuración.
  - Gitea \#8 (histórico): la descarga de binarios bajo demanda (`GIT_LFS_SKIP_SMUDGE`) depende de que se elija LFS.
