# Progresso do port para Windows

Atualizado a cada commit da branch `port-windows`. Se a sessão cair, a próxima continua daqui.
Plano em `docs/port-windows.md`; regras em `windows/CLAUDE.md`.

## Como retomar
```bash
CLAUDE_CODE_REMOTE=true bash windows/scripts/preparar-nuvem.sh   # instala o .NET 8 se faltar
export PATH=$HOME/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
cd windows && dotnet test tests/AulaCast.Core.Tests
```
O app WinUI (`windows/src/AulaCast.App`) só compila no Windows: conferir pelo CI (`.github/workflows/windows.yml`).

## Fases
| Fase | Estado |
| :--- | :--- |
| 0. Base | Pronta (antes desta branch) |
| 1. Contrato | Pronta (PR #3 e #4) |
| 2. Núcleo | Em andamento |
| 3. Servidor | A fazer |
| 4. Vídeo e rede no Windows | A fazer |
| 5. App (telas, MSIX) | A fazer |

## Paridade com o Mac
| Item | Núcleo | Windows | Observação |
| :--- | :--- | :--- | :--- |
| Transmissão: monitor ou janela, troca ao vivo | | | |
| Apps ocultos | | | |
| Qualidade (resolução, fps) e pausa | | | |
| Sala de espera | | | |
| Participantes com perfil | | | |
| Lista de presença em CSV | | | |
| Chat, mensagem fixada, chat visível | | | |
| Mão levantada | | | |
| Enquete | | | |
| Arquivos nos dois sentidos | | | |
| 21 com painel do anfitrião | | | |
| Métricas | | | |
| Permissões e avisos | | | |
| Menus enxutos | | | |

## Testes do Swift portados
Seções de `src/tests/aulacast-tests` e quantas verificações já têm equivalente em C#.

| Origem | Verificações no Swift | Portadas | Observação |
| :--- | ---: | ---: | :--- |
| VinteEUm (JogoTests, parte de cartas) | — | 20 | Fase 0 |

## Decisões
1. Uma branch só (`port-windows`), PR rascunho, sem merge (pedido do titular para esta tarefa).

## Bloqueios
Nenhum por enquanto.

## O que só o titular pode fazer
(preenchido ao longo do trabalho)
