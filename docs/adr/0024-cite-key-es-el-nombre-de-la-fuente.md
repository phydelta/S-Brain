# ADR-0024 — La cite-key de una fuente es su nombre

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#7 (histórico) |
| Sustituye a | — |
| Requisitos derivados | LNK-003, LNK-008, LNK-011, LNK-012 |

## Contexto
El borrador cita las fuentes con `[@cite-key]` (§5), pero no dice qué es una cite-key, quién la asigna ni a qué apunta: al fichero de `raw/` o a la página `source` que lo resume. La issue Gitea \#7 (histórico) lo pregunta.

Ya está decidido que:
- el nombre de una fuente (su nombre de fichero sin la extensión) es único en el vault (VAULT-023);
- ese nombre lo asigna el sistema al registrar la fuente (VAULT-021);
- las fuentes son inmutables (ALC-023);
- la página `source` declara qué fuente resume (FM-017);
- una fuente está pendiente de ingerir mientras ninguna página la cite (ALC-025).

## Opciones consideradas
1. **El nombre de la fuente**: la cite-key es el nombre del fichero de `raw/` sin la extensión. La cita apunta a la fuente, y su página de resumen se encuentra por el campo `source`.
2. **El slug de la página de resumen**: `[@clave]` apunta a la página `source`.
3. **Registro aparte**: un fichero de bibliografía del vault (estilo BibTeX) declara las cite-keys y sus metadatos.

## Criterios de evaluación

| Criterio | 1. Nombre de la fuente | 2. Slug del resumen | 3. Registro aparte |
|---|---|---|---|
| Se puede citar antes del ingest | Sí | No | Sí |
| Fuentes de verdad | Una (el fichero) | Una (la página) | Dos (fichero y registro) |
| Encaja con ALC-025 ("ninguna página la cita") | Sí | Con rodeos | Sí |
| Metadatos bibliográficos (autor, año) | En la página `source` | En la página `source` | En el registro |

## Decisión
La **cite-key** de una fuente es su **nombre**: el del fichero de `raw/` sin la extensión. Es única en el vault (VAULT-023). La asigna el sistema al registrar la fuente y **no cambia** mientras exista. Una cita (`[@clave]`), una entrada de `sources` o el campo `source` apuntan a la **fuente**, no a su página de resumen.

## Consecuencias
- **Positivas:** una sola fuente de verdad. Se puede citar una fuente desde que se registra. Las citas tienen la sintaxis de Pandoc, así que el contenido se puede procesar con herramientas estándar.
- **Negativas / costes asumidos:**
  - Los metadatos bibliográficos no tienen un sitio estructurado en v1. Van en el texto de la página `source` o en su `extra`.
  - El nombre del fichero tiene que ser significativo, porque es lo que se escribe al citar (por ejemplo, `ieee-802-1q`).
  - El sistema no permite renombrar una fuente. Si se renombra por edición externa, sus citas quedan rotas.
- **Impacto en otras secciones o issues:** Gitea \#8 (histórico) (registro de fuentes y nombre de las subidas, sustitución de fuentes), Gitea \#11 (histórico) (el ingest cita la fuente por su nombre), Gitea \#13 (histórico) (verificación de citas: que el texto citado esté en la fuente), Gitea \#20 (histórico) (de una cita a la fuente y a su página de resumen).
