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
| 5. App (telas, MSIX) | Esqueleto no CI: compila, abre, salva captura e gera MSIX sem assinatura |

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
| Seção 1 ClientManagerService | 21 | 14 | o resto passa pelo MainViewModel (orquestração) |
| Seção 2 ChatManagerService | 6 | 6 | |
| Seção 28 mão levantada (domínio) | 12 | 12 | E2E na fase 3 |
| Seção 29 mensagem fixada (domínio) | 4 | 4 | E2E na fase 3 |
| ConexoesPorPessoa: navegador | 11 | 11 | |

## Decisões
1. Uma branch só (`port-windows`), PR rascunho, sem merge (pedido do titular para esta tarefa).
2. Ícones pelo código do glifo (`M3Icone.codigos` do Mac), não por ligadura: a fonte recortada não traz as ligaduras e o Mac também usa os códigos.
3. Grafemas contados com `StringInfo` (`Texto.Comprimento`), como `String.count` do Swift (docs/04, 3.19).

## Bloqueios
Nenhum por enquanto.

## O que só o titular pode fazer
(preenchido ao longo do trabalho)
