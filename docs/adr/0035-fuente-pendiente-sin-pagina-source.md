# ADR-0035 — Una fuente está pendiente de ingerir mientras no tenga página `source`

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-09 |
| Decisor | phydelta |
| Issue | Gitea \#11 (histórico) |
| Sustituye a | — (cambia la definición de ALC-025 y LNK-016, que no venían de un ADR) |
| Requisitos derivados | ING-017, ING-020, ING-023; cambia ALC-025 y LNK-016 |

## Contexto
ALC-025 (Gitea \#2 (histórico)) y LNK-016 (Gitea \#7 (histórico)) definieron «fuente pendiente de ingerir» como la fuente que ninguna página cita, siguiendo el borrador (§2: «¿alguna página de la wiki la referencia?»). La issue Gitea \#11 (histórico) pregunta si basta con eso o si hace falta su página `source`.

Con la definición actual, una cita de pasada basta para sacar una fuente de pendientes. Por ejemplo, una respuesta archivada (FM-016) que cita una fuente recién subida, sin que nadie la haya ingerido. La fuente desaparece de la lista de trabajo pendiente sin que exista su resumen, y el propietario no tiene forma de verlo. FM-017 ya prevé una página `source` por fuente, y el borrador (§5) hablaba de «una página resumen por fuente ingerida».

## Opciones consideradas
1. **Pendiente = sin página `source`**: una fuente deja de estar pendiente cuando existe en su vault una página `source` que la resume. Todo ingest crea o actualiza esa página.
2. **Pendiente = sin ninguna cita** (situación actual): cualquier cita, en cualquier página, la saca de pendientes. La página `source` es recomendable.

## Criterios de evaluación

| Criterio | 1. Sin página `source` | 2. Sin cita |
|---|---|---|
| Refleja si la fuente se ha procesado de verdad | Sí | No: una cita de pasada basta |
| Comprobable de forma determinista | Sí | Sí |
| Exige trabajo en cada ingest | Crear o actualizar la página `source` | Ninguno extra |
| Cambios en requisitos ya aprobados | ALC-025, LNK-016 y notas de FM-017 y VAULT-019 | Ninguno |

## Decisión
Una fuente está **pendiente de ingerir** mientras no exista en su mismo vault una página `source` válida cuyo campo `source` se resuelva a ella. Las citas desde otras páginas no cambian ese estado. Todo ingest deja la fuente con su página `source`.

## Consecuencias
- **Positivas:** la lista de pendientes coincide con el trabajo que falta. Cada fuente ingerida tiene un resumen localizable desde sus citas (LNK-008).
- **Negativas / costes asumidos:**
  - Una fuente citada pero sin resumen sigue pendiente. La lista de pendientes indica qué páginas la citan ya (ING-020), para que se vea el caso.
  - Se cambia el texto de ALC-025 y de LNK-016, y las notas de FM-017 y VAULT-019.
- **Impacto en otras secciones o issues:** §7.1 (ING-017, ING-023), §7.3 (Gitea \#13 (histórico): el lint informa de las pendientes con esta definición), §8.2 (Gitea \#15 (histórico): lista de pendientes), §8.3 (Gitea \#20 (histórico)).
