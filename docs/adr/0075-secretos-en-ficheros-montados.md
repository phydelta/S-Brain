# ADR-0075 — Los secretos se leen de ficheros montados, fuera de la configuración, del entorno y del volumen de datos

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#18 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SEC-026 a SEC-030 |

## Contexto
El servicio necesita secretos: las credenciales git (ADR-0074) y la clave privada del certificado TLS (ADR-0073). `repos.yaml` no puede contenerlos (ADR-0015, REPO-010). El borrador (§4.3, §8) prevé desplegar en Docker. El volumen de datos (ARQ-007) entra en las copias de seguridad, que pueden acabar en sitios menos protegidos que el servidor.

## Opciones consideradas
1. **Ficheros en un directorio de secretos**, uno por secreto, montado en solo lectura (compatible con Docker *secrets* en `/run/secrets`).
2. **Variables de entorno**.
3. **Almacén cifrado en la base SQLite**, gestionado desde la web, con una clave maestra.
4. **Gestor de secretos externo** (HashiCorp Vault, Azure Key Vault...).

## Criterios de evaluación

| Criterio | 1. Ficheros | 2. Entorno | 3. SQLite cifrado | 4. Externo |
|---|---|---|---|---|
| Visible en `docker inspect`, listados de procesos o volcados | No | Sí | No | No |
| Entra en las copias del volumen de datos | No | No | Sí | No |
| Rotar sin reiniciar | Sí, releyendo el fichero | No | Sí | Sí |
| Piezas nuevas | Ninguna | Ninguna | Una clave maestra que guardar en otro sitio | Un servicio más |
| Claves multilínea (SSH, TLS) | Natural | Incómodo | Natural | Natural |

## Decisión
Se adopta la **opción 1**. Todos los secretos se leen de **ficheros de un directorio de secretos** de la instalación, uno por secreto y con el nombre de la credencial. El directorio está fuera del volumen de datos y de los repositorios. El servicio **no lee secretos** de variables de entorno, de `repos.yaml` ni de la base SQLite, y los vuelve a leer en cada uso, de modo que sustituir el fichero rota la credencial sin reiniciar. Ningún secreto aparece en registros, errores, respuestas, la web, los commits ni las líneas de órdenes de los procesos que lanza el servicio.

## Consecuencias
- **Positivas:** encaja con Docker sin piezas nuevas. Las copias del volumen de datos no llevan secretos.
- **Negativas / costes asumidos:** los secretos no se gestionan desde la web: hay que tener acceso al servidor. Las copias de los secretos son cosa del propietario, aparte.
- **Impacto en otras secciones o issues:** §14 (Gitea \#22 (histórico): ruta del directorio, nombres de los ficheros y permisos). El hash de la contraseña y los hashes de los tokens no son secretos sino verificadores, y van en SQLite (ARQ-009).
