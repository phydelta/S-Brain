# ADR-0063 — En v1 no hay permisos por cliente: el actor se determina por el canal

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#16 (histórico) |
| Sustituye a | — |
| Requisitos derivados | PERM-001 a PERM-004 |

## Contexto
El borrador (§2, §10, §13) propone permisos por cliente, con una matriz cliente × vault × operación × tipo de página, y pospone los permisos a la v4. La issue Gitea \#16 (histórico) pregunta cómo sabe el servidor qué cliente le habla y si los permisos llegan en v1. En v1 el único agente es Claude Code local (ADR-0003), el sistema es mono-usuario (ADR-0006) y todos los canales ven todos los vaults (ADR-0016). La política de escritura por vault la fija ADR-0062.

## Opciones consideradas
1. **Sin permisos por cliente en v1**: el sistema distingue dos actores por el canal, el propietario (web) y el agente (MCP). La política de cada vault vale para todos los agentes.
2. **Matriz por cliente en v1**: cada cliente MCP tiene su identidad y su propia política por vault.

## Criterios de evaluación

| Criterio | 1. Por canal | 2. Matriz por cliente |
|---|---|---|
| Casos de uso de v1 que lo necesitan | Ninguno pendiente | Ninguno: solo hay un agente |
| Complejidad (identidades, configuración, pruebas) | Baja | Alta |
| Preparación para varios clientes | La política tiene forma ampliable | Completa |
| Riesgo de que el agente se haga pasar por el propietario | Lo evita el canal y su credencial (Gitea \#18 (histórico)) | Igual |

## Decisión
En v1 el sistema reconoce **dos actores**: el **propietario**, que actúa desde la web, y el **agente** Claude Code, que actúa por MCP. El actor lo determina el canal por el que llega la petición y su credencial (§10), nunca un dato de la propia petición. La política de ADR-0062 vale para todos los agentes. No hay identidades ni permisos por cliente, ni restricciones de lectura por vault. Añadirlos más adelante es un cambio compatible: la política podrá tener una sección por cliente.

## Consecuencias
- **Positivas:** un modelo simple, suficiente para el único agente de v1.
- **Negativas / costes asumidos:** si en el futuro hay varios clientes, habrá que ampliar la política y la identificación.
- **Impacto en otras secciones o issues:** §10 (Gitea \#18 (histórico): credencial del canal MCP), §11 (Gitea \#17 (histórico): *trailers* de autoría con el actor), §15 (Gitea \#23 (histórico): permisos por cliente en el roadmap).
