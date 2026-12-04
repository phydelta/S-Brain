# ADR-0013 — Stack tecnológico: .NET, con auxiliares solo donde no haya alternativa

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-08 |
| Decisor | phydelta |
| Issue | Gitea \#3 (histórico) |
| Sustituye a | — |
| Requisitos derivados | DEP-001 a DEP-011 |

## Contexto
El borrador (§12) dejaba abierto el lenguaje del backend (servidor MCP, indexación, servidor de la web): ¿Python, Node/TypeScript u otro? La elección condiciona el SDK de MCP, el parseo de markdown y frontmatter, SQLite con FTS5 y `sqlite-vec`, los embeddings locales (Gitea \#19 (histórico)), la validación de diagramas (Gitea \#9 (histórico)) y la integración de mermaid.js y Excalidraw en la web.

El código lo escribirán sobre todo agentes de desarrollo, pero lo revisa y lo mantiene el propietario, cuyo stack habitual es .NET. Además, el propietario dispone de skills de Claude Code para .NET que ayudan a generar código de calidad.

Por el ADR-0005 el servidor no invoca LLM, así que en v1 el backend no necesita frameworks de agentes. Sí puede necesitar, según Gitea \#19 (histórico), un modelo local de embeddings.

## Opciones consideradas
1. **C# / .NET** para todo el backend.
2. **TypeScript / Node** para todo el backend.
3. **Python** para todo el backend.
4. **Mezcla por componente** (por ejemplo, núcleo en Python y web en TypeScript).

Sobre la mezcla de runtimes:
- **a.** Un único lenguaje, sin excepciones.
- **b.** Un único lenguaje, con un auxiliar mínimo en otro runtime solo cuando no exista alternativa viable.
- **c.** Libre por componente.

## Criterios de evaluación

Ponderación fijada por el propietario: los criterios decisivos son *mantenible por el propietario* y *ecosistema del dominio*.

| Criterio | Peso | .NET | TypeScript / Node | Python |
|---|---|---|---|---|
| Mantenible por el propietario | Decisivo | Stack habitual | Menor experiencia | Menor experiencia |
| SDK de MCP | Alto | Oficial, 2.x estable (especificación MCP 2026-07-28) | Oficial, implementación de referencia | Oficial |
| Markdown y frontmatter | Alto | Markdig + YamlDotNet, maduros | unified/remark, el más rico | Bueno |
| SQLite + FTS5 + `sqlite-vec` | Medio | Microsoft.Data.Sqlite (FTS5 incluido). `sqlite-vec` vía CommunityToolkit.VectorData.SqliteVec, con el paquete nativo aún en *prerelease* | Bueno | Bueno |
| Embeddings locales | Medio | ONNX Runtime de primera clase. Abstracción estándar `IEmbeddingGenerator` (Microsoft.Extensions.AI). Los paquetes "listos para usar" son de la comunidad | Bueno | El más amplio |
| Validar Mermaid sin navegador | Medio | No nativo (ver prueba de concepto) | Nativo | No nativo |
| Visor Mermaid y Excalidraw en la web | Medio | Interop JS desde Blazor | Nativo | Interop JS |
| Productividad de agentes y verificación (tipos, tests, analizadores) | Medio | Alta, con skills .NET disponibles | Alta | Media |

### Prueba de concepto: validar Mermaid sin navegador
Hecha fuera del repositorio, solo para decidir, con mermaid 12.3.0:
- **Node + jsdom + `mermaid.parse()`**: los 7 casos se clasifican bien (flowchart, secuencia, ER y architecture válidos; flowchart roto, secuencia rota y tipo inexistente inválidos). Tarda entre 3 y 123 ms por diagrama.
- **.NET con un motor JS embebido (Jint 4.17) y `mermaid.min.js`**: el bundle carga y valida diagramas de secuencia, pero los flowchart fallan porque Mermaid sanea las etiquetas con DOMPurify, que necesita un DOM real. Emular el DOM en .NET es frágil.

Conclusión: validar Mermaid con el parser oficial requiere un runtime JavaScript con DOM emulado. En .NET no existe una alternativa fiable.

### Estado del ecosistema .NET de IA y agentes (noviembre de 2026)
El propietario pidió revisarlo porque cambia muy rápido:
- **SDK de MCP para C#** (`ModelContextProtocol`): versión 2.x estable, implementa la revisión 2026-07-28 de la especificación MCP. Mantenido por la organización `modelcontextprotocol` con Microsoft.
- **Microsoft.Extensions.AI**: abstracciones estables (`IChatClient`, `IEmbeddingGenerator`) sobre las que se construye el resto.
- **Microsoft Agent Framework**: 1.0 GA desde abril de 2026, sucesor de Semantic Kernel y AutoGen para trabajo nuevo. No hace falta en v1, porque el servidor no invoca LLM (ADR-0005).
- **Microsoft.Extensions.VectorData** con el proveedor `sqlite-vec` del Community Toolkit: el más actual para SQLite.
- **Embeddings locales**: ONNX Runtime es sólido. Los envoltorios con modelos preconfigurados que implementan `IEmbeddingGenerator` son paquetes de la comunidad, así que la elección concreta se valida en Gitea \#19 (histórico).

## Decisión
- El backend se desarrolla en **C# sobre .NET** (opción 1). Se usa la **última versión GA de .NET disponible al iniciar el desarrollo**: a fecha de este ADR, .NET 11, con publicación prevista el 10 de noviembre de 2026.
- La web se desarrolla con **Blazor**. El modo de renderizado se decide en Gitea \#20 (histórico). mermaid.js y Excalidraw se integran como librerías de terceros mediante interop JS, sin desarrollo propio en React ni TypeScript más allá del código de integración.
- Se admite un **auxiliar en otro runtime** solo cuando no exista alternativa .NET viable (opción b), aislado detrás de una interfaz .NET y registrado en un ADR. El primer caso previsto es la **validación de Mermaid** con un auxiliar Node, si Gitea \#9 (histórico) adopta Mermaid.
- El servidor MCP usa el **SDK oficial de MCP para C#**.
- La lógica determinista del dominio vive en un **núcleo del vault**: una biblioteca .NET que no depende del canal (web o MCP). Sus límites están en la especificación (§5.2).

## Consecuencias
- **Positivas:** el propietario puede revisar y depurar todo el backend y la web. Un solo lenguaje para el dominio, el MCP y la web. Hay SDK de MCP oficial y estable, y las skills .NET están disponibles para los agentes de desarrollo.
- **Negativas / costes asumidos:**
  - Si se adopta Mermaid, el despliegue incluye un runtime Node para el auxiliar de validación. Dónde se ejecuta depende de Gitea \#24 (histórico).
  - `sqlite-vec` y los modelos de embeddings tienen en .NET paquetes menos maduros que en Python. El riesgo se evalúa en Gitea \#19 (histórico).
  - .NET 11 es STS. Según la política de soporte anunciada en 2025 (24 meses para STS, por confirmar en su publicación), su soporte llegaría a noviembre de 2028. Habrá que migrar de versión con regularidad.
- **Impacto en otras secciones o issues:** Gitea \#9 (histórico) (validación de diagramas), Gitea \#15 (histórico) (SDK de MCP), Gitea \#19 (histórico) (motor de búsqueda y embeddings), Gitea \#20 (histórico) (modo de renderizado de Blazor), Gitea \#22 (histórico) (imágenes Docker con .NET y, en su caso, Node), Gitea \#24 (histórico) (en qué componentes vive el núcleo del vault).

## Notas
- Para las operaciones git no se fija librería. LibGit2Sharp no soporta Git LFS, así que si Gitea \#8 (histórico) adopta LFS habrá que usar el cliente `git`. Se decide en Gitea \#8 (histórico) y Gitea \#17 (histórico).
- Los agentes de desarrollo **deberían** usar las skills .NET disponibles (por ejemplo, `dotnet-data`) al implementar.
- Fuentes de la revisión del ecosistema: notas de versión del SDK de MCP para C# (GitHub `modelcontextprotocol/csharp-sdk`), InfoQ (octubre de 2026), Visual Studio Magazine (abril de 2026) y las páginas de NuGet de los paquetes citados.
