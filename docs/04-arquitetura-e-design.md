# Documento de Arquitetura & Design de Software
## Projeto: AulaCast - Transmissão de Tela em Rede Local (IFPI)

---

### 1. Visão Geral da Arquitetura de Software

O **AulaCast** segue uma arquitetura baseada em **Host Nativo (macOS)** e **Clientes Leves (Web)** conectados por uma rede de área local (LAN). O servidor embarcado utiliza a API moderna de redes da Apple (`Network.framework`) para servir conteúdo estático (HTML/CSS/JS) e gerenciar conexões bidirecionais persistentes via **WebSockets**.

```mermaid
flowchart TB
    subgraph Host["Host macOS (App do Anfitrião)"]
        UI["SwiftUI Dashboard"]
        SCK["ScreenCaptureKit Engine"]
        ENC["MJPEGFrameEncoder (CoreImage + GPU)"]
        NET["Network.framework (HTTP & WebSocket Server)"]
        MDNS["Bonjour / mDNS Advertiser"]

        UI --> SCK
        SCK --> ENC
        ENC --> NET
        UI <--> NET
        NET <--> MDNS
    end

    subgraph LAN["Rede Local LAN (Wi-Fi / Ethernet IFPI)"]
        WS1["Cliente Web 1 (Linux Lab IFPI)"]
        WS2["Cliente Web 2 (Windows / macOS)"]
    end

    NET <--> WS1
    NET <--> WS2
```

---

### 2. Componentes Principais do App macOS (Swift)

#### 2.1. `ScreenCaptureService` (`ScreenCaptureKit`)
- **Responsabilidade:** Capturar o conteúdo dos monitores ou janelas selecionadas com alta taxa de quadros e baixo overhead de memória.
- **Implementação:** Utiliza `SCStream` e `SCStreamOutput`. Envia amostras de vídeo (`CMSampleBuffer`) para o codificador.
- **Parâmetros:** formato `32BGRA`, `queueDepth = 5` (`ScreenCaptureService.swift:228`), padrão **720p e 15 fps** (opções de fps 15/30/45 e resolução 720p ou 1080p, que o anfitrião muda na hora, com efeito imediato), na proporção da fonte e sem ampliar. O padrão é baixo para poupar banda dos participantes (RNF-10).
- **Ocultar apps (RF-19):** o menu de botão direito aparece nos cartões de janela (`SourcePickerView`) e marca o app inteiro (`hiddenBundleIDs`). A marcação só tem efeito quando o monitor é a fonte: `filtroDeMonitor` exclui esses apps da captura, mesmo em tela cheia. A escolha é guardada entre execuções por `HiddenAppsStore` (UserDefaults, chave `aulacast.appsOcultos.v1`, JSON de bundle ID + nome), carregada no `init` do serviço e gravada a cada mudança; o cartão de um app oculto mostra o selo de olho cortado (não há lista de apps lembrados na interface). `filtroDeMonitor` usa uma fotografia dos apps em execução; por isso, durante a captura de monitor, o serviço observa `NSWorkspace.didLaunchApplicationNotification` e, se abrir um app oculto (`deveRefazerFiltro`), refaz o filtro após ~150 ms e ~600 ms (a lista do ScreenCaptureKit pode atrasar). Limite: o app pode aparecer por uma fração de segundo até o filtro ser refeito.
- **AulaCast oculto ou visível:** por padrão a janela do próprio app sai da captura do monitor e nunca aparece como fonte (o painel mostra as conversas reservadas e a lista). A chave "Mostrar o AulaCast na transmissão" (`ScreenCaptureService.mostrarOAulaCast`, `UserDefaults` `aulacast.mostrarOAulaCast.v1`) o libera: ele entra na captura do monitor e pode ser escolhido como janela; vale ao vivo e é lembrada. A decisão de quem sai é `ScreenCaptureService.deveExcluirDaCaptura`.

#### 2.2. `MJPEGFrameEncoder` (`CoreImage`)
- **Responsabilidade:** Converter `CMSampleBuffer` em quadros JPEG.
- **Decisões relevantes:**
  - O `CIContext` é criado **uma única vez** e reaproveitado. Recriá-lo por quadro compila shaders e aloca recursos de GPU repetidamente, inviabilizando o tempo real.
  - Quadros novos são **descartados enquanto o anterior ainda está sendo codificado**. Sem isso, uma codificação mais lenta que a captura enfileira quadros e o atraso cresce indefinidamente.
- **Qualidade:** JPEG fixo em 0,6 (`MJPEGFrameEncoder.swift:26`), sem ajuste conforme a rede.
- **Saída:** `Data` com o JPEG pronto para envio.

#### 2.3. `NetworkListenerService` & `WebSocketHandlerService` (`Network.framework`)
- **Responsabilidade:** Subir o ouvinte (`NWListener`) na porta 8080.
- **Rotas HTTP:**
  - `GET /`: Entrega o arquivo `index.html` (Player do Participante).
  - `GET /styles.css` e `GET /js/*`: Recursos estáticos do cliente.
  - `GET /stream`: Fluxo de vídeo em `multipart/x-mixed-replace` (MJPEG), consumido por uma tag `<img>`. Servido por `MJPEGStreamerService`: um laço por participante, que só envia o próximo quadro depois de o anterior sair **do app para o buffer de envio do sistema**, não até o participante (ver 4.1.1).
  - `GET /arquivos/<id>`: download de arquivo compartilhado (`FileDownloadService`).
- **Rota WebSocket (`/ws`):** Gerencia conexões ativas e a troca de mensagens JSON (identificação, presença, chat e lista de arquivos).

> **O vídeo não trafega pelo WebSocket.** São duas conexões independentes: MJPEG sobre HTTP para a imagem e WebSocket para as mensagens. Por isso o cliente vigia as duas separadamente — uma pode cair enquanto a outra segue viva.

#### 2.4. `WebSocketFrameDecoder`
- **Responsabilidade:** Decodificar frames RFC 6455, isoladamente do gerenciamento de conexões.
- **Motivo de existir separado:** o TCP não respeita fronteira de mensagem. Uma leitura pode trazer dois frames colados ou metade de um, então o decodificador mantém um buffer próprio por conexão. Tratar cada leitura como exatamente um frame descartava mensagens em silêncio.

#### 2.5. `BonjourAdvertiserService` e `MDNSHostnameService`
- **Responsabilidade:** Anunciar o serviço `_aulacast._tcp` usando `NWListener.service` no **próprio listener do servidor**, na porta fixa 8080. Antes o anúncio saía de um segundo listener, em porta sorteada a cada execução: quem achava a sala pelo Bonjour recebia uma porta que recusava conexão, e a porta mudava de aula para aula (ruim para liberar o app no firewall). Um nome repetido na rede é renomeado pelo sistema ("AulaCast (2)") sem derrubar o servidor.
- **Nome `aulacast.local`:** `MDNSHostnameService` registra o nome por mDNS e o painel passa a mostrar `aulacast.local:8080` com a sala aberta (servidor, Bonjour e nome sobem na abertura do app e seguem no ar entre transmissões, ADR-010) (`MainViewModel.swift:14-30`); antes disso mostra o IP. Redirecionar a porta 80 para esconder o `:8080` foi tentado e revertido (commit `0d38433`; `MainViewModel.swift:21-24`). Ver ADR-002.
- **Duas transmissões na rede:** o registro é único e o sistema avisa o conflito (`NameConflict`); `MDNSHostnameService` tenta `aulacast-2.local`, `-3` etc. (`proximoPasso`, até `maxAttempts` = 20). O nome só é divulgado depois de confirmado e é retirado ao se perder (conflito tardio, queda do `mDNSResponder`, troca de IP: `MainViewModel.updateServerURL`); sem nome confirmado ou sem rede (loopback), o painel mostra o IP. O `MainViewModel` recebe o serviço pelo protocolo `HostnameAdvertisingProtocol`, o que permite testá-lo com um dublê.

#### 2.6. Serviços de apoio
- `SystemActivityService`: evita o App Nap durante a transmissão.
- `SourceThumbnailProvider`: miniaturas da grade de fontes.
- `WebSocketFrameEncoder`: monta frames RFC 6455 de saída (par do `WebSocketFrameDecoder`).
- `FileDownloadService` e `SharedFile`: arquivos compartilhados (RF-17).
- `agruparPorPessoa` / `LinhaDoAluno`: a lista de participantes é **por pessoa**, não por conexão. Conexões da mesma pessoa (ledger: mesmo IP, depois nome) viram uma linha; ela sai só quando a última conexão fecha, está à vista se alguma estiver, e a mão mais antiga mantém a vez na fila. Contadores (conectados, mãos, à vista) contam pessoas. O servidor segue por conexão.

---

### 3. Protocolo de Comunicação WebSocket (JSON Schemas)

Toda a comunicação interativa utiliza o protocolo WebSocket na rota `/ws`. As mensagens trafegam em formato JSON estruturado com o campo `type`.

#### 3.1. Mensagem de Boas-Vindas (`CONNECTED`)
Enviada pelo servidor assim que o participante conecta. Carrega o estado atual do chat e da
transmissão: sem isso, quem entra (ou reconecta) no meio da aula veria o campo de mensagem
liberado com o chat desligado, ou o último quadro congelado como se a aula estivesse ao vivo
quando ela está pausada ou encerrada. `stream` é `live`, `paused` ou `ended` (este com
`reason`). `chatVisibleToClass` diz se a conversa entre participantes está aberta (seção 3.12). `files` é a lista de arquivos compartilhados (seção 3.4). `pinned` só vem quando há mensagem fixada (seção 3.11). `stream` também pode ser `idle` (sala de espera, seção 3.7). O `CONNECTED` traz ainda `upload` (seção 3.16), `poll` e `polls` (seção 3.14), `metricas` e, só em build de depuração, `debugConsole` (seção 3.13).
```json
{
  "type": "CONNECTED",
  "payload": {
    "chatEnabled": true,
    "chatVisibleToClass": false,
    "stream": "paused",
    "files": [],
    "pinned": "Material de apoio: https://material.exemplo.com.br"
  }
}
```

#### 3.2. Identificação do Participante (`IDENTIFY`)
Enviada pelo participante na entrada. O servidor **revalida** o nome (de 2 a 40 caracteres) e
responde `IDENTIFY_ACCEPTED` ou `IDENTIFY_REJECTED` (com `payload.reason`). Só depois disso o
participante aparece na lista do anfitrião. O nome aceito fica guardado por conexão e é ele que
assina o chat.
```json
{
  "type": "IDENTIFY",
  "payload": {
    "name": "Ana Beatriz Sousa"
  }
}
```

