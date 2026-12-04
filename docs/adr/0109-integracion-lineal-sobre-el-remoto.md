# ADR-0109 — Los cambios del remoto se integran con historia lineal: avance rápido o reaplicando los commits sin publicar, nunca con *merge* ni *push* forzado

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#17 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SYNC-012 a SYNC-016, SYNC-019 a SYNC-022 |

## Contexto
Con un solo escritor por repositorio (ARQ-006), el clon del servicio y el remoto solo divergen si llegan cambios externos mientras el servicio tiene commits sin publicar: con Gitea caído, o con un *push* externo entre el último `fetch` y el *push* del servicio. Hay que decidir cómo se juntan las dos líneas sin perder ninguna versión (ALC-042) y manteniendo cada operación atómica (ING-029, NFR-024). Además, el remoto puede reescribir su historia (por ejemplo, al purgar un fichero con `git filter-repo` fuera del sistema, ADR-0027), y un repositorio con commits sin publicar puede retirarse de `repos.yaml` (REPO-012).

## Opciones consideradas
1. **Reaplicar (*rebase*)**: si el clon no tiene nada sin publicar, avance rápido. Si lo tiene, se reaplican sus commits sin publicar sobre el remoto, uno a uno y en orden. Un commit que choca se retira de la rama y se guarda como conflicto.
2. ***Merge***: se crea un commit de fusión entre el remoto y el clon. Un choque deja la fusión a medias.
3. **Solo avance rápido**: si hay divergencia, la sincronización se detiene hasta que intervenga el propietario.

## Criterios de evaluación

| Criterio | 1. Reaplicar | 2. *Merge* | 3. Solo avance rápido |
|---|---|---|---|
| Historia | Lineal: un commit por operación | Con fusiones | Lineal |
| Choque | Se aísla la operación que choca y el resto se publica | Una fusión a medias no se puede confirmar: bloquea el repositorio | Bloquea el repositorio |
| Reescribe historia ya publicada | No: solo commits sin publicar | No | No |
| Autoría y mensajes de cada operación (§11.5) | Se conservan | Se conservan, más el commit de fusión | Se conservan |
| Complejidad | Media | Media | Baja |

## Decisión
Se adopta la **opción 1**. El servicio nunca hace *merge* ni *push* forzado, y solo reescribe commits que no ha publicado. Si el remoto deja de descender de lo último que el servicio publicó (historia reescrita), la sincronización de ese repositorio se detiene hasta que el propietario decide, desde la web, adoptar la historia del remoto. Al retirar un repositorio con commits sin publicar, el servicio los guarda en un *bundle* de git en el volumen de datos.

## Consecuencias
- **Positivas:** la historia de los repositorios es lineal y legible, con un commit por operación. Un choque no bloquea el resto de cambios del repositorio. Ningún cambio publicado se reescribe.
- **Negativas / costes asumidos:** los commits reaplicados cambian de identificador, así que el sistema tiene que traducir las versiones base que apuntan a ellos (SYNC-003). La reaplicación tiene que ser atómica: se prepara fuera de la rama y solo después se mueve la rama.
- **Impacto en otras secciones o issues:** REPO-012 (*bundle*), REPO-013 y NFR-023 (remoto no disponible), IDX-011 (`index.md` regenerado al reaplicar), ADR-0027 (las purgas del historial se hacen fuera del sistema y reescriben la historia del remoto).
