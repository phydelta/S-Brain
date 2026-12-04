# ADR-0085 — La web usa Blazor en modo servidor interactivo; el inicio de sesión, renderizado estático

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#20 (histórico) |
| Sustituye a | — |
| Requisitos derivados | UI-001 |

## Contexto
DEP-004 fija Blazor y deja a Gitea \#20 (histórico) el modo de renderizado. La web corre en el mismo proceso que el núcleo (ARQ-002) y lo invoca en proceso, sin la API HTTP (ARQ-003). La sesión del propietario va en una cookie que se fija en una respuesta HTTP (SEC-012). Hay un solo usuario, en la LAN o la VPN (ADR-0004, ADR-0006).

## Opciones consideradas
1. **Servidor interactivo** (Interactive Server): la interfaz se ejecuta en el servidor y se actualiza por una conexión en tiempo real.
2. **WebAssembly**: la interfaz se ejecuta en el navegador.
3. **Automático**: empieza en el servidor y pasa a WebAssembly cuando se ha descargado.

## Criterios de evaluación

| Criterio | 1. Servidor | 2. WebAssembly | 3. Automático |
|---|---|---|---|
| Usa el núcleo en proceso (ARQ-003) | Sí | No: necesitaría una API para la web | Solo en la parte de servidor |
| Carga inicial | Ligera | Descarga del runtime | Ligera, luego descarga |
| Depende de la conexión con el servidor | Sí, continua | Solo para los datos | Mixto |
| Escala a muchos usuarios | Limitada | Buena | Buena |
| Complejidad | Baja | Media | Alta: dos modos que probar |

## Decisión
Se adopta la **opción 1**. Toda la web interactiva usa **Blazor Interactive Server**. Las páginas de inicio de sesión y de fijar la contraseña se sirven con **renderizado estático en el servidor**, porque fijan la cookie de sesión en una respuesta HTTP.

## Consecuencias
- **Positivas:** la web llama al núcleo directamente; no hay una segunda API ni lógica duplicada en el navegador.
- **Negativas / costes asumidos:** si se corta la conexión con el servidor, la interfaz deja de responder hasta reconectar; hay que evitar perder lo que se está editando (UI-041). No escalaría a muchos usuarios, que no es un objetivo (ADR-0006).
- **Impacto en otras secciones o issues:** DEP-004 (nota resuelta), SEC-008 y SEC-015 (la conexión en tiempo real exige sesión y comprueba el origen).