**`IDENTIFY_ACCEPTED` e `IDENTIFY_REJECTED` (servidor → participante).** A resposta vai só à
conexão que mandou o `IDENTIFY`. O aceite não tem payload; a recusa traz o motivo pronto para a
tela, e a página reabre a entrada com ele.
```json
{ "type": "IDENTIFY_ACCEPTED" }
{ "type": "IDENTIFY_REJECTED", "payload": { "reason": "Digite pelo menos 2 letras" } }
```
- `reason` (texto): um de três textos fixos.

| Nome recebido, sem os espaços e quebras de linha das pontas | `reason` |
| :--- | :--- |
| Vazio (ou `name` ausente ou que não é texto) | Digite seu nome para entrar |
| 1 caractere | Digite pelo menos 2 letras |
| Mais de 40 caracteres | Use até 40 caracteres |

Regras do servidor: o nome aceito é o já aparado. Depois da recusa a conexão continua aberta e
pode mandar outro `IDENTIFY`; um `IDENTIFY` aceito de novo troca o nome da conexão. Sem
`IDENTIFY` aceito, a conexão recebe as mensagens para todos (`STREAM_*`, `FILES`, `UPLOAD_CONFIG`
etc.), mas o servidor ignora mão, voto, jogo, envio de arquivos e métricas dela (o chat e o
`PRESENCE` são exceções; ver a seção 3.19).

#### 3.3. Presença na Tela (`PRESENCE`)
Enviada pelo participante quando a aula deixa de estar (ou volta a estar) à vista.
```json
{
  "type": "PRESENCE",
  "payload": {
    "visible": false
  }
}
```

#### 3.4. Arquivos Compartilhados (`FILES` e `GET /arquivos/<id>`)
Enviada pelo servidor a todos quando o anfitrião compartilha ou remove um arquivo; a mesma
lista vai em `payload.files` do `CONNECTED`. O download é uma requisição HTTP comum na porta
8080: o servidor só entrega arquivos da lista, pelo `id` sorteado, como
`application/octet-stream` com `Content-Disposition: attachment` (nome original em UTF-8,
RFC 6266/5987, e um nome só ASCII de reserva). O arquivo é lido do disco em pedaços de
256 KB, e o próximo só sai quando o anterior foi entregue — um arquivo grande não vai
inteiro para a memória. Id desconhecido, arquivo removido ou apagado do disco: 404.
A resposta 200 traz `Content-Type: application/octet-stream`, `Content-Length` (lido do disco no
momento do pedido), `Content-Disposition`, `Cache-Control: no-store`,
`X-Content-Type-Options: nosniff` e `Connection: close`. A 404 é
`text/plain; charset=utf-8` com o corpo "Arquivo não disponível. O anfitrião pode tê-lo
removido.". A rota não exige `IDENTIFY`; o anfitrião vê quantos downloads estão em andamento e
quantos IPs baixaram cada arquivo até o fim.
```json
{
  "type": "FILES",
  "payload": {
    "files": [
      { "id": "5E0C…", "name": "Lista 3.pdf", "size": 184320 }
    ]
  }
}
```

#### 3.5. Envio de Mensagem de Chat (`CHAT_SEND`)
Mensagem de participante vai ao anfitrião e retorna **somente ao autor**. Já a mensagem do anfitrião
é retransmitida a todos. O servidor é quem impõe essa separação — o cliente não decide. O
remetente é o nome aceito no `IDENTIFY` (um `sender` na mensagem é ignorado), e o texto é
cortado em 1000 caracteres. A resposta chega como `CHAT_MESSAGE` (`sender`, `text`, `isProf`).
```json
{
  "type": "CHAT_SEND",
  "payload": {
    "text": "Como compilar o código pelo Terminal?"
  }
}
```

#### 3.6. Estado do Chat (`CHAT_STATE`)
Enviada a todos os participantes quando o anfitrião liga ou desliga o chat nas configurações. O
servidor já descartava as mensagens com o chat desligado, mas em silêncio: o participante escrevia,
enviava e o texto sumia sem explicação. Agora o campo e o botão ficam inativos na hora, sem
anunciar aos participantes que o anfitrião desligou o chat. O descarte no servidor continua valendo — um
cliente adulterado que reative o campo segue sem alcançar o anfitrião.
```json
{
  "type": "CHAT_STATE",
  "payload": {
    "enabled": "false"
  }
}
```

#### 3.7. Estado da Transmissão (`STREAM_STARTED`, `STREAM_PAUSED`, `STREAM_RESUMED`, `STREAM_ENDED`)
Enviadas pelo servidor a **todas** as conexões WebSocket, inclusive as que ainda não fizeram
`IDENTIFY` (`broadcastControlMessage`). O servidor guarda o último estado anunciado e o repete
no campo `stream` do `CONNECTED` de quem chega depois (seção 3.1).

| Mensagem | Quando sai | `CONNECTED.stream` depois dela |
| :--- | :--- | :--- |
| `STREAM_STARTED` | O anfitrião inicia a transmissão (também quando recomeça depois de a captura cair) | `live` |
| `STREAM_PAUSED` | O anfitrião congela a imagem, ou a janela transmitida some | `paused` |
| `STREAM_RESUMED` | O anfitrião retoma a imagem, ou a janela transmitida volta | `live` |
| `STREAM_ENDED` | O anfitrião para a transmissão, ou a captura cai sozinha | `ended` (com `reason`) |

Antes da primeira transmissão, e de novo quando o servidor é reiniciado (`reset()`), o estado
é `idle` (sala de espera, ADR-010); nenhuma mensagem `STREAM_*` anuncia o `idle`, ele só
aparece no `CONNECTED`.

`STREAM_STARTED`, `STREAM_PAUSED` e `STREAM_RESUMED` **não têm a chave `payload`**: o JSON é só
o `type`.
```json
{ "type": "STREAM_STARTED" }
{ "type": "STREAM_PAUSED" }
{ "type": "STREAM_RESUMED" }
{ "type": "STREAM_ENDED", "payload": { "reason": "O monitor utilizado foi desconectado." } }
```
- `reason` (texto, sempre presente em `STREAM_ENDED`): `""` quando o anfitrião parou a
  transmissão; o texto do erro mostrado ao anfitrião quando a captura caiu sozinha
  (`captureDidStopUnexpectedly`). No `CONNECTED` o mesmo texto vai em `payload.reason`, ao lado
  de `stream: "ended"`; nos outros estados `reason` não vai.

Regras do servidor:
- Os valores do payload são sempre texto (`[String: String]`).
- Na parada pelo anfitrião, `STREAM_ENDED` só sai se houve transmissão e a sala continua aberta
  (servidor no ar). Se o servidor já caiu, ninguém é avisado e o estado `ended` não é gravado.
- Efeitos no jogo de 21 (seção 3.15): `STREAM_STARTED` e `STREAM_RESUMED` encerram as mesas e
  desligam o jogo; parar a transmissão religa o jogo. Cada mudança manda um `GAME_STATE` novo.

#### 3.8. Batimento (`PING` / `PONG`)
O cliente manda `{"type":"PING"}` a cada 10 s e o servidor responde `{"type":"PONG"}`. Sem
nenhuma mensagem do servidor por 25 s, o cliente dá a conexão por morta e reconecta; sem
nenhum frame do cliente por 30 s, o servidor a encerra e tira o participante da lista. É o que pega
o notebook que dormiu ou saiu do Wi-Fi sem fechar a conexão.

#### 3.9. Regras do protocolo impostas pelo servidor
Frames do navegador precisam vir mascarados. Frames de controle têm até 125 bytes e não são
fragmentados. Opcodes reservados e bits RSV encerram a conexão. Um `CLOSE` recebido é
devolvido antes de fechar.

#### 3.10. Mão levantada (`RAISE_HAND`, `RAISE_HAND_ACK`, `HAND_LOWERED`)
O participante levanta ou abaixa a mão com `{"type":"RAISE_HAND","payload":{"active":true}}`, e o
servidor confirma com `RAISE_HAND_ACK` (mesmo `active`). Só vale depois do `IDENTIFY`
aceito, e o nome é sempre o do `IDENTIFY`, nunca um campo do payload: de outra forma um participante
levantaria a mão em nome de um colega. Quando o anfitrião abaixa a mão de alguém, só aquele
participante recebe `{"type":"HAND_LOWERED"}`. A mão é estado da conexão: ao reconectar, o cliente
reenvia `RAISE_HAND` logo depois do `IDENTIFY`; ao sair, a mão sai com ele.

#### 3.11. Mensagem fixada (`CHAT_PINNED`)
O anfitrião fixa uma mensagem sua (um link de material de apoio, um prazo) e ela
fica no topo do chat de todos os participantes. Uma por vez: fixar outra substitui. O texto vai
serializado por `JSONSerialization` (aspas e quebras de linha chegam intactas); `null`
desafixa. Quem entra depois recebe a fixada no `CONNECTED`.
```json
{ "type": "CHAT_PINNED", "payload": { "text": "Lista 4: https://portal.exemplo.edu.br/l4" } }
{ "type": "CHAT_PINNED", "payload": { "text": null } }
```

#### 3.12. Chat entre participantes (`CHAT_VISIBILITY`)
Opção do anfitrião (RF-18), **desligada por padrão**. Enviada a todos os participantes quando muda,
e o valor atual vai no `CONNECTED` (`chatVisibleToClass`). Com ela ligada, o servidor entrega a
mensagem do participante a todos, sem duplicar para o autor (`WebSocketHandlerService.swift:527-531`).
`visible` vai como string, como em `CHAT_STATE`. Ver ADR-003.
```json
{ "type": "CHAT_VISIBILITY", "payload": { "visible": "true" } }
```

#### 3.13. Métricas (`METRICS` / `METRICS_TABLE`)
**Coleta permanente (ADR-006).** Em todo build o `CONNECTED` traz `metricas: "true"`, o navegador reporta em silêncio (`METRICS`/`ENV`/`EVENT`) e o servidor valida, grava o arquivo da sessão e imprime a linha `[Métricas]`. **Só o console é temporário:** `METRICS_TABLE`, `DEBUG_INFO` e a saída no navegador exigem build de depuração ou `-DMETRICAS_DEBUG` (`AULACAST_DEBUG_METRICS=1 scripts/build-app.sh`; `MetricasDebug.consoleAtivo`) e são anunciados por `debugConsole: "true"` no `CONNECTED`.

