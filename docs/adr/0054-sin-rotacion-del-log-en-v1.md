# ADR-0054 — Sin rotación de `log.md` en v1

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#14 (histórico) |
| Sustituye a | — |
| Requisitos derivados | IDX-019, IDX-027 |

## Contexto
El borrador (§5, §11.1) propone rotar `log.md` a `log/AAAA-MM.md`, un fichero por mes, cuando crezca, para que el agente no tenga que leerlo entero. Con ADR-0053 solo el sistema escribe en el log, y el agente lo lee por MCP con filtros por fecha, operación y número de entradas (IDX-027): nunca necesita el fichero entero.

## Opciones consideradas
1. **Sin rotación en v1**: un único `log.md`. La rotación queda fuera de v1, con la carpeta `log/` reservada.
2. **Mensual, siempre**: en la primera entrada de cada mes, el sistema mueve las de meses anteriores a `log/AAAA-MM.md`, en el mismo commit.
3. **Por umbral**: rotación mensual cuando `log.md` supera N entradas, configurable en `vault.yaml`.

## Criterios de evaluación

| Criterio | 1. Sin rotación | 2. Mensual | 3. Por umbral |
|---|---|---|---|
| Contexto del agente | Resuelto por MCP | Resuelto por ficheros y por MCP | Resuelto por ficheros y por MCP |
| Complejidad (escritura, lectura, lint) | Mínima | Media | Media, más una configuración |
| Ficheros en vaults poco activos | Uno | Muchos pequeños | Uno hasta el umbral |
| Commits que mueven entradas | Ninguno | Uno al mes | Al cruzar el umbral |

## Decisión
En v1 cada vault tiene **un único `log.md`**, sin rotación. El nombre `log/` en la raíz del vault queda reservado para una rotación futura. Si se añade, conservará la gramática de las entradas.

## Consecuencias
- **Positivas:** un solo fichero que escribir, leer y comprobar. Ningún commit mueve entradas.
- **Negativas / costes asumidos:** en un vault muy activo, `log.md` crece sin límite. Se mitiga con la lectura filtrada por MCP y en la web. Con unas pocas entradas al día, el fichero sigue siendo manejable durante años.
- **Impacto en otras secciones o issues:** §6.7.7 (fuera de alcance), §13 (Gitea \#21 (histórico): tamaño de los ficheros de un vault).
