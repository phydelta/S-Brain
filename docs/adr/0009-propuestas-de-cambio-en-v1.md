# ADR-0009 — Propuestas de cambio con revisión humana en v1

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-08 |
| Decisor | phydelta |
| Issue | Gitea \#2 (histórico) |
| Sustituye a | — |
| Requisitos derivados | ALC-038, ALC-039, ALC-040 |

## Contexto
El borrador (§2, §10) distingue la "escritura directa" de los agentes de confianza de la "propuesta de cambio", que requiere revisión humana (`propose_change`). En v1 el único agente es Claude Code local (ADR-0003), que es de confianza, así que cabe preguntarse si el flujo de propuestas sigue haciendo falta en v1. El comentario del propietario en Gitea \#2 (histórico) pide el caso de uso "revisar propuesta de un agente desde la web".

## Opciones consideradas
1. **Propuestas en v1**: el agente puede proponer y el humano revisa, aprueba o rechaza desde la web.
2. **Fuera de v1**: en v1 Claude Code escribe siempre de forma directa y la revisión se hace con el historial de git. Las propuestas llegarían junto con los agentes invitados.

## Criterios de evaluación

| Criterio | 1. En v1 | 2. Fuera de v1 |
|---|---|---|
| Principio "desconfianza del output del modelo" (borrador §2) | Se aplica | Solo revisión a posteriori |
| Coste de implementación v1 | Mayor (almacenar, mostrar diferencias, aprobar) | Menor |
| Preparación para agentes no confiables (futuro) | Ya resuelto | Pendiente |

## Decisión
El flujo de **propuesta de cambio** entra en **v1**. Un agente puede proponer un cambio que no se aplica hasta que el propietario lo aprueba desde la web. Qué operaciones o tipos de página exigen propuesta en lugar de escritura directa se decide en Gitea \#16 (histórico).

## Consecuencias
- **Positivas:** el propietario controla los cambios sensibles antes de que entren en el conocimiento consolidado. La infraestructura queda lista para agentes menos confiables.
- **Negativas / costes asumidos:** hay que modelar el estado de una propuesta (pendiente, aprobada, rechazada) y su caducidad si el contenido base cambia.
- **Impacto en otras secciones o issues:** Gitea \#15 (histórico) (herramienta MCP de propuesta), Gitea \#16 (histórico) (política y almacenamiento de propuestas), Gitea \#17 (histórico) (una propuesta sobre una página que ha cambiado), Gitea \#20 (histórico) (pantalla de revisión).