Cada 2 s o navegador manda a própria medição; o servidor (só de participante já identificado) valida, guarda a última por conexão e, no mesmo relógio de 2 s, manda a tabela a todos. **Todos veem os números e os nomes de todos, por decisão do usuário**; aparecem só no console (DevTools), nunca na página.
```json
{ "type": "METRICS", "payload": { "rota": "H.264", "fps": 29.5, "mbps": 2.25, "dropped": 2, "lagMs": 150 } }
{ "type": "METRICS_TABLE", "payload": { "alunos": 2, "alunosH264": 1, "alunosMJPEG": 1, "telaFps": 30, "mediaFps": 28, "minimoFps": 25, "mbps": 4.2,
  "rows": [ { "nome": "Ana", "rota": "H.264", "fps": 29.5, "mbps": 2.25, "dropped": 2, "lagMs": 150, "reportadoHa": 1.2 } ] } }
```
Validação: chaves conhecidas, `rota` em {`H.264`,`MJPEG`}, números finitos limitados (fps 0-240, mbps 0-1000, dropped >= 0, lagMs 0-3600000), 1 mensagem aceita por segundo por cliente, até 100 linhas; a linha some na desconexão. Na rota MJPEG o navegador não mede por quadro: manda só a rota e os números vão `null`.
**Arquivo da sessão** (permanente): `~/Documents/AulaCast/Metricas/sessao-AAAAMMDD-HHmmss-mmm.jsonl` (`PastasDoApp.metricas`), um único arquivo **autoexplicativo** para uma IA plotar. Toda linha tem `tipo`, `tSeg` (segundos desde o início) e `t` (ISO 8601). Teto de **64 MB** (a `legenda` não conta), com uma última linha `truncado`; o `fim` sempre sai. Algumas IAs recusam arquivos grandes: numa aula longa, mande um trecho.
- `legenda` (1ª linha): versão do esquema, dicionário de campos por tipo com unidades, 9 gráficos sugeridos (o 9º compara configurações) e um prompt pronto em português.
- `inicio`: app e flag de debug, macOS, modelo do Mac (`sysctl hw.model`), núcleos, porta, IP e interfaces ativas, resolução, fps, taxa-alvo, **tipo** da fonte (monitor/janela, nunca títulos), limites do servidor e só a **quantidade** de apps ocultos.
- `amostra` (a cada 2 s com participante conectado): `alunos`, aVista, h264/mjpeg, telaFps, mediaFps, minFps, mbpsTotal, perdaEstimadaPct, estourosDeFila e pedidosDeQuadroChave (acumulados), bytesTotais, `cpuPct` e `memMB` do app (`getrusage` por intervalo; `phys_footprint`), pausada, `wifi` do Mac (`{rssi, ruido, taxaTxMbps, canal}` ou `null`).
- `aluno` (uma linha **plana** por participante por amostra): o que o navegador mediu (nome, rota, fps, mbps, dropped, droppedTotal, lagMs, rttMs, bufferS, playbackRate, visivel, reportadoHa) mais o que o **servidor** mediu para ele, ligado pelo IP da conexão de vídeo (`srvFps`, `srvMbps`, `srvQuadros`, `srvEstouros`; `srvCompartilhado` quando dois participantes têm o mesmo IP). A ligação é uma função pura (`StreamAttribution`).
- Configuração em **toda** `amostra` e `aluno`: `resolucao`, `fpsAlvo`, `taxaAlvoBps` e `fpsEncoder` (o que o encoder H.264 realmente usa; ele só lê fps e taxa ao criar a sessão), `fonte` e `blocoConfig` (1, 2, ...; sobe a cada mudança). `null` quando desconhecido. O `fim.porConfiguracao` resume cada bloco (médias incrementais, O(1) por amostra) para comparar 720p com 1080p; descarte os 5 s iniciais de cada bloco.
- Eventos: `entrada` (nome, ip, userAgent, plataforma, tela, dpr, idioma, conexão), `saida` (motivo: fechou a aba | sem sinal por 30 s | erro; duração), `visibilidade`, `rota`, `ws_reconexao`, `video_reconexao`, `quota`, `seek`, `pausa`/`retomada` (origem `professor`|`janela`), `config` (um por mudança: resolucaoDe/Para, fpsDe/Para, fonteDe/Para, `taxaAlvoBpsAplicada`, `encoderAtualizado`; escrito mesmo sem participantes), `captura` (caiu, só a categoria do motivo), `mdns`, `rede`, `fila`, `quadroChave` (origem), `chat` (ligado e participantes veem uns aos outros, **sem texto**), `apps` (só a contagem).
- `fim`: duração, pico de participantes (`picoAlunos`), `alunos` (tempo na aula, à vista, %, saídas, maior trecho do `AttendanceLedger`; fps médio e mínimo, mbps médio, quadros descartados) e `porConfiguracao`.
- **Privacidade, por decisão do usuário:** o IP e o navegador de cada participante são gravados. Nunca vão para o arquivo: texto de chat e títulos de janela.

**Contrato navegador -> servidor** (só com a trava `metricas`): `METRICS` a cada 2 s `{rota, fps, mbps, dropped, droppedTotal, lagMs, rttMs, bufferS, playbackRate, visivel, conexao: {tipo, downlinkMbps, rttMs} | null}` (campos novos opcionais; 1 por segundo por cliente); `ENV` uma vez `{userAgent <=200, plataforma <=40, telaLarg, telaAlt, dpr, idioma <=16, conexao}`; `EVENT` `{tipo in [rota, video_reconexao, quota, seek, ws_reconexao], dados}` com `dados` plano de até 6 chaves (texto imprimível <=80, número finito), no máximo 5 por segundo por cliente. O servidor aceita só chaves conhecidas, limita os números, descarta o resto e apaga tudo na desconexão. `entrada` espera até 0,75 s pelo `ENV` (senão usa o `User-Agent` do handshake). `[Métricas]` no terminal segue a cada ~6 s.

`METRICS_TABLE` também traz `estourosDeFila`, `pedidosDeQuadroChave` e `bytesTotais` (bytes entregues ao buffer do sistema, MJPEG + H.264).
**`DEBUG_INFO` (trava `debugConsole`)**: logo depois do `CONNECTED`, uma vez por conexão, `{ versao, porta, ip, h264, h264TaxaMinBps, h264TaxaMaxBps, quadroChaveMaxSeg, maxMp4PorIp, maxMp4Total, filaMaxBytes, filaMaxMs, pedidoQuadroChaveMs }`. Fps/resolução da captura, taxa-alvo exata e nome mDNS não vão (vivem no `MainViewModel`; acoplar o servidor a eles não compensa).
**Painel de depuração do participante** (`debug-panel.js`): botão "Debug" e gaveta (folha inferior em tela estreita), criados só com `debugConsole: "true"`; abre expandido uma vez ao entrar. Traz a explicação de ponta a ponta e um log ao vivo (anel de 500 linhas, ms) de WebSocket, PING/PONG com RTT, tipos de mensagem do servidor (nunca o texto do chat), rota/codec/init segment, fragmentos, MSE, buffer, atraso, `playbackRate`, seeks e visibilidade, com "Copiar log" (fallback para http) e "Baixar .txt". Os módulos chamam `globalThis.AulaCastDebug?.log(...)`, que só existe com o painel.

#### 3.14. Enquete (`POLL_*`, ADR-011)
Só acréscimos; nenhuma mensagem, campo ou rota existente mudou.
```json
{ "type": "POLL_OPENED", "payload": { "id": "uuid", "question": "Qual linguagem?", "options": [ { "id": "o0", "text": "Swift" }, { "id": "o1", "text": "JS" } ], "multiple": false, "anonymous": false } }
{ "type": "POLL_VOTE",   "payload": { "id": "uuid", "options": ["o0"] } }
{ "type": "POLL_RESULT", "payload": { "id": "uuid", "totals": { "o0": 3, "o1": 1 }, "voters": 4 } }
{ "type": "POLL_CLOSED", "payload": { "id": "uuid", "totals": { "o0": 3, "o1": 1 }, "voters": 4 } }
```
`POLL_RESULT` só vai a quem já votou (o próprio votante na hora; os demais votantes no máximo 1 por segundo, com os últimos totais); `POLL_CLOSED`, a todos. `CONNECTED.poll` traz o retrato (`state: "open"|"closed"`, totais só se `closed`). **O servidor nunca envia o voto de ninguém (não há `mine`)**: o navegador guarda o seu e o reenvia como `POLL_VOTE` ao reconectar. `POLL_VOTE` substitui o voto. Servidor: exige nome validado, 10 votos/10 s por IP, ignora JSON torto, ids de até 64 caracteres e no máximo 6 opções; as regras (aberta, `id`, opções da enquete, única = 1, múltipla = 1..N) são do `EnqueteManagerService`. Nenhum voto de outra pessoa vai ao fio.

**CSV** (`EnqueteCSV`, `~/Documents/AulaCast/Enquetes/enquetes-AAAA-MM-DD-HHmm.csv`): `;`, UTF-8 com BOM, CRLF. Cabeçalho `Enquete;Tipo;Votos anônimos;Opção;Votos;Percentual;Quem votou`; uma linha por opção; Tipo "Escolha única" ou "Múltipla escolha"; Votos anônimos "Sim"/"Não"; Percentual inteiro sobre quem votou (`40%`); "Quem votou" com os nomes separados por ` / ` (vazio nas anônimas).


#### 3.15. Jogo de 21 (`GAME_JOIN`, `GAME_LEAVE`, `GAME_BET`, `GAME_ACTION`, `GAME_STATE`, ADR-013)
Jogo de 21 para os participantes passarem o tempo na sala de espera. **O servidor decide tudo**
(fila, mesas, vez, cartas, saldo): o participante só manda a intenção, e a página desenha o
`GAME_STATE` que recebe. Regras do jogo em `JogoManagerService` e `VinteEUm`; ligação com a rede
em `MainViewModel+Jogo.swift`; tela em `game-panel.js`.

