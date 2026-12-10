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
| 2. Núcleo | Modelos e gerenciadores prontos (participantes, chat, lista de presença, enquetes, 21, métricas); falta a orquestração (MainViewModel) |
| 3. Servidor | Pronto no núcleo: HTTP/WebSocket sobre sockets, página, vídeo MJPEG e fMP4, arquivos nos dois sentidos, métricas da sessão; testes de ponta a ponta com `ClientWebSocket` e `HttpClient` |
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
| Chat, mensagem fixada, chat visível | Servidor pronto | | |
| Mão levantada | Servidor pronto | | |
| Enquete | | | |
| Arquivos nos dois sentidos | Servidor pronto (download e envio) | | |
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
| ConexoesPorPessoa: ledger | 13 | 13 | |
| ListaPorPessoa | 12 | 12 | |
| PerfilChamada: ledger, CSV, escritor | 18 | 18 | parte do MainViewModel e do servidor fica para depois |
| EnqueteTests: validação, votos, fio, CSV, fusão, espaçador | 63 | 63 | servidor e MainViewModel ficam para depois |
| EnquetesRealizadas | 14 | 14 | |
| JogoTests: JogoManagerService | 28 | 28 | mais 2 casos novos (aposta repetida, aposta fora das fichas) |
| MetricsRich: contrato, medida, atribuição, arquivo, blocos | 45 | 45 | sessão gravada pelo servidor fica para os testes de ponta a ponta |
| Seção 32 StreamRates | 11 | 11 | |
| Métricas: METRICS (unidade) e logger | 22 | 22 | parte com WebSocket real fica para os testes de ponta a ponta |
| Seções 7 e 14 frames WebSocket | 23 | 23 | |
| Seções 3, 5 e 6 página (traversal, ícone) | 9 | 12 | mais `%5C` e nome com acento |
| Seções 4, 8, 11, 15, 20, 30 rede e WebSocket real | ~45 | ~45 | com `ClientWebSocket` (cliente independente) e porta 0 |
| Seções 34 e 35 empacotador fMP4 | 14 | 16 | |
| Seção 18 endereço para a turma | 8 | 8 | mais 2 casos do Windows (Wi-Fi e cabo pelo tipo) |
| Seções 23 e 25 arquivos e downloads | 16 | 16 | |
| RecebimentoTests | 19 | 19 | mais o envio de ponta a ponta |

## Decisões
1. Uma branch só (`port-windows`), PR rascunho, sem merge (pedido do titular para esta tarefa).
2. Ícones pelo código do glifo (`M3Icone.codigos` do Mac), não por ligadura: a fonte recortada não traz as ligaduras e o Mac também usa os códigos.
3. Grafemas contados com `StringInfo` (`Texto.Comprimento`), como `String.count` do Swift (docs/04, 3.19).
4. Arquivo de métricas: no `inicio`, o Windows grava `windows` (versão do sistema) e `modeloPC` no lugar de `macOS` e
   `modeloMac`, e a legenda diz "computador" onde o Mac diz "Mac". Gravar `macOS` num PC seria dado falso; os demais campos e
   tipos de linha são idênticos, então a mesma análise serve aos dois. `memMB` é o conjunto de trabalho privado (no Mac,
   `phys_footprint`).
5. Valores do Swift que eram struct (`Enquete`, mesas do 21) viram objetos: a enquete é copiada a cada mudança (a tela nunca vê
   uma pela metade); as mesas são mexidas no lugar, com o mesmo efeito observável.
6. JSON pelo `System.Text.Json` com acentos sem escape (`Json.Texto`), como o `JSONSerialization` do Mac.
7. **Servidor sobre `Socket`, não Kestrel** (o plano dizia Kestrel). O servidor do Mac é HTTP/1.1 escrito à mão sobre TCP,
   e o contrato é o que ele manda byte a byte: com Kestrel seria preciso desligar o cabeçalho `Date`, o `chunked`, as
   respostas 400/431 próprias e os códigos de fechamento do WebSocket dele. Em `System.Net.Sockets` tudo fica no núcleo
   (`net8.0`), testável no Linux, e os testes do Swift portam direto. Cada conexão tem um laço único de envio (o
   `NWConnection` também serializa), o fechamento é `Shutdown(Send)` antes de `Close` (sem RST no 403/413 do envio), o IP
   do participante vem sem `::ffff:` nem zona, e no Windows os sockets são exclusivos (`ExclusiveAddressUse`), porque lá
   o `SO_REUSEADDR` deixa abrir a porta por cima de outro app. "Acesso negado" (a 80 tomada pelo HTTP.sys) conta como
   porta ocupada.
8. Endereço para a turma no Windows: as interfaces vêm do `NetworkInterface`, o Wi-Fi é o tipo `Wireless80211` (o papel
   do CoreWLAN) e o cabo (`Ethernet`) vem antes de outros adaptadores; adaptadores virtuais (Hyper-V, VirtualBox, VMware)
   ficam de fora como os túneis do Mac.

## Bloqueios
Nenhum por enquanto.

## O que só o titular pode fazer
(preenchido ao longo do trabalho)
