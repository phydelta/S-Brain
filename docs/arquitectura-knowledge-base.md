# Arquitectura — Repositorio de Conocimiento Personal / Second Brain

> Estado: borrador v0.6 — documento vivo, se itera antes de empezar a programar.
> Objetivo de este documento: servir de contexto base para un agente de desarrollo (Claude Code) que va a implementar el sistema.
>
> **Nota de migración (2026-12-04):** este borrador conserva su carácter histórico. Las menciones operativas al proveedor se han actualizado a GitHub, conforme a ADR-0116. Para cualquier contradicción prevalece `especificacion.md`.

---

## 1. Objetivo del proyecto

Construir un repositorio de conocimiento personal que:

1. Almacena conocimiento en **markdown plano**, versionado en git.
2. Es **instanciable**: varios "vaults" independientes (personal, desarrollo, por proyecto...) con la misma estructura y mecánica.
3. Soporta **múltiples repositorios git**, cada uno pudiendo contener uno o varios vaults (§4).
4. Soporta **diagramas** (arquitectura, red, flujos...) como contenido de primera clase, con dos vías complementarias: diagramas **como código** (Mermaid, editable/generable por agentes) y diagramas **freehand/whiteboard** (embeds de Excalidraw) — ambos versionados en texto, con **renderizado visual** en la UI (§6).
5. Permite **consulta y mantenimiento por humano** (UI propia, 100% en Docker) y por **agentes IA** (vía MCP, con su propio clon local).
6. El conocimiento **se acumula y se mantiene activamente**, en vez de re-derivarse en cada consulta (patrón "LLM wiki" — ver §2).
7. Escala de "solo texto + índice" a "búsqueda híbrida (texto + semántica)" cuando el volumen lo justifique, sin rehacer la base.

**No objetivo (de momento):** editor WYSIWYG estilo Obsidian, colaboración multiusuario en tiempo real, hosting multiusuario.

---

## 2. Principios de diseño (el patrón "LLM wiki")

