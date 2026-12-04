# ADR-0040 — El sistema no descarga URLs en v1; las fuentes web las obtiene el agente

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#11 (histórico) |
| Sustituye a | — |
| Requisitos derivados | ING-005, ING-006 |

## Contexto
La issue Gitea \#11 (histórico) pregunta cómo llega al sistema una fuente web: como contenido subido, como URL que el sistema descarga o como ruta ya existente en `raw/`. §6.5.5 dejó para Gitea \#11 (histórico) el registro de una fuente a partir de una URL.

El sistema solo es accesible por LAN o VPN (ADR-0004). Un servidor que descarga URLs arbitrarias necesita salida a internet y controles para no hacer peticiones a la red interna. Claude Code, en cambio, ya sabe obtener páginas web y convertirlas a texto, y corre en el equipo del propietario.

## Opciones consideradas
1. **Las obtiene el agente**: el sistema no descarga URLs. Claude Code obtiene el contenido y lo registra como fichero (`.md`, `.html` o `.pdf`). La URL de origen se anota en la página `source`.
2. **Las descarga el sistema**: la web y el MCP aceptan una URL; el sistema la descarga sin LLM y guarda la captura en `raw/`.
3. **Ninguno en v1**: solo se registran ficheros. Quien quiera una página web la guarda antes como fichero.

## Criterios de evaluación

| Criterio | 1. Agente | 2. Sistema | 3. Ninguno |
|---|---|---|---|
| Superficie de ataque del servidor | Sin cambios | Peticiones salientes a sitios arbitrarios | Sin cambios |
| Fuentes web desde la web | No: hay que guardar el fichero | Sí | No |
| Fuentes web desde Claude Code | Sí | Sí | No, salvo guardando antes el fichero |
| Fidelidad de la captura | La que dé la herramienta del agente | Captura del HTML original | La que elija el propietario |

## Decisión
- El sistema **no descarga** contenido a partir de una URL en v1, ni desde la web ni desde MCP.
- Una fuente web se registra como un fichero más. Si la obtiene Claude Code, la registra por MCP como fichero.
- La página `source` de una fuente obtenida de la web indica la URL de origen y la fecha en que se obtuvo.

## Consecuencias
- **Positivas:** el servidor no necesita salida a internet ni protección contra peticiones a la red interna.
- **Negativas / costes asumidos:**
  - Desde la web no se puede registrar una URL: el propietario guarda antes la página como fichero o pide a Claude Code que la registre.
  - La captura depende de la herramienta del agente. Si convierte la página a markdown, la fuente no es el HTML original.
- **Impacto en otras secciones o issues:** §6.5.5 (queda resuelto), §8.3 (Gitea \#20 (histórico): la subida solo acepta ficheros), §10 (Gitea \#18 (histórico): sin tráfico saliente por esta causa).
