# CLAUDE.md

Guía para las sesiones de Claude Code en este repositorio. Las reglas comunes a todos los agentes están en [AGENTS.md](AGENTS.md) y se aplican íntegras; este fichero solo añade cómo se organiza el trabajo con Claude.

@AGENTS.md

## Roles

El trabajo se reparte entre la sesión principal (orquestador) y dos subagentes definidos en [.claude/agents/](.claude/agents/):

| Rol | Modelo | Responsabilidad | No debe |
|---|---|---|---|
| **Orquestador** (sesión principal) | el más capaz | Habla con el propietario, prepara y selecciona issues, decide cuestiones de diseño y de especificación (o las eleva al propietario), arbitra, actualiza documentación, ADR y especificación, hace commits, push y PR cuando se le pide | Escribir código de producción o pruebas cuando puede hacerlo un subagente |
| **`sbrain-developer`** | sonnet | Código de producción en `src/`, `Dockerfile`, `compose.yaml`, `docker/` y `deploy/` | Escribir o ejecutar pruebas, hacer commits |
| **`sbrain-tester`** | sonnet | Escribe **y ejecuta** las pruebas en `tests/` y las de Mermaid con `npm test`, e informa de los fallos con evidencia | Tocar `src/` ni debilitar una prueba |

- El ciclo es: el desarrollador implementa → el tester prueba → si falla, el diagnóstico del tester vuelve al desarrollador. Nunca al revés.
- Cada subagente trabaja sobre **una sola issue** técnica (AGENTS.md) y ejecuta una especificación cerrada: la issue con su alcance y sus criterios, la especificación y los ADR. **Toda decisión de diseño o de alcance vuelve al orquestador**, y lo que no resuelvan la issue, la especificación ni el código va al propietario.
- El orquestador pasa a cada subagente un encargo breve y autocontenido: número de issue, requisitos (`UI-0NN`, `DIAG-0NN`…), ficheros afectados, criterios de aceptación y qué ya se ha descartado. Si el tema cambia, se lanza un agente nuevo en lugar de reutilizar uno largo.
- Los subagentes independientes se lanzan **en paralelo** (p. ej. el tester prepara las pruebas de una issue mientras el desarrollador implementa otra). Dos subagentes nunca editan los mismos ficheros a la vez.
- Antes de pasar una issue a `In progress`, el orquestador comprueba sus dependencias `Blocked by` y la asigna, según `docs/flujo-de-colaboracion.md`.

## Skills de .NET

AGENTS.md exige inspeccionar el catálogo [`dotnet/skills`](https://github.com/dotnet/skills) y cargar **solo** el mínimo pertinente para cada tarea. Con Claude Code eso se cumple así:

- El catálogo es un marketplace de plugins (`dotnet-agent-skills`). `.claude/settings.json` habilita solo los plugins que usa este proyecto y deshabilita `dotnet-data` (S-Brain usa `Microsoft.Data.Sqlite` sin Entity Framework).
- Cada agente tiene en su definición la tabla de skills que puede usar **según el área de la tarea** (núcleo C#, servicio y API, web Blazor, build y empaquetado, pruebas). Carga con la herramienta `Skill` solo la fila que corresponda, nunca todas.
- Si ninguna skill cubre el paso, el agente sigue el flujo genérico y lo dice en su informe («sin recurso aplicable en dotnet/skills; flujo genérico» y el motivo). El orquestador lo traslada a la issue o a la PR.
- Una skill es una técnica, no una especificación: si su consejo choca con `docs/especificacion.md`, un ADR o AGENTS.md, mandan las reglas del proyecto.

| Plugin | Para qué se habilita | Quién lo usa |
|---|---|---|
| `dotnet` | Servidor de lenguaje C# (herramienta `LSP`, también en `.razor`), `csharp-refactoring`, `msbuild` | desarrollador y tester |
| `dotnet-blazor` | Componentes, formularios, interop JS, prerender y autenticación de la web | desarrollador |
| `dotnet-aspnetcore` | API HTTP `/api/v1/` | desarrollador |
| `dotnet11` | APIs nuevas de .NET 11 (`System.Text.Json`, `Process`) | desarrollador |
| `dotnet-msbuild` | `.csproj`, targets propios (Mermaid) y fallos de build | desarrollador |
| `dotnet-diag` | Rendimiento de búsqueda, lint e indexado (NFR) | desarrollador |
| `dotnet-test` | Ejecutar, filtrar y escribir pruebas MSTest | tester |

Habilitarlos en el `settings.json` versionado no los descarga. Cada colaborador los instala una vez:

```powershell
foreach ($p in 'dotnet','dotnet-blazor','dotnet-aspnetcore','dotnet11','dotnet-msbuild','dotnet-diag','dotnet-test') {
    claude plugin install "$p@dotnet-agent-skills" --scope project
}
```

El servidor de lenguaje del plugin `dotnet` se descarga la primera vez con `dotnet dnx roslyn-language-server`.

## Estructura

```
src/SBrain.Vault        núcleo: vault.yaml, páginas, frontmatter, enlaces, fuentes y LFS, Mermaid, index/log, búsqueda, lint, sincronización
src/SBrain.Vault/Diagrams/Engine   motor Mermaid (Node.js, versión fijada) y sus pruebas en Chromium (npm test)
src/SBrain.Service      servicio ASP.NET Core: estado SQLite, API /api/v1/, web Blazor (Components/), seguridad y copias
src/SBrain.Mcp          adaptador MCP local sbrain-mcp (stdio) sobre la API HTTP
tests/SBrain.Vault.Tests   pruebas MSTest 4 de todos los proyectos; fixtures en Fixtures/
deploy/docker-demo      configuración y vault de la demostración Docker
docs/                   especificación, ADR, flujo de colaboración y operación
```

## Órdenes

```powershell
dotnet build SBrain.sln --nologo
dotnet test SBrain.sln --nologo                       # suite completa, la misma que PR validation
dotnet test SBrain.sln --nologo --filter "FullyQualifiedName~VaultPagesTests"   # iterar sobre un área
cd src/SBrain.Vault/Diagrams/Engine; npm ci --ignore-scripts; npm test           # Mermaid en Chromium
docker compose up --build                             # demo en http://localhost:8080
```

- La primera compilación de `SBrain.Service` ejecuta `npm ci` en el motor Mermaid: necesita Node.js 24.
- Al iterar, se filtra por el área tocada; la suite completa se ejecuta una vez antes de dar la issue por terminada y antes de abrir la PR, no en cada vuelta.

## Git y PR

- `main` solo recibe cambios por PR con **PR validation** en verde. Ramas: `spec/<issue>-<tema>` para la especificación (AGENTS.md) y `feature/`, `fix/` o `docs/<issue>-<tema>` para lo demás.
- Solo el orquestador hace commits y push, y solo cuando el propietario lo pide. Nunca fusiona, nunca hace force-push ni push directo a `main`.
- La PR incluye `Closes #<issue>` y la evidencia de validación (resultado de `dotnet test` y, si aplica, de `npm test` o de la demo Docker).
- Antes de publicar, se revisa el diff completo: repositorio público, sin secretos, credenciales, rutas privadas, direcciones de la red local ni contenido de los vaults del propietario.
