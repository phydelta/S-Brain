# ADR-0038 — La entrada de `log.md` y el mensaje de commit de un ingest los genera el sistema

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#11 (histórico) |
| Sustituye a | — |
| Requisitos derivados | ING-027, ING-033 a ING-036 |

## Contexto
El borrador (§7) pide que cada ingest añada a `log.md` una entrada con un prefijo parseable, `## [YYYY-MM-DD] ingest | <título>`, y que se haga commit y push. La issue Gitea \#11 (histórico) pide la gramática completa de esa entrada y del mensaje de commit.

Si las escribe el agente, el formato depende de que siga las reglas, y la entrada puede no coincidir con lo que de verdad se confirmó (por ejemplo, listar una página que al final no se escribió). Con el conjunto atómico (ADR-0037), el sistema ya conoce todos los datos: la fuente, las páginas creadas y modificadas, las imágenes añadidas y la fecha.

## Opciones consideradas
1. **Las genera el sistema**: el agente aporta solo un resumen opcional de una línea. El sistema escribe la entrada de `log.md` y el mensaje de commit a partir del conjunto confirmado.
2. **Las escribe el agente**: el conjunto incluye la entrada de `log.md` y el mensaje de commit, y el sistema valida su formato.

## Criterios de evaluación

| Criterio | 1. Sistema | 2. Agente |
|---|---|---|
| Coincidencia con lo confirmado | Garantizada | Depende del agente |
| Formato disciplinado (borrador §2) | Por construcción | Por validación |
| Libertad para describir el ingest | Un resumen de una línea | Total |
| Errores de formato que rechazar | Ninguno | Posibles en cada ingest |

## Decisión
- El sistema **genera** la entrada de `log.md` y el mensaje de commit de cada ingest a partir del conjunto confirmado. El agente **no** escribe en `log.md`.
- El agente **puede** aportar un resumen de una línea, que se incluye en los dos.
- Las claves de la entrada y los prefijos del commit son fijos en todos los vaults (ALC-031). Los valores (título, resumen) van en el idioma del contenido.
- El registro de una fuente también tiene un mensaje de commit generado por el sistema, que lleva la nota de ingest del propietario si la hay (ADR-0036).

## Consecuencias
- **Positivas:** `log.md` y el historial de git son fiables y se pueden procesar sin LLM. La web puede construir la cronología a partir de ellos.
- **Negativas / costes asumidos:** el agente no puede ampliar la entrada del log más allá del resumen. Lo que quiera contar del ingest va en las páginas.
- **Impacto en otras secciones o issues:** §6.7 (Gitea \#14 (histórico): la gramática general de `log.md`, su rotación y si el registro de fuentes también deja entrada), §11 (Gitea \#17 (histórico): los *trailers* de autoría, ALC-027).
