# ADR-0021 — Toda página escrita por un agente cita al menos una fuente o una página

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#6 (histórico) |
| Sustituye a | — |
| Requisitos derivados | FM-011 a FM-016 |

## Contexto
El borrador establece que "ninguna página se genera sin al menos una fuente citada" (§5), para evitar contenido no citable. Pero también dice que una respuesta valiosa se archiva "con fuente = la consulta/síntesis misma" (§7 Query), lo que contradice la regla. La issue Gitea \#6 (histórico) pide resolverlo.

Desde entonces la web es de escritura (ADR-0002), y el propietario puede escribir conocimiento propio que no procede de ninguna fuente registrada. La desconfianza hacia el output del modelo (borrador §2) se refiere al contenido de los agentes, no al del propietario.

## Opciones consideradas
1. **Obligatorio para agentes**: `sources` admite fuentes de `raw/` y una lista aparte admite páginas de la wiki. Una respuesta archivada cita las páginas en las que se basa. A un agente se le rechaza toda página sin ninguna referencia. El propietario puede guardar sin fuentes, y la página figura como "sin fuente" (estado calculado).
2. **Obligatorio siempre**: nadie puede guardar una página sin referencias. Para conocimiento propio, el propietario registra antes una fuente en `raw/`.
3. **Recomendado**: las referencias son opcionales para todos y su ausencia solo es un hallazgo del lint.

## Criterios de evaluación

| Criterio | 1. Obligatorio para agentes | 2. Obligatorio siempre | 3. Recomendado |
|---|---|---|---|
| Garantía sobre lo escrito por el modelo | Total | Total | Ninguna en la escritura |
| Fricción para el propietario | Ninguna | Alta | Ninguna |
| Resuelve el caso de las respuestas archivadas | Sí: citan páginas | Sí: citan páginas | No hace falta |
| Visibilidad del contenido sin respaldo | Estado calculado | No existe | Hallazgo del lint |

## Decisión
- El frontmatter distingue dos listas de referencias: `sources`, con las **fuentes** de `raw/` que respaldan la página, y `based_on`, con las **páginas** de la wiki en las que se basa.
- El sistema **rechaza** toda página escrita por un agente que no tenga al menos una referencia en `sources` o en `based_on`.
- El propietario **puede** guardar páginas sin referencias. Esas páginas figuran como **"sin fuente"**, un estado calculado (ALC-025).
- Una respuesta archivada (ALC-010) es una síntesis que referencia en `based_on` las páginas, y en `sources` las fuentes, que usó para responder. "La consulta misma" no es una fuente.

## Consecuencias
- **Positivas:** todo lo que escribe un agente es trazable hasta fuentes o páginas existentes. El propietario no tiene trabas para escribir conocimiento propio, y ese contenido sigue siendo identificable.
- **Negativas / costes asumidos:**
  - Una síntesis basada solo en páginas hereda la fiabilidad de esas páginas. El lint semántico (Gitea \#13 (histórico)) puede comprobar la cadena hasta las fuentes.
  - Para que una referencia valga, tiene que existir al escribir. Si luego se borra, queda rota (estado calculado).
- **Impacto en otras secciones o issues:** Gitea \#7 (histórico) (sintaxis de las cite-keys en `sources` y de las referencias entre vaults en `based_on`), Gitea \#11 (histórico) (el ingest siempre cita la fuente que ingiere), Gitea \#12 (histórico) (el archivado de respuestas usa `based_on`), Gitea \#13 (histórico) (hallazgos de páginas sin fuente y de referencias rotas), Gitea \#16 (histórico) (identificar si una escritura viene de un agente).
