# ADR-0066 — Una propuesta desfasada se trata como conflicto, y las propuestas no caducan

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#16 (histórico) |
| Sustituye a | — |
| Requisitos derivados | PERM-016 a PERM-018, PERM-021, PERM-022 |

## Contexto
Entre que un agente hace una propuesta y el propietario la aprueba, el vault puede cambiar: otra escritura, una sincronización o la aprobación de otra propuesta. CU-10 dejaba a Gitea \#16 (histórico) y Gitea \#17 (histórico) decidir si eso es un conflicto o invalida la propuesta. ADR-0011 y ALC-042 exigen que no se pierda ninguna versión y que los conflictos los resuelva el propietario.

## Opciones consideradas
1. **Conflicto, sin caducidad**: si ninguno de los ficheros de la propuesta ha cambiado desde su versión base, se aprueba aunque el vault haya cambiado, revalidándola sobre el estado actual. Si alguno ha cambiado, la propuesta pasa a conflicto y la resuelve el propietario. Las propuestas no caducan.
2. **Se invalida**: si cambió cualquier fichero de la propuesta, queda desfasada y el agente tiene que rehacerla.
3. **Conflicto y caducidad**: como la 1, pero las propuestas pendientes caducan a los N días.

## Criterios de evaluación

| Criterio | 1. Conflicto | 2. Se invalida | 3. Conflicto y caducidad |
|---|---|---|---|
| Coherencia con ADR-0011 y ALC-042 | Total | Se pierde el trabajo del agente | Total hasta la caducidad |
| Propuestas que se pueden aprobar aunque el vault cambie | Todas las que no chocan | Todas las que no chocan | Las que no chocan y no han caducado |
| Acumulación de propuestas olvidadas | Posible; se ven en la web | Posible | No |
| Complejidad | Media: reutiliza el flujo de conflictos | Baja | Media, más una configuración |

## Decisión
Al aprobar, el sistema revalida la propuesta sobre el estado actual del vault. Si no es válida, no se puede aprobar: solo rechazar. Si es válida y **ninguno** de sus ficheros ha cambiado desde su versión base, se confirma. Si **alguno** ha cambiado, la propuesta pasa al estado **`conflict`** y sigue el flujo de conflictos de §11 (CU-11), sin perder ninguna versión. Las propuestas **no caducan**: siguen pendientes hasta que el propietario las aprueba o las rechaza.

## Consecuencias
- **Positivas:** ningún trabajo del agente se pierde por un cambio ajeno, y los conflictos se resuelven en un único flujo.
- **Negativas / costes asumidos:** pueden acumularse propuestas antiguas; la web debe mostrar su antigüedad. Una propuesta antigua tiene más probabilidades de acabar en conflicto.
- **Impacto en otras secciones o issues:** §11 (Gitea \#17 (histórico): cómo se detecta que un fichero cambió desde la versión base y cómo se resuelve), §4.3 (CU-10).
