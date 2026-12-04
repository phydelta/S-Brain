# ADR-0019 — Renombrar reescribe los enlaces; borrar avisa y pide confirmación

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | #5 |
| Sustituye a | — |
| Requisitos derivados | VAULT-017 a VAULT-020 |

## Contexto
La issue #5 pregunta qué pasa con los enlaces entrantes cuando una página se renombra o se mueve, y si se permite borrar páginas. Con el ADR-0018, mover una página de carpeta ya no afecta a los enlaces: solo importa el cambio de slug. Los enlaces rotos son estado computado (ALC-025) y los detecta el lint.

## Opciones consideradas
**Renombrar:**
1. **Reescritura automática**: renombrar es una operación del sistema que reescribe todos los enlaces entrantes, sin LLM.
2. **Alias en el frontmatter**: la página conserva sus nombres anteriores (`aliases:`) y los enlaces viejos siguen resolviendo.
3. **Ambas.**

**Borrar:**
1. **Borrado con aviso**: se permite. El sistema muestra antes los enlaces entrantes y pide confirmación; los que queden pasan a ser enlaces rotos.
2. **Bloquear si hay enlaces**: no se puede borrar mientras otras páginas la enlacen.
3. **Archivar en vez de borrar**: la página se marca como archivada y sigue resolviendo enlaces.

## Criterios de evaluación

| Criterio | Reescritura | Alias | Ambas |
|---|---|---|---|
| Enlaces tras renombrar | Con el nombre nuevo | Con nombres antiguos | Con el nombre nuevo |
| Datos que se acumulan | Ninguno | Alias que crecen sin fin | Alias |
| Ficheros que toca la operación | La página y las que la enlazan | Solo la página | Todos |
| Enlaces externos al sistema | Se rompen | Siguen resolviendo | Siguen resolviendo |

| Criterio | Borrado con aviso | Bloquear | Archivar |
|---|---|---|---|
| Esfuerzo para borrar | Bajo | Alto: hay que editar cada página que enlaza | Bajo |
| Enlaces rotos posibles | Sí, visibles en el lint | No | No |
| La wiki se limpia de verdad | Sí (git conserva el historial) | Sí | No: se acumulan páginas archivadas |

## Decisión
- **Renombrar** una página (cambiar su slug) es una operación del sistema que **reescribe automáticamente todos los enlaces entrantes**, del mismo vault y de los demás vaults de la instalación. No se usan alias en v1. Un renombrado hecho por edición externa no se repara solo: sus enlaces rotos los señala el lint.
- **Borrar** una página está permitido. Antes de confirmar, el sistema **muestra los enlaces entrantes y pide confirmación explícita**. Los enlaces que queden pasan a ser enlaces rotos (ALC-025). El historial de git conserva la página borrada.

## Consecuencias
- **Positivas:** la wiki no acumula alias ni páginas archivadas. Los enlaces se mantienen correctos sin intervención y sin LLM (ALC-037 no se ve afectado).
- **Negativas / costes asumidos:**
  - Un renombrado toca varias páginas: si alguna está en conflicto o pendiente de propuesta, la operación es más delicada (#16, #17).
  - Los enlaces desde fuera del sistema (marcadores del navegador, notas externas) se rompen al renombrar.
  - Si los enlaces entrantes están en vaults de otro repositorio, hace falta un commit por repositorio y la operación no es atómica entre repositorios.
- **Impacto en otras secciones o issues:** #7 (qué cuenta como enlace que se reescribe: wikilinks, enlaces entre vaults, citas a páginas), #15 (operaciones de renombrar y borrar en MCP y confirmación explícita), #16 (si un agente puede renombrar o borrar directamente o solo proponerlo), #17 (renombrado concurrente con otras escrituras), #20 (pantallas de renombrar y borrar).
