# ADR-0117 — Preservar el ámbito al truncar la primera línea de un mensaje de commit

| Campo | Valor |
|---|---|
| Estado | Propuesta |
| Fecha | 2026-12-05 |
| Decisor | phydelta |
| Issue | #15 |
| Sustituye a | — |
| Requisitos derivados | SYNC-037 |

## Contexto
SYNC-037 conserva la forma `<tipo>(<ámbito>): <resumen>` de [ADR-0112](0112-autoria-con-trailers.md) y recorta el resumen para limitar la primera línea a 72 caracteres. Con un ámbito válido de 64 caracteres, algunos tipos de operación no dejan espacio ni para la elipsis.

## Opciones consideradas
1. **Conservar el ámbito** y acortar solo el resumen, con una excepción mínima cuando no quepa la elipsis.
2. **Abreviar el ámbito** para cumplir siempre 72 caracteres y dejar la identidad íntegra solo en los *trailers*.
3. **Rechazar ámbitos largos** para los que no se pueda cumplir el límite.

## Criterios de evaluación

| Criterio | 1. Conservar | 2. Abreviar | 3. Rechazar |
|---|---|---|---|
| Primera línea con el ámbito exacto | Sí | No | Sí, solo para las operaciones admitidas |
| Admite todos los ámbitos válidos | Sí | Sí | No |
| Límite de 72 caracteres | Salvo el mínimo inevitable | Sí | Sí |

## Decisión
Solo se trunca el resumen y se cierra con `…`, sin acortar el ámbito ni los *trailers*. Si el prefijo íntegro más `…` no cabe en 72 caracteres, se conserva exactamente ese mínimo.

## Consecuencias
- **Positivas:** el titular conserva la identidad del vault o repositorio y no se rechazan operaciones válidas por su nombre.
- **Negativas / costes asumidos:** en el caso límite la primera línea supera 72 caracteres por la longitud mínima del prefijo y la elipsis.
- **Impacto en otras secciones o issues:** SYNC-037, ING-035 y QRY-024. No cambia el catálogo ni el cálculo de autoría de ADR-0112.
