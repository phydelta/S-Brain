# ADR-0015 — La configuración de repositorios es un fichero único de la instalación

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#4 (histórico) |
| Sustituye a | — |
| Requisitos derivados | REPO-001 a REPO-013 |

## Contexto
El borrador (§4.1) dice que `config/repos.yaml` vive "fuera de los repos de contenido", pero no dice dónde, ni si hay uno global o uno por consumidor. La issue Gitea \#4 (histórico) plantea tres posibilidades: un repositorio de configuración propio, un volumen del despliegue o un fichero local por despliegue.

Restricciones que pesan:
- ADR-0006: el sistema es mono-usuario y una instalación sirve a un único propietario.
- ADR-0012 y ALC-018: añadir un repositorio es un procedimiento de configuración, sin cambios de código.
- La arquitectura de componentes (Gitea \#24 (histórico)) no está decidida. La configuración no puede depender de cuántos componentes haya ni de dónde se ejecuten.
- La configuración no debe contener secretos: las credenciales se tratan en Gitea \#18 (histórico).

## Opciones consideradas
1. **Fichero de la instalación**: un único `repos.yaml` por instalación, en la configuración del despliegue y fuera de los repositorios de contenido. Versionarlo o incluirlo en las copias de seguridad queda en manos del propietario.
2. **Repositorio de configuración en Gitea**: un repositorio git propio solo para la configuración, que el sistema clona al arrancar.
3. **Dentro de un repositorio de contenido**: el fichero vive en un repositorio de contenido "principal".

## Criterios de evaluación

| Criterio | 1. Fichero de la instalación | 2. Repo de configuración | 3. Dentro de un repo de contenido |
|---|---|---|---|
| Simplicidad para un único propietario | Alta | Media | Media |
| Arranque sin configuración previa | Sí | No: hace falta configuración local para encontrar el repo | No: hay que saber cuál es el repo principal |
| Historial de cambios | Si el propietario lo versiona | Sí | Sí |
| Separación entre configuración y contenido | Total | Total | No: un repo de contenido pasa a ser especial |
| Repos adicionales que sincronizar | Ninguno | Uno | Ninguno |

## Decisión
La lista de repositorios de contenido se declara en **un único fichero `repos.yaml` por instalación**, que forma parte de la configuración del despliegue y **no reside en ningún repositorio de contenido**. Todos los componentes de una instalación usan la misma configuración. El fichero **no contiene secretos**: referencia las credenciales por nombre.

## Consecuencias
- **Positivas:** es lo más simple de operar. No hay que resolver el arranque de la configuración ni sincronizar un repositorio más, y el contenido queda libre de configuración del sistema.
- **Negativas / costes asumidos:** el historial de la configuración no es automático. Si el propietario lo quiere, versiona el fichero por su cuenta o lo incluye en las copias de seguridad (Gitea \#21 (histórico), Gitea \#22 (histórico)).
- **Impacto en otras secciones o issues:** Gitea \#18 (histórico) (almacén de las credenciales que `repos.yaml` referencia por nombre), Gitea \#22 (histórico) (ruta concreta del fichero en el despliegue y, si Gitea \#24 (histórico) reparte componentes en máquinas distintas, cómo llega la misma configuración a cada uno), Gitea \#24 (histórico).
