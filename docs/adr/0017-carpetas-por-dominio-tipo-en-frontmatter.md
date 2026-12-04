# ADR-0017 — Carpetas libres por dominio; el tipo de página va en el frontmatter

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#5 (histórico) |
| Sustituye a | — |
| Requisitos derivados | VAULT-008, VAULT-009, VAULT-010, VAULT-022 |

## Contexto
El borrador clasifica las páginas por tipo en carpetas fijas (`wiki/entities/`, `wiki/concepts/`, `wiki/sources/`, `wiki/diagrams/`, §5) y más adelante propone subcarpetas por dominio (`wiki/redes/`, `wiki/backend/`, §11.1) para que el vault escale. La issue Gitea \#5 (histórico) señala dos problemas:
- El enum de tipos incluye `synthesis`, pero no existe `wiki/syntheses/`, y no está claro dónde van las respuestas archivadas de una query (ALC-010).
- No se dice qué eje manda cuando conviven tipo y dominio: `wiki/<dominio>/<tipo>/` o al revés.

Además, el tipo ya se declara obligatoriamente en el frontmatter (borrador §5, Gitea \#6 (histórico)). Si también lo indica la carpeta, son dos fuentes de verdad.

## Opciones consideradas
1. **Dominio libre, tipo en frontmatter**: `wiki/` admite subcarpetas libres (dominios) y el tipo de página va solo en el frontmatter. La carpeta no tiene significado para el sistema.
2. **Tipo primero**: carpetas fijas por tipo (`entities/`, `concepts/`, `sources/`, `syntheses/`, `diagrams/`), con dominios opcionales dentro.
3. **Dominio y luego tipo**: `wiki/<dominio>/<tipo>/`.

## Criterios de evaluación

| Criterio | 1. Dominio libre | 2. Tipo primero | 3. Dominio y tipo |
|---|---|---|---|
| Fuentes de verdad sobre el tipo | Una (frontmatter) | Dos (carpeta y frontmatter) | Dos |
| Cambiar el tipo de una página | Editar el frontmatter | Mover el fichero | Mover el fichero |
| Agrupar por tema, como pide §11.1 del borrador | Directo | Disperso entre carpetas de tipo | Directo |
| Lugar para síntesis y respuestas archivadas | Cualquier carpeta | Hace falta una carpeta nueva | Hace falta una carpeta nueva por dominio |
| Navegar por tipo sin el sistema (ALC-012) | Solo con búsqueda | Directo | Directo |
| Reglas que validar | Formato de nombres | Carpeta coherente con tipo | Ídem, en dos niveles |

## Decisión
Dentro de `wiki/`, las páginas se organizan en **subcarpetas libres**, normalmente por dominio y a cualquier profundidad. El **tipo de página se declara solo en el frontmatter** (§6.3), y **la carpeta no tiene significado para el sistema**. El mismo criterio se aplica a `raw/`: subcarpetas libres, sin significado salvo la carpeta reservada `raw/assets/`.

## Consecuencias
- **Positivas:**
  - Una sola fuente de verdad para el tipo. Las síntesis y las respuestas archivadas van donde corresponda por tema.
  - El vault crece por dominios, como pide el borrador (§11.1), sin una matriz de carpetas de tipo.
  - Combinado con el ADR-0018 (nombre único en el vault), mover una página de carpeta no rompe ningún enlace.
- **Negativas / costes asumidos:**
  - Sin el sistema, ver "todas las entidades" exige buscar en el frontmatter, no abrir una carpeta.
  - La organización por dominios depende de la disciplina de quien escribe. Las reglas de cada vault (`schema/AGENTS.md`, Gitea \#10 (histórico)) pueden recomendar dominios.
- **Impacto en otras secciones o issues:** Gitea \#6 (histórico) (el tipo en el frontmatter es obligatorio y es el único que cuenta), Gitea \#10 (histórico) (la plantilla de `AGENTS.md` describe los dominios del vault), Gitea \#14 (histórico) (índices jerárquicos por carpeta), Gitea \#20 (histórico) (la web ofrece vistas por tipo calculadas a partir del frontmatter).