**Do participante para o servidor.** As quatro mensagens só valem depois do `IDENTIFY` aceito.
```json
{ "type": "GAME_JOIN" }
{ "type": "GAME_LEAVE" }
{ "type": "GAME_BET", "payload": { "amount": 20 } }
{ "type": "GAME_ACTION", "payload": { "action": "hit" } }
```
- `GAME_JOIN` (sem payload): botão Jogar, ou "Voltar à mesa". Entra na fila; quando a fila junta
  `lugares` pessoas, abre uma mesa. Quem tinha saído da mesa e volta paga a penalidade (perde 25%
  do saldo) e espera uma rodada.
- `GAME_LEAVE` (sem payload): botões Sair, Sair da mesa e Fechar. Sai da fila ou da mesa; a mesa
  segue sem a pessoa. Na mesa, o lugar fica guardado (`ausente`) até alguém da fila ocupá-lo no
  começo de uma rodada; um segundo `GAME_LEAVE` (botão Fechar) larga o lugar de vez. Se todos da
  mesa saem, ela fecha.
- `GAME_BET.amount` (inteiro): aposta da rodada, em pontos. Substitui a aposta anterior da mesma
  rodada.
- `GAME_ACTION.action`: `hit` (pedir carta), `stand` (parar) ou `double` (dobrar a aposta,
  receber uma carta e parar).

Regras do servidor (`WebSocketHandlerService.processClientJSON` e `MainViewModel.receberJogada`):
- Sem `IDENTIFY` aceito, a mensagem é ignorada, sem resposta.
- Limite de **30 mensagens a cada 10 s por conexão** (`limiteDeJogadas`). Acima disso, a
  mensagem é ignorada, sem resposta. O mesmo contador vale para `UPLOAD_REQUEST` (seção 3.16).
- Se o payload trouxer `amount` fora de 0…1.000.000, ou `action` fora de `hit`/`stand`/`double`,
  a mensagem inteira é ignorada, sem resposta, seja qual for o `type`.
- O nome que aparece na mesa é o do `IDENTIFY`, e a identidade é a pessoa da lista de presença
  (`AttendanceLedger`), não a conexão: duas abas da mesma pessoa veem a mesma mesa.
- Com a transmissão ao vivo (não pausada) a sala não joga: o servidor só devolve o `GAME_STATE`
  atual, sem executar nada.
- Fora isso, a jogada passa pelo `JogoManagerService`, e o servidor **sempre** devolve um
  `GAME_STATE` a quem a mandou, mesmo quando a jogada é recusada em silêncio (fora da vez, fase
  errada, saldo curto). Nesses casos a tela não fica defasada; as jogadas barradas antes, no servidor
  WebSocket (limite, `amount` ou `action` inválidos), não devolvem estado (seção 3.19, item 8).
- `GAME_BET` só vale na fase `apostando`, para quem pode apostar (presente e sem castigo), com
  `amount` inteiro, de no mínimo 10, múltiplo de 10 e no máximo o saldo. Não precisa ser um dos
  valores de `fichas`. `amount` ausente ou que não seja inteiro: nada muda, mas o estado volta.
- `GAME_ACTION` só vale na fase `jogando`, na vez da pessoa e com a mão em `espera`. `double`
  exige duas cartas, não ter dobrado e saldo maior ou igual à aposta.
- Se todas as conexões da pessoa caem, ela só sai da fila ou da mesa se não voltar em 45 s
  (`toleranciaDaQueda`). Enquanto isso, se for a vez dela, o prazo da jogada faz "parar".

Prazos e regras da mesa (constantes de `JogoManagerService`):

| Constante | Valor |
| :--- | :--- |
| Saldo inicial | 500 pontos; quem fica com menos de 10 volta a 500 na rodada seguinte |
| Aposta mínima | 10 (múltiplos de 10) |
| Fichas oferecidas | 10, 20, 50, 100 |
| Lugares por mesa | 2 a 6 (padrão 4), escolhido pelo anfitrião; vale para as próximas mesas |
| Prazo da aposta | 20 s; sem aposta, a última se repete sozinha até 2 rodadas seguidas |
| Prazo da jogada | 15 s; ao acabar, a mão para (`tempoEsgotado`) |
| Ritmo da banca | 1 s por carta; a banca para em qualquer 17 |
| Pausa entre rodadas | 6 s |
| Penalidade da volta | 25% do saldo e uma rodada de espera (`castigo`) |
| Pagamento | blackjack paga 3:2; empate devolve a aposta |

**Do servidor para o participante: `GAME_STATE`.** É o retrato do jogo **visto por uma pessoa**.
Vai só a conexões identificadas:
- logo depois do `IDENTIFY` aceito (jogo ligado ou não), só à conexão que se identificou;
- em resposta a cada `GAME_*`, só à conexão que o mandou (inclusive nas recusas em silêncio);
- quando algo muda na mesa ou na fila da pessoa (aposta, carta, vez, prazo, fim da rodada), a
  todas as conexões identificadas dela;
- a todos os identificados, quando o anfitrião liga ou desliga o jogo, a transmissão começa ou
  é retomada (o jogo acaba, sem penalidade, e a aposta de mão não resolvida volta ao saldo), ou a
  transmissão para (o jogo volta ligado).

Na mesa, com a vez de quem recebe:
```json
{
  "type": "GAME_STATE",
  "payload": {
    "habilitado": true,
    "lugares": 4,
    "fichas": [10, 20, 50, 100],
    "estado": "mesa",
    "mesa": {
      "id": 1,
      "rodada": 2,
      "fase": "jogando",
      "mensagem": "Vez de Ana Beatriz",
      "banca": { "cartas": ["KS", "??"], "total": 10, "rotulo": "10" },
      "assentos": [
        { "nome": "Ana Beatriz", "voce": true, "saldo": 500, "aposta": 20, "cartas": ["9H", "AD"], "total": "10 / 20",
          "estado": "espera", "ausente": false, "castigo": 0, "participa": true, "dobrou": false, "vez": true,
          "tempoEsgotado": false, "apostaRepetida": false },
        { "nome": "Carlos", "voce": false, "saldo": 400, "aposta": 50, "cartas": ["10C", "7S"], "total": "17",
          "estado": "espera", "ausente": false, "castigo": 0, "participa": true, "dobrou": false, "vez": false,
          "tempoEsgotado": false, "apostaRepetida": false }
      ],
      "restam": 12,
      "acoes": { "pedir": true, "parar": true, "dobrar": true },
      "podeApostar": false,
      "apostou": 20
    },
    "saldo": 500,
    "ganhos": 20,
    "ranking": {
      "top": [
        { "posicao": 1, "nome": "Ana Beatriz", "ganhos": 20, "voce": true },
        { "posicao": 2, "nome": "Carlos", "ganhos": -50, "voce": false }
      ],
      "voce": { "posicao": 1, "ganhos": 20 },
      "total": 2
    }
  }
}
```
No fim da rodada, cada assento que jogou ganha `delta` e `desfecho` (só na fase `fim`):
```json
{ "nome": "Carlos", "voce": true, "saldo": 400, "aposta": 50, "cartas": ["10C", "7S"], "total": "17",
  "estado": "parou", "ausente": false, "castigo": 0, "participa": true, "dobrou": false, "vez": false,
  "tempoEsgotado": false, "apostaRepetida": false, "delta": -50, "desfecho": "derrota" }
```
Na fila, fora do jogo, e com o jogo desligado:
```json
{ "type": "GAME_STATE", "payload": { "habilitado": true, "lugares": 4, "fichas": [10, 20, 50, 100], "estado": "fila",
  "fila": { "posicao": 2, "total": 3, "lugares": 4 }, "saldo": 500, "ganhos": 0, "ranking": { "top": [], "total": 0 } } }
{ "type": "GAME_STATE", "payload": { "habilitado": true, "lugares": 4, "fichas": [10, 20, 50, 100], "estado": "fora",
  "ranking": { "top": [], "total": 0 } } }
{ "type": "GAME_STATE", "payload": { "habilitado": false, "lugares": 4, "fichas": [10, 20, 50, 100], "estado": "fora",
  "ranking": { "top": [], "total": 0 } } }
```
Quem saiu da mesa e ainda tem o lugar guardado recebe `estado: "fora"` **com** `mesa` (a mesma
estrutura do primeiro exemplo), mais `"podeVoltar": true` e `"penalidade": 25`.

Campos do payload:
- `habilitado` (bool): o jogo está ligado. Desligado, a página esconde o botão Jogar.
- `lugares` (int): lugares das próximas mesas.
- `fichas` (lista de int): valores dos botões de aposta (`[10, 20, 50, 100]`).
- `estado`: `mesa` (sentado e presente), `fila` (esperando mesa) ou `fora` (nem um nem outro, ou
  saiu da mesa com o lugar guardado).
- `mesa` (objeto, só com lugar numa mesa): ver abaixo.
- `fila` (objeto, só na fila): `posicao` (1 = a próxima a sentar), `total` (pessoas na fila) e
  `lugares` (quantas a mesa precisa).
- `podeVoltar` (`true`) e `penalidade` (`25`, em %): só para quem saiu da mesa com o lugar
  guardado.
- `saldo` e `ganhos` (int): pontos da pessoa e saldo de ganhos e perdas na sessão (zeram quando o
  anfitrião fecha a sala). Só existem depois do primeiro `GAME_JOIN` da sessão.
- `ranking.top`: até 3 linhas `{posicao, nome, ganhos, voce}`, de quem mais ganhou na sessão. Só
  entra quem apostou em alguma rodada; empate divide a posição (1, 1, 3).
  `ranking.voce` (`{posicao, ganhos}`) só vem se a pessoa está no ranking; `ranking.total` é
  quantas pessoas estão nele.

Campos de `mesa`:
- `id` (int), `rodada` (int, começa em 1).
- `fase`: `apostando`, `jogando`, `banca` (a banca compra) ou `fim` (resultado na tela).
- `mensagem` (texto pronto para a tela), por exemplo "Façam suas apostas", "Vez de Ana Beatriz",
  "A banca revela a carta", "Fim da rodada 2", "Carlos saiu. A mesa continua".
- `banca.cartas`: códigos das cartas; a segunda vai como `"??"` enquanto não é revelada.
  `banca.total` (int): com a carta fechada, só os pontos da primeira; revelada, o total da mão;
  `0` sem cartas. `banca.rotulo` (texto): o que a tela mostra (`"1 / 11"` com um ás aberto e a
  outra fechada; `""` sem cartas).
