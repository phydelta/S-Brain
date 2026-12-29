# ADR-0123 — Gitea como proveedor de repositorios de contenido, junto a GitHub

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-12-29 |
| Decisor | phydelta |
| Issue | #92 |
| Sustituye a | ADR-0116, solo en que GitHub sea el único proveedor |
| Requisitos derivados | ALC-015, ALC-016, REPO-006, REPO-007, BIN-010, SEC-005, SEC-007, SEC-025, NFR-030, DEP-012, DEP-013, DEP-023, DEP-051, UI-055 |

## Contexto

ADR-0116 solo admite repositorios de contenido en GitHub. Hay instalaciones que ya tienen los vaults en un Gitea propio, y funcionan, pero obligan a declararlo como `github`. El propietario ha decidido que Gitea sea un proveedor válido.

La mecánica es git estándar, así que el proveedor solo influye en los requisitos previos, los mensajes de rechazo y los certificados. Un Gitea propio usa a menudo una autoridad de certificación interna. Además, REPO-007 exigía admitir remotos `http://` y SEC-005 los daba por bloqueados; el código los rechaza.

## Opciones consideradas

1. **Solo GitHub**, como hasta ahora.
2. **GitHub y Gitea**, los dos proveedores que se prueban.
3. **Proveedor genérico**, cualquier servidor git con LFS.

## Criterios de evaluación

| Criterio | 1. Solo GitHub | 2. GitHub y Gitea | 3. Genérico |
|---|---|---|---|
| Contenido en un servidor propio | No | Sí | Sí |
| Comportamiento comprobado | Sí | Sí | No se puede comprobar |
| Cambio en el formato de configuración | Ninguno | Un valor más | Un valor más |

## Decisión

Se adopta la opción 2: `provider` admite `github` y `gitea`, y una instalación puede tener repositorios en los dos.

- **Protocolos:** SSH y HTTPS. Los remotos `http://` se rechazan, porque enviarían la credencial sin cifrar.
- **Autoridad propia:** cada credencial puede llevar un `git-<nombre>.crt`. Se usa también con SSH, porque los objetos LFS viajan por HTTPS. No hay opción para no verificar el certificado.
- **Rechazos:** el servicio reconoce los mensajes de Gitea cuando la credencial no tiene permiso y avisa de la credencial, igual que con GitHub.
- **Lo demás de ADR-0116 sigue vigente:** procesos automáticos, sondeo, credenciales, copias y pruebas sin servicios reales. El desarrollo del producto continúa en GitHub.

## Consecuencias

- **Positivas:** el contenido puede quedarse en la red del propietario, sin cuotas de un tercero.
- **Negativas / costes asumidos:** con un Gitea propio, su disponibilidad y su copia dependen del propietario. Un Gitea que solo sirva HTTP necesita SSH, y sus objetos LFS irían sin cifrar hasta que su `ROOT_URL` sea `https://`; el servicio no lo detecta.
- **Impacto en otras secciones o issues:** especificación 3.0.0 y `docs/operacion.md`.

## Notas

Comprobado con Gitea 29.0.0, HTTPS con autoridad propia y SSH: clonado, publicación de commits, subida de objetos LFS y los rechazos por falta de permiso.
