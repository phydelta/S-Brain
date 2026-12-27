# ADR-0122 — Los cambios de `repos.yaml` se aplican releyendo el fichero, y un repositorio retirado conserva su clon

| Campo | Valor |
|---|---|
| Estado | Propuesta |
| Fecha | 2026-12-27 |
| Decisor | phydelta |
| Issue | #75 |
| Sustituye a | — |
| Requisitos derivados | Ninguno; relacionado con DEP-028, REPO-011, REPO-012, REPO-013, SYNC-022 y UI-003 |

## Contexto

DEP-028 exige aplicar `repos.yaml` en caliente en menos de un minuto, y REPO-012, no descartar los cambios sin publicar de un repositorio retirado y avisar de ellos. La especificación no dice cómo detectar el cambio, qué hacer con el clon retirado, qué ocurre si cambia el remoto o la rama de un `id` existente ni cuándo termina el aviso.

## Opciones consideradas

1. **Detectar el cambio:** (a) vigilar el directorio con avisos del sistema de ficheros, o (b) releer el fichero cada pocos segundos.
2. **Clon retirado:** (a) borrarlo tras crear el bundle, o (b) conservarlo.
3. **Mismo `id` con otro remoto o rama:** (a) apartar el clon y clonar de nuevo, o (b) rechazar el cambio en ese repositorio.
4. **Fin del aviso:** (a) un botón en la web, o (b) el propio estado: el repositorio vuelve o el bundle ya no está en su sitio.

## Criterios de evaluación

| Criterio | Opción (a) | Opción (b) |
|---|---|---|
| 1. Funciona en los montajes de Docker | No en todos | Sí |
| 2. No se pierde nada | El bundle no lleva los ficheros de Git LFS ni los conflictos | Sí, a cambio de espacio |
| 3. Riesgo | Hay que mover el clon, los conflictos y el estado de la base | Ninguno; se usa otro `id` |
| 4. Coste | Pantalla, API y estado nuevos | Ninguno |

## Decisión

Se adopta la opción (b) en los cuatro puntos:

- El servicio relee `repos.yaml` cada 15 segundos y aplica un cambio válido cuando lo lee igual dos veces seguidas: un fichero a medio escribir puede ser válido y faltarle repositorios.
- El clon de un repositorio retirado se queda en `/data/repos/<id>`. Al volver a añadirlo, se recupera con sus commits y conflictos pendientes.
- Un `id` cuyo clon es de otro repositorio remoto u otra rama queda no disponible, con el motivo. Cambiar solo el protocolo o la credencial conserva el clon.
- El aviso de commits sin publicar termina al volver a añadir el repositorio o al mover su bundle; el de conflictos sin resolver, al volver a añadirlo.

## Consecuencias

- **Positivas:** retirar un repositorio por error se deshace volviendo a poner su entrada.
- **Negativas / costes asumidos:** los clones retirados ocupan disco hasta que el propietario los borre, y para cambiar de rama hay que usar otro `id`.
- **Impacto en otras secciones o issues:** `docs/operacion.md` describe el procedimiento.
