---
type: diagram
title: Modelo de datos del huerto
summary: Diagrama entidad-relación de bancales, siembras, cultivos y cosechas para llevar el huerto en una base de datos.
engine: mermaid
based_on: [clases-del-huerto]
sources: [cosechas-de-ejemplo]
tags: [diagrama, datos]
---

# Modelo de datos del huerto

Traducción a tablas del modelo de [[clases-del-huerto]]. Cada siembra une un bancal con un cultivo y genera cosechas, como las del conjunto de ejemplo [@cosechas-de-ejemplo]. Vuelve a la [[huerto-urbano]].

```mermaid
erDiagram
  accTitle: Modelo de datos del huerto
  accDescr: Un bancal tiene muchas siembras, cada siembra es de un cultivo y produce muchas cosechas.
  BANCAL ||--o{ SIEMBRA : tiene
  CULTIVO ||--o{ SIEMBRA : "se siembra en"
  SIEMBRA ||--o{ COSECHA : produce
  BANCAL {
    int id PK
    string nombre
    float superficie_m2
  }
  CULTIVO {
    int id PK
    string especie
  }
  SIEMBRA {
    int id PK
    date fecha
  }
  COSECHA {
    int id PK
    float kilos
    string mes
  }
```
