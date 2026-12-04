# ADR-0072 — El agente se autentica en la API con tokens de API que el propietario emite desde la web

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#18 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SEC-016 a SEC-021, SEC-043 |

## Contexto
El proceso MCP corre en la máquina del propietario y llama a la API del servicio por LAN/VPN (ADR-0055, ADR-0067). API-007 exige una credencial que identifique al cliente como agente, y PERM-001 que el actor salga del canal y de su credencial. En v1 no hay permisos por cliente (ADR-0063), pero ALC-027 pide que cada cambio indique qué agente lo originó, y el propietario puede usar Claude Code en más de una máquina.

## Opciones consideradas
1. **Tokens de API** aleatorios, emitidos y revocados por el propietario desde la web, con un nombre cada uno.
2. **Un único secreto compartido** fijado en la configuración de la instalación.
3. **Certificados de cliente** (TLS mutuo).
4. **OAuth 2.0** (flujo de dispositivo o código con PKCE) entre el proceso MCP y el servicio.
5. **Sin credencial**: se confía en la red.

## Criterios de evaluación

| Criterio | 1. Tokens | 2. Secreto único | 3. TLS mutuo | 4. OAuth | 5. Sin |
|---|---|---|---|---|---|
| Cumple API-007 y PERM-001 | Sí | Sí | Sí | Sí | No |
| Saber qué máquina hizo un cambio | Sí, por el nombre | No | Sí | Sí | No |
| Revocar una máquina sin tocar las demás | Sí | No | Con lista de revocación | Sí | — |
| Coste para el propietario | Copiar un token una vez | Editar un fichero del servidor | Gestionar una CA | Bajo, pero más piezas | Nulo |
| Coste de implementar | Bajo | Muy bajo | Medio | Alto | Nulo |

## Decisión
Se adopta la **opción 1**. El propietario emite desde la web **tokens de API con nombre** (por ejemplo, `portatil`), que se muestran una sola vez. El servicio guarda solo su hash. Cada token se puede revocar con efecto inmediato y puede tener caducidad. El proceso MCP lo envía en la cabecera `Authorization: Bearer`. Todo token de API identifica a un **agente** (PERM-001), nunca al propietario. La API no acepta la sesión de la web, ni la web un token. El nombre del token queda en la autoría de cada cambio.

## Consecuencias
- **Positivas:** mínimo coste para el propietario. Se sabe desde qué máquina se hizo cada cambio y se puede cortar una sola máquina.
- **Negativas / costes asumidos:** el token queda en la máquina del propietario, donde el propio agente podría leerlo con sus herramientas de ficheros. Lo mitigan la revocación y que un token nunca da las funciones del propietario (MCP-037).
- **Impacto en otras secciones o issues:** §8.3 (Gitea \#20 (histórico): gestión de tokens), §11 (Gitea \#17 (histórico): el nombre del token en los *trailers* de autoría), §14 (Gitea \#22 (histórico): dónde guarda el token el proceso MCP).

## Notas
El nombre del token no es una identidad con permisos propios: ADR-0063 sigue vigente. Si llegan los permisos por cliente, el token será la forma natural de asociarlos.
