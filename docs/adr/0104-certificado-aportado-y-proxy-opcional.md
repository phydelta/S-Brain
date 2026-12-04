# ADR-0104 — El certificado TLS lo aporta el propietario y se recarga sin reiniciar; un proxy inverso es opcional

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-10 |
| Decisor | phydelta |
| Issue | Gitea \#22 (histórico) |
| Sustituye a | — |
| Requisitos derivados | DEP-029 a DEP-032 |

## Contexto
El servicio sirve la web y la API por HTTPS con el certificado que aporte la instalación (SEC-002, ADR-0073); HTTP plano solo con autorización expresa (SEC-003). El proceso MCP verifica el certificado y el nombre del servidor, y puede confiar en una CA indicada en su configuración (SEC-004). El servicio solo acepta peticiones de las redes permitidas (SEC-001), lo que obliga a conocer la dirección real del cliente aunque haya un proxy delante. El acceso es solo por LAN o VPN (ADR-0004): no hay validación HTTP-01 de una CA pública.

## Opciones consideradas
1. **Certificado aportado por el propietario**, en el directorio de secretos, de una CA interna o de una CA pública obtenido fuera del sistema (por ejemplo, con DNS-01); el servicio lo recarga al cambiar. Un proxy inverso que termine TLS es opcional, con HTTP autorizado y proxies de confianza declarados.
2. **Autofirmado automático**: si no hay certificado, el servicio lo genera al primer arranque.
3. **Proxy inverso obligatorio** que termina TLS; el servicio solo sirve HTTP dentro de la red de Docker.

## Criterios de evaluación

| Criterio | 1. Aportado | 2. Autofirmado | 3. Proxy obligatorio |
|---|---|---|---|
| Coherencia con SEC-002 y SEC-003 | Total | Cambia «sin certificado no arranca» | Obliga a autorizar HTTP siempre |
| Piezas extra | Ninguna (proxy opcional) | Ninguna | Un proxy |
| Confianza en los navegadores y en el proceso MCP | La de la CA elegida | Hay que instalar el certificado en cada equipo | La del proxy |
| Renovación | Sustituir el fichero, sin reinicio | Nunca caduca o caduca sin aviso | La del proxy |

## Decisión
Se adopta la **opción 1**. El certificado (con su cadena) y su clave privada son dos ficheros del directorio de secretos con nombres fijos. El servicio los vuelve a leer cuando cambian, sin reiniciar, y avisa en la web 30 días antes de que el certificado caduque. Si un proxy inverso termina TLS, la instalación autoriza HTTP (SEC-003) y declara las direcciones de los proxies de confianza; solo de ellos se aceptan las cabeceras con la dirección real del cliente.

## Consecuencias
- **Positivas:** no se cambia ninguna decisión de §10; la renovación no corta el servicio.
- **Negativas / costes asumidos:** el propietario tiene que conseguir y renovar el certificado por su cuenta. La documentación da un ejemplo con una CA interna.
- **Impacto en otras secciones o issues:** SEC-001 (dirección real tras un proxy), SEC-029 (el certificado también se rota sin reiniciar), UI-003 (aviso de caducidad).
