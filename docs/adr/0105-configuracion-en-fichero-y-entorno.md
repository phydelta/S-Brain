# ADR-0105 — La configuración de la instalación va en `settings.yaml`, con variables de entorno que la sobrescriben; `repos.yaml` se aplica en caliente

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#22 (histórico) |
| Sustituye a | — |
| Requisitos derivados | DEP-024 a DEP-028 |

## Contexto
Muchos requisitos dejan valores «configurables en la instalación» (redes permitidas, plazos de sesión, límites de tamaño, periodicidad del lint, reserva de disco, hora de las copias, nivel de registro...). `repos.yaml` es un fichero de la instalación, validado contra un esquema y con versión de formato (ADR-0015, REPO-003, REPO-004), que se aplica como tarde al reiniciar y puede aplicarse en caliente (REPO-011). Los secretos no pueden ir ni en el entorno ni en la configuración (SEC-027). El servicio corre en un contenedor (ADR-0103).

## Opciones consideradas
Origen de la configuración:
1. **Fichero + entorno**: `settings.yaml` junto a `repos.yaml`, y variables `SBRAIN_*` que sobrescriben clave a clave.
2. **Solo fichero**.
3. **Solo entorno**, salvo `repos.yaml`.

Aplicar cambios:
- **a.** `settings.yaml` al reiniciar y `repos.yaml` en caliente, conservando la configuración anterior si la nueva no es válida.
- **b.** Todo al reiniciar.

## Criterios de evaluación

| Criterio | 1. Fichero + entorno | 2. Fichero | 3. Entorno |
|---|---|---|---|
| Idiomático en Docker | Sí | A medias | Sí |
| Listas y estructuras (redes, carpetas) | Cómodas en el fichero | Cómodas | Incómodas |
| Validación con esquema y versión, como `repos.yaml` | Sí | Sí | Difícil |
| Dos orígenes que combinar | Sí, con precedencia fija | No | No |

| Criterio | a. `repos.yaml` en caliente | b. Todo al reiniciar |
|---|---|---|
| Añadir un repositorio sin cortar el servicio | Sí | No |
| Riesgo de una configuración inválida | Ninguno: se conserva la anterior | Ninguno: no arranca |

## Decisión
Se adoptan la **opción 1** y la **a**. `settings.yaml` tiene versión de formato (`version: 1`) y un esquema cerrado, como `repos.yaml`. Una variable `SBRAIN_<SECCIÓN>__<CLAVE>` sobrescribe la clave correspondiente. Precedencia: entorno, fichero, valor por defecto. Ninguna clave es un secreto: las credenciales se nombran, no se incluyen. `settings.yaml` se aplica al arrancar. `repos.yaml` se aplica en caliente al cambiar; si la versión nueva no es válida, se conserva la anterior y se muestra el error en la web.

## Consecuencias
- **Positivas:** un solo sitio documentado para cada valor, validado al arrancar. Añadir o retirar un repositorio no corta el servicio.
- **Negativas / costes asumidos:** hay que documentar la correspondencia entre claves y variables. Cambiar `settings.yaml` exige reiniciar.
- **Impacto en otras secciones o issues:** REPO-003 (configuración inválida al recargar, que quedaba pendiente de Gitea \#22 (histórico)), REPO-011 (se aplica en caliente), §11 (Gitea \#17 (histórico): las claves de sincronización se añaden al catálogo).
