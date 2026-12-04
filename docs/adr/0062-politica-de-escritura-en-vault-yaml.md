# ADR-0062 — Política de escritura de los agentes en `vault.yaml`: directo salvo borrar y retirar

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#16 (histórico) |
| Sustituye a | — |
| Requisitos derivados | PERM-005 a PERM-011; amplía REPO-018 |

## Contexto
ADR-0009 introduce las propuestas en v1 y deja a Gitea \#16 (histórico) decidir qué exige propuesta. El borrador (§2, §10) habla de permisos por cliente y pone como ejemplo que `type: entity` siempre requiera confirmación. ADR-0032 establece que las reglas que aplica el sistema van en `vault.yaml`, y ADR-0034 que un agente nunca escribe `vault.yaml` sin propuesta, así que el agente no puede relajar su propia política. MCP-032 ya exige dos pasos para borrar y retirar por MCP, y FM-021 marca como no revisado todo lo que escribe un agente.

## Opciones consideradas
1. **Directo salvo borrar y retirar**: por defecto, crear, modificar, ingerir, archivar, renombrar y registrar se confirman; borrar páginas y retirar fuentes quedan como propuesta. Cada vault puede cambiarlo por operación y por tipo de página.
2. **Todo directo por defecto**: el control es a posteriori (FM-021) y por la confirmación en dos pasos.
3. **Todo como propuesta por defecto**: nada entra sin aprobación en la web.

## Criterios de evaluación

| Criterio | 1. Directo salvo borrar y retirar | 2. Todo directo | 3. Todo propuesta |
|---|---|---|---|
| Fluidez del ingest y del archivado supervisados (ADR-0036) | Alta | Alta | Baja: cada ingest pasa por la web |
| Operaciones que rompen referencias de otras páginas | Revisadas en la web | Solo con la conformidad dada en la sesión | Revisadas |
| Reversibilidad de lo que se escribe directamente | Alta: git lo conserva todo y la página queda no revisada | Igual, más borrados | — |
| Ajuste por vault | Sí | Sí | Sí |

## Decisión
- La política de escritura de los agentes se declara en la clave **`policy`** de `vault.yaml`, con un modo (`direct` o `propose`) por **operación** y por **tipo de página**.
- Por defecto, todas las operaciones son `direct` salvo **`delete_page`** y **`retire_source`**, que son `propose`. Todos los tipos de página son `direct`.
- Un cambio queda como propuesta si el agente lo pide (`propose`), si su operación es `propose` o si toca una página de un tipo `propose`: **gana la opción más restrictiva**.
- Si el sistema no puede leer la política de un vault, trata como propuesta toda escritura de un agente en él.
- La política solo se aplica a los agentes. Los ficheros de reglas (`schema/AGENTS.md`, `vault.yaml`) son siempre propuesta (ADR-0034), y ninguna política lo cambia.

## Consecuencias
- **Positivas:** el trabajo habitual con Claude Code no exige ir a la web, y las operaciones que rompen referencias se revisan por defecto. El ejemplo del borrador (`entity: propose`) se expresa directamente.
- **Negativas / costes asumidos:** por defecto, lo que escribe un agente entra sin revisión previa; se revisa después (FM-021). Un vault que quiera más control tiene que declararlo.
- **Impacto en otras secciones o issues:** §6.1 (REPO-018: esquema de `vault.yaml`), §6.8 (SCH-005: la política va en el contexto del vault), §8.2 (MCP-022), §8.3 (Gitea \#20 (histórico): edición de la política desde la web).
