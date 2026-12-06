---
type: concept
title: Compostaje
summary: Transformación de restos orgánicos en abono mediante capas de material verde y seco, riego y volteo.
sources: [diario-del-bancal]
based_on: [flujo-del-compostaje]
tags: [tecnica, suelo, abono]
---

# Compostaje

El **compostaje** convierte restos de cocina y de poda en un abono oscuro y suelto. El proceso completo se ve en [[flujo-del-compostaje]].

## Materiales

| Tipo | Ejemplos | Aporta |
|---|---|---|
| Verde | Restos de verdura, posos de café | Nitrógeno |
| Seco | Hojas secas, cartón sin tinta | Carbono |

## Capas y volteo

Se alternan capas finas de material verde y seco, se humedece como una esponja escurrida y se voltea cada dos semanas. Un cálculo sencillo de la mezcla:

```python
def proporcion_seco_verde(kilos_verde: float) -> float:
    """Devuelve los kilos de material seco recomendados."""
    return kilos_verde * 2

print(proporcion_seco_verde(3))  # 6.0
```

En el diario se extiende una capa de unos cinco centímetros de compost maduro en marzo [@diario-del-bancal].

## Usos

- Abonado de fondo antes de plantar.
- Acolchado ligero alrededor de las plantas.

Vuelve a la [[huerto-urbano]]; el compost es clave en la [[rotacion-de-cultivos]].
