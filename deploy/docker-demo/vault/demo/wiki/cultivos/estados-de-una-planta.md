---
type: diagram
title: Estados de una planta
summary: Diagrama de estados del ciclo de vida de una planta hortícola, del semillero a la cosecha o a la baja.
engine: mermaid
based_on: [tomate, lechuga]
tags: [diagrama, ciclo-de-vida]
---

# Estados de una planta

Una planta pasa por varios estados desde que se siembra. Se puede perder por una plaga o por un riego deficiente, y si llega a la cosecha el ciclo vuelve a empezar con la siguiente siembra. Sirve igual para el [[tomate]] que para la [[lechuga]].

```mermaid
stateDiagram-v2
  accTitle: Ciclo de vida de una planta del huerto
  accDescr: La planta pasa de semilla a plántula, crece, florece y se cosecha; en cualquier fase puede perderse por plaga o falta de agua.
  [*] --> Semilla
  Semilla --> Plantula: germina
  Plantula --> Crecimiento: trasplante
  Crecimiento --> Floracion
  Floracion --> Cosecha
  Cosecha --> [*]
  Plantula --> Perdida: plaga
  Crecimiento --> Perdida: sequia
  Perdida --> [*]
```

Más sobre las plagas en [[pulgon]].
