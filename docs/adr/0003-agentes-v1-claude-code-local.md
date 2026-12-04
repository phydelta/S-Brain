# ADR-0003 — Agentes en v1: Claude Code local vía MCP

| Campo | Valor |
|---|---|
| Estado | Aceptada |
| Fecha | 2026-11-08 |
| Decisor | phydelta |
| Issue | Gitea \#1 (histórico), Gitea \#15 (histórico) |
| Sustituye a | — |
| Requisitos derivados | — (se derivarán en Gitea \#15 (histórico)) |

## Contexto
El sistema tiene que poder consumirse desde agentes. Las opciones de conexión van desde un MCP local por stdio hasta conectores remotos (claude.ai, otros LLMs, API REST/OpenAPI). Estos últimos exigen exposición de red y autenticación (OAuth).

## Opciones consideradas
1. **Claude Code local** (MCP por stdio).
2. **Conector remoto para claude.ai/desktop** (MCP por HTTP con OAuth).
3. **Otros agentes/LLMs** (API REST/OpenAPI además de MCP).
4. **Scripts y automatizaciones** (API, webhooks).

## Decisión
En v1 el único cliente agente soportado es **Claude Code ejecutándose en local**, conectado por **MCP**. Las opciones 2–4 quedan **fuera de alcance v1**, pero la arquitectura **no debe impedirlas** más adelante.

## Consecuencias
- El transporte stdio es suficiente para v1. No hacen falta OAuth ni un endpoint MCP público.
- El contrato de herramientas MCP conviene diseñarlo sobre una capa (API o núcleo) reutilizable por futuros conectores (Gitea \#24 (histórico)).
- "Dónde corre el MCP" (borrador §12) queda resuelto en parte: en la máquina del usuario, junto a Claude Code.
