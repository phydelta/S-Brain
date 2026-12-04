# ADR-0047 — El lint semántico revisa por defecto lo cambiado desde el último lint y sus vecinas

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#13 (histórico) |
| Sustituye a | — |
| Requisitos derivados | LINT-023, LINT-024, LINT-026 |

## Contexto
Detectar contradicciones comparando todas las páginas entre sí crece de forma cuadrática. El borrador (§11.4) propone un **lint incremental**: las páginas cambiadas desde el último lint más sus vecinas en el grafo, con un lint completo de vez en cuando. La issue Gitea \#13 (histórico) pide definir «páginas cambiadas + vecinos» y dónde se guarda el último commit revisado.

El lint semántico lo ejecuta Claude Code a petición del propietario (ADR-0005). Sus hallazgos se guardan en un almacén del sistema (ADR-0044).

## Opciones consideradas
1. **Incremental con vecinas por defecto**: el sistema calcula el alcance (páginas creadas o modificadas desde el último lint cerrado, más las vecinas a un salto) y guarda el commit de referencia. El propietario puede pedir el vault entero o páginas concretas.
2. **Lo elige el propietario siempre**: sin alcance por defecto ni estado guardado. En cada lint se indican las páginas, las carpetas o el vault entero.

## Criterios de evaluación

| Criterio | 1. Incremental | 2. A elección |
|---|---|---|
| Coste de un lint habitual | Proporcional a los cambios | Depende de lo que se elija |
| Riesgo de dejar cambios sin revisar | Bajo: el alcance acumula hasta que se cierra un lint | Alto: depende de la memoria del propietario |
| Estado que guarda el sistema | El commit del último lint cerrado | Ninguno |
| Determinismo del alcance | Total, calculado de git y del grafo | — |

## Decisión
- El sistema calcula el **alcance por defecto**: las páginas creadas o modificadas desde el commit del último lint semántico cerrado, las vecinas a un salto (enlaces entrantes y salientes, incluido `based_on`) y las páginas `source` de las fuentes registradas en ese intervalo. Sin lint previo, el alcance es el vault entero.
- Claude Code **cierra** el lint al terminar, indicando el commit evaluado. Solo un lint con el alcance por defecto o con el vault entero mueve el commit de referencia.
- El propietario puede pedir un lint del vault entero o de páginas o carpetas concretas.
- El commit de referencia se guarda con los hallazgos semánticos (ADR-0044), fuera de git.

## Consecuencias
- **Positivas:** el lint habitual es barato y no deja cambios sin revisar. El alcance es reproducible.
- **Negativas / costes asumidos:**
  - Una contradicción entre dos páginas que no han cambiado ni son vecinas solo aparece en un lint completo. Conviene hacer uno de vez en cuando.
  - Si la sesión se corta antes de cerrar el lint, el siguiente repite el alcance.
- **Impacto en otras secciones o issues:** §8.2 (Gitea \#15 (histórico): herramientas de alcance y cierre), §12 (Gitea \#19 (histórico): el grafo de enlaces sale del mismo índice).