- `assentos`: um por lugar, na ordem da mesa. **Todos na mesa veem o saldo, a aposta e as cartas
  de todos.**
  - `nome`, `voce` (é quem recebe), `saldo`, `aposta`.
  - `cartas`: códigos valor + naipe, com naipe `S` (espadas), `H` (copas), `D` (ouros) ou
    `C` (paus): `"KS"`, `"10H"`, `"AD"`.
  - `total` (texto): `""` sem cartas, `"17"`, ou `"10 / 20"` com ás que ainda vale 1 ou 11.
  - `estado`: `espera`, `parou`, `estourou`, `blackjack`, `fora` (não jogou a rodada) ou `saiu`
    (nunca atribuído hoje; ver a seção 3.19).
  - `ausente` (saiu da mesa), `castigo` (rodadas que ainda espera depois de voltar), `participa`
    (apostou nesta rodada), `dobrou`, `vez` (é a vez deste lugar), `tempoEsgotado` (parou porque
    o prazo acabou), `apostaRepetida` (a aposta se repetiu sozinha).
  - `delta` (int, ganho ou perda da rodada) e `desfecho` (`blackjack`, `vitoria`, `empate`,
    `derrota` ou `estouro`): só na fase `fim` e só em quem jogou.
- `restam` (int, segundos, arredondado para cima): tempo do prazo atual (aposta, jogada ou pausa
  entre rodadas). Ausente quando não há prazo (fase `banca`, ou a banca com blackjack).
- `acoes` (`{pedir, parar, dobrar}`, bools), `podeApostar` (bool) e `apostou` (int, aposta da
  pessoa nesta rodada): o que os botões de quem recebe podem fazer agora.

`GAME_STATE` nunca traz a carta fechada da banca, e a página não pode deduzi-la do payload.

#### 3.16. Envio de arquivos ao anfitrião (`UPLOAD_CONFIG`, `UPLOAD_REQUEST`, `UPLOAD_READY`, `UPLOAD_REJECTED` e `POST /upload/<bilhete>`, ADR-013)
O participante envia arquivos ao anfitrião em duas etapas: pede pelo WebSocket, já identificado,
e recebe um bilhete de uso único; depois manda o corpo do arquivo por HTTP. O servidor nunca
confia no navegador: nome, tamanho e destino são conferidos de novo em `UploadReceiverService`.
Na página, `file-uploader.js` manda um arquivo por vez.

**`UPLOAD_CONFIG` (servidor → participante).** Sai a **todas** as conexões, inclusive as não
identificadas, quando o anfitrião liga ou desliga o recebimento ou troca o limite. O mesmo objeto
vai em `payload.upload` do `CONNECTED` de quem chega depois.
```json
{ "type": "UPLOAD_CONFIG", "payload": { "enabled": true, "maxBytes": 25000000 } }
```
- `enabled` (bool): o anfitrião está recebendo arquivos.
- `maxBytes` (int): tamanho máximo de um arquivo, em bytes (1 MB = 1.000.000 bytes). O app
  oferece 10, 25, 50, 100, 200 e 500 MB (`limitesPermitidos`).

Até o anfitrião configurar, o `CONNECTED` traz `{ "enabled": false, "maxBytes": 10000000 }`. A
página confere o tamanho antes de pedir, para recusar sem gastar a rede, mas o servidor confere
de novo.

**`UPLOAD_REQUEST` (participante → servidor).** Pede para enviar um arquivo.
```json
{ "type": "UPLOAD_REQUEST", "payload": { "name": "Trabalho final.pdf", "size": 2483117 } }
```
- `name` (texto): nome do arquivo no computador do participante.
- `size` (int): tamanho em bytes. É o `Content-Length` que o `POST` vai ter de trazer.

Regras do servidor. O pedido é **ignorado, sem resposta**, quando:
- a conexão não tem `IDENTIFY` aceito;
- passou do limite de 30 mensagens a cada 10 s da conexão (o mesmo contador do `GAME_*`, seção
  3.15);
- `name` falta, está vazio ou tem mais de 512 caracteres;
- `size` falta, não é número ou é negativo (número com casas decimais é truncado; ver a seção
  3.19).

Sem resposta, a página desiste depois de 10 s ("O anfitrião não respondeu. Tente de novo").
Passando dessas conferências, o servidor sempre responde com `UPLOAD_READY` ou `UPLOAD_REJECTED`,
só a quem pediu.

**`UPLOAD_READY` (servidor → participante).** O pedido foi aceito.
```json
{ "type": "UPLOAD_READY", "payload": { "token": "9F1C2D7E-4B3A-4E8F-9C21-6A0B5D3E7F10" } }
```
- `token` (texto, UUID): o bilhete. Vale uma vez, por 120 s, para o `POST /upload/<token>`.

**`UPLOAD_REJECTED` (servidor → participante).** O pedido foi recusado.
```json
{ "type": "UPLOAD_REJECTED", "payload": { "reason": "grande", "message": "O arquivo passa do limite de 25 MB" } }
```
- `reason` (texto): o motivo, para a página decidir o que fazer. Com `grande` a página marca o
  arquivo como recusado de vez; com os outros, como falha que pode ser tentada de novo.
- `message` (texto): frase pronta para mostrar ao participante.

As conferências são feitas nesta ordem, e a primeira que falha dá o motivo:

| `reason` | Quando | `message` |
| :--- | :--- | :--- |
| `desligado` | O anfitrião não está recebendo | O anfitrião não está recebendo arquivos agora |
| `vazio` | `size` é 0 | O arquivo está vazio |
| `grande` | `size` passa de `maxBytes` | O arquivo passa do limite de 25 MB (o limite atual, em MB ou KB) |
| `nomeInvalido` | Não sobra nome depois da limpeza (ver abaixo) | Esse nome de arquivo não pode ser usado |
| `jaEnviando` | A conexão já tem um envio em curso ou um bilhete válido | Você já tem um envio em andamento |
| `ocupado` | Envios em curso + bilhetes válidos já somam 4 (`maxEnviosSimultaneos`) | Muitos envios ao mesmo tempo. Tente de novo em instantes |

