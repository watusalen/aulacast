# ADR-011: Enquete (votação rápida dos participantes)

- **Status:** Proposto (implementado na branch `integracao-teste`; **sem teste em navegador nem rede reais**)
- **Substituído em parte por:** ADR-012 (a enquete aberta não é mais encerrada quando a transmissão começa)
- **Relaciona:** RF-22, UC-12, US-16, ADR-005 (identidade por pessoa), ADR-006 (dados ficam no Mac), ADR-008 (vocabulário), ADR-010 (sala de espera)

## Contexto
O anfitrião quer perguntar algo à turma durante a aula (ou na espera) e ver as respostas na hora, sem sair do AulaCast. Protótipo de referência: `AulaCast-fluxo-enquete.html`. A rede continua local e sem internet; nada pode sair do Mac.

## Decisão
- **Tipos e limites:** escolha única ou múltipla; pergunta de até 140 caracteres; 2 a 6 opções de até 60; textos aparados; opções distintas (sem diferenciar caixa). Voto de múltipla escolha: de 1 a N opções.
- **Privacidade:** o anfitrião escolhe por enquete "Votos anônimos" (padrão desligado = nominal: ele vê quem votou em quê). O participante nunca vê o voto de ninguém: vê os totais só **depois de votar** (ao vivo) ou, com a enquete encerrada, todos veem. Sem limite de tempo e sem opção de "totais ao vivo" (sempre ao vivo para quem votou).
- **Várias abertas ao mesmo tempo (até 5):** abrir outra NÃO encerra a anterior. Cada enquete tem os próprios votos, o próprio resultado e o próprio encerramento (botão em cada uma, com confirmação). O `CONNECTED` leva `polls` (todas as abertas, ou só a última encerrada) e `poll` (a mais nova, para quem só conhece uma). Encerradas ficam no histórico da transmissão.
- **Um voto por pessoa:** a identidade é a do `AttendanceLedger.pessoaId(clientId:)` (ADR-005): quem o ledger reconhece como a mesma pessoa (mesmo IP, ou o mesmo nome de quem já saiu) conta uma vez, em quantos navegadores abrir. Duas pessoas ao mesmo tempo com IPs diferentes e o mesmo nome (homônimos) são **dois votos**; duas pessoas atrás do mesmo IP dividem **um voto**. Se o ledger funde duas pessoas depois que ambas votaram, o `EnqueteManagerService` reata o voto pelo `idAtual` (mapa `fusoes` do ledger) e vale o mais recente. Pode trocar o voto até o anfitrião encerrar (a troca substitui). Quem não se identificou não vota.
- **Ciclo de vida:** pode abrir na sala de espera ou ao vivo. **Pausar não mexe**; parar a transmissão (`stopStream`), a queda da captura (`captureDidStopUnexpectedly`) e **o início de uma transmissão** encerram a aberta (a enquete aberta na sala de espera fecha quando a transmissão começa, com o aviso "A enquete foi encerrada porque a transmissão começou" no painel e `POLL_CLOSED` normal aos participantes: o `ledger.reset()` daria id novo a quem saiu e voltou, e votar de novo). Ao começar, o retrato do `CONNECTED` é limpo (quem entra na transmissão seguinte não recebe o resultado da anterior); as encerradas seguem no histórico para o CSV. Fechar a sala de propósito também encerra a aberta e grava o CSV. O estado vive no ViewModel, que sobrevive às transmissões com a sala aberta; se a sala reabre, o retrato volta ao servidor.
- **Arquitetura:** `EnqueteManagerService` (puro, sem rede: regras, voto, histórico), `Enquete` (dados, contas e payloads do fio), `EnqueteCSV`/`EnqueteWriter` (como `ChamadaCSV`), `MainViewModel+Enquete` (liga manager, servidor e tela), `EnquetePanelView` (quinta aba "Enquete"; ícone `radio_button_checked`, porque a fonte reduzida não tem "poll"). Web: `poll-panel.js`.
- **Protocolo (só acréscimos; nada existente muda):**
  - servidor para participantes: `POLL_OPENED {id, question, options:[{id,text}], multiple, anonymous}`; `POLL_RESULT {id, totals:{opcaoId:n}, voters}` (só a quem já votou; quem votou recebe o seu na hora e a turma, no máximo um por segundo por enquete, sempre com os últimos totais e com envio final garantido); `POLL_CLOSED {id, totals, voters}` (a todos).
  - participante para servidor: `POLL_VOTE {id, options:[opcaoId]}` (substitui o voto anterior).
  - `CONNECTED.poll`: retrato `{id, question, options, multiple, anonymous, state: "open"|"closed"}`, com `totals`/`voters` só se `closed`. Um só vocabulário no fio: `open`/`closed` (os nomes em português ficam dentro do Swift). O contrato está travado por literais JSON idênticos em `EnqueteTests.swift` ("Contrato do fio") e em `poll-panel.test.js`/`main-messages.test.js`.
  - **O servidor nunca manda o voto de ninguém, nem o do próprio dono (não existe `mine`).** O navegador guarda o seu voto (sessionStorage, chave por id da enquete), mostra "Você votou em: ..." e, depois de reconectar e identificar, se a enquete segue aberta, **reenvia o `POLL_VOTE`** (idempotente: substitui, e religa o voto à identidade atual). Ao identificar, o servidor só reenvia o `POLL_CLOSED` de enquete já encerrada.
  - Os totais da enquete aberta vão só às conexões de pessoas que votaram; com a enquete encerrada, a todos.
