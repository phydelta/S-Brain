---
type: diagram
title: Flujo del compostaje
summary: Diagrama de flujo del compostaje doméstico, desde los restos hasta el compost maduro.
engine: mermaid
based_on: [compostaje]
tags: [diagrama, abono]
---

# Flujo del compostaje

El diagrama resume el compostaje doméstico: se mezclan restos verdes y secos, se comprueba que la mezcla sea equilibrada y se riega y voltea hasta que el material huele a bosque. Los detalles están en [[compostaje]] y el contexto general en [[huerto-urbano]].

```mermaid
flowchart TD
  accTitle: Flujo del compostaje doméstico
  accDescr: Los restos verdes y secos se mezclan; si la mezcla es equilibrada se montan capas, se riega y se voltea hasta obtener compost maduro.
  A[Restos verdes] --> C{"¿Mezcla equilibrada?"}
  B[Restos secos] --> C
  C -->|No| D[Ajustar proporción]
  D --> C
  C -->|Sí| E[Montar capas]
  E --> F[Regar y voltear]
  F --> G{"¿Huele a bosque?"}
  G -->|No| F
  G -->|Sí| H[Compost maduro]
```
