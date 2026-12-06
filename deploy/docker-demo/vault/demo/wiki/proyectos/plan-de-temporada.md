---
type: diagram
title: Plan de temporada
summary: Diagrama de Gantt con las fases de la temporada de cultivo del bancal comunitario.
engine: mermaid
based_on: [calendario-de-siembra]
tags: [diagrama, planificacion]
---

# Plan de temporada

El diagrama de Gantt muestra cuándo se prepara la tierra, se siembra, se trasplanta y se cosecha en la temporada de ejemplo. Parte del [[calendario-de-siembra]] y afecta al [[bancal-comunitario]].

```mermaid
gantt
  accTitle: Plan de la temporada del bancal
  accDescr: Preparación del suelo en marzo, semilleros hasta abril, trasplante en mayo y cosecha de julio a octubre.
  dateFormat YYYY-MM-DD
  title Temporada del bancal
  section Preparación
  Preparar la tierra :a1, 2026-03-01, 15d
  Extender compost :after a1, 7d
  section Siembra
  Semilleros :2026-03-10, 40d
  Trasplante :milestone, 2026-05-15, 0d
  section Cosecha
  Lechuga :2026-05-01, 45d
  Tomate :2026-07-01, 120d
```
