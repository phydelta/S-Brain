# ADR-0006 — Sistema mono-usuario y no-objetivos permanentes

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-08 |
| Decisor | phydelta |
| Issue | Gitea \#2 (histórico) |
| Sustituye a | — |
| Requisitos derivados | ALC-014, ALC-020, ALC-021 |

## Contexto
El borrador (§1) dejaba como no-objetivos "de momento" la colaboración multiusuario en tiempo real y el hosting multiusuario, sin decir hasta cuándo. La issue Gitea \#2 (histórico) pregunta si el sistema es mono-usuario por diseño o si debe contemplar varios humanos con permisos distintos. La respuesta condiciona la autenticación (Gitea \#18 (histórico)), los permisos (Gitea \#16 (histórico)) y la concurrencia (Gitea \#17 (histórico)).

## Opciones consideradas
1. **Mono-usuario**: un único humano, el propietario.
2. **Propietario + lectores**: un humano escribe y otros humanos de la LAN/VPN solo consultan.
3. **Varios humanos con permisos**: usuarios y roles por repositorio o vault.

Sobre el horizonte de los no-objetivos:
- **a. Permanentes**: no forman parte del producto. Cambiarlos requiere un ADR nuevo.
- **b. Fuera de v1**: se excluyen solo de v1 y la arquitectura no debe impedirlos.

## Criterios de evaluación

| Criterio | 1. Mono-usuario | 2. Propietario + lectores | 3. Varios con permisos |
|---|---|---|---|
| Uso real previsto (conocimiento personal) | Se ajusta | Excede | Excede |
| Complejidad (autenticación, roles, auditoría) | Mínima | Media | Alta |
| Conflictos de escritura entre humanos | No existen | No existen | Existen |

## Decisión
S-Brain es un sistema **mono-usuario**: hay un único usuario humano, el propietario. La colaboración en tiempo real, el hosting multiusuario (varios propietarios en una misma instalación) y el soporte de varios usuarios humanos son **no-objetivos permanentes** del producto.

## Consecuencias
- **Positivas:** no hay que modelar usuarios, roles ni permisos por persona. La única concurrencia de escritura es entre el propietario y los agentes, o entre el propietario y él mismo desde fuera del sistema (Gitea \#17 (histórico)).
- **Negativas / costes asumidos:** compartir conocimiento con otras personas queda fuera del sistema. Si algún día se quiere, hará falta un ADR que sustituya a este.
- **Impacto en otras secciones o issues:** Gitea \#16 (histórico) (los permisos son por cliente agente, no por humano), Gitea \#18 (histórico) (la autenticación protege a un único usuario), Gitea \#17 (histórico) (ver ADR-0011).
