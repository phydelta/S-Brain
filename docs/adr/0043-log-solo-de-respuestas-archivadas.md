# ADR-0043 — Solo las respuestas archivadas dejan entrada en `log.md`

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#12 (histórico) |
| Sustituye a | — |
| Requisitos derivados | QRY-002, QRY-022 a QRY-024 |

## Contexto
La issue Gitea \#12 (histórico) pregunta si `log.md` registra todas las queries o solo las archivadas. `log.md` es un registro cronológico en git (borrador §5) y su entrada de ingest la genera el sistema (ADR-0038). Cada entrada nueva es un commit en el repositorio de contenido.

## Opciones consideradas
1. **Solo las archivadas**: el sistema añade una entrada `query`, con la pregunta, al confirmar un archivado. Las consultas que no se archivan no dejan rastro en el repositorio.
2. **Todas las queries**: el agente registra cada consulta (pregunta y páginas usadas), se archive o no.
3. **Ninguna**: archivar es crear una página más, sin entrada propia en el log.

## Criterios de evaluación

| Criterio | 1. Solo archivadas | 2. Todas | 3. Ninguna |
|---|---|---|---|
| Ruido en git y en `log.md` | Bajo | Alto: un commit por pregunta | Ninguno |
| Cronología útil de lo que aporta la wiki | Sí | Sí, mezclada con consultas sin valor | No |
| Una consulta modifica el repositorio | Nunca | Siempre | Nunca |
| Coherencia con ADR-0041 (archiva el propietario) | Total | Registra lo que el propietario no quiso conservar | Parcial |

## Decisión
- Una query que no se archiva **no modifica** el repositorio.
- Al confirmar un archivado, el sistema añade a `log.md` una entrada con el prefijo `query`, la pregunta y las páginas afectadas, en el mismo commit. La entrada y el mensaje de commit los genera el sistema, como en el ingest (ADR-0038).

## Consecuencias
- **Positivas:** `log.md` muestra lo que se incorporó a la wiki y por qué pregunta. Consultar es gratis para el repositorio.
- **Negativas / costes asumidos:** no queda registro de las preguntas sin archivar. Si se quiere un historial de consultas, sería un dato fuera de los repositorios de contenido (fuera de v1).
- **Impacto en otras secciones o issues:** §6.7 (Gitea \#14 (histórico): integra la entrada `query` en la gramática de `log.md`), §8.3 (Gitea \#20 (histórico): cronología).
