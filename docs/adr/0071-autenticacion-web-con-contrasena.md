# ADR-0071 — El propietario entra en la web con una contraseña única y una sesión por cookie

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#18 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SEC-008 a SEC-015 |

## Contexto
La web es de lectura y escritura (ADR-0002), aprueba propuestas (ADR-0009) y reúne las funciones del propietario (ADR-0061). El acceso es solo por LAN/VPN (ADR-0004), pero ese ADR deja claro que hace falta autenticar la web, porque escribe. El sistema es mono-usuario (ADR-0006): no hay cuentas ni roles (ALC-014). PERM-001 determina el actor por el canal y su credencial, así que la credencial de la web es la que identifica al propietario.

## Opciones consideradas
1. **Sin autenticación**: se confía en la red (LAN/VPN).
2. **Contraseña única del propietario** con sesión por cookie, gestionada por el propio servicio.
3. **Inicio de sesión delegado en Gitea** (OAuth2/OIDC), que ya tiene la cuenta del propietario.
4. **Proxy inverso con autenticación** delante del servicio (por ejemplo, un SSO doméstico).
5. **Llaves de acceso (WebAuthn/passkeys)** como único método.

## Criterios de evaluación

| Criterio | 1. Sin | 2. Contraseña | 3. Gitea | 4. Proxy | 5. Passkeys |
|---|---|---|---|---|---|
| Protege frente a otro equipo de la LAN | No | Sí | Sí | Sí | Sí |
| Piezas o dependencias nuevas | Ninguna | Ninguna | Gitea disponible para entrar | Un proxy con SSO | Ninguna, pero HTTPS obligatorio |
| Coste de especificar e implementar | Nulo | Bajo (ASP.NET Core) | Medio | Fuera del sistema | Medio |
| Funciona aunque Gitea esté caído | Sí | Sí | No | Sí | Sí |
| Segundo factor | No | No en v1 | El de Gitea | Según el proxy | Implícito |

## Decisión
Se adopta la **opción 2**. La web exige una **sesión del propietario**, que se abre con **una única contraseña** guardada solo como hash lento con sal. La contraseña inicial y su restablecimiento se hacen con un **procedimiento en el servidor**, nunca desde la web sin sesión. La sesión va en una cookie `HttpOnly`, `SameSite=Strict` y `Secure` con HTTPS, y caduca por inactividad y por tiempo máximo. Los intentos fallidos se limitan, y las acciones de escritura se protegen contra CSRF.

## Consecuencias
- **Positivas:** no depende de Gitea ni de otras piezas. ASP.NET Core lo resuelve con autenticación por cookies y *antiforgery*.
- **Negativas / costes asumidos:** sin segundo factor en v1. Si la red no cifra el tráfico y se usa HTTP plano (ADR-0073), la contraseña viaja en claro.
- **Impacto en otras secciones o issues:** §8.3 (Gitea \#20 (histórico): pantallas de inicio de sesión, cambio de contraseña y sesiones), §14 (Gitea \#22 (histórico): comando para fijar o restablecer la contraseña y duración de la sesión), ARQ-009 (el hash y las sesiones van en SQLite).

## Notas
El inicio de sesión con Gitea, un proxy con SSO y las passkeys quedan fuera de v1 sin que nada los impida: serían otra forma de abrir la misma sesión del propietario.
