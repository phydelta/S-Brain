# ADR-0106 — El proceso MCP se distribuye como un ejecutable autocontenido que se descarga del propio servicio

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#22 (histórico) |
| Sustituye a | — |
| Requisitos derivados | DEP-033 a DEP-037 |

## Contexto
El proceso MCP corre en la máquina del propietario, lanzado por Claude Code por stdio (MCP-001, ARQ-004), en Windows, macOS o Linux (NFR-044). Lee un token de API de un fichero o del entorno, nunca de la línea de órdenes (SEC-021), y admite listas de carpetas permitidas (SEC-035). Tiene que ser compatible con la versión mayor de la API del servicio (API-005). El sistema no se conecta fuera de la LAN (SEC-007).

## Opciones consideradas
1. **Ejecutable autocontenido** de un solo fichero por plataforma, que se descarga de la web del propio servicio y se registra con `claude mcp add`.
2. **Herramienta global de .NET** (`dotnet tool install`) desde un feed NuGet, por ejemplo el registro de paquetes de Gitea.
3. **Las dos**.

## Criterios de evaluación

| Criterio | 1. Autocontenido | 2. Herramienta .NET | 3. Las dos |
|---|---|---|---|
| Requisitos en la máquina | Ninguno | SDK o runtime de .NET | — |
| Versión emparejada con el servicio | Siempre: la sirve el servicio | Hay que elegirla | — |
| Sin internet ni registro de paquetes | Sí | Exige un feed | — |
| Actualizar | Descargar de nuevo | `dotnet tool update` | — |
| Canales que mantener | Uno | Uno | Dos |

## Decisión
Se adopta la **opción 1**. Cada versión del servicio incluye los ejecutables del proceso MCP de todas las plataformas de NFR-044, con su SHA-256, y la web los ofrece para descarga junto a la orden exacta para registrarlo en Claude Code. El proceso MCP lee su configuración de un fichero en la carpeta de configuración del usuario, con el token en un fichero aparte solo legible por él. Una orden de comprobación verifica la configuración, la conexión, el certificado y el token. Al iniciar la sesión, el proceso MCP compara su versión con la del servicio.

## Consecuencias
- **Positivas:** instalar el proceso MCP no exige nada en la máquina del propietario y siempre se obtiene la versión que corresponde al servicio.
- **Negativas / costes asumidos:** la imagen del servicio crece con los ejecutables de cada plataforma. En macOS, un ejecutable sin firmar exige un paso manual para autorizarlo.
- **Impacto en otras secciones o issues:** MCP-001 (instalación), SEC-021 (dónde va el fichero del token), §8.3.5 (descarga en la web), API-005 (compatibilidad de versiones).
