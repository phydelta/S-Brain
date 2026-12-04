# ADR-0033 — Las reglas comunes las genera el sistema; `AGENTS.md` solo contiene lo propio del vault

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#10 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SCH-004 a SCH-013, SCH-019, SCH-021, SCH-022 |

## Contexto
El borrador (§5, §10, §12) preveía un `schema/AGENTS.md` por vault con todas las reglas del agente, entregado por la herramienta MCP `get_instructions`, y dejaba abierto su formato y si hay herencia entre vaults.

Buena parte de esas reglas son comunes a todos los vaults y las fija esta especificación: tipos de página y frontmatter (§6.3), nombres (§6.2.3), enlaces y citas (§6.4), fuentes (§6.5), diagramas (§6.6) y los flujos de ingest, query y lint (§7). Cambian con cada versión del sistema, y el sistema ya las aplica al validar. Lo que de verdad varía por vault es su propósito, sus dominios, su vocabulario y su estilo.

## Opciones consideradas
1. **Reglas comunes generadas por el sistema + `AGENTS.md` propio**: el sistema entrega las reglas comunes de su versión junto con el `AGENTS.md` del vault, que solo contiene lo propio.
2. **Cada vault autocontenido**: al crear el vault se copia una plantilla completa, reglas comunes incluidas.
3. **Plantilla global + overrides**: un `AGENTS.md` global y cada vault sobrescribe secciones.

## Criterios de evaluación

| Criterio | 1. Del sistema + propio | 2. Autocontenido | 3. Global + overrides |
|---|---|---|---|
| Reglas comunes al día con la versión del sistema | Siempre | Hay que actualizar cada vault | Hay que actualizar el global |
| Coherencia con la validación | Alta: salen de las mismas definiciones | Puede divergir | Puede divergir |
| Utilizable sin el sistema (ALC-012) | Solo la parte propia | Completo | Depende de dónde viva el global |
| Complejidad | Baja | Baja | Fusión de secciones, ubicación del global |

## Decisión
- El sistema **genera las reglas comunes** de su versión, a partir de las mismas definiciones que usa para validar siempre que sea posible.
- Las **instrucciones de un vault** que recibe el agente son: las reglas comunes, el contexto del vault (nombre, idioma, otros vaults, reglas de `vault.yaml` que le afecten) y el contenido de `schema/AGENTS.md`, en ese orden. Si se contradicen, prevalecen las reglas comunes.
- `schema/AGENTS.md` contiene **solo lo propio del vault** y no repite las reglas comunes. Se crea desde una plantilla con secciones recomendadas (Anexo C).
- No hay herencia entre vaults: cada `AGENTS.md` es independiente.

## Consecuencias
- **Positivas:** las reglas que lee el agente no se quedan desfasadas respecto a lo que el sistema valida. `AGENTS.md` es corto y se centra en lo que solo el propietario sabe.
- **Negativas / costes asumidos:**
  - Abriendo un vault fuera del sistema (edición externa con un agente) solo se tiene la parte propia. Las reglas comunes están en esta especificación.
  - El sistema tiene que mantener el texto de las reglas comunes en cada idioma admitido.
- **Impacto en otras secciones o issues:** Gitea \#15 (histórico) (herramienta de instrucciones e `instructions` del servidor MCP), Gitea \#11 (histórico), Gitea \#12 (histórico) y Gitea \#13 (histórico) (los flujos de §7 forman parte de las reglas comunes), Gitea \#14 (histórico) (reglas de `index.md` y `log.md`).
