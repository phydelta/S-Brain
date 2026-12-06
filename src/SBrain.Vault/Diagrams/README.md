# Mermaid en el núcleo

`Engine/package.json` fija la única versión de Mermaid; el lock fija también las dependencias transitivas. El núcleo incorpora ese manifiesto al compilar. `NodeMermaidValidator` comprueba la versión instalada antes de aceptar respuestas, reutiliza el proceso Node y lo termina si agota el plazo de validación. No instala dependencias durante la ejecución.

El servicio debe compartir una instancia de `NodeMermaidValidator` entre sus `VaultPages`, indicando el directorio local de `Engine`, y disponerla al detenerse. El constructor admite el tamaño y plazo de instalación; los valores por defecto son 50 000 unidades UTF-16 (la medida que usa Mermaid) y 5 s por bloque, incluida la espera por el auxiliar. Sin validador, las páginas sin Mermaid siguen siendo editables y las páginas con bloques no pueden guardarse. La lectura conserva el texto y expone en cada bloque el estado de validación, sus posiciones empezando en 1 y los textos alternativos. El texto fuente de los bloques está disponible para el índice, sin convertirlo en frontmatter.

Al arrancar, el servicio debe comparar la última versión validada con `MermaidEngine.Version` y pasar **todos** sus vaults a `MermaidEngine.InspectAfterUpgrade`. Debe registrar la nueva versión solo tras completar los chequeos, sin marcar como comprobados los bloques cuyo validador no estuvo disponible. El núcleo no persiste esta marca ni modifica el contenido; cada `Inspect()` revalida con el motor activo.

## Integración web

La web no usa `Engine/render.mjs`. Dibuja los diagramas con `MermaidDiagram` del paquete `Phydelta.Ph4Blazor.Integrations.Diagrams`, que sirve su propia copia de Mermaid desde el origen de la web, con `securityLevel: 'strict'` y estilos en hojas adoptadas, sin `iframe` ni política propia (ADR-0121). Esa copia **DEBE** ser de la misma versión que fija `Engine/package.json` (DIAG-008); una prueba lo comprueba. Al actualizar Mermaid aquí hay que actualizar también el paquete, y al revés.

El componente no aplica la configuración de `Engine/config.mjs`. Por eso el servicio filtra cada bloque con `MermaidDefinitionFilter` antes de dibujarlo: quita las directivas `%%{…}%%` y la configuración del frontmatter, y solo conserva `title` (DIAG-016). El validador sigue validando el bloque original con `config.mjs`. Ph4Blazor#137 pide que el componente admita la configuración segura; cuando lo haga, el filtro podrá retirarse.

`Engine/render.mjs` y sus pruebas se conservan como render de referencia del núcleo (#20). No se escribe ninguna imagen en el vault.

## Pruebas

Con Node 24.20.0 y el SDK de la solución, desde la raíz:

```text
npm --prefix src/SBrain.Vault/Diagrams/Engine ci --ignore-scripts --no-audit --no-fund
npm --prefix src/SBrain.Vault/Diagrams/Engine exec --no -- playwright install --only-shell chromium
dotnet test SBrain.sln --nologo
npm --prefix src/SBrain.Vault/Diagrams/Engine test
```

El aprovisionamiento puede requerir red. Las pruebas usan fuentes sintéticas; Chromium intercepta las cargas y sirve los módulos desde disco, sin contactar con servicios externos.
