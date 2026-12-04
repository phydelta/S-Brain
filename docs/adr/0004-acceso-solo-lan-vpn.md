# ADR-0004 — Acceso solo por red local / VPN

> **Nota de trazabilidad de la migración (2026-12-04):** las referencias a Gitea en este ADR describen el contexto histórico de su aceptación. ADR-0116 fija GitHub como proveedor vigente para v1; el resto de esta decisión se mantiene salvo sustitución expresa.

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-08 |
| Decisor | phydelta |
| Issue | #1, #18, #22 |
| Sustituye a | — |
| Requisitos derivados | — (se derivarán en #18, #22) |

## Contexto
La web y los conectores podrían publicarse en internet (dominio, HTTPS público, autenticación fuerte) o quedarse dentro de la red del propietario.

## Opciones consideradas
1. **Solo LAN/VPN.**
2. **Expuesto a internet** con dominio, HTTPS y autenticación.

## Decisión
Opción 1. En v1, ningún componente (web, API, MCP, Gitea) se expone a internet. El acceso remoto se hace mediante la VPN del propietario.

## Consecuencias
- Simplifica la seguridad de v1: sin TLS público, sin OAuth y sin protección frente a ataques desde internet.
- **No elimina** la necesidad de autenticar la web y el MCP frente a la API, porque ambos escriben (#18).
- Los webhooks de Gitea hacia el servicio funcionan dentro de la misma red (#17).
- Junto con ADR-0003, un futuro conector para claude.ai exigiría revisar esta decisión.
