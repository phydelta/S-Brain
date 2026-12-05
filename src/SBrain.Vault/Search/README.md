# Derivados de búsqueda y lint

El núcleo no aloja el servicio ni ejecuta tareas programadas. El contrato de
integración de los derivados es:

- El servicio conserva un `VaultSearchIndex` por vault. `Update(commit)` lee los
  blobs confirmados de `wiki/`, no el árbol de trabajo. Es incremental salvo si el
  índice no es usable o se reescribe la historia. Un cambio del idioma por defecto
  también invalida las páginas que lo heredan. `Update(commit, rebuild: true)`
  reconstruye a petición y publica el fichero completo de una vez.
- `VaultSearch.Query` recibe el commit que se está sirviendo para cada vault.
  Si algún índice no refleja ese commit, la respuesta es `index-unavailable`,
  sin resultados parciales. El consumidor fija esos commits durante la consulta
  y los incorpora al cursor del transporte. La ruta `.kb/search.db` se comprueba
  contra git antes de escribir; no es la fuente de verdad.
- `DeterministicLint.Run()` evalúa el catálogo determinista sobre clones limpios
  y conserva la última instantánea calculada en un `lint.db` independiente, en
  el directorio de estado fuera de los repositorios. `ReadStatus()` devuelve
  también el último fallo total, si lo hubo. Las comprobaciones imposibles
  producen `check-failed` y conservan sus hallazgos anteriores. El lint no
  modifica contenido ni descarga objetos Git LFS.

La publicación de commits, los disparadores del lint y la adaptación HTTP/MCP y
web se integran en las issues [#15](https://github.com/phydelta/S-Brain/issues/15),
[#16](https://github.com/phydelta/S-Brain/issues/16),
[#17](https://github.com/phydelta/S-Brain/issues/17) y
[#20](https://github.com/phydelta/S-Brain/issues/20). El catálogo semántico,
las excepciones y las estadísticas de búsqueda de v1 corresponden a
[#24](https://github.com/phydelta/S-Brain/issues/24).

## Reproducir las medidas

```powershell
dotnet test SBrain.sln --configuration Release --nologo --filter 'FullyQualifiedName~VaultSearchQualityTests' --logger 'console;verbosity=detailed'
```

Las pruebas miden el recall@10 de 64 consultas clasificadas sobre dos vaults y
el p95 de 200 búsquedas calientes sobre un vault de 5 000 páginas sintéticas.
También comprueban el tiempo de reconstrucción. Las medidas son del núcleo local;
no certifican los objetivos del servicio en las condiciones NFR-002/NFR-003.
