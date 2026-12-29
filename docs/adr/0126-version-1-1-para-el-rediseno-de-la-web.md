# ADR-0126 — El roadmap añade la versión v1.1, con el rediseño de la web

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-12-29 |
| Decisor | phydelta |
| Issue | #96 |
| Sustituye a | ADR-0114, solo en el número de versiones comprometidas |
| Requisitos derivados | ALC-045, ALC-057, ALC-058 |

## Contexto

ADR-0114 fija dos versiones comprometidas, v0 y v1, y deja lo demás como `Futuro` hasta que una issue y una PR le asignen versión (ALC-054). Los requisitos del rediseño de la web (ADR-0124, ADR-0125) se aprobaron como `Futuro` para no cambiar lo exigido a la 1.0.0. El propietario ha decidido que entren en la siguiente versión.

## Opciones consideradas

1. **Versión v1.1** con el rediseño y nada más.
2. **Versión v1.1** con el rediseño y el contenido nuevo explorado en #96 (vídeo, audio, guías y diagramas de red).
3. **Mantener `Futuro`** e implementar sin versión comprometida.

## Criterios de evaluación

| Criterio | 1. Solo rediseño | 2. Rediseño y contenido | 3. `Futuro` |
|---|---|---|---|
| Requisitos ya redactados | Sí | No: quedan cinco decisiones abiertas | Sí |
| Aceptación verificable (ALC-051) | Sí | Sí | No |
| Compatible con v1 | Sí | No: el contenido nuevo cambia requisitos **DEBE** | Sí |

## Decisión

Se adopta la **opción 1**. La versión **v1.1** contiene los 22 requisitos del rediseño y los 2 de esta decisión, e incluye todo v1 salvo UI-003, que sustituyen UI-058 y UI-059. La búsqueda híbrida sigue como `Futuro`. El contenido nuevo tendrá su propia versión cuando se decida.

## Consecuencias

- **Positivas:** la 1.0.0 no cambia y el rediseño tiene escenarios de aceptación propios.
- **Negativas / costes asumidos:** UI-003 convive en el documento con sus sucesores mientras v1 siga en uso.
- **Impacto en otras secciones o issues:** §2.4, §8.3.7, §15 y Anexo B.
