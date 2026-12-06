---
type: diagram
title: Secuencia de riego automático
summary: Diagrama de secuencia entre programador, sensor, electroválvula y bancal durante un riego automático.
engine: mermaid
based_on: [riego-por-goteo]
tags: [diagrama, agua]
---

# Secuencia de riego automático

Cuando llega la hora programada, el programador consulta el sensor de humedad. Si el suelo está seco abre la electroválvula, deja correr el agua diez minutos y la cierra. La técnica se describe en [[riego-por-goteo]].

```mermaid
sequenceDiagram
  accTitle: Secuencia de un riego automático
  accDescr: El programador consulta al sensor, abre la válvula si la humedad es baja, el agua llega al bancal y después la válvula se cierra.
  autonumber
  participant P as Programador
  participant S as Sensor de humedad
  participant V as Electroválvula
  participant B as Bancal
  P->>S: Consultar humedad
  S-->>P: Humedad baja
  P->>V: Abrir
  V->>B: Agua por goteo
  Note over P,B: Riego de diez minutos
  P->>V: Cerrar
```
