# ADR-0041 — Una respuesta se archiva solo a petición del propietario, según la política de §9

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#12 (histórico) |
| Sustituye a | — |
| Requisitos derivados | QRY-008, QRY-009, QRY-020, QRY-021 |

## Contexto
El borrador (§2, §7) pide que «las respuestas buenas se archiven de vuelta en la wiki» como páginas nuevas, para que el conocimiento se acumule (ALC-010). La issue Gitea \#12 (histórico) pregunta quién decide que una respuesta es valiosa y si el archivado va siempre como propuesta.

En Gitea \#1 (histórico) se decidió que las queries con LLM solo se hacen desde Claude Code y que el archivado se hace por MCP (ADR-0005). Para el ingest, la supervisión ocurre en la sesión y la escritura sigue la política de §9 (ADR-0036). Lo que escribe un agente queda como no revisado (FM-021).

## Opciones consideradas
1. **Decide el propietario; escritura según §9**: solo se archiva cuando el propietario lo pide. El agente puede sugerirlo. La página se escribe directamente o como propuesta según §9.
2. **Decide el agente; escritura según §9**: el agente archiva por iniciativa propia cuando considera que la respuesta tiene valor.
3. **Decide el propietario; siempre como propuesta**: toda respuesta archivada pasa por una propuesta que se aprueba en la web.

## Criterios de evaluación

| Criterio | 1. Propietario, §9 | 2. Agente, §9 | 3. Propietario, propuesta |
|---|---|---|---|
| Riesgo de llenar la wiki de síntesis poco útiles | Bajo | Alto | Bajo |
| Fricción | Baja: una petición en la sesión | Ninguna | Alta: salta a la web en cada archivado |
| Coherencia con el ingest (ADR-0036) | Total | Baja | Baja |
| El propietario ve lo archivado | En la sesión, y como «no revisada» | Solo como «no revisada» | Al aprobar |

## Decisión
- Una respuesta se archiva **solo cuando el propietario lo pide**. El agente puede sugerirlo, pero no archiva por su cuenta.
- La página se escribe **según la política de §9**: de forma directa o como propuesta. Si §9 exige propuesta para cualquier cambio del archivado, todo el archivado va como una sola propuesta (como en ADR-0037).

## Consecuencias
- **Positivas:** la wiki solo crece con lo que el propietario considera valioso. El flujo es el mismo que el del ingest.
- **Negativas / costes asumidos:** el sistema no puede comprobar que el archivado lo pidió el propietario. Lo mitigan la política de §9 y el estado «no revisada».
- **Impacto en otras secciones o issues:** §6.8 (las reglas comunes describen cuándo archivar), §9 (Gitea \#16 (histórico)).
