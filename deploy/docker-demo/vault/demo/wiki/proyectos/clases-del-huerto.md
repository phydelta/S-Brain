---
type: diagram
title: Clases del huerto
summary: Diagrama de clases de un modelo sencillo con bancales, cultivos y tareas del huerto.
engine: mermaid
based_on: [bancal-comunitario]
tags: [diagrama, modelo]
---

# Clases del huerto

Un modelo orientado a objetos mínimo: un bancal contiene varios cultivos y cada cultivo tiene tareas. El [[bancal-comunitario]] sería una instancia de `Bancal`. El mismo dominio se representa como tablas en [[modelo-de-datos-del-huerto]].

```mermaid
classDiagram
  accTitle: Clases del modelo del huerto
  accDescr: Un bancal agrupa cultivos, un cultivo tiene tareas y puede ser una hortaliza de hoja o de fruto.
  class Bancal {
    +String nombre
    +Float superficie
    +plantar(Cultivo cultivo)
  }
  class Cultivo {
    +String especie
    +Date siembra
    +cosechar() Float
  }
  class Tarea {
    +String descripcion
    +Boolean hecha
  }
  class HortalizaDeHoja
  class HortalizaDeFruto
  Bancal "1" o-- "*" Cultivo : contiene
  Cultivo "1" --> "*" Tarea : requiere
  Cultivo <|-- HortalizaDeHoja
  Cultivo <|-- HortalizaDeFruto
```
