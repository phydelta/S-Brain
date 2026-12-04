# ADR-0108 — La sincronización con Gitea se hace por sondeo cada minuto y publicando tras cada commit, sin *webhooks* en v1

| Campo | Valor |
|---|---|
| Estado | Sustituida por ADR-0116 |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#17 (histórico) |
| Sustituye a | — |
| Requisitos derivados | SYNC-008 a SYNC-011 |

## Contexto
El servicio es el único escritor de sus clones (ARQ-005, ARQ-006), así que la sincronización se reduce a servicio ↔ Gitea: publicar lo que confirma el sistema (ALC-035) e incorporar lo que llega al remoto sin pasar por él, sobre todo la edición externa (ALC-012, ALC-034). NFR-012 pide que un cambio del remoto se vea en menos de 5 minutos. El borrador (§13, v4) dejaba para el final una «estrategia definitiva» con *webhooks*. Gitea y el servicio están en la misma LAN (DEP-012), pero el servicio solo escucha por HTTPS con un certificado aportado (DEP-029 a DEP-031) y no es accesible fuera de las redes permitidas (SEC-001).

## Opciones consideradas
1. **Sondeo periódico**: el servicio consulta el remoto cada cierto tiempo (`git fetch`) y publica tras cada commit.
2. ***Webhooks* de Gitea**: Gitea avisa al servicio de cada *push* y el servicio incorpora el cambio al recibir el aviso.
3. **Ambos**: *webhooks* para la latencia y sondeo como respaldo.

## Criterios de evaluación

| Criterio | 1. Sondeo | 2. *Webhooks* | 3. Ambos |
|---|---|---|---|
| Latencia de un cambio externo | Hasta el intervalo (60 s) | Segundos | Segundos |
| Cumple NFR-012 (5 min) | Sí | Sí, si no se pierde ningún aviso | Sí |
| Requisitos de red y de Gitea | Ninguno nuevo | Gitea tiene que alcanzar el servicio y confiar en su certificado; un secreto de *webhook* más | Los de 2 |
| Se recupera de un aviso perdido o de un servicio parado | Sí, en el siguiente sondeo | No, sin otro mecanismo | Sí |
| Coste | Un `fetch` por repositorio y minuto: despreciable con 10 repositorios (NFR-001) | Mínimo | El de 1 |

## Decisión
Se adopta la **opción 1**. El servicio publica cada commit en cuanto lo confirma y sondea cada repositorio cada `sync.interval_seconds` segundos (60 por defecto), además de al arrancar y cuando el propietario lo pide (UI-056). Los *webhooks* quedan fuera de v1.

## Consecuencias
- **Positivas:** ningún requisito nuevo de red ni de Gitea (DEP-051 no cambia). El mismo mecanismo cubre el arranque, los avisos perdidos y los cortes del remoto.
- **Negativas / costes asumidos:** un cambio externo tarda hasta un minuto en verse, en lugar de segundos.
- **Impacto en otras secciones o issues:** NFR-012 (se cumple con margen), DEP-026 (clave `sync.interval_seconds`), DEP-051 (sin *webhooks*). Añadir *webhooks* más adelante sería solo otro disparador del mismo proceso, sin cambiar el resto de §11.
