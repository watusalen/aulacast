# ADR-010: Sala de espera (servidor e nome na rede sobem com o app)

- **Status:** Proposto (implementado na branch `integracao-teste`, **ainda não testado em rede real**)
- **Relaciona:** ADR-002 (`aulacast.local:8080`), ADR-005 (tempo do participante), ADR-006 (métricas), ADR-007 (sandbox), RF-05

## Contexto
O servidor HTTP/WebSocket, o anúncio Bonjour e o nome mDNS só subiam em `startStream()`, depois da captura, e `stopStream()` os derrubava. Os participantes só conseguiam abrir o endereço depois que o anfitrião já estava transmitindo, e cada transmissão desconectava a turma. Pedido do usuário: o nome tem que existir assim que o app abre, para a turma entrar e esperar com uma mensagem.

## Decisão
- `MainViewModel.abrirSala()` (idempotente) sobe servidor, Bonjour e mDNS; é chamada uma vez pela tela principal ao abrir (`.task`) e de novo por `startStream()` se a sala não está de pé. Nova flag `isRoomOpen` ("servidor no ar"); `isSessionOpen` continua significando "há uma transmissão iniciada e não encerrada" (inclui captura caída).
- Estado novo `idle` no campo `stream` do `CONNECTED` (inicial e após `start()`/`reset()` do servidor). A página mostra "Aguardando o anfitrião", não pede vídeo, e as métricas (só com `live`) não correm. `STREAM_STARTED` troca para o vídeo; `STREAM_ENDED` continua mostrando "Transmissão encerrada".
- `startStream()` mantém permissão e captura; não reinicia o servidor. `ledger.reset()` mantém quem está conectado e zera os tempos, que só correm depois de o acúmulo ligar (início da transmissão). o histórico de "X de Y baixaram" é refeito por `reiniciarHistoricoMantendoConectados()`, a partir de quem está conectado e identificado, para "X de Y baixaram" incluir quem esperou.
- `stopStream()` não para mais servidor, Bonjour nem mDNS: manda `STREAM_ENDED`, e `NetworkServerProtocol.encerrarTransmissao()` faz o que era por transmissão no antigo `stop()` (fecha o arquivo de métricas com os tempos, zera o quadro e as conexões de vídeo) sem desconectar os WebSockets. A lista de presença só é gravada se houve transmissão.
- Falha de porta ou queda do servidor (antes ou durante a transmissão) fecha a sala, mostra o recado em `streamErrorMessage` e **tenta reabri-la sozinho** (5 s, 10 s, 30 s e depois a cada 30 s) enquanto não houver transmissão; "Iniciar transmissão" também tenta. A reabertura para ao abrir, ao fechar a sala de propósito (`fecharSala()`) e fica em espera durante uma transmissão. IP muda enquanto a sala está aberta: nome refeito (guarda trocada de `isSessionOpen` para `isRoomOpen`).
- Painel: chip "Sala aberta" quando há sala e nenhuma transmissão.

## Consequências
- O aviso de Rede Local do macOS passa a aparecer na abertura do app (checklist da App Store atualizado).
- O servidor e o mDNS ficam no ar o tempo todo em que o app está aberto, mesmo sem transmissão: porta 8080 e UDP 5353 expostas na rede enquanto o app roda. A proteção contra o sono só vale durante a transmissão: com o Mac ocioso na sala de espera ele pode dormir e derrubar os participantes.
- Parar a transmissão fica mais rápido (sem derrubar servidor) e os participantes não precisam recarregar a página.
- Arquivo de métricas: um por transmissão e, na sala de espera, um por trecho **criado só no primeiro evento de um participante** (nada de arquivo vazio a cada abertura do app). Eventos do sistema sem participante na espera (por exemplo, o nome mDNS confirmado) não entram no arquivo, porque ainda não há arquivo. O nome ganhou milissegundos (e contador, se repetir) para uma transmissão curta não sobrescrever o arquivo anterior. O arquivo da espera que estiver aberto só é fechado (com o `fim`) ao começar a transmissão ou ao encerrá-la; fechar o app não o fecha (sem `fim`).
- Quem fica conectado de uma transmissão para a seguinte "entra" no início da nova no CSV (a hora real da conexão fica no perfil); o `ledger` é zerado antes de fechar o arquivo da espera.
- O fps escolhido vale na sala de espera e ao vivo: o encoder H.264 atualiza taxa e fps da sessão existente, sem recriá-la. Não verificado no VideoToolbox real.
- **Mac dormindo na espera:** sem a proteção contra o sono, o Mac pode dormir com a sala aberta; as conexões caem e, ao acordar, o servidor pode ter caído (a reabertura automática cobre só falha do listener) e os participantes reconectam sozinhos pela página.
- Ao sair do app nada é parado explicitamente: o fim do processo libera os sockets e o registro mDNS.
- **Não verificado:** rede real, mDNS real, aviso de Rede Local, Mac dormindo na espera.

## Alternativas
- Abrir a sala só quando o anfitrião clicar em "Abrir sala" antes de transmitir: mais um passo para o anfitrião e não atende "ao abrir o app".
- Parar o servidor ao encerrar, como antes: derruba a turma a cada transmissão e fecha o endereço entre aulas.
