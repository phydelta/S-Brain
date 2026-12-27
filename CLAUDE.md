# CLAUDE.md

Guía para las sesiones de Claude Code en este repositorio. Las reglas comunes a todos los agentes están en [AGENTS.md](AGENTS.md) y se aplican íntegras; este fichero solo añade cómo se organiza el trabajo con Claude.

@AGENTS.md

## Roles

Se sigue el flujo y el reparto de subagentes de la configuración global de Claude: la sesión principal planifica, implementa y prueba, y delega solo encargos acotados y autocontenidos. En S-Brain, los subagentes de [.claude/agents/](.claude/agents/) sustituyen a los globales `dev` y `test`; para la revisión previa a la PR se usa el global `review`.

| Subagente | Para qué | No debe |
|---|---|---|
| **`sbrain-developer`** | Encargos acotados y mecánicos de código de producción en `src/`, `Dockerfile`, `compose.yaml`, `docker/` y `deploy/` | Escribir o ejecutar pruebas |
| **`sbrain-tester`** | Escribir **y ejecutar** las pruebas en `tests/` y las de Mermaid con `npm test`, e informar de los fallos con evidencia | Tocar `src/` ni debilitar una prueba |

- Los subagentes ejecutan una especificación cerrada: la issue con su alcance y sus criterios, la especificación y los ADR. **Toda decisión de diseño o de alcance vuelve a la sesión principal**, y lo que no resuelvan la issue, la especificación ni el código va al propietario.
- El encargo a cada subagente incluye el número de issue, los requisitos (`UI-0NN`, `DIAG-0NN`…), los ficheros afectados, los criterios de aceptación y qué ya se ha descartado. Si el tema cambia, se lanza un agente nuevo en lugar de reutilizar uno largo.
- Dos subagentes nunca editan los mismos ficheros a la vez ni compilan a la vez sobre el mismo árbol de trabajo.
- Antes de pasar una issue a `In progress`, la sesión principal comprueba sus dependencias `Blocked by` y la asigna, según `docs/flujo-de-colaboracion.md`.

## Skills de .NET

AGENTS.md exige inspeccionar el catálogo [`dotnet/skills`](https://github.com/dotnet/skills) y cargar **solo** el mínimo pertinente para cada tarea. Con Claude Code eso se cumple así:

- El catálogo es un marketplace de plugins (`dotnet-agent-skills`). Sus skills se cargan bajo demanda, según la regla global; `.claude/settings.json` declara los plugins que usa este proyecto para quien no los tenga activados. `dotnet-data` no aplica: S-Brain usa `Microsoft.Data.Sqlite` sin Entity Framework.
- Cada subagente tiene en su definición la tabla de skills **según el área de la tarea** (núcleo C#, servicio y API, web Blazor, build y empaquetado, pruebas); la sesión principal usa las mismas tablas.
- Cuando un agente informa de que ha seguido el flujo genérico, la sesión principal lo traslada a la issue o a la PR.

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
- En local se ejecutan solo las clases de prueba de las áreas tocadas, al iterar y antes de abrir la PR. La suite completa la ejecuta **PR validation**, y la issue no se da por terminada hasta que está en verde.
- `WebConflictsTests` es la clase más lenta (unos 10 minutos en Windows): en local se ejecuta solo si el cambio toca la sincronización, la escritura de páginas o la vista de conflictos.
- La suite completa en local se reserva para cuando la pide el propietario o para cambios transversales que puedan comportarse distinto en Windows (procesos git, rutas, ficheros), que el CI, en Linux, no detectaría.

## Git y PR

- `main` solo recibe cambios por PR con **PR validation** en verde.
- Nunca force-push.
- La PR incluye `Closes #<issue>` y la evidencia de validación (resultado de `dotnet test` y, si aplica, de `npm test` o de la demo Docker).
