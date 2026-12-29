# ADR-0116 — GitHub como proveedor de repositorios de contenido en v1

| Campo | Valor |
|---|---|
| Estado | Aceptada; sustituida en parte por ADR-0123 (GitHub como único proveedor) |
| Fecha | 2026-12-04 |
| Decisor | phydelta |
| Issue | #2 (auditoría de cierre); aclaración directa de phydelta |
| Sustituye a | ADR-0007, ADR-0010, ADR-0074, ADR-0099 y ADR-0108 |
| Requisitos derivados | ALC-015, ALC-033 a ALC-037, BIN-010, SEC-005, SEC-006, SEC-022 a SEC-025, NFR-030 a NFR-035, SYNC-008 a SYNC-011, DEP-051 |

## Contexto

S-Brain pasó de un desarrollo privado en Gitea a colaboración pública en GitHub. La especificación histórica vinculaba también los repositorios de contenido del producto a Gitea, así como las credenciales, el almacenamiento LFS, las copias, el sondeo y los ejemplos de despliegue. Mantener ese proveedor obligaría al producto a conservar una infraestructura local que ya no representa la fuente de verdad del proyecto.

La migración del repositorio público de desarrollo no significa que los vaults personales del propietario sean públicos. La visibilidad de cada repositorio de contenido se configura en GitHub y se decide fuera del flujo de S-Brain. El servicio sigue siendo local, accesible solo por LAN/VPN y sin endpoint público entrante (ADR-0004); solo necesita conexiones salientes a GitHub para git y Git LFS.

## Opciones consideradas

1. **GitHub en v1**: el repositorio de desarrollo y los remotos de contenido usan GitHub. La mecánica del sistema sigue siendo git estándar.
2. **Separación de planos**: GitHub para el desarrollo, pero Gitea para el contenido. Mantiene dos proveedores, dos modelos de credenciales y las referencias históricas.
3. **Proveedor genérico en v1**: cualquier servidor git compatible. Aumenta el contrato y la validación sin una necesidad actual.

## Criterios de evaluación

| Criterio | 1. GitHub | 2. Dos planos | 3. Genérico |
|---|---|---|---|
| Fuente de verdad única del proyecto | Sí | No | Depende de cada instalación |
| Proveedores y credenciales en v1 | Uno | Dos | Varios |
| Compatibilidad con el diseño git existente | Total | Total | Requiere verificar variantes |
| Distingue repositorios públicos y privados | Por visibilidad en GitHub | Por proveedor | Por proveedor |

## Decisión

En v1, los repositorios de contenido **DEBEN** usar GitHub y `repos.yaml` **DEBE** admitir `github` como único proveedor.

Se conservan las decisiones mecánicas que no dependen del proveedor:

- son automáticos el lint determinista, la sincronización bidireccional y el reindexado;
- el servicio publica tras confirmar cada commit y sondea los repositorios cada 60 segundos por defecto; los *webhooks* siguen fuera de v1;
- las credenciales git residen solo en el servicio, usan SSH o HTTPS con token, y sirven también para LFS; se usa una cuenta de máquina de GitHub con mínimo privilegio o una *deploy key* de escritura por repositorio;
- GitHub aloja los objetos LFS sujetos a sus cuotas de almacenamiento y ancho de banda;
- GitHub es la fuente remota de verdad del contenido, pero el propietario **DEBE** mantener una copia externa de los repositorios y de sus objetos LFS; el sistema copia diariamente su propia base SQLite;
- las pruebas ordinarias **NO DEBEN** depender de GitHub ni de internet y usan remotos git locales controlados. La prueba opcional de integración con GitHub usa un repositorio desechable.

Los accesos entrantes a la web, la API y el MCP no cambian: siguen limitados a LAN/VPN. La comunicación saliente a GitHub no convierte al producto en un servicio expuesto a internet.

## Consecuencias

- **Positivas:** una sola plataforma para gobernanza del proyecto y remotos de contenido; las issues, PR y discusiones del producto son públicas y trazables; no se mantiene una instalación Gitea propia para v1.
- **Negativas / costes asumidos:** hay que administrar el alcance de las cuentas o tokens, la visibilidad y las cuotas de Git LFS de GitHub. Una caída de GitHub mantiene disponibles las lecturas locales y las escrituras pendientes, pero no la publicación.
- **Impacto en otras secciones o issues:** actualiza §1, §3, §4, §5, §6.1, §6.5, §10, §11, §13, §14, §17 y los anexos A, B, C y D. El formato de configuración y la mecánica git no cambian salvo el valor `provider: github` y los requisitos previos del proveedor.

## Notas

Las decisiones anteriores se conservan como trazabilidad histórica. Cualquier referencia a Gitea en las mismas describe el contexto original, no el proveedor vigente después de ADR-0116.
