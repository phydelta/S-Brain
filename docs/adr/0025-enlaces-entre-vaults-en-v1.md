# ADR-0025 — Enlaces y citas entre vaults desde v1

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#7 (histórico) |
| Sustituye a | — |
| Requisitos derivados | LNK-010 |

## Contexto
El borrador propone `[[vault:pagina]]` para enlazar entre vaults (§11.5) y deja abierto si se admite desde el principio o solo cuando se divida el primer vault (§12). En ese momento, un vault no clonado por un consumidor se mostraba como "no resoluble".

Desde entonces:
- los nombres de vault son únicos en la instalación (REPO-016);
- la identidad de un vault no depende de su repositorio (REPO-017);
- todos los canales ven todos los vaults (REPO-022, ADR-0016), así que ya no existe el caso "vault no clonado por este consumidor";
- renombrar una página ya reescribe los enlaces de otros vaults (VAULT-018).

## Opciones consideradas
1. **Desde v1**: `[[vault:slug]]` para páginas y `[@vault:clave]` para fuentes de otro vault. Lo mismo en `based_on` y en `sources`.
2. **Fuera de v1**: solo enlaces dentro del vault. Se añadirían al dividir el primer vault.

## Criterios de evaluación

| Criterio | 1. Desde v1 | 2. Fuera de v1 |
|---|---|---|
| Coste adicional | Bajo: lo necesario ya está fijado en §6.1 y §6.2 | Nulo ahora; después habría que reabrir esta sección |
| Dividir un vault sin perder conexiones | Posible desde el principio | Exige esperar a la ampliación |
| Comportamiento si el vault destino no existe | Enlace roto, como cualquier otro | — |

## Decisión
Los **enlaces y citas entre vaults** se admiten **desde v1**, con un prefijo con el nombre del vault: `[[vault:slug]]`, `![[vault:imagen.png]]`, `[@vault:clave]`, y las mismas formas sin corchetes en `based_on`, `sources` y `source`. Una referencia sin prefijo se resuelve en el vault de la página que la contiene. Si el vault destino no existe en la instalación, la referencia es una **referencia rota** más (ALC-025), sin otro tratamiento especial.

## Consecuencias
- **Positivas:** dividir un vault no pierde conexiones. La búsqueda federada (Gitea \#19 (histórico)) y el grafo pueden cruzar vaults desde v1.
- **Negativas / costes asumidos:**
  - Los enlaces entre vaults no los resuelve Obsidian (ADR-0023).
  - Una referencia de otro vault puede romperse por cambios en ese vault, y se detecta igual que las demás.
- **Impacto en otras secciones o issues:** Gitea \#19 (histórico) (grafo y backlinks entre vaults, búsqueda federada), Gitea \#20 (histórico) (presentación de enlaces entre vaults), Gitea \#13 (histórico) (comprobación de referencias entre vaults), y una futura vista por consumidor (ADR-0016): si un consumidor no ve un vault, sus enlaces a él se mostrarían como no resolubles sin revelar si el vault existe.
