---
type: concept
title: Riego por goteo
summary: Sistema que reparte el agua gota a gota junto a la raíz con un programador, para ahorrar agua y evitar mojar las hojas.
sources: [ficha-siembra-tomate, diario-del-bancal]
tags: [tecnica, agua]
---

# Riego por goteo

El **riego por goteo** lleva el agua directamente a la base de cada planta. Reduce el consumo y evita enfermedades de la hoja.

## Ventajas

- Ahorra agua frente al riego a manto.
- Se automatiza con un programador.
- Mantiene la humedad estable.

## Configuración de ejemplo

Un programa sencillo para el verano, como el que usa el [[tomate]] (tres litros por planta cada dos días [@ficha-siembra-tomate]):

```yaml
programa: verano
riego:
  - dias: [lunes, miercoles, viernes]
    hora: "07:30"
    minutos: 10
```

Y un comando de comprobación imaginario:

```bash
huerto riego --programa verano --simular
```

## En el bancal

En el diario consta que se instala el goteo en mayo [@diario-del-bancal; @ficha-siembra-tomate, p. 1]. El orden de las llamadas entre sensor, programador y válvula está en [[secuencia-de-riego]].

Vuelve a la [[huerto-urbano]].