Basado en el patrón descrito por Karpathy ([gist](https://gist.github.com/karpathy/442a6bf555914893e9891c11519de94f)) y en lecciones de implementaciones reales del mismo patrón:

- **Tres capas separadas**: fuentes crudas (inmutables) → wiki (mantenida por el LLM) → schema (reglas de cómo mantenerla).
- **La wiki es un artefacto que compone**, no un índice que se re-consulta desde cero cada vez. Ingerir una fuente nueva puede tocar varias páginas relacionadas (actualizar entidades, conceptos, síntesis, diagramas).
- **Las respuestas buenas se archivan de vuelta en la wiki** como páginas nuevas — una comparación, un análisis, un diagrama generado en una consulta no debe perderse en el historial de chat.
- **Operaciones explícitas**: `ingest`, `query`, `lint` (ver §7).
- **Estado computado, no flags manuales**: p. ej. "fuente pendiente de ingerir" se calcula (¿alguna página de la wiki la referencia?) en vez de marcarse a mano — evita que el flag se desincronice de la realidad.
- **Formato disciplinado**: el frontmatter y la estructura de página no se dejan a discreción del modelo en cada escritura; se valida/normaliza programáticamente. Lo mismo aplica a los diagramas: sintaxis validada, no solo "texto que parece un diagrama" (§6.4).
- **Desconfianza del output del modelo**: una página (o diagrama) que el LLM escribe es una afirmación no verificada hasta que se compruebe. Contradicciones, alucinaciones y datos obsoletos deben ser detectables (lint).
- **Permisos por cliente**: no todo agente que hable con el sistema debería poder escribir directamente; conviene distinguir "escritura directa" (agentes de confianza) de "propuesta de cambio" (requiere revisión humana).
- **Todo el contenido, diagramas incluidos, es texto plano diffable en git** — es la razón por la que se elige un formato de diagrama basado en texto (§6) en vez de un formato binario/JSON de editor visual.

---

## 3. Decisión de partida: sin Obsidian como dependencia dura

Obsidian se usó como referencia de inspiración pero **no es un requisito**. Se aprovecha lo que aportaba (markdown + wikilinks + backlinks/graph + frontmatter consultable) sin depender de su app ni de su plugin de REST API.

Implicaciones:
- Un vault es **solo datos en disco** (markdown + frontmatter YAML, incluidos los diagramas en texto), bajo git. Cualquier proceso puede leerlo/escribirlo: la UI propia, el servidor MCP, scripts, un editor de texto cualquiera.
- El servidor MCP lee/escribe sobre su propio clon local del repositorio (§4.3) — sin capas intermedias de terceros.
- Grafo de enlaces, backlinks y vistas tipo Dataview se reconstruyen con tooling propio (parseo de `[[wikilinks]]` y frontmatter).
- Cualquier editor de texto sirve para edición manual; la UI propia puede ser solo de consulta/navegación, o evolucionar a editor más adelante (ver §8 y §13).

---

## 4. Modelo de repositorios y vaults

Dos conceptos separados, a propósito:

- **Repositorio git**: unidad de versionado y de remoto alojada en GitHub. Tiene su propia URL, permisos de acceso e historial.
- **Vault**: unidad lógica de conocimiento (personal, dev-global, un proyecto...), con la estructura interna de §5.

**Un repositorio puede contener uno o varios vaults.** Esto permite el modelo de despliegue que quieres:

- Un repositorio principal en **GitHub**, normalmente privado, que contiene la mayoría o todos los vaults (`personal`, `dev-global`, proyectos internos...).
- Uno o varios repositorios adicionales en **GitHub**, cada uno con uno o varios vaults concretos que quieras compartir públicamente o con colaboradores externos.
- Un mismo vault vive en un único repositorio (no se duplica entre repos); por repositorio se decide *qué conjunto de vaults agrupa* y su visibilidad en GitHub, no vault a vault de forma aislada.

### 4.1 Registro de repositorios (`config/repos.yaml`)

Un fichero de configuración, fuera de los propios repos de contenido, que dice qué repositorios existen, dónde están y qué vaults contiene cada uno. Es la fuente de verdad que usan tanto la UI (Docker) como el MCP para saber qué clonar.

```yaml
repos:
  - id: kb-main
    remote: git@github.com:usuario/kb-main.git
    provider: github
    visibility: private
    vaults: [personal, dev-global, proyecto-x]

  - id: kb-shared-research
    remote: git@github.com:usuario/kb-shared-research.git
    provider: github
    visibility: shared
    vaults: [investigacion-publica]
```

### 4.2 Estructura de un repositorio (contiene 1..N vaults)

```
<repo>/
  personal/                # un vault
    raw/
    wiki/
    schema/
    index.md
    log.md
    .kb/
  dev-global/               # otro vault, mismo repo
    raw/
    wiki/
    schema/
    index.md
    log.md
    .kb/
  ...
```

La estructura interna de cada vault (§5) no cambia por estar en un repo multi-vault o en uno de un solo vault — es la misma siempre.

### 4.3 Clones independientes por consumidor

No hay un único clon compartido entre UI y MCP. Cada consumidor mantiene **su propio clon local**, de forma independiente:

- **UI**: corre 100% dentro de Docker. El contenedor (o un volumen asociado) mantiene su propio clon de cada repositorio listado en `config/repos.yaml` que necesite mostrar.
- **MCP**: corre con su propio clon local, independiente del de la UI (puede estar en el mismo host, en otro, o incluso ser otro contenedor — pero es un checkout distinto, no un volumen compartido con la UI).

Motivos de este diseño:
- Aísla fallos: un `git pull` roto en la UI no afecta al MCP y viceversa.
- Permite que un cliente MCP "invitado" solo tenga clonado un repo compartido de GitHub (por diseño, no recibe los repos privados no concedidos) — seguridad por arquitectura, no solo por lógica de permisos en el servidor (complementa el modelo de permisos de §10).
- Evita bloqueos/conflictos de escritura concurrente sobre el mismo working directory.

**Requisito de cada clon — Git LFS:** como `raw/` se versiona con Git LFS (§5.1), todo entorno que clone un repo de contenido debe tener `git-lfs` instalado y ejecutar `git lfs install`. Esto incluye explícitamente la imagen Docker de la UI y el entorno del MCP. Si falta, el checkout deja en disco los ficheros puntero de LFS en lugar de los binarios reales, y el agente leería unas líneas de texto donde espera un PDF — un fallo silencioso fácil de pasar por alto. El arranque de cada consumidor debe verificarlo y fallar de forma explícita si no está.

**Clones sin binarios:** un consumidor que solo necesita la wiki (p. ej. una UI que no muestra fuentes originales, o un MCP de solo consulta) puede clonar sin descargar los binarios de LFS (`GIT_LFS_SKIP_SMUDGE=1`) y bajarlos bajo demanda (`git lfs pull --include=<ruta>`) solo cuando haga falta. Combinado con sparse checkout (§11.3), reduce mucho el tamaño de cada clon.

**Contrapartida a diseñar:** con clones independientes, hay que definir cómo se mantienen sincronizados entre sí y con el remoto (§4.4).

### 4.4 Sincronización entre clones (a definir, ver también §12 y §13)

Puntos a resolver:
- **Quién hace pull y cuándo**: ¿polling periódico (cron dentro de cada contenedor/proceso), webhook de GitHub que dispara un pull, o manual?
- **Quién puede hacer push**: por diseño, la UI es de solo lectura (§8), así que en principio **solo el MCP escribe y hace push**. Esto reduce mucho el riesgo de conflictos entre clones — la UI nunca diverge del remoto en el sentido de tener cambios locales sin subir, solo puede quedarse "desactualizada" hasta el siguiente pull.
- **Conflictos de escritura del propio MCP** si en algún momento hay más de una instancia MCP escribiendo sobre el mismo repo: pull-antes-de-escribir + push inmediato como estrategia mínima; mecanismos de lock o cola si se vuelve un problema real.
- **Latencia aceptable** entre "el MCP escribe algo" y "la UI lo ve": al ser solo lectura y no tiempo real, un pull cada X minutos (o por webhook) es razonable para v1.

---

## 5. Estructura de un vault

```
<vault>/
  raw/              # fuentes originales, inmutables. Artículos, PDFs, transcripciones, clippings.
    assets/         # imágenes descargadas localmente (evita depender de URLs externas)
  wiki/             # páginas markdown mantenidas por el LLM (y/o por el humano)
    entities/
    concepts/
    sources/        # una página resumen por fuente ingerida
    diagrams/       # diagramas como página propia: .md (Mermaid embebido) o .md+.excalidraw (freehand) — ver §6
  schema/
    AGENTS.md       # reglas de la instancia: convenciones, workflows de ingest/query/lint
  index.md          # catálogo de todo lo que hay en la wiki, por categoría (jerárquico al crecer — §11.1)
  log.md            # registro cronológico append-only (se rota a log/AAAA-MM.md al crecer — §11.1)
  .kb/              # DERIVADO, en .gitignore: índice de búsqueda (sqlite), cache de embeddings — §11.2
```

`.kb/` nunca se versiona: es un artefacto que cada clon reconstruye a partir de los `.md`. Versionarlo generaría conflictos de git sobre un fichero binario de SQLite entre clones distintos.

### 5.1 Ficheros binarios en `raw/`: Git LFS

Los `.md` y `.excalidraw` pesan poco y git gestiona bien sus diferencias. Los binarios de `raw/` (PDFs, imágenes, capturas) no: git guarda una copia completa de cada versión para siempre, y cada `git clone` descarga todo ese historial. Por eso **`raw/` se versiona con Git LFS** desde el primer commit (migrar un repo a LFS a posteriori obliga a reescribir el historial).

Git LFS sustituye cada binario en el repo por un fichero puntero de pocas líneas (hash + tamaño) y almacena el contenido real aparte, en el almacenamiento LFS del servidor git. En cada checkout solo se descarga la versión correspondiente a ese commit.

`.gitattributes` en la raíz de cada repositorio de contenido:
```gitattributes
# Binarios de fuentes originales → LFS
*/raw/**/*.pdf    filter=lfs diff=lfs merge=lfs -text
*/raw/**/*.png    filter=lfs diff=lfs merge=lfs -text
*/raw/**/*.jpg    filter=lfs diff=lfs merge=lfs -text
*/raw/**/*.jpeg   filter=lfs diff=lfs merge=lfs -text
*/raw/**/*.webp   filter=lfs diff=lfs merge=lfs -text
*/raw/**/*.mp3    filter=lfs diff=lfs merge=lfs -text
*/raw/**/*.mp4    filter=lfs diff=lfs merge=lfs -text
*/raw/**/*.docx   filter=lfs diff=lfs merge=lfs -text
*/raw/**/*.xlsx   filter=lfs diff=lfs merge=lfs -text
*/raw/**/*.zip    filter=lfs diff=lfs merge=lfs -text
```

Reglas:
- **Fuera de LFS siempre**: `.md`, `.excalidraw`, `.yaml`, `.txt` y cualquier texto plano, esté donde esté (incluido `raw/`, p. ej. una transcripción en texto). Necesitan diffs normales y el agente los lee directamente.
- El patrón `*/raw/**` cubre todos los vaults de un repo multi-vault con un único `.gitattributes`.
- `write_page`/`ingest_source` (§10) no necesitan saber nada de LFS: escriben el fichero normalmente y git aplica el filtro al hacer commit, siempre que el clon tenga `git-lfs` instalado (§4.3).
- Lint (§7) añade una comprobación: ningún fichero bajo `raw/` que debería estar en LFS ha entrado como blob normal, y ningún fichero del working directory es un puntero LFS sin resolver.

**En GitHub:** los objetos LFS cuentan contra las cuotas de almacenamiento y ancho de banda del plan. En repositorios compartidos conviene vigilar el tamaño de los binarios y el uso de LFS.

Alternativa para volúmenes grandes: almacenamiento de objetos externo (§11.3).

### Convenciones de página (wiki/*)

- Frontmatter YAML obligatorio y validado (no libre):
  ```yaml
  ---
  type: entity | concept | source | synthesis | diagram   # obligatorio, enum cerrado
  title: <string>
  created: <date>
  updated: <date>
  sources: [<path o cite-key>, ...]              # de qué fuentes/páginas se deriva
  tags: [...]
  ---
  ```
- Enlaces internos con `[[wikilink]]`.
- Citas a fuente con `[@cite-key]` (mismo mecanismo que un wikilink a efectos de grafo — ver nota en §7).
- Ninguna página se genera sin al menos una fuente citada (evita contenido "no citable").

---

## 6. Diagramas

Requisito explícito: la solución debe ser **visual** en la UI, pero el contenido de base tiene que ser **texto versionable en git** — igual que el resto de la wiki. Se soportan **dos motores complementarios**, para dos casos de uso distintos:

- **Mermaid** (§6.1): diagrama como código declarativo. Es el motor **primario**, pensado para que un agente lo genere y edite directamente como texto (arquitectura, red, flujos, secuencia...).
- **Excalidraw** (§6.5): diagrama freehand/whiteboard (formas dibujadas a mano, libertad de composición). Su formato nativo es JSON, que sigue siendo texto plano diffable en git, pero no es un formato pensado para que un agente lo "escriba desde cero" con la misma naturalidad que Mermaid — es la vía para diagramas que un humano dibuja (bocetos, explicaciones visuales libres, capturas anotadas) y que el sistema simplemente almacena, versiona y muestra.

Ambos motores conviven: cada página `type: diagram` declara qué motor usa (`engine: mermaid` o `engine: excalidraw`), y la UI renderiza uno u otro en consecuencia.

### 6.1 Mermaid — diagrama como código, embebido en markdown

Un diagrama Mermaid se representa como un bloque de código con un lenguaje declarativo dentro del propio `.md`:

```markdown
---
type: diagram
engine: mermaid
diagram_type: architecture   # architecture | network | sequence | er | flowchart | state | class | deployment
title: Arquitectura del servidor de ingest
sources: [...]
tags: [...]
---

# Arquitectura del servidor de ingest

\`\`\`mermaid
flowchart LR
  MCP[Servidor MCP] -->|commit+push| GitHub[(GitHub: kb-main)]
  UI[UI Docker] -->|pull| GitHub
  GitHub -->|repositorio separado| SHARED[(GitHub: kb-shared-research)]
\`\`\`

Notas de contexto, decisiones, enlaces [[wikilink]] a páginas relacionadas...
```

- El agente lee/escribe el `.md` entero con las mismas herramientas MCP que cualquier otra página (`read_page`/`write_page`) — **no hace falta un tipo de objeto especial**, un diagrama es una página `type: diagram` con un bloque de código dentro.
- Es diffable en git como cualquier texto: un cambio en el diagrama se ve en el `git diff` como cambio de una línea del código del grafo, no como un blob binario reemplazado entero.
- Se puede versionar, citar (`[@diagrama-x]`) y enlazar (`[[diagrama-x]]`) igual que cualquier otra página de la wiki.

### 6.2 Elección de lenguaje de diagramación (a decidir, ver §12)

| Opción | Puntos a favor | Puntos en contra |
|---|---|---|
| **Mermaid** | Más extendido, el que mejor "saben escribir" los LLMs en general, buen soporte de renderizado en JS (mermaid.js) para la UI, cubre flowchart/secuencia/ER/estado/clases/arquitectura básica. | Los diagramas de red/infraestructura complejos quedan algo limitados. |
| **D2** (terrastruct) | Más expresivo para arquitectura e infraestructura/red, mejor look visual out-of-the-box, sigue siendo texto plano. | Menos extendido, motor de renderizado a integrar aparte (no es tan "plug and play" en navegador como mermaid.js). |
| **PlantUML** | Muy maduro para UML (secuencia, componentes, despliegue), buena adopción en el mundo dev. | Sintaxis más verbosa, requiere Java o un servidor de renderizado. |

Recomendación por defecto: **Mermaid** como lenguaje principal (cubre dev y red de forma razonable, es el más "nativo" para agentes y para renderizado ligero en la UI), dejando la puerta abierta a soportar D2 para diagramas de red/infraestructura más elaborados si Mermaid se queda corto (ambos pueden convivir, el `diagram_type` o un campo `engine:` en el frontmatter indica cuál usa cada página).

### 6.3 Renderizado en la UI

- La UI (Docker, §8) detecta el bloque de código del lenguaje de diagramación dentro del markdown renderizado y lo pinta como SVG/canvas interactivo (zoom, pan) en vez de mostrar el texto crudo.
- El diagrama entra también en el **grafo general** de la wiki (§8): una página `type: diagram` es un nodo más, con sus propios backlinks.
- No se persiste ninguna imagen generada (PNG/SVG) como fuente de verdad — se renderiza al vuelo desde el texto. Si se quiere exportar una imagen (para pegar en un documento externo, por ejemplo), es una operación derivada, no el dato canónico.

### 6.4 Validación (lint)

Añade categorías al `lint` de §7, distintas según el motor:
- **Mermaid**: comprobar que cada bloque de código **compila** (sintaxis válida) sin necesidad de abrir la UI. Un diagrama con sintaxis rota debe aparecer como hallazgo de lint igual que una contradicción o una página huérfana.
- **Excalidraw**: comprobar que el JSON de la escena es válido y que el fichero referenciado por la página existe (no hay "compilación" real que validar, al ser trazos libres, pero sí integridad de fichero/referencia).

### 6.5 Excalidraw — diagramas freehand/whiteboard

Para diagramas que no tiene sentido generar como código (un boceto libre, una explicación visual dibujada a mano, una captura anotada), se usa **Excalidraw** vía su formato nativo `.excalidraw` (JSON), que sigue siendo texto plano versionable en git.

**Almacenamiento:** cada diagrama Excalidraw es un par de ficheros junto en `wiki/diagrams/`:
```
wiki/diagrams/
  topologia-red-oficinas.md            # página wiki: frontmatter + contexto + enlaces
  topologia-red-oficinas.excalidraw    # escena Excalidraw (JSON), mismo nombre base
```
La página `.md` referencia el fichero de la escena en el frontmatter:
```yaml
---
type: diagram
engine: excalidraw
file: topologia-red-oficinas.excalidraw
title: Topología de red — bocetado a mano
sources: [...]
tags: [...]
---
```

**Renderizado en la UI:** la UI embebe el visor de Excalidraw (el componente/librería oficial de Excalidraw se puede usar en modo solo-lectura) para pintar la escena con fidelidad — zoom, pan, formas y texto tal cual se dibujaron.

**Creación/edición — resuelto: opción (a), Excalidraw siempre externo.** Los diagramas Excalidraw se dibujan fuera del sistema (app standalone de Excalidraw u otra herramienta compatible con el formato `.excalidraw`), y el fichero resultante se deposita en el repo por un humano — commit manual, o vía el flujo normal de `ingest_source`/`write_page` del MCP si se quiere que quede registrado como un ingest. La UI del proyecto **solo lo visualiza, nunca lo edita**. Esto mantiene intacta, sin excepciones, la regla "solo el MCP escribe" (§4.4/§8) — no hace falta editor embebido ni ruta de escritura especial para este motor.

**Búsqueda:** el texto contenido en los elementos de tipo texto de la escena (etiquetas, notas dentro del dibujo) se extrae y se indexa igual que el resto del contenido (§9), para que una búsqueda por palabra encuentre también diagramas Excalidraw relevantes.

**Cuándo usar cada motor:** Mermaid por defecto para todo lo que un agente pueda/deba generar o mantener (arquitectura, red, flujos, secuencia). Excalidraw para lo que nace de una sesión humana de pizarra/boceto y donde la forma libre importa más que la precisión sintáctica.

---

## 7. Operaciones

### Ingest
1. Se deposita una fuente nueva en `raw/` (del vault correspondiente).
2. El agente la lee, extrae información clave.
3. Escribe/actualiza página(s) de `wiki/` afectadas (entidades, conceptos, síntesis, diagramas si aplica).
4. Actualiza `index.md`.
5. Añade entrada a `log.md` con prefijo parseable: `## [YYYY-MM-DD] ingest | <título de la fuente>`.
6. Commit + push desde el clon local del MCP (§4.3/§4.4).
7. Modo de trabajo por defecto: **ingest supervisado** (uno a uno, el humano revisa antes de continuar). Se puede permitir batch sin supervisión más adelante si el flujo lo justifica.

### Query
1. El agente busca páginas relevantes (índice / búsqueda híbrida según fase, §9).
2. Lee las páginas, sintetiza respuesta con citas (y genera un diagrama si ayuda a explicar la respuesta).
3. Si la respuesta es valiosa, se archiva de vuelta como página nueva en `wiki/` (con su frontmatter y fuente = la consulta/síntesis misma), commit + push incluido.

### Lint
Chequeo periódico (manual o programado) que busca:
- Contradicciones entre páginas.
- Claims obsoletos (una fuente nueva contradice una página antigua).
- Páginas huérfanas (sin enlaces entrantes).
- Conceptos mencionados repetidamente sin página propia.
- Fuentes en `raw/` sin ingerir — **calculado**, no marcado a mano (§2).
- Diagramas con sintaxis inválida (§6.4).
- Binarios de `raw/` fuera de LFS, o punteros LFS sin resolver en el working directory (§5.1).
- (Deseable, fase posterior) Verificación de citas: la cita `[@cite-key]` apunta a un fragmento que realmente existe en la fuente referenciada.

---

## 8. Interfaz humana (UI)

**Despliegue: 100% en Docker.** El contenedor de la UI:
- Mantiene su propio clon local de cada repositorio configurado en `config/repos.yaml` (o de un subconjunto, si se quiere una UI acotada a ciertos repos/vaults).
- Hace `git pull` periódico (o por webhook) para mantenerse al día — ver §4.4.
- Es **de solo lectura sobre el contenido** (no escribe en el vault): toda escritura pasa por el MCP. Esto simplifica mucho la gestión de clones múltiples (§4.4) y evita construir a la vez un editor y un sistema de resolución de conflictos.

Funcionalidad mínima (v1):
- Selector de repositorio y de vault activo (según `config/repos.yaml`).
- Listado/navegación de páginas por categoría (equivalente a `index.md` navegable).
- Renderizado de markdown con wikilinks clicables y backlinks visibles.
- **Renderizado visual de diagramas** (§6): bloques Mermaid pintados como SVG interactivo, y escenas Excalidraw pintadas con el visor de Excalidraw en modo lectura — ninguno se muestra como texto/JSON crudo.
- Vista de grafo (nodos = páginas, incluidos diagramas; aristas = `[[wikilinks]]` y `[@citas]`) — construido parseando el vault, no dependiente de ningún plugin.
- Vista cronológica (`log.md`) filtrable.
- Panel de resultados de `lint` (contradicciones, huérfanos, pendientes de ingerir, diagramas rotos).

Fuera de alcance v1 (y sin excepciones previstas, ver §6.5): edición inline de texto, edición de diagramas, comentarios, multiusuario. La UI es puramente de visualización — toda escritura, diagramas incluidos, pasa por el MCP o por commits manuales fuera del sistema.

---

## 9. Indexación y búsqueda

**Fase 1 (arranque, hasta ~cientos de páginas):**
- `index.md` + búsqueda de texto simple (grep/FTS) sobre el contenido de `wiki/` y `raw/`, por vault. El código de los diagramas se indexa como texto igual que cualquier página (buscar "postgres" debe encontrar tanto una nota como un diagrama que mencione `postgres` en una etiqueta de nodo).
- Sin infraestructura de embeddings todavía — se ha demostrado suficiente a esta escala y evita complejidad prematura.

**Fase 2 (cuando el volumen o la necesidad de búsqueda semántica lo justifique):**
- SQLite embebido por vault en `.kb/index.db`, no versionado (§5). Cada clon (MCP, UI) genera y mantiene el suyo de forma incremental a partir de su propio checkout (§11.2).
- Búsqueda híbrida: FTS5 (léxica, precisa en términos exactos/jerga) + vectorial (`sqlite-vec` o similar, embeddings locales vía modelo pequeño tipo ONNX/Ollama para no depender de una API externa) combinadas por Reciprocal Rank Fusion (RRF).
- Grafo de enlaces (backlinks, huérfanos) derivado de las mismas tablas — no requiere motor de grafo aparte a esta escala.

> Decisión abierta: si desde el día uno ya se quiere semántica (p. ej. porque se va a migrar contenido existente voluminoso), se puede adelantar la Fase 2. Por defecto: empezar en Fase 1.

---

## 10. Interfaz para agentes (MCP)

**Despliegue:** el servidor MCP corre con su propio clon local de los repositorios (§4.3), independiente del de la UI. Se configura contra `config/repos.yaml` (o un subconjunto — ver nota de seguridad-por-arquitectura en §4.3) para saber qué clonar y sobre qué vaults puede operar.

Herramientas mínimas propuestas:

| Herramienta | Descripción | Acceso |
|---|---|---|
| `list_repos_vaults` | Lista los repos/vaults disponibles para este cliente MCP (según qué tenga clonado). | lectura |
| `get_instructions` | Devuelve el contenido de `schema/AGENTS.md` del vault activo. El propio prompt/reglas vive en el repo, no hardcodeado en el servidor. | lectura |
| `search` | Búsqueda (texto o híbrida según fase) sobre `wiki/` (+ `raw/` opcionalmente) de un vault. | lectura |
| `read_page` | Lee una página de la wiki (incluye diagramas: se devuelve el `.md` con su bloque de código tal cual). | lectura |
| `list_index` | Devuelve `index.md` estructurado. | lectura |
| `ingest_source` | Registra una fuente nueva en `raw/` y dispara/guía el flujo de ingest. | escritura (commit+push) |
| `write_page` | Crea/actualiza una página de `wiki/` (valida frontmatter contra el schema; si `type: diagram`, valida también sintaxis del bloque de código — §6.4). | escritura (commit+push) |
| `propose_change` | Igual que `write_page` pero queda pendiente de aprobación humana en vez de aplicarse. | escritura (no confirmada, no push) |
| `lint` | Ejecuta el chequeo de salud descrito en §7 y devuelve hallazgos (incluye diagramas rotos). | lectura |

Para diagramas Mermaid no hace falta herramienta separada: al ser texto embebido en una página normal, `read_page`/`write_page` ya cubren el caso, con validación de sintaxis añadida (§6.4). Para Excalidraw, `write_page`/`ingest_source` se extienden para aceptar también el fichero `.excalidraw` (JSON) asociado a la página — sigue siendo escritura de texto, solo que de un fichero adicional junto a la página; no hace falta ninguna herramienta ni ruta de escritura especial, porque la creación/edición de la escena siempre ocurre fuera del sistema (opción (a) de §6.5).

**Modelo de permisos, con dos niveles:**
1. **Por arquitectura**: qué repos tiene clonados esta instancia de MCP (un MCP "invitado" solo con un repo de GitHub compartido, nunca ve los repos privados no concedidos).
2. **Por configuración/schema**: dentro de lo que sí tiene clonado, qué puede hacer (`write_page` directo vs. solo `propose_change`), pudiendo variar por tipo de página (p. ej. `type: entity` requiere siempre confirmación humana).

---

## 11. Escalabilidad de un vault

Un vault crece por cuatro ejes distintos que no se saturan a la vez, y cada uno tiene su propia palanca. Ninguna de ellas cambia la base (markdown en git): lo que escala son las capas derivadas, que se pueden reconstruir. Se aplican cuando aparece la señal, no por adelantado.

| Señal | Palanca | Sección |
|---|---|---|
| `index.md` no cabe cómodo en el contexto del agente | Índices jerárquicos, subcarpetas por dominio, log rotado | §11.1 |
| La búsqueda por texto falla en sinónimos o conceptos | Búsqueda híbrida con reindexado incremental | §11.2 |
| El clon tarda o el repo pesa demasiado | LFS, object storage, sparse checkout, separar vault a su propio repo | §11.3 |
| Lint o ingest se vuelven lentos o caros | Lint incremental, ingest guiado por búsqueda | §11.4 |
| El vault mezcla temas que no se relacionan | Dividir en varios vaults con enlaces y búsqueda federada | §11.5 |
| El grafo de la UI es ilegible | Grafo local y filtros | §11.6 |

### 11.1 Contexto del agente: navegación jerárquica

Es lo primero que se satura: a partir de unos cientos de páginas, `index.md` es demasiado largo para leerlo entero en cada consulta.

- **Subcarpetas por dominio** dentro de `wiki/` (p. ej. `wiki/redes/`, `wiki/backend/`), además de la separación por tipo de página.
- **Índices jerárquicos**: `index.md` raíz que solo lista dominios con una línea de resumen cada uno, y un `_index.md` por subcarpeta con su catálogo. El agente desciende nivel a nivel en vez de leerlo todo.
- **Búsqueda como punto de entrada**: el agente pasa a empezar por `search` (§10); el índice queda principalmente para navegación humana.
- **Log rotado**: `log.md` pasa a `log/AAAA-MM.md`, un fichero por mes. Se conserva el prefijo parseable de las entradas (§7).

### 11.2 Búsqueda: índice derivado e incremental

Concreta la Fase 2 de §9 para que escale:

- **Índice derivado, no versionado**: `.kb/` en `.gitignore` (§5). Cada clon lo construye a partir de sus `.md`.
- **Reindexado incremental por git**: el índice guarda el último commit indexado. Tras cada pull, solo se reindexan los ficheros que aparecen en `git diff --name-status <último-indexado>..HEAD` (altas, modificaciones, borrados, renombrados). El reindexado completo solo ocurre en la primera construcción o si el índice se corrompe.
- SQLite + FTS5 + `sqlite-vec` es suficiente para decenas de miles de páginas por vault. Una BD vectorial con servidor propio solo se justificaría con volúmenes muy superiores a los de uso personal o de equipo pequeño.

### 11.3 Tamaño del repositorio

El texto pesa poco; el riesgo está en los binarios de `raw/`.

- **Git LFS para `raw/`** desde el primer commit (§5.1).
- **Object storage externo** (p. ej. MinIO en el propio servidor) si los binarios llegan a ser muy grandes o se quiere desacoplarlos del servidor git: en `raw/` queda un fichero de referencia en texto (URL + hash + tamaño + tipo) y el binario vive fuera. Sin la integración automática de LFS: la subida y descarga las gestiona el propio sistema (`ingest_source`).
- **Sparse checkout / partial clone**: en un repo multi-vault, un consumidor que solo trabaja con un vault clona solo esa carpeta (`git clone --filter=blob:none --sparse` + `git sparse-checkout set <vault>`). Encaja con el modelo de clones independientes de §4.3 y se puede declarar por consumidor en `config/repos.yaml`.
- **Separar un vault a su propio repositorio**: como `config/repos.yaml` desacopla vault de repo (§4.1), mover un vault grande a un repo propio es extraer su historial (`git filter-repo --subdirectory-filter <vault>`) y actualizar la configuración. UI y MCP no necesitan cambios de código.

### 11.4 Coste de las operaciones del agente

- **Lint incremental**: detectar contradicciones comparando todas las páginas entre sí crece de forma cuadrática. El lint habitual cubre solo las páginas cambiadas desde el último lint (por git diff) más sus vecinos directos en el grafo de enlaces. Un lint completo se ejecuta de forma programada y poco frecuente.
- **Lint por coste**: las comprobaciones deterministas (huérfanos, sintaxis de diagramas, frontmatter, LFS) son baratas y se pueden lanzar siempre sobre todo el vault; las que requieren LLM (contradicciones, claims obsoletos) son las que se acotan.
- **Ingest guiado por búsqueda**: al ingerir una fuente, el agente no revisa el vault entero para decidir qué actualizar; primero busca las páginas relacionadas (orden de 10-20) y trabaja solo sobre ellas.

### 11.5 Dividir vaults: enlaces entre vaults y búsqueda federada

A veces un vault "grande" es en realidad un vault que mezcla dominios sin relación. La solución es organizativa: dividirlo. Para no perder conexiones hacen falta dos piezas (decisiones abiertas, §12):

- **Enlaces entre vaults**: sintaxis cualificada, p. ej. `[[dev-global:postgres-tuning]]`. Un `[[pagina]]` sin prefijo sigue resolviendo dentro del vault actual. Si el vault destino no está clonado por ese consumidor, el enlace se muestra como no resoluble, sin romper nada (coherente con la seguridad por arquitectura de §4.3).
- **Búsqueda federada en el MCP**: `search` acepta uno, varios o todos los vaults accesibles para ese cliente, y cada resultado indica de qué vault viene.

### 11.6 Grafo en la UI

Con miles de nodos el grafo global deja de ser útil. La vista por defecto pasa a ser el **grafo local** (vecindario de 1-2 saltos de la página actual), con filtros por tipo de página, dominio y etiqueta. El grafo global queda como vista opcional con agrupación por dominio.

---

## 12. Decisiones abiertas (a resolver antes o durante la implementación)

- [ ] **Lenguaje/runtime del backend** (servidor MCP + motor de indexación + servidor de la UI): ¿Python, Node/TypeScript, otro?
- [ ] **Lenguaje de diagramación** (§6.2): ¿Mermaid solo, o Mermaid + D2 conviviendo según `diagram_type`?
- [ ] **Estrategia de sincronización de clones** (§4.4): polling con qué frecuencia o webhooks de GitHub.
- [ ] **Dónde corre el MCP**: ¿siempre local (la máquina del propietario) o también contenedorizado / desplegado junto al servicio?
- [ ] **Fase de indexación de arranque**: ¿empezar en Fase 1 (texto) o adelantar Fase 2 (híbrida) desde el día uno?
- [ ] **Motor de embeddings** (si se adelanta Fase 2): local (Ollama/ONNX) vs. API externa.
- [ ] **Alcance real de la UI v1**: ¿se mantiene estrictamente de solo lectura, o se quiere ya alguna edición mínima (a costa de complicar §4.4)?
- [ ] **Verificación de citas** (comprobar que `[@cite-key]` referencia texto real en la fuente): ¿se implementa desde v1 o se deja para cuando haya evidencia de que el modelo "alucina" fuentes?
- [ ] **Formato exacto del schema `AGENTS.md`** por vault: plantilla común a definir.
- [ ] **Gestión de credenciales git** (claves SSH/deploy keys para GitHub) de los clones del producto — especialmente el contenedor Docker y el proceso MCP si corre en otro entorno.
- [ ] **Excalidraw — alcance v1**: ¿se soporta desde v1 (renderizado en la UI) o se deja fuera hasta que exista un primer diagrama freehand real que ingerir?
- [ ] **Binarios de `raw/`** (§5.1/§11.3): Git LFS (propuesta por defecto) o object storage externo tipo MinIO desde el principio. ¿Política distinta para los repos de GitHub, por las cuotas LFS?
- [ ] **Enlaces entre vaults** (§11.5): confirmar la sintaxis `[[vault:pagina]]` y si se soporta desde el principio o solo cuando se divida el primer vault.
- [ ] **Búsqueda federada** (§11.5): ¿`search` multi-vault desde la primera versión del MCP o más adelante?
- [ ] **Sparse checkout por consumidor** (§11.3): ¿se declara en `config/repos.yaml` qué vaults clona cada consumidor, o se deja como configuración local de cada despliegue?

---

## 13. Roadmap propuesto

1. **v0**: estructura de carpetas + `schema/AGENTS.md` mínimo para el vault `personal`, dentro de un único repo (`kb-main` en GitHub), con **Git LFS y `.gitattributes` configurados desde el primer commit** (§5.1) y `.kb/` en `.gitignore`. Ciclo ingest/query/lint probado manualmente con un agente (sin MCP todavía, sin UI todavía, sin diagramas todavía).
2. **v1**: `config/repos.yaml` + servidor MCP mínimo (herramientas de lectura + `write_page`, con su propio clon local) sobre `kb-main`. Validación de frontmatter.
3. **v2**: UI mínima en Docker, de solo lectura, con su propio clon de `kb-main`: visor + grafo + índice + log + **renderizado de diagramas Mermaid y Excalidraw** (Excalidraw siempre creado externamente y comiteado — §6.5).
4. **v3**: añadir `dev-global` y el primer proyecto real a `kb-main`; crear el primer repo compartido en GitHub con un vault concreto; MCP y UI multi-repo.
5. **v4**: Fase 2 de indexación (híbrida) con reindexado incremental si el volumen lo pide. Permisos por cliente (`propose_change`). Lint con verificación de citas y de diagramas. Definir estrategia de sincronización definitiva (webhooks).
6. **Bajo demanda** (cuando aparezca la señal correspondiente de §11): índices jerárquicos, lint incremental, sparse checkout, enlaces entre vaults y búsqueda federada, grafo local, object storage.

---

## 14. Glosario rápido

- **Repositorio**: unidad de versionado git con remoto propio en GitHub; puede contener uno o varios vaults.
- **Vault**: unidad lógica de conocimiento (una carpeta con la estructura de §5), vive dentro de un repositorio.
- **Wiki**: subcarpeta `wiki/` de un vault — el conocimiento sintetizado y mantenido, distinto de las fuentes crudas.
- **Diagrama**: página `type: diagram`, con dos motores posibles: **Mermaid** (bloque de código embebido en el `.md`, generable/editable como texto por agentes) o **Excalidraw** (fichero `.excalidraw` JSON junto a la página, pensado para dibujo freehand humano), ambos renderizados visualmente en la UI.
- **Ingest**: proceso de incorporar una fuente nueva y propagar sus efectos en la wiki.
- **Lint**: chequeo de salud/consistencia de la wiki (incluye validación de sintaxis de diagramas).
- **Schema**: `schema/AGENTS.md`, las reglas de comportamiento del agente para esa instancia/vault.
- **Git LFS**: extensión de git que guarda en el repo un puntero de texto en lugar de cada binario y almacena el contenido real aparte; se usa para `raw/` (§5.1).
- **Sparse checkout**: clon que solo materializa en disco algunas carpetas del repo (p. ej. un único vault de un repo multi-vault).
- **Búsqueda federada**: búsqueda que consulta varios vaults a la vez y devuelve resultados indicando el vault de origen.
