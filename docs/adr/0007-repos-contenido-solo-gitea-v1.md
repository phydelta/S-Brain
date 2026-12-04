# ADR-0007 — Repositorios de contenido solo en Gitea en v1

| Campo | Valor |
|---|---|
| Estado | Sustituida por ADR-0116 |
| Fecha | 2026-11-08 |
| Decisor | phydelta |
| Issue | Gitea \#2 (histórico) |
| Sustituye a | — |
| Requisitos derivados | ALC-015, ALC-016 |

## Contexto
El borrador (§4, §4.3, §10) preveía repositorios de contenido en GitHub "compartidos" con colaboradores o publicados, y un "agente invitado" que solo clonaría esos repos. La issue Gitea \#2 (histórico) pregunta qué significa "compartido". Desde entonces, el ADR-0003 (solo Claude Code local) y el ADR-0004 (solo LAN/VPN) han dejado sin consumidores a esos repos en v1, y el ADR-0006 descarta a otros humanos como usuarios del sistema.

## Opciones consideradas
1. **Solo Gitea en v1**: todos los repos de contenido están en el Gitea del propietario. Los repos compartidos y el agente invitado quedan fuera de v1, sin que la arquitectura los impida.
2. **Remotos externos privados**: se admite cualquier remoto git (GitHub incluido) como almacenamiento privado del propietario.
3. **Compartido de solo lectura**: un repo publicado que otros leen fuera del sistema.
4. **Compartido con escritura**: colaboradores externos escriben por git y el sistema integra sus cambios.

## Criterios de evaluación

| Criterio | 1 | 2 | 3 | 4 |
|---|---|---|---|---|
| Coherencia con ADR-0003/0004/0006 | Total | Alta | Media | Baja |
| Credenciales y proveedores que gestionar en v1 | Uno | Varios | Varios | Varios |
| Integrar cambios de terceros | No | No | No | Sí |

## Decisión
En v1 todos los repositorios de contenido **DEBEN** estar alojados en el **Gitea del propietario**. Los repositorios en otros proveedores, los repositorios compartidos y el agente invitado quedan **fuera de alcance v1**. La configuración de repositorios **no debe impedir** añadirlos más adelante.

## Consecuencias
- **Positivas:** un solo proveedor y un solo juego de credenciales en v1 (Gitea \#18 (histórico)). No hay cambios de terceros que integrar.
- **Negativas / costes asumidos:** publicar un vault o compartirlo requiere trabajo fuera del sistema hasta que se reabra esta decisión.
- **Impacto en otras secciones o issues:** Gitea \#4 (histórico) (`config/repos.yaml` mantiene el campo de proveedor, pero en v1 solo se admite Gitea), Gitea \#16 (histórico) (el nivel de permiso "por arquitectura" del borrador §10 pierde su caso principal en v1), Gitea \#18 (histórico).