- **Validação no servidor (obrigatória):** identificado (nome validado), no máximo 10 `POLL_VOTE` a cada 10 s **por IP** (reconectar não zera a conta), JSON torto ou tipos errados ignorados, `id` e ids de opção de até 64 caracteres, no máximo 6 ids; depois o manager confere enquete aberta, `id` igual, opções da própria enquete, sem repetição, 1 para única e 1..N para múltipla. Voto recusado devolve ao participante o estado certo (`POLL_CLOSED` ou `POLL_OPENED`).
- **CSV ao fim da transmissão** (se houve enquete): `~/Documents/AulaCast/Enquetes/enquetes-AAAA-MM-DD-HHmm.csv` (`PastasDoApp.enquetes`), `;`, UTF-8 com BOM, CRLF, nunca sobrescreve (`-2`...), gravado depois de a tela mostrar tudo parado e fora da thread principal. Colunas `Enquete;Tipo;Votos anônimos;Opção;Votos;Percentual;Quem votou`, uma linha por opção; Percentual = fatia de quem votou (inteiro, ex. `40%`); "Quem votou" lista os nomes (` / `) nas nominais e fica **vazio** nas anônimas. Texto digitado é escapado e fórmulas são neutralizadas. Aviso (snackbar) "Enquetes salvas (N)", igual ao da lista de presença; os dois entram numa fila e aparecem um depois do outro.

## Consequências
- Participantes novos na rede enxergam a enquete aberta no `CONNECTED`; clientes antigos ignoram as mensagens `POLL_*` (acréscimos).
- Na enquete nominal o nome fica no CSV, no Mac do anfitrião; na anônima o servidor ainda sabe quem votou (para impedir voto duplo) mas nada disso é exibido nem gravado com nome.
- **Limites honestos da identidade:** é por nome/IP, como a lista de presença, sem autenticação. Duas pessoas atrás do mesmo IP dividem um voto; alguém pode digitar o nome de outro participante e assumir a identidade dele (por isso o servidor não devolve o voto: quem se passa por outro não descobre o que ele escolheu, mas pode trocar o voto dele, e na enquete aberta recebe os totais). Homônimos em IPs diferentes e conectados juntos contam como dois votos.
- Enquete anônima não guarda nome de quem votou nem em memória; só a nominal guarda (lista do painel e CSV).
- O histórico vai ao CSV ao fim da transmissão e quando a sala é fechada de propósito. **Limite conhecido:** enquetes feitas só na sala de espera e perdidas porque o app foi encerrado sem fechar a sala (ou a sala caiu) não geram arquivo.
- **Não verificado:** navegador real, rede real, clique do snackbar no Finder, layout da aba na janela mínima (a barra de baixo ganhou um botão).

## Alternativas
- Voto por conexão (mais simples): duplica o voto de quem abre dois navegadores; descartado.
- Devolver `mine` pelo servidor após o IDENTIFY: vazaria o voto a quem digitasse o nome de um participante que saiu; descartado (o navegador guarda e reenvia).
- Totais para todos desde a abertura: induz o voto pelo que a maioria faz; descartado.
- Tempo limite e "totais ao vivo" ligável: o protótipo tinha; removidos para simplificar.
- Enquete como mensagem de chat: perde estado, voto e histórico.

## Acessibilidade e Material Design 3 (revisão)

Uma revisão de design (Mac e navegador) e de código apontou e corrigiu: opções de voto com 48 px, controle de 20 px, borda de 3:1 e seleção com borda de 2 px; grupo de opções como `radiogroup`/`group` rotulado pela pergunta; barras com `role="progressbar"` e `aria-valuetext`; região `role="status"` que anuncia nova enquete, voto enviado e encerramento; foco devolvido ao título depois de votar, mudar o voto ou encerrar; marca "✓ Seu voto" além da cor; chips de tipo também para o participante; botão de envio fixo no rodapé. No Mac: campos com foco de 2 pt, estado e texto de erro junto do campo (que some ao editar), contadores nas opções, interruptor M3 com trilho primário, rótulos de acessibilidade, confirmação ao encerrar e respeito a "reduzir movimento".

O nome da aba é "Enquetes" no Mac (lista de realizadas) e "Enquete" no navegador (o participante vê as abertas empilhadas, a mais nova primeiro); a diferença é intencional. Fica fora de escopo o anfitrião decidir quando o resultado aparece (como no Meet e no Slido).
