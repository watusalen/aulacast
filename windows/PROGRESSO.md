# Progresso do port para Windows

Atualizado a cada commit da branch `port-windows`. Se a sessão cair, a próxima continua daqui.
Plano em `docs/port-windows.md`; regras em `windows/CLAUDE.md`.

## Como retomar
```bash
CLAUDE_CODE_REMOTE=true bash windows/scripts/preparar-nuvem.sh   # instala o .NET 8 se faltar
export PATH=$HOME/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
cd windows && dotnet test tests/AulaCast.Core.Tests
```
O app WinUI (`windows/src/AulaCast.App`) não tem `.xaml` (telas em código, decisão 19), então o C# dele também compila no
Linux (o pacote e o PRI só no Windows, pelo CI):
```bash
pip install fonttools && python3 windows/scripts/gerar-fontes.py src/web-assets/fonts windows/src/AulaCast.App/obj/fontes
cd windows/src/AulaCast.App && dotnet build -p:Platform=x64 -p:RuntimeIdentifier=win-x64 -p:WindowsPackageType=None \
  -p:AppxGeneratePriEnabled=false -p:WindowsAppSDKSelfContained=false
```

## Fases
| Fase | Estado |
| :--- | :--- |
| 0. Base | Pronta (antes desta branch) |
| 1. Contrato | Pronta (PR #3 e #4) |
| 2. Núcleo | Pronto: modelos, gerenciadores e a orquestração (`MainViewModel` em `Orquestracao/`, com contratos para captura, codificadores, mDNS, atividade e permissão) |
| 3. Servidor | Pronto no núcleo: HTTP/WebSocket sobre sockets, página, vídeo MJPEG e fMP4, arquivos nos dois sentidos, métricas da sessão; testes de ponta a ponta com `ClientWebSocket` e `HttpClient` |
| 4. Vídeo e rede no Windows | Pronta em `AulaCast.Plataforma` (captura, H.264 do Media Foundation, JPEG, miniaturas, sono, Wi-Fi) e no núcleo (mDNS, codificador H.264, imagem). Provada no CI pela sonda (`windows/tools/AulaCast.Sonda`): captura real do monitor, MP4 e JPEG salvos como artefato `sonda` |
| 5. App (telas, MSIX) | Pronta: janela principal (palco, barra, painel), Escolher tela, Chat, Ferramentas, Participantes, perfil, Arquivos (meus e recebidos), Configurações, aviso (snackbar), Qualidade, Sobre e menu da janela prontos, com captura no CI (`--capturas`). Enquetes (início, formulário, detalhe, quem votou) e Vinte-e-um prontos |

## Paridade com o Mac
| Item | Núcleo | Windows | Observação |
| :--- | :--- | :--- | :--- |
| Transmissão: monitor ou janela, troca ao vivo | Contratos e regiões | `CapturaDeTelaService` (Windows.Graphics.Capture), vigia de 700 ms, janela fechada | Sonda: 5 quadros reais no CI |
| Apps ocultos | Lista persistida (`HiddenAppsStore`, JSON em `%LOCALAPPDATA%`) e regiões a tapar | Parte visível vira preto; o AulaCast sai pela afinidade de exibição; no Escolher tela, o cartão do app oculto esmaece com o olho riscado e o botão direito alterna | Decisões 12 e 14; captura 22 |
| Qualidade (resolução, fps) e pausa | Pausa e fps ao vivo prontos | Tamanho de saída e fps na captura; taxa ao vivo no Media Foundation | Capturas 08 (qualidade) e 05 (pausada); testes do MainViewModel (pausa, fps ao vivo) |
| Sala de espera | Pronta (abre ao abrir o app, reabre sozinha) | O app abre a sala ao iniciar; chip "Sala aberta" e endereço na barra | Captura 01 |
| Participantes com perfil | Pronto (lista por pessoa, perfil por nome) | `PainelParticipantes` e `PerfilDoParticipante` (onda, linha do tempo dos nomes) | Capturas 10 e 11 |
| Lista de presença em CSV | Pronta (uma por transmissão, aviso em fila) | `Snackbar` (clique mostra no Explorador) | Captura 16 |
| Chat, mensagem fixada, chat visível | Pronto | `PainelChat` | Captura 04 |
| Mão levantada | Pronta | Na lista e no contador de Ferramentas | Captura 10 |
| Enquete | Pronta (CSV ao parar) | `PainelEnquetes`; confirmação e "Quem votou" em `ContentDialog` com as cores do M3 | Capturas 17 a 19 |
| Arquivos nos dois sentidos | Prontos (compartilhar, downloads, recebidos) | `PainelArquivos` (arrastar e soltar, seletor, Salvar em…) e `PainelConfiguracoes` | Capturas 13 a 15 |
| 21 com painel do anfitrião | Pronto (espera e pausa) | `PainelJogo` (mesas em carrossel, fila, ranking) | Captura 20; testes do JogoManagerService (espera e pausa) e a rodada de ponta a ponta (`AppE2ETests`) |
| Métricas | Pronto (arquivo da sessão, eventos de config, chat, mdns, rede) | Modelo do PC (BIOS) e Wi-Fi (`netsh`) | Decisão 17; testes MetricsRich, METRICS e logger (67) e a sessão gravada nos testes de ponta a ponta |
| Permissões e avisos | Fluxo pronto (recados do Mac; texto do Windows para as Configurações) | Faixa de aviso no palco (erro e permissão); a captura não pede permissão no Windows (`PermissaoConcedida`) | Capturas 06 (erro) e 21 (captura bloqueada); decisão 24 |
| Menus enxutos | Não se aplica (só a tela) | Sem barra de menus: "Sobre o AulaCast" e "Mostrar pasta de dados no Explorador" no menu da janela (Alt+Espaço); Ctrl+Shift+D, Ctrl+W e Ctrl+Alt+I | Decisão 21; captura 09 (Sobre) |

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
| Seção 18 endereço para os participantes | 8 | 8 | mais 2 casos do Windows (Wi-Fi e cabo pelo tipo) |
| Seções 23 e 25 arquivos e downloads | 16 | 16 | |
| RecebimentoTests | 19 | 19 | mais o envio de ponta a ponta |
| MainViewModel: seções 1, 10, 13, 20, 21, 23, 25-29, SalaDeEspera, PermissaoDeTela, PerfilChamada (VM), Enquete (VM), Recebidos (VM) | ~150 | ~150 | dublês iguais aos do `TestDoubles.swift`; esperas trocadas por `await` |
| OcultacaoDoApp: armazenamento | 4 | 4 | a exclusão da captura é tapar (decisão 12), com testes próprios |
| Codificador H.264 (comportamento do `H264FrameEncoder`) | — | 11 | motor falso; o real é provado pela sonda do CI |
| Captura: regiões, nome da fonte, colunas, encaixe; Wi-Fi do `netsh` | — | 17 | novos, do Windows |
| App de ponta a ponta (`AppE2ETests`) | — | 1 | `MainViewModel` real sobre o servidor real: IDENTIFY, chat, enquete, rodada de 21 com dois participantes, envio e download |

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
8. Endereço para os participantes no Windows: as interfaces vêm do `NetworkInterface`, o Wi-Fi é o tipo `Wireless80211` (o papel
   do CoreWLAN) e o cabo (`Ethernet`) vem antes de outros adaptadores; adaptadores virtuais (Hyper-V, VirtualBox, VMware)
   ficam de fora como os túneis do Mac.
9. `MainViewModel` no núcleo, com contratos (`ICapturaDeTela`, `ICodificadorH264`, `INomeNaRede`...). `StartStream`/`StopStream`
   devolvem `Task` (o Mac usa `Task {}` dentro): o app não espera, os testes esperam e dispensam os `sleep`. Na queda do servidor
   a sala fecha antes de a parada correr, para o mesmo efeito do Mac (sem `STREAM_ENDED` sem sala).
10. Permissão de captura: o Windows 10 2004+ e o 11 não pedem permissão a um app desktop; `PermissaoConcedida` é o padrão e o
    texto de recusa aponta para Configurações > Privacidade e segurança > Captura de tela.
11. Apps ocultos guardam o caminho do executável no campo `bundleID` (mesmo JSON do Mac), em `%LOCALAPPDATA%\AulaCast\apps-ocultos.json`.
12. Apps ocultos: o Windows.Graphics.Capture não tira da captura a janela de outro app (o ScreenCaptureKit tira). A parte
    visível das janelas dos apps ocultos vira preto na imagem do monitor, refeita a cada 250 ms (`Regioes.VisiveisDasOcultas`).
13. Janela transmitida que muda de tamanho: a saída fica do mesmo tamanho e a imagem é encaixada com faixas pretas
    (`Imagem.Encaixar`), como o ScreenCaptureKit faz; o codificador não troca de tamanho no meio da sessão.
14. O próprio AulaCast sai da captura por `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`, que exige Windows 10 2004
    ou mais novo; no 1903 a 1909 a janela do AulaCast aparece na captura do monitor. Quando a fonte é a janela do próprio
    AulaCast, a afinidade é tirada (senão os participantes veriam preto).
15. H.264: só MFT síncrono (o de software da Microsoft); os de hardware são assíncronos e ficam de fora. A lógica (2 quadros
    em voo, quadro-chave para quem entra com reenvio do último quadro em 60 ms, tempo crescente, fps ao vivo) está no núcleo
    (`CodificadorH264`), testada com um motor falso; o motor do Windows é `MotorMediaFoundation`.
16. A janela fechada (evento `Closed` do item) encerra a captura com o motivo do Mac ("A janela “X” foi fechada..."); minimizada,
    a vigia avisa "sumiu" e "disponível de novo", como no Mac.
17. Wi-Fi para as métricas: lido de `netsh wlan show interfaces` (chaves em inglês e português). O Windows não informa o
    ruído, então `ruido` é 0; sem `Rssi`, ele vem do sinal em % (`% / 2 - 100`).

18. Firewall: o MSIX declara regras de entrada (TCP 80 e 8080, UDP 5353) para todos os perfis de rede; o Wi-Fi de uma sala
    costuma ser "público" no Windows. O exe solto (sem pacote) recebe a pergunta normal do Firewall na primeira vez.
19. Telas em C#, sem arquivos `.xaml`: o compilador de XAML só roda no Windows, e assim tudo compila no Linux. O `App`
    liga à mão o provedor de metadados dos controles (`IXamlMetadataProvider`), e o `Main` é o nosso (`Programa.cs`).
20. Fontes: o XAML não escolhe eixos de fonte variável, e o Mac usa peso, tamanho óptico e preenchimento (ícone cheio no
    estado ativo). O build gera instâncias estáticas das fontes de `src/web-assets/fonts` (`windows/scripts/gerar-fontes.py`,
    fontTools) em `obj/fontes`: texto 400/500/600 e ícones vazados e cheios. Nada é copiado para o repositório.
21. Menus: o Windows não tem a barra de menus do Mac. Os itens do menu do app ("Sobre o AulaCast" e "Mostrar pasta de
    dados") vão para o menu da janela (Alt+Espaço), e os atalhos do Mac viram Ctrl+Shift+D, Ctrl+W e Ctrl+Alt+I (abre e
    fecha o painel, o ⌥⌘I).
22. Capturas do CI (`AulaCast.exe --capturas <pasta>`): o `MainViewModel` é o de verdade, com servidor e captura de exemplo
    (`Demo.cs`); cada cena é montada pelas mesmas entradas do servidor e desenhada em 1280×800. Não há capturas do Mac no
    repositório: a comparação é com o código SwiftUI (layout, textos, tokens).
23. Diálogos: o `.alert` e a `.sheet` do Mac são nativos; no Windows viram `ContentDialog` com fundo, cantos e cores
    do M3. As cartas do 21 usam a fonte do sistema (Segoe UI), como o Mac usa a dele (SF).

24. Permissão de tela: o Windows não tem o pedido de "Gravação de tela" do macOS; `Windows.Graphics.Capture` funciona
    sem consentimento para o próprio app. O app usa `PermissaoConcedida`, e a faixa de permissão só aparece se a captura
    falhar com o recado de acesso negado (ex.: política da empresa). A faixa de erro é a mesma do Mac.

25. Posse das amostras do H.264: o `ProcessOutput` do Vortice devolve a amostra num objeto C# novo, mesmo quando ela é a
    que o app passou. Comparar por referência liberava a mesma amostra duas vezes, e o app caía uns 30 s depois de
    iniciar a transmissão (achado no primeiro teste num PC real). A comparação é pelo ponteiro nativo, e a sonda ganhou
    a resistência (900 quadros), que derrubava o processo antes da correção.
26. Animações do M3 (as molas de `M3.Mola`): o véu de hover e clique e o encolher usam as transições do WinUI
    (opacidade e escala). Como as telas são remontadas a cada mudança, botão selecionado, interruptor e contador
    lembram o estado anterior pela chave (`Animacao.Trocar`) e animam a partir dele ao nascer de novo. As
    durações seguem o tempo de assentar da mola (~1,6× a resposta). Com "Efeitos de animação" desligado no
    Windows, nada anima.

## Bloqueios
Nenhum item da paridade ficou impossível no Windows. O que não dá para provar no CI (sem rede Wi-Fi, sem segundo monitor,
sem pessoa olhando) está na lista abaixo.

## O que só o titular pode fazer
- **Conta da Microsoft Store:** registrar o app no Partner Center e trocar o `Publisher` do `Package.appxmanifest`
  (hoje `CN=AulaCast`, provisório) e o nome reservado pelos da conta.
- **Assinatura:** o MSIX do CI não tem assinatura de loja. Para instalar fora da loja, assinar com um certificado próprio
  (fora do repositório, por variável de ambiente ou no cofre do CI); para a loja, a Microsoft assina no envio.
- **Teste numa máquina Windows real (10 e 11):**
  - transmitir para celulares na mesma rede Wi-Fi, por `aulacast.local` e pelo IP;
  - aceitar o aviso do Firewall do Windows na primeira abertura (porta 80, reserva na 8080);
  - dois monitores, troca de tela ao vivo, janela fechada no meio da transmissão, apps ocultos;
  - codificador de hardware (Intel, AMD, NVIDIA) e a reserva em MJPEG;
  - arquivos nos dois sentidos, lista de presença e métricas em `Documentos\AulaCast`;
  - teclado, foco e leitor de tela (Narrador) nos componentes M3;
  - comparar lado a lado com o Mac (as capturas do CI são a primeira conferência).
- **Revisar e fazer o merge do PR** (esta tarefa não faz merge).
