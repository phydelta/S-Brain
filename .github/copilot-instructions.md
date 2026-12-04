# Instrucciones para Copilot en S-Brain

- Trabaja en castellano y conserva el idioma castellano en documentación, issues, PR, commits y comentarios.
- El repositorio se gobierna en GitHub (`phydelta/S-Brain`). Usa GitHub y `gh` como fuente de verdad.
- Fase actual: análisis documental. No implementes el producto ni configures una factoría multiagente hasta que `docs/especificacion.md` sea 1.0.0 (Aprobado).
- `docs/especificacion.md` prevalece sobre `docs/arquitectura-knowledge-base.md`.
- No alteres silenciosamente decisiones aceptadas: crea un ADR sucesor y actualiza `docs/adr/README.md`.
- Vincula los cambios a una issue cuando proceda. En PR de especificación actualiza la sección, ADR, historial, Anexo A y Anexo B que correspondan.
- Mantén los identificadores normativos y usa **DEBE**, **NO DEBE**, **DEBERÍA**, **NO DEBERÍA** y **PUEDE** según `docs/especificacion.md` §2.
- No abras ni fusiones PR sin petición expresa. El propietario revisa, aprueba y fusiona.
- El repositorio es público: no publiques secretos, tokens, credenciales, datos personales, rutas locales ni contenido sensible de vaults.
- Antes de dar por terminado un cambio documental, busca referencias obsoletas, decisiones contradictorias y requisitos sin trazabilidad.
- Distingue siempre el repositorio de desarrollo en GitHub de los repositorios de contenido que usa el producto; sus decisiones vigentes están en ADR-0116.
- Sigue `docs/flujo-de-colaboracion.md`: una issue activa por agente, dependencias `Blocked by`, Project y estados explícitos, sin automatizaciones externas.