Limpeza do nome (`nomeLimpo`): tira o caminho (o que vem antes do último `/`, `\` ou `:`), os
caracteres de controle, os espaços das pontas e os pontos do começo; acima de 120 caracteres,
corta mantendo a extensão (se ela tiver até 12 caracteres).

**`POST /upload/<bilhete>` (HTTP).** O navegador manda o arquivo como corpo cru da requisição
(`XMLHttpRequest.send(arquivo)`, não `multipart/form-data`), com progresso.
```
POST /upload/9F1C2D7E-4B3A-4E8F-9C21-6A0B5D3E7F10 HTTP/1.1
Content-Length: 2483117

<bytes do arquivo>
```
Regras do servidor:
- O bilhete é consumido no primeiro `POST`, mesmo quando a resposta é de erro. Ele não está preso
  à conexão nem ao IP de quem pediu.
- `Content-Length` é obrigatório e precisa ser igual ao `size` do pedido. Envio em pedaços
  (`Transfer-Encoding: chunked`) não é aceito. O `Content-Type` da requisição é ignorado.
- O corpo é gravado em disco aos poucos (pedaços de até 256 KB), num arquivo temporário. Ao
  terminar, vai para `<pasta de recebidos>/AAAA-MM-DD/<nome do participante>/<nome limpo>`, com
  " (2)", " (3)"… antes da extensão se o nome já existir. A pasta padrão é
  `~/Documents/AulaCast/Recebidos` (`PastasDoApp.recebidos`), e o anfitrião pode trocá-la.
- Toda resposta tem `Content-Type: application/json; charset=utf-8`, `Cache-Control: no-store` e
  `Connection: close`, e o servidor fecha a conexão em seguida.

| Status | Corpo | Quando |
| :--- | :--- | :--- |
| 200 | `{"ok":true}` | Arquivo gravado |
| 403 | `{"ok":false,"erro":"Envio não autorizado"}` | Bilhete desconhecido, já usado ou vencido |
| 400 | `{"ok":false,"erro":"Tamanho diferente do combinado"}` | `Content-Length` ausente ou diferente de `size` |
| 413 | `{"ok":false,"erro":"Arquivo maior que o combinado"}` | Chegaram mais bytes que `size` |
| 408 | `{"ok":false,"erro":"Envio parado"}` | 30 s sem receber nada |
| 500 | `{"ok":false,"erro":"Não foi possível gravar o arquivo"}` | Falha ao criar a pasta, gravar ou mover o arquivo |

Se a conexão cai no meio, o servidor não responde e apaga o que foi gravado. Em qualquer falha o
arquivo temporário é apagado. A página mostra o `erro` da resposta, ou uma frase própria quando
não há JSON.

#### 3.17. Ambiente e eventos do navegador (`ENV` e `EVENT`, ADR-006)
As duas mensagens alimentam o arquivo de métricas da sessão (seção 3.13). Vão do participante
para o servidor, o servidor nunca responde, e nada delas chega a outros participantes. As duas
só valem depois do `IDENTIFY` aceito; antes disso são ignoradas. Na página, quem manda é
`metrics-reporter.js`, e só com `metricas: "true"` no `CONNECTED` (em todo build).

**`ENV`.** O navegador manda uma vez, na primeira amostra de métricas (transmissão ao vivo e
participante identificado).
```json
{
  "type": "ENV",
  "payload": {
    "userAgent": "Mozilla/5.0 (Linux; Android 14; SM-A546E) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Mobile Safari/537.36",
    "plataforma": "Android",
    "telaLarg": 412,
    "telaAlt": 915,
    "dpr": 2.625,
    "idioma": "pt-BR",
    "conexao": { "tipo": "4g", "downlinkMbps": 10, "rttMs": 50 }
  }
}
```
- `userAgent` (texto, até 200): `navigator.userAgent`.
- `plataforma` (texto, até 40): `navigator.userAgentData.platform` ou `navigator.platform`.
- `telaLarg` e `telaAlt` (número, 0 a 20.000): `screen.width` e `screen.height`.
- `dpr` (número, 0 a 16): `devicePixelRatio`.
- `idioma` (texto, até 16): `navigator.language`.
- `conexao` (objeto ou `null`): `navigator.connection`, quando existe. `tipo` (texto, até 16),
  `downlinkMbps` (0 a 100.000) e `rttMs` (0 a 3.600.000).

Regras do servidor (`StudentMetricsBook.validarAmbiente`):
- Todos os campos são opcionais: ausente ou `null` quer dizer "desconhecido".
- Uma chave desconhecida, no payload ou em `conexao`, invalida a mensagem inteira.
- Texto com caractere de controle, de formatação ou separador de linha invalida a mensagem;
  texto longo é cortado no limite.
- Número pode vir como número ou como texto numérico; fora da faixa, é trazido para o limite;
  infinito ou não numérico invalida a mensagem. Booleano não vale como número.
- Só o primeiro `ENV` válido de cada conexão conta; os seguintes são ignorados.
- Aceito, o `userAgent` substitui o do cabeçalho do handshake (é o que a lista de presença mostra
  como navegador), e a linha `entrada` do arquivo da sessão é escrita na hora. Sem `ENV` em
  0,75 s depois do `IDENTIFY`, a `entrada` sai com o `User-Agent` do handshake.

**`EVENT`.** Algo que aconteceu no navegador e que o servidor não vê.
```json
{ "type": "EVENT", "payload": { "tipo": "rota", "dados": { "de": "inicio", "para": "H.264", "motivo": "escolha inicial" } } }
```
- `tipo` (texto): um de `rota`, `video_reconexao`, `quota`, `seek` e `ws_reconexao`.
- `dados` (objeto plano, opcional): detalhes do evento. O que o navegador manda hoje:

| `tipo` | `dados` | Quando |
| :--- | :--- | :--- |
| `rota` | `de`, `para` (`inicio`, `H.264`, `MJPEG`), `motivo` | O vídeo troca de rota, ou na escolha inicial |
| `video_reconexao` | `tentativa` (número), `motivo` | O player de H.264 reconecta o `/stream.mp4` |
| `quota` | `acao` | O buffer do navegador encheu (`QuotaExceededError`) |
| `seek` | `motivo` (`atraso`, `antes do buffer`, `buraco`), `saltoS` (número) | O player pula para perto do ao vivo |
| `ws_reconexao` | `atrasoMs`, `codigo`, `tentativas` (números) | O WebSocket volta depois de uma queda |

Regras do servidor (`StudentMetricsBook.validarEvento` e `registrarEvento`):
- O payload só pode ter `tipo` e `dados`; `tipo` fora da lista invalida a mensagem.
- `dados` ausente ou `null` vira `{}`. Com até 6 chaves, cada uma com 1 a 24 caracteres ASCII
  (letra, número ou `_`). Cada valor é texto (sem caractere de controle, cortado em 80), número
  finito ou booleano. Qualquer outra coisa invalida a mensagem inteira.
- No máximo 5 eventos por conexão numa janela de 1 s, que começa no primeiro evento aceito; o
  resto é ignorado. O navegador aplica o mesmo limite antes de mandar.
- Aceito, o servidor acrescenta o `nome` do `IDENTIFY` e grava uma linha do `tipo` no arquivo da
  sessão. Texto de chat nunca vai em `EVENT`.

#### 3.18. Vídeo (`GET /stream.mp4` e `GET /stream`)
Rotas HTTP comuns, na mesma porta do WebSocket. Nenhuma exige `IDENTIFY`. O servidor escolhe a
rota pela linha de requisição: método `GET` (comparado em maiúsculas: `get` também vale) e caminho exato, sem a query string
(`GET /stream?t=1` também vale; `HEAD /stream` ou `/stream/` caem no servidor de arquivos
estáticos). As duas respondem `200 OK` com `Cache-Control: no-cache, no-store, must-revalidate`,
`Pragma: no-cache` e `Connection: close`, e seguem abertas, mandando vídeo, até o navegador
fechar ou o servidor parar. Sem transmissão, a resposta fica aberta e não manda nada.

**`GET /stream.mp4` (H.264 em fMP4, rota principal, ADR-004).** `Content-Type: video/mp4`. O corpo
é um fMP4 contínuo, sem `Content-Length`: primeiro o segmento de inicialização (`ftyp` + `moov`),
depois os fragmentos (`moof` + `mdat`), sempre começando por um quadro-chave.
- Cada conexão nova pede um quadro-chave ao codificador. Os pedidos são agrupados em no máximo
  um por segundo; um pedido dentro da janela é adiado, não perdido.
- Cada conexão tem sua fila e recebe todos os fragmentos em ordem; o próximo só sai quando o
  anterior foi entregue. Se a fila passa de ~1 MB ou de ~1 s, os fragmentos pendentes são
  descartados e a conexão volta a receber a partir do próximo quadro-chave (o segmento de
  inicialização ainda não enviado é mantido).
- No máximo 4 conexões por IP e 120 no total. Acima disso, a conexão é fechada sem resposta HTTP.
- Quando a transmissão para (ou o servidor para), todas as conexões caem e o segmento de
  inicialização é esquecido (`encerrarTransmissao`).

**`GET /stream` (MJPEG, reserva, ADR-001 e ADR-009).**
`Content-Type: multipart/x-mixed-replace; boundary=frame`. Cada quadro é uma parte:
```
--frame\r\n
Content-Type: image/jpeg\r\n
Content-Length: <bytes do JPEG>\r\n
\r\n
<JPEG>\r\n
```
- Sempre o quadro mais recente: quem não acompanha pula quadros. O próximo só sai quando o
  anterior foi entregue.
- Com a imagem parada (ou a transmissão pausada), o último quadro é repetido **uma vez** depois
  de 0,15 s (o Safari só desenha uma parte quando a seguinte começa) e depois nada mais é enviado.
- Quando a transmissão para, o último quadro é esquecido; as conexões abertas continuam, sem
  receber nada, até a próxima transmissão.
- Não há limite de conexões nesta rota.

#### 3.19. Comportamentos do Mac que parecem estranhos, mas são o contrato
Pontos que chamaram atenção ao documentar o protocolo. **Decisão do titular (10/12/2026): o
comportamento do Mac está certo e vale como está.** O app de Windows reproduz cada item igual ao
Mac; nenhum deles é defeito a corrigir no port. Mudar algum exige ADR e entra aqui antes do código.

1. **O WebSocket aceita qualquer caminho.** O servidor faz o handshake em qualquer requisição com
   `Upgrade: websocket` (`NetworkListenerService.pedeWebSocket`), não só em `/ws`. A página usa `/ws`.
2. **`GAME_*` e `UPLOAD_REQUEST` dividem o mesmo limite** (`permitirJogada`: 30 a cada 10 s por
   conexão). Jogar muito pode fazer um pedido de envio ser ignorado.
3. **Limites por conexão e por IP.** `GAME_*` e `UPLOAD_REQUEST` contam por conexão (reconectar
   zera a conta); `POLL_VOTE` conta por IP.
4. **Pedido de envio ignorado em silêncio.** Nos casos da seção 3.16 (sem `IDENTIFY`, limite,
   nome com mais de 512 caracteres, `size` inválido) não há resposta; a página desiste depois de 10 s.
5. **Bilhete de envio solto.** O bilhete não está preso à conexão nem ao IP de quem pediu, e é
   gasto até num `POST` recusado (403/400). Quem souber o bilhete envia no lugar do participante.
6. **`jaEnviando` é por conexão**, não por pessoa: com duas abas, a mesma pessoa tem dois envios
   ao mesmo tempo.
7. **Aposta fora das fichas.** `GAME_BET` aceita qualquer múltiplo de 10 até o saldo (30, 70…),
   não só os valores de `fichas`.
8. **Recusa sem `GAME_STATE`.** Uma jogada barrada no servidor WebSocket (limite, `amount` fora de
   0…1.000.000, `action` desconhecida) não devolve estado; uma recusada pelo `JogoManagerService`
   devolve. A tela do participante só fica certa no segundo caso.
9. **Estado `saiu` sem uso.** `Assento.Estado.saiu` existe, e o `resolver` e a tela do anfitrião
   o tratam, mas nada atribui esse estado: quem sai durante a vez fica `parou` (e a mão enfrenta
   a banca). O port mantém o valor no enum e a mesma lógica.
10. **`STREAM_ENDED.reason` vai aos participantes como foi mostrado ao anfitrião**, mesmo quando
    cita o título de uma janela (o arquivo da sessão grava só a categoria do motivo).
11. **Booleano em `EVENT.dados`.** O servidor aceita, embora o navegador (`limparDados`) só mande
    texto e número.
12. **`/stream` sem limite de conexões**, ao contrário de `/stream.mp4` (4 por IP, 120 no total).
13. **Chat antes do `IDENTIFY`.** `CHAT_SEND` não exige `IDENTIFY` aceito: sem ele, a mensagem
    chega ao anfitrião assinada com o nome provisório da conexão (`Aluno-` mais os 4 últimos
    caracteres do IP, `fallbackName`). `PRESENCE` também é aceito antes do
    `IDENTIFY`. A página só libera o chat depois da entrada; só um cliente adulterado chega aqui.
14. **`size` aceita qualquer número.** O `UPLOAD_REQUEST` lê `size` como número e o converte para
    inteiro: `2.7` vira 2 e `true` passa como 1.

**Regra para o port:** todo limite em "caracteres" do Swift (`String.count`) conta grafemas (o
que a pessoa vê como uma letra), não unidades UTF-16 nem bytes: nome de 2 a 40, chat até 1000,
nome de arquivo até 512 no pedido e 120 depois da limpeza, ids de enquete até 64, chaves de
`EVENT` até 24. Em C#, `string.Length` conta unidades UTF-16 e daria outro resultado com emoji;
use `StringInfo.LengthInTextElements`.

---

### 4. Diagrama de Sequência: Fluxo de Transmissão & Interação

```mermaid
sequenceDiagram
    autonumber
    actor Anfitriao as Anfitrião (Mac)
    participant App as AulaCast macOS App
    participant Net as Embedded Server (8080)
    actor Participante as Participante (Web Client)

    Anfitriao->>App: Clica em "Iniciar Transmissão"
    App->>App: Inicializa ScreenCaptureKit e o codificador MJPEG
    App->>Net: Sobe NWListener HTTP/WebSocket na porta 8080
    App->>Net: Ativa Anúncio Bonjour (_aulacast._tcp)

    Participante->>Net: Digita aulacast.local:8080 (ou o IP) no navegador
    Net-->>Participante: Retorna index.html, styles.css e os módulos JS
    Participante->>Participante: Preenche o nome na tela de entrada
    Participante->>Net: Conecta ao WebSocket /ws
    Net-->>App: Novo cliente conectado (+1)
    Participante->>Net: IDENTIFY (nome)
    Net->>Net: Revalida o nome no servidor
    Net-->>Participante: IDENTIFY_ACCEPTED
    Net-->>App: Registra o participante na lista de presença

    Participante->>Net: GET /stream (conexão HTTP separada)
    loop Enquanto houver quadros novos
        App->>Net: Entrega quadro JPEG
        Net->>Participante: Envia parte do multipart MJPEG
    end

    Participante->>Net: PRESENCE (visible: false) ao sair da tela
    Net-->>App: Marca o participante como "não assistindo"

    Anfitriao->>App: Compartilha "Lista 3.pdf"
    App->>Net: Atualiza a lista de arquivos
    Net-->>Participante: FILES (lista nova)
    Participante->>Net: GET /arquivos/<id>
    Net-->>Participante: Arquivo, em pedaços de 256 KB
```

---

### 4.1. Desempenho: o que foi medido e comparado com as práticas consolidadas

Medições feitas num MacBook Air (Apple Silicon), monitor 1470x956 pontos (Retina), 30 fps.

| Ponto | Prática de referência | Antes | Agora |
| :--- | :--- | :--- | :--- |
| Codificação JPEG | Trabalho mínimo por quadro na fila da captura (guia do ScreenCaptureKit) | `CIContext` → `CGImage` → `NSBitmapImageRep`: 6,0 ms de CPU por quadro 1080p | `CIContext.jpegRepresentation` direto do pixel buffer: 1,0 ms, mesmo tamanho de arquivo |
| CPU do app transmitindo | — | ~31% de um núcleo (monitor), ~27% (janela) | ~16% (monitor), ~14% (janela) |
| Tamanho da captura | Saída na proporção da fonte (exemplo "Capturing screen content in macOS" da Apple) | 16:9 fixo: faixas pretas no monitor 16:10; janela encostada no canto | Proporção da fonte, limitada a 1920x1080 ou 1280x720, sem ampliar |
| Último quadro no Safari | Repetir o último quadro quando a imagem para (como fazem servidores MJPEG como o µStreamer) | O WebKit só desenha uma parte quando a próxima chega (bug 36536): os participantes viam o quadro anterior, e quem entrava com a tela parada não via nada | O último quadro é repetido uma vez, 150 ms depois de a imagem parar |
| Delimitador multipart | RFC 2046: o separador é `--` + boundary | Cabeçalho declarava `boundary=--frame` e o corpo usava `--frame` | `boundary=frame` |
| Quadros `.idle` / `.suspended` | Descartar o que não é `.complete` (exemplo da Apple) | Já chegam sem imagem e morrem no codificador, sem custo | Igual |
| Janela transmitida sumiu | Consulta periódica (o exemplo da Apple consulta o conteúdo a cada 3 s) | — | `CGWindowListCopyWindowInfo` de uma janela a cada 0,7 s: 77 µs por consulta, 0,011% de um núcleo. O status `.suspended` do ScreenCaptureKit também avisa, mas não veio em todos os fechamentos medidos, então não serve sozinho |

Protocolo: MJPEG sobre HTTP continua sendo a escolha certa para o requisito de zero
instalação e rede local. WebRTC (usado pelo Deskreen) exige negociação e UDP; H.264 sobre
WebSocket com WebCodecs acumula atraso quando a rede congestiona, porque o TCP entrega tudo
em ordem — foi o motivo de a Helix.ml voltar a JPEG sequencial. O AulaCast faz algo parecido: cada participante só recebe o próximo quadro quando o anterior terminou de sair
do app. Isso vale até o buffer de envio do sistema, não até o participante, e a escolha do MJPEG foi
reavaliada para salas grandes (4.1.1).

Fontes: exemplo "Capturing screen content in macOS" (Apple); WWDC22 10156 e 10155; README
do µStreamer (pikvm/ustreamer); bug 36536 do WebKit; bug 987135 do Firefox; "We Mass-Deployed
15-Year-Old Screen Sharing Technology" (blog da Helix.ml).

### 4.1.1. Limite de escala conhecido (RNF-10, Proposto)

O quadro é codificado **uma vez** e guardado em `latestFrameData`, mas cada participante recebe uma
**cópia própria** por uma conexão TCP própria (`MJPEGStreamerService`). Com n participantes e quadro
de S bytes, o custo por quadro é O(n·S) de rede e de cópias de memória; só a codificação é O(1).

- **Banda (estimativa de pior caso, não medida):** com a tela mudando a 30 fps, 1080p e JPEG 0,6,
  ~150–250 KB por quadro dão ~36–60 Mbps por participante e ~1,4–2,4 Gbps para 40 participantes. Com um Wi-Fi
  **suposto** de 100–300 Mbps úteis, seriam ~2–5 fps por participante. Com a tela parada o servidor não envia
  quadros novos, então o número real depende do conteúdo. Falta medir (Fase 0).
- **Sem adaptação:** qualidade e fps não mudam com a rede, e o app não limita o buffer de envio (o atraso cresce até o tamanho do buffer do sistema).
  `.contentProcessed` indica que o dado entrou no buffer do sistema, não que o participante o recebeu;
  um participante lento acumula quadros velhos e vê atraso e rajadas.
- **Repetição por causa do Safari:** o último quadro é repetido uma vez (bug 36536 do WebKit) para
  **todos** os participantes, não só os do Safari: é uma rajada extra de n×S a cada pausa da tela.
- **Como medir:** o servidor escreve no log, a cada 5 s e só com participantes com o vídeo aberto, uma
  linha `[Métricas] N alunos | tela X fps | por aluno: média Y fps, mínimo Z fps | W Mbps`.
  Vem de contadores no `MJPEGStreamerService` (quadros publicados, bytes e quadros distintos por
  participante) e de `StreamRates.entre` (diferença entre duas fotografias, dividida pelo tempo real do
  intervalo). É o que chegou ao buffer de envio do sistema, **um teto** do que o participante vê; a
  repetição do Safari conta bytes, mas não quadros. O fps por participante no navegador não é medido.
- **Direção em estudo:** codec com predição entre quadros (H.264 em fMP4, via MSE no navegador,
  sem app no participante), mantendo o MJPEG como compatibilidade. Há uma implementação de referência
  na branch local `compressao-video-h264` (commit `c63592b`), fora da main. Integrado na branch `integracao-teste`: ver ADR-004 (Proposto) e a medição `[Métricas]`.
  As metas numéricas dependem de medição (RNF-10).

### 4.2. Tela do anfitrião: Material 3 Expressive no desenho do Google Meet

A tela do anfitrião segue o **Material 3 Expressive** (Google, 2025) e a organização do **Google Meet**:
um palco escuro com a prévia, uma barra de controles embaixo e um painel lateral que mostra uma área por vez.
Continua mínima: cada informação tem um lugar só.

- **Barra inferior em três partes, como a do Meet:**
  - *Esquerda:* estado da aula num chip ("Ao vivo 12:04", "Pausada", "Interrompida", "Fora do ar") e o endereço
    dos participantes com botão de copiar. O endereço nunca é cortado. Se a janela estreita, o chip mostra só o ponto
    e o tempo.
  - *Centro:* os controles da aula (o que apresentar, pausar, qualidade) e a ação principal, "Iniciar
    transmissão" ou a pílula vermelha "Encerrar", no lugar do "Sair da chamada" do Meet.
  - *Direita:* os botões dos painéis (Participantes, Chat, Arquivos), com contadores. O botão do painel aberto
    fica preenchido e troca o círculo por um quadrado arredondado: é o *shape morph* do M3 Expressive.
- **Painel lateral, uma área por vez:** um cartão arredondado (28 pt) com título e botão de fechar. Clicar
  no botão do painel já aberto fecha o painel, como no Meet. O painel "Escolher tela" (escolha de tela ou
  janela) também fica ali. O painel e a aba abertos são lembrados, e ⌥⌘I abre e fecha.
- **Não lidas:** as mensagens dos participantes que chegam com o chat fora de vista contam no botão do chat, num
  badge vermelho.
- **Chat:** no topo, o controle "Participantes podem escrever", onde o Meet põe o "Permitir que todos enviem
  mensagens". Antes ele ficava escondido no popover de qualidade. Abaixo vem o aviso de quem vê o quê. As
  mensagens aparecem sem balões (nome, hora e texto) e o campo de mensagem é uma pílula.
- **Participantes:** a lista segue o painel Pessoas do Meet. Cada participante tem um avatar com as iniciais, numa cor
  fixa pelo nome, e uma linha "com a aula à vista" ou "em outra janela ou aba". No topo, um resumo diz
  quantos estão com a aula à vista.
- **Qualidade:** a resolução e os quadros por segundo são escolhidos em *connected button groups*, o
  substituto do segmented button no M3 Expressive.
- **Tokens:** o código tem os papéis de cor do M3 (surface containers tonais, primary, error e outros, com
  a paleta do Google para o modo claro e o escuro), a escala de tipos (display → label), os cantos 4/8/12/16/28, as
  molas de movimento (rígidas para efeitos, amortecidas para posição) e as camadas de estado (8% no hover,
  10% no clique). Tudo está em `views/Material/M3.swift`.
- **Fontes:** o texto usa a **Google Sans Flex** (SIL OFL 1.1) e os ícones usam os **Material Symbols
  Rounded** (Apache 2.0), as fontes do Material 3. As duas são variáveis: o ícone do painel aberto
  aparece preenchido pelo eixo FILL. Foram reduzidas ao alfabeto latino e aos cerca de 50 ícones usados:
  270 KB e 65 KB, com as licenças ao lado em `src/web-assets/fonts`, a mesma pasta que a página do participante usa. O app as registra em tempo de execução
  (`CTFontManagerRegisterFontsForURL`) e, se não achar, volta para a fonte do sistema.
- **Por que não uma biblioteca:** o *Material Components for iOS* está em modo de manutenção desde 2021 e
  é UIKit/iOS. Não há biblioteca Material mantida para SwiftUI no macOS, então os tokens foram escritos
  à mão a partir da especificação.

Referências: [Material 3 Expressive](https://m3.material.io/blog/building-with-m3-expressive);
[cores](https://m3.material.io/styles/color/roles), [formas](https://m3.material.io/styles/shape/corner-radius-scale)
e [movimento](https://m3.material.io/styles/motion/overview/how-it-works) no m3.material.io;
[button groups](https://m3.material.io/components/button-groups/overview);
[Google Sans Flex](https://fonts.google.com/specimen/Google+Sans+Flex);
[Material Symbols](https://github.com/google/material-design-icons);
[Google Meet](https://workspace.google.com/products/meet/);
[Material Components iOS em manutenção](https://github.com/material-components/material-components-ios).

### 4.3. Tela do participante: o mesmo desenho, do lado do navegador

A página do participante foi refeita com os mesmos tokens do anfitrião (cores claro/escuro, tipos,
formas, fontes), servidos pelo próprio app, sem internet. O que mudou, e por quê (retorno dos
participantes):

- **Palco + barra + painel, como no Meet:** a imagem num palco escuro; embaixo, o estado ("Ao
  vivo", "Pausada", "Reconectando…") e o nome com que o participante entrou à esquerda, e os botões
  **Chat** e **Arquivos** à direita, cada um com seu contador. Uma área por vez no
  painel lateral, que o participante fecha para ganhar tela.
- **Celular:** em pé, o painel sobe como folha por cima da imagem (tocar fora ou Esc fecha);
  deitado, a barra vira um trilho vertical à direita e a imagem ganha a altura inteira. Alvos
  de toque de 48 px e margens do entalhe do iPhone (`safe-area-inset`).
- **Tela cheia como a do YouTube:** vai para a tela cheia só a imagem (e os avisos de pausa e
  reconexão), sem barra nem painel. O botão fica na própria imagem, no canto de baixo à
  direita, como nos players: aparece quando o mouse passa por cima e some parado (na tela
  cheia, o cursor some junto); no celular fica sempre à vista. A tecla **F** e o duplo clique
  na imagem entram e saem. (Na primeira versão a tela cheia levava a página inteira, como no
  Meet, e os participantes acharam que a tela "nunca ficava cheia".) O Safari do iPhone não põe imagem em tela cheia;
  lá o caminho é "Adicionar à Tela de Início": o `manifest.webmanifest` (`display:
  fullscreen`) e as metas `apple-mobile-web-app-*` abrem a aula como app, sem a barra do
  navegador.
- **Mão levantada:** um ícone pequeno ao lado do campo de mensagem, que funciona mesmo com o
  chat desligado. O anfitrião vê quem levantou primeiro no topo da lista e pode abaixar.
- **Links e mensagem fixada:** os links nas mensagens do anfitrião viram clicáveis (só
  `http(s)://` e `www.`, montados com DOM, nunca `innerHTML`); a fixada fica no topo do chat.
  Com isso, "materiais e links da aula" não precisou de uma área nova: arquivos já têm o painel
  Arquivos, e links vão pelo chat.
- **Imagem que não pisca:** o vigia do vídeo só troca o `src` quando precisa (antes, cada
  reconexão reiniciava o vídeo duas vezes) e, ao trocar ou quando a conexão cai, pinta o
  último quadro num `<canvas>` por cima até chegar o quadro novo. Medido no Chrome 153 e no
  WebKit: nenhum quadro vazio na troca; antes, cerca de 1,85 s de área vazia. Com a conexão
  caída o participante vê a imagem parada com um aviso pequeno, e não mais uma tela preta.
- **Tela que não apaga:** o módulo `manter-tela-acesa.js` pede a Screen Wake Lock API, que só
  existe em contexto seguro (`https://` ou localhost). A página é `http://` num IP da rede
  local, então na prática **a tela do participante apaga por inatividade**, como em qualquer
  página. O truque do NoSleep.js (vídeo escondido, com som, em laço) foi **removido** por
  decisão do usuário: aparecia como "tocando áudio" na aba, podia pausar a música de outro app
  e custava CPU. Só voltaria com HTTPS no servidor.

#### Permissão de Gravação de Tela
- A decisão não usa só `CGPreflightScreenCaptureAccess`: se ele der falso, `probe()` tenta uma consulta real ao ScreenCaptureKit antes de bloquear.
- Ao voltar ao app (`didBecomeActive`), `reverificarPermissao()` limpa o banner sozinho; `userDeclined` (-3801) vira o estado "falta autorização".
- `relaunch()` só encerra o app se o novo abriu; o banner mostra `tccutil reset ScreenCapture <bundleId>` após a primeira tentativa.

### 5. Estrutura de Arquivos e Módulos do Código Fonte

O projeto usa **Swift Package Manager** (sem `.xcodeproj`), com o núcleo isolado na biblioteca
`AulaCastCore` para que a suíte de testes possa exercitá-lo sem abrir a interface.

```text
AulaCast/
├── docs/
│   ├── 01-especificacao-requisitos.md
│   ├── 02-casos-de-uso.md
│   ├── 03-historias-de-usuario.md
│   ├── 04-arquitetura-e-design.md
│   ├── README.md                          # Índice (RF, RNF, UC, US, ADR)
│   ├── padroes.md
│   └── adr/                               # Decisões de arquitetura
├── README.md
├── scripts/                               # build-app.sh, gerar-dmg.sh, gerar-icone.swift
└── src/
    ├── Package.swift
    ├── sources/
    │   ├── aulacast-app/
    │   │   └── AulaCastApp.swift              # Executável AulaCast
    │   └── aulacast/                          # Biblioteca AulaCastCore
    │       ├── core/                          # Protocolos (DIP/ISP)
    │       │   ├── ScreenCaptureProtocol.swift
    │       │   ├── VideoEncoderProtocol.swift
    │       │   ├── NetworkServerProtocol.swift
    │       │   ├── FrameReceiverProtocol.swift
    │       │   └── EventObserverProtocols.swift
    │       ├── models/
    │       │   ├── ConnectedClient.swift      # Identificação e presença
    │       │   ├── ChatMessage.swift
    │       │   ├── DisplaySource.swift
    │       │   ├── SharedFile.swift
    │       │   └── VideoResolution.swift
    │       ├── managers/
    │       │   ├── ClientManagerService.swift
    │       │   └── ChatManagerService.swift
    │       ├── services/
    │       │   ├── ScreenCaptureService.swift
    │       │   ├── ShareableContentFetcher.swift
    │       │   ├── ScreenRecordingPermissionService.swift
    │       │   ├── MJPEGFrameEncoder.swift
    │       │   ├── MJPEGStreamerService.swift
    │       │   ├── NetworkListenerService.swift
    │       │   ├── WebSocketHandlerService.swift
    │       │   ├── WebSocketFrameDecoder.swift
    │       │   ├── WebSocketFrameEncoder.swift
    │       │   ├── FileDownloadService.swift
    │       │   ├── MDNSHostnameService.swift
    │       │   ├── SystemActivityService.swift
    │       │   ├── SourceThumbnailProvider.swift
    │       │   ├── StaticFileProviderService.swift
    │       │   ├── BonjourAdvertiserService.swift
    │       │   └── WebAssetsPathResolver.swift
    │       ├── viewmodels/
    │       │   └── MainViewModel.swift
    │       └── views/
    │           ├── Material/M3.swift          # Tokens e componentes do Material 3
    │           ├── MainDashboardView.swift    # Palco + barra inferior (desenho do Meet)
    │           ├── ClassInspectorView.swift   # Painel lateral (uma área por vez)
    │           ├── SourcePickerView.swift
    │           ├── StudentListView.swift
    │           ├── ChatPanelView.swift
    │           ├── SharedFilesPanelView.swift
    │           ├── QualitySettingsView.swift
    │           └── AulaCastPalette.swift      # Cores da marca
    ├── tests/aulacast-tests/
    │   ├── TestRunnerMain.swift               # Suíte executável
    │   └── TestDoubles.swift                  # Dublês de captura, rede e codificação
    └── web-assets/                            # Cliente do participante (sem framework)
        ├── index.html
        ├── styles.css                         # Tokens do Material 3 (claro e escuro)
        ├── manifest.webmanifest               # "Adicionar à Tela de Início" em tela cheia
        ├── apple-touch-icon.png
        ├── favicon-32.png, favicon-192.png     # Ícone na aba do navegador
        ├── fonts/                             # Google Sans Flex e Material Symbols (+ licenças),
        │                                      #   usadas também pela tela do anfitrião
        ├── js/
        │   ├── main.js
        │   ├── entry-gate.js                  # Tela de identificação
        │   ├── student-identity.js            # Nome do participante na sessão
        │   ├── presence-reporter.js           # Presença na tela
        │   ├── socket-client.js               # WebSocket + reconexão
        │   ├── stream-watchdog.js             # Vigia o MJPEG; segura o último quadro
        │   ├── manter-tela-acesa.js           # Screen Wake Lock (só em contexto seguro)
        │   ├── chat-manager.js
        │   ├── links.js                       # Links clicáveis, montados com DOM
        │   ├── raise-hand.js                  # Mão levantada
        │   ├── files-list.js
        │   ├── ui-controller.js
        │   └── config.js
        └── tests/                             # Testes com node --test
```

---

### 6. Estratégia de Testes

Duas suítes, ambas **sem dependências externas** — coerente com o requisito de operação offline.

| Suíte | Como executar | Cobre |
| :--- | :--- | :--- |
| Swift (modo **core**, padrão) | `swift run AulaCastTestRunner` | Só lógica pura: domínio, ledger, chamada em CSV, protocolo, métricas (gate nos dois modos). **Não exercita a rede real nem o hardware H.264.** No fim imprime o modo e quantas seções pularam |
| Swift (modo completo) | `swift run AulaCastTestRunner --tudo` | Tudo do core mais portas reais, WebSocket ponta a ponta, VideoToolbox e esperas longas. Domínio (participantes, chat, identificação, presença), segurança (directory traversal), protocolo WebSocket (frames colados, partidos e malformados) e integração ponta a ponta com servidor e WebSocket reais |
| Cliente Web | `node --test "tests/*.test.js"` | 12 arquivos: identificação do participante, reconexão (`socket-client`, `config`), watchdog do vídeo, presença, chat (`chat-manager`), mensagens do servidor (`main-messages`), interface (`ui-controller`), lista de arquivos, links, mão levantada e manter a tela acesa |

Os testes de integração sobem um `NetworkListenerService` real numa porta de teste e se
conectam como um participante de verdade, em vez de simular as camadas — vários defeitos deste
projeto viviam justamente nas emendas entre camadas, invisíveis a testes isolados.