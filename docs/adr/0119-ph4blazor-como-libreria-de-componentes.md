# ADR-0119 — Ph4Blazor como librería de componentes de la web

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-12-05 |
| Decisor | phydelta |
| Issue | #39 |
| Sustituye a | — |
| Requisitos derivados | — (precisa DEP-004 y DEP-005 en sus notas; condiciona UI-001, UI-027, UI-032, UI-033, DIAG-015, SEC-037 y SEC-038) |

## Contexto

La web de v0 (§8.3) está construida con HTML y CSS propios sobre Blazor (DEP-004, UI-001). El hito v0.1 la rehace sobre una librería de componentes para mejorar el marco común, la lectura, el editor y las vistas de estado (#40 a #44, #47) sin multiplicar el código de interfaz propio.

El propietario mantiene **Ph4Blazor**, una librería de componentes Blazor para `net11.0` (0.5.0-beta.1 o posterior) con estos paquetes:

- `Ph4Blazor`: componentes base.
- `Ph4Blazor.Icons`: iconos.
- `Ph4Blazor.Themes.Bootstrap` y `Ph4Blazor.Themes.Phoenix`: temas.
- `Ph4Blazor.Integrations.CodeEditor`: editor de código basado en CodeMirror 6.
- `Ph4Blazor.Charts`: gráficos.

Hasta ahora Ph4Blazor es de uso privado, sin licencia de distribución, y su registro NuGet solo es accesible en la red local del propietario. S-Brain, en cambio, es un repositorio público: su CI (**PR validation**, GitHub Actions) y la construcción de su imagen Docker (DEP-014, ADR-0103) se ejecutan fuera de esa red, y la imagen incluye las DLL de todas sus dependencias. Ph4Blazor#109 propone publicar Ph4Blazor en GitHub con licencia MIT y sus paquetes en nuget.org, sin el tema Phoenix, que deriva de una plantilla comercial.

Restricciones vigentes que la decisión **DEBE** respetar:

- DEP-004 y UI-001: Blazor en modo servidor interactivo, con el inicio de sesión y fijar la contraseña en renderizado estático.
- DEP-005: el JavaScript **propio** se limita a integrar librerías de terceros.
- DIAG-015 y SEC-037: la web no carga ningún recurso que no sirva el propio servicio.
- SEC-038 y ADR-0094: CSP solo del propio origen, sin scripts en línea salvo los que exija Blazor o el tema (con *nonce* o hash), sin elementos `<style>` en línea y con atributos `style` admitidos.
- El repositorio no publica secretos ni rutas o direcciones privadas (AGENTS.md).

## Opciones consideradas

Librería de componentes:

1. **HTML y CSS propios**, como en v0.
2. **Otra librería pública de componentes Blazor** (por ejemplo, MudBlazor o Fluent UI Blazor).
3. **Ph4Blazor.**

Distribución de los paquetes de Ph4Blazor (solo si se elige la opción 3):

- **a. nuget.org con licencia MIT**, al completarse Ph4Blazor#109.
- **b. GitHub Packages con credencial** en los secretos del repositorio y un secreto de BuildKit en Docker, manteniendo la licencia privada ampliada para S-Brain.
- **c. `.nupkg` versionados en el repositorio** como fuente local, con una licencia que permita redistribuirlos.

## Criterios de evaluación

Criterios decisivos: *mantenible por el propietario* y *restaurable sin credenciales ni red privada*, porque el repositorio y su CI son públicos.

| Criterio | 1. HTML/CSS propios | 2. Otra librería pública | 3. Ph4Blazor |
|---|---|---|---|
| Mantenible por el propietario | Todo el código de interfaz es de S-Brain | Depende de un proyecto ajeno y de su ritmo | Librería propia; los fallos se corrigen en origen |
| Componentes para v0.1 (marco, editor, grafo) | Hay que escribirlos | Amplios, pero el editor de código y el grafo requieren paquetes adicionales | Incluye editor (CodeMirror 6) y gráficos |
| JavaScript propio de S-Brain (DEP-005) | Crece con cada vista interactiva | Lo aporta la librería | Lo aporta la librería |
| Encaje con la CSP vigente (SEC-038) | Controlado | Variable según la librería | Por verificar en #40; se corrige en origen |
| Madurez | — | Alta | Beta (0.5.0-beta.1) |

| Criterio | a. nuget.org | b. GitHub Packages | c. `.nupkg` en el repo |
|---|---|---|---|
| Restaura sin credenciales (desarrollo, CI, Docker) | Sí | No: PAT en secretos y secreto de BuildKit | Sí |
| PR desde forks | Funcionan | No restauran (los secretos no se exponen a forks) | Funcionan |
| Licencia válida para la imagen pública | MIT | Exige ampliar la licencia privada igualmente | Exige licencia redistribuible |
| Cambios en el workflow y el `Dockerfile` | Ninguno | Autenticación en ambos | `nuget.config` y binarios en git |
| Coste en el repositorio | Ninguno | Ninguno | El historial crece con cada versión |

## Decisión

La web de S-Brain se construye sobre **Ph4Blazor** (opción 3), consumida **solo como paquetes publicados en nuget.org bajo licencia MIT** (opción a):

1. **Paquetes adoptados:** `Phydelta.Ph4Blazor`, `Phydelta.Ph4Blazor.Icons`, `Phydelta.Ph4Blazor.Themes.Bootstrap`, `Phydelta.Ph4Blazor.Integrations.CodeEditor` (editor de UI-032 y UI-033) y `Phydelta.Ph4Blazor.Charts` (grafo local de UI-027, que se adelanta a v0.1 en #47). El tema **Phoenix no se adopta**: deriva de una plantilla comercial y no puede distribuirse en un repositorio ni en una imagen públicos.
2. **Versión:** 0.5.0-beta.1 o posterior, con `net11.0`, fijada a una versión exacta en cada `PackageReference`, como el resto de dependencias. Todos los paquetes de Ph4Blazor usan la misma versión.
3. **Fuente de paquetes:** nuget.org es la única fuente. El repositorio **NO DEBE** referenciar el registro privado de Ph4Blazor ni ninguna otra fuente privada, credencial, ruta o dirección de la red local. Un `nuget.config` en la raíz limita las fuentes a nuget.org (`<clear/>` más nuget.org, con `packageSourceMapping`), de modo que el restore es igual en todas partes.
4. **Restauración:**
   - **Desarrollador:** `dotnet restore SBrain.sln`, sin configuración adicional. Para probar una versión de Ph4Blazor aún no publicada, el desarrollador **PUEDE** usar una fuente local fuera del repositorio (`dotnet restore --source …`), pero ningún cambio que dependa de ella se fusiona.
   - **PR validation:** el `dotnet restore SBrain.sln --nologo` actual, sin secretos ni pasos nuevos.
   - **`Dockerfile`:** la etapa `build` actual restaura desde nuget.org durante `dotnet publish`, sin secretos de BuildKit; solo se añade `COPY nuget.config` antes de la publicación.
5. **Licencia:** Ph4Blazor y todos los paquetes adoptados **DEBEN** estar publicados bajo MIT antes de que una PR los incorpore. La imagen Docker conserva los avisos de licencia incluidos en los paquetes.
6. **Condición de entrada:** mientras Ph4Blazor#109 no publique los paquetes en nuget.org con licencia MIT, #40 y las issues que dependen de ella siguen bloqueadas. Esta decisión no autoriza ninguna fuente transitoria.
7. **Coherencia con los requisitos vigentes**, que esta decisión no relaja:
   - El JavaScript y el CSS de Ph4Blazor y de CodeMirror 6 son **de terceros** y se sirven desde el propio origen como recursos estáticos del paquete (`_content/Ph4Blazor…`). No cuentan como JavaScript propio a efectos de DEP-005; el código de S-Brain sigue limitado a la integración.
   - Mermaid sigue servido por el sistema en su versión fijada (DIAG-015, DIAG-008). Ph4Blazor no lo sustituye ni lo empaqueta.
   - UI-001 se mantiene: los componentes interactivos se usan en Interactive Server, y las páginas de inicio de sesión y de fijar la contraseña quedan en renderizado estático, sin depender de componentes que exijan interactividad.
   - **Verificación de la CSP en #40:** se comprueba que Ph4Blazor, su tema, CodeMirror 6 y Charts no cargan nada de una CDN, no usan scripts en línea sin *nonce* o hash ni insertan elementos `<style>` (CodeMirror 6 usa hojas de estilo construidas, `adoptedStyleSheets`; si recurre a `<style>`, debe llevar el *nonce* de la respuesta mediante `EditorView.cspNonce`). Lo que choque con SEC-037 o SEC-038 se corrige en Ph4Blazor. Relajar la CSP exige un ADR sucesor de ADR-0094 y un cambio de SEC-038.

## Consecuencias

- **Positivas:** la web gana componentes, tema y editor sin escribir JavaScript propio. El restore no necesita credenciales en ninguna parte, las PR desde forks se validan igual y el workflow y el `Dockerfile` apenas cambian. Los defectos de la librería se corrigen en origen.
- **Negativas / costes asumidos:** S-Brain depende de una librería en beta que mantiene el propio propietario. El hito v0.1 queda bloqueado por la publicación de Ph4Blazor#109. Las correcciones que necesite la web exigen publicar una versión nueva de Ph4Blazor en nuget.org antes de usarla. Se añade un riesgo en §15.5.
- **Impacto en otras secciones o issues:**
  - Notas de DEP-004 y DEP-005 y riesgo nuevo en §15.5.
  - #40 integra los paquetes, el tema, `nuget.config` y la verificación de la CSP; queda `Blocked by #39` y por la publicación de Ph4Blazor#109.
  - #43 usa `Phydelta.Ph4Blazor.Integrations.CodeEditor` para UI-032 y UI-033.
  - #47 usa `Phydelta.Ph4Blazor.Charts` para UI-027.
  - No cambia ningún requisito ni su versión de entrega: UI-027 sigue siendo de v1 en la especificación aunque se entregue antes en v0.1.

## Notas

- Ph4Blazor#109 es una issue del repositorio de Ph4Blazor, no de S-Brain.
- Si Ph4Blazor#109 no llega a completarse, esta decisión se revisa con un ADR sucesor; las opciones b y c quedan descritas aquí como alternativas evaluadas.
- Corrección de redacción (#40): los paquetes se publicaron en nuget.org con el prefijo `Phydelta.` (`Phydelta.Ph4Blazor`, `Phydelta.Ph4Blazor.Icons`…), versión 1.0.0, licencia MIT y `net11.0`. La decisión no cambia; la condición de entrada del punto 6 quedó cumplida el 2026-12-06.
