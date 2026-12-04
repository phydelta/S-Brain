# ADR-0074 — Las credenciales git están solo en el servicio y son de una cuenta de servicio de Gitea

| Campo | Valor |
|---|---|
| Estado | Sustituida por ADR-0116 |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#18 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SEC-005, SEC-006, SEC-022 a SEC-025 |

## Contexto
El borrador (§4.3, §12) preveía una credencial por clon: una *deploy key* de solo lectura para la UI y otra con escritura para el MCP. Con el servicio central (ADR-0067) hay un solo clon por repositorio y un solo escritor, el servicio; la web escribe (ADR-0002) y el proceso MCP no clona (ADR-0055). En v1 todos los repositorios están en el Gitea del propietario (ADR-0007). `repos.yaml` nombra la credencial de cada repositorio sin contenerla (REPO-009, REPO-010), y REPO-007 deja a esta sección qué protocolos se admiten.

## Opciones consideradas
1. **Cuenta del propietario**: el servicio usa una clave o un token de la cuenta personal del propietario en Gitea.
2. **Cuenta de servicio**: una cuenta de Gitea dedicada al sistema, sin administración, con escritura solo en los repositorios de contenido; con una clave SSH o un token de acceso.
3. **Deploy keys** con escritura, una por repositorio.

Y, para el protocolo:
- **a.** Solo SSH.
- **b.** SSH o HTTPS con token; `http://` admitido con aviso.

## Criterios de evaluación

| Criterio | 1. Propietario | 2. Cuenta de servicio | 3. Deploy keys |
|---|---|---|---|
| Alcance si se filtra la credencial | Todo lo del propietario en Gitea | Solo los repos de contenido | Un repositorio |
| Credenciales que gestionar | Una | Una | Una por repositorio |
| Añadir un repositorio (§6.1.6) | Nada | Darle acceso a la cuenta | Crear y registrar una clave |
| Distinguir en Gitea los *push* del sistema | No | Sí | Sí |
| LFS | Sí | Sí | Sí, por SSH |

| Criterio | a. Solo SSH | b. SSH o HTTPS |
|---|---|---|
| Cifrado sin certificados | Sí | Solo SSH |
| Encaja con el Gitea actual (HTTP en el puerto 3000) | Sí, si Gitea expone SSH | Sí |
| Token en claro si el remoto es `http://` | — | Sí: por eso se avisa |

## Decisión
Se adoptan la **opción 2** y la **b**. Las credenciales git están **solo en el servicio**. Cada credencial con nombre es una **clave privada SSH** o un **token de acceso HTTP** (usuario y token), y sirve también para LFS. Se recomienda que pertenezcan a una **cuenta de servicio** de Gitea con el mínimo privilegio. Las *deploy keys* con escritura se admiten como alternativa. La credencial por defecto (REPO-009) se llama `default`. Los remotos `ssh://` y `https://` se usan sin más; un remoto `http://` se admite, pero el sistema avisa de que la credencial viaja sin cifrar. Con SSH, el servicio verifica la clave del servidor contra un `known_hosts` de la instalación.

## Consecuencias
- **Positivas:** una credencial filtrada no da acceso al resto de la cuenta del propietario. Los *push* del sistema se distinguen en Gitea.
- **Negativas / costes asumidos:** hay que crear la cuenta de servicio y darle acceso a cada repositorio nuevo. La autoría de cada cambio no puede salir de quién hace el *push*: va en el commit (§11).
- **Impacto en otras secciones o issues:** REPO-007 y REPO-009 (protocolos y credencial por defecto), §6.1.6 (procedimiento de añadir un repositorio), §11 (Gitea \#17 (histórico): autoría en el commit), §14 (Gitea \#22 (histórico): `known_hosts` y alta de la cuenta de servicio).

## Notas
Las deploy keys de solo lectura del borrador pierden su sentido: ya no hay clones de solo lectura (ADR-0067).
