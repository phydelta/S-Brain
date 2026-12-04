# ADR-0073 — La web y la API van por HTTPS por defecto; HTTP plano solo con autorización expresa

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#18 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SEC-002 a SEC-004 |

## Contexto
ADR-0004 descarta exponer nada a internet, y con ello el TLS público. Pero por la LAN viajan la contraseña del propietario (ADR-0071), el token del agente (ADR-0072) y el contenido de los vaults. La VPN cifra el tráfico remoto; dentro de la LAN (wifi, otros equipos de la casa) no hay cifrado salvo el que ponga el sistema. El Gitea del propietario, en cambio, se sirve hoy por HTTP plano.

## Opciones consideradas
1. **HTTP plano siempre**: la LAN y la VPN se dan por seguras.
2. **HTTPS obligatorio**, con un certificado que aporta la instalación (CA propia, autofirmado o uno emitido por ACME con desafío DNS).
3. **HTTPS por defecto y HTTP plano solo con autorización expresa** de la instalación, con aviso permanente.

## Criterios de evaluación

| Criterio | 1. HTTP | 2. HTTPS obligatorio | 3. HTTPS por defecto |
|---|---|---|---|
| Contraseña y token protegidos en la LAN | No | Sí | Sí, salvo que se desactive |
| Coste de puesta en marcha | Nulo | Un certificado de confianza | Un certificado, o una decisión consciente de no usarlo |
| Pruebas y desarrollo en local | Fácil | Más incómodo | Fácil (con autorización expresa) |
| Riesgo de quedarse en HTTP por descuido | Total | Ninguno | Bajo: hay que activarlo y se avisa |
| Cookies `Secure` y passkeys futuras | No | Sí | Sí con HTTPS |

## Decisión
Se adopta la **opción 3**. El servicio sirve la web y la API por **HTTPS** con el certificado y la clave que aporte la instalación. Solo sirve **HTTP plano** si la instalación lo autoriza **expresamente**; entonces la web muestra un **aviso permanente**, y el proceso MCP también necesita una autorización expresa en su configuración para enviar su token por HTTP. El proceso MCP verifica siempre el certificado del servicio, y puede confiar en una CA o un certificado indicados en su configuración; no hay opción para desactivar la verificación.

## Consecuencias
- **Positivas:** lo seguro es lo que ocurre por defecto, sin cerrar la puerta a un laboratorio en HTTP.
- **Negativas / costes asumidos:** el propietario tiene que obtener un certificado en el que confíen su navegador y el proceso MCP (por ejemplo, con una CA doméstica).
- **Impacto en otras secciones o issues:** §14 (Gitea \#22 (histórico): ficheros del certificado, opción de HTTP plano y cómo confiar en el certificado desde el proceso MCP). Los remotos git siguen su propia regla (ADR-0074).
