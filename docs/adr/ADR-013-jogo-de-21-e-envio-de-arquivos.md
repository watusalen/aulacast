# ADR-013: Jogo de 21 na sala de espera e envio de arquivos do participante

Status: Proposto

## Contexto
Na sala de espera (sala aberta, sem transmissão) o participante só aguarda. Também faltava um caminho
para o participante entregar um arquivo ao anfitrião.

## Decisão
### Jogo de 21
- O jogo se chama "Vinte-e-um" na interface (ícone de carta com espadas). Vem ligado por padrão; o anfitrião o
  desliga em Ferramentas > Jogos e define quantos jogam por mesa (2 a 6, padrão 4) com os botões − e +.
- O painel do anfitrião mostra uma mesa por vez, em feltro verde: fase e rodada, as cartas da banca (a segunda
  virada até a revelação), a frase do momento ("Vez de Ana") e, por jogador, aposta, cartas, total e estado
  (Na vez, Parou, Estourou, Blackjack, Ganhou +N…). Setas e pontos trocam de mesa. Abaixo, a fila e o ranking.
- O participante aperta "Jogar 21 enquanto espera" e entra numa fila; quando ela junta os lugares, abre uma
  mesa. Ninguém escolhe com quem joga. Só há participantes humanos; sem robôs.
- Regras: 4 baralhos, pedir, parar e dobrar (nas duas primeiras cartas, com saldo); sem dividir nem seguro;
  banca para em qualquer 17; blackjack paga 3:2; empate devolve a aposta; 15 s por jogada (parar sozinho);
  20 s para apostar. Pontos virtuais: 500 por pessoa, recarga a 500 se ficar abaixo de 10. Sem dinheiro.
- Quem sai deixa a mesa seguir sem ela e perde a aposta da rodada. Para voltar à mesma mesa perde 25% dos
  pontos e espera uma rodada. Mesa que esvazia fecha; voltar é pela fila, sem penalidade.
- A transmissão começar (ou o anfitrião desligar o jogo) tira todos da mesa na hora, sem penalidade.
- Ranking de quem mais ganhou: reinicia a cada aula (sala fechada de propósito); os participantes sempre o veem
  (não há opção de ocultar). A pessoa é a da lista de presença (mesmo IP = mesma pessoa).
- O servidor decide tudo (`JogoManagerService`, sem rede); o navegador só desenha o `GAME_STATE` e envia
  `GAME_JOIN`, `GAME_LEAVE`, `GAME_BET`, `GAME_ACTION`, com limite de 30 mensagens a cada 10 s por conexão.
  A carta fechada da banca nunca vai antes da hora.

### Envio de arquivos
- Fica na área "Arquivos" do participante (abas "Do anfitrião" e "Enviar ao anfitrião") e, no Mac, na aba
  "Dos participantes" (abrir, salvar em…, salvar todos).
- Duas etapas: `UPLOAD_REQUEST` (WebSocket, com nome já validado) devolve um bilhete de uso único e
  validade de 2 min; então `POST /upload/<bilhete>`, gravado em disco aos poucos.
- Limite padrão 10 MB por arquivo; o anfitrião escolhe 10, 25, 50, 100, 200 ou 500 MB em "Configurações
  avançadas" e pode desligar o recebimento. O navegador confere o tamanho antes; o servidor confere de novo
  (pedido, Content-Length e bytes recebidos). No máximo 4 envios simultâneos e 1 por pessoa.
- Destino: `Documentos/AulaCast/Recebidos/<data>/<participante>/` (dentro do contêiner no sandbox). O nome é
  limpo (sem caminho, sem controle, sem ponto inicial) e nunca sobrescreve.

## Consequências
- O jogo e o recebimento usam a identificação do `IDENTIFY`; quem não se identificou não participa.
- Nada sai para a internet; o estado do jogo vive só na memória do Mac.
- Pendente: revisar os textos da interface (vocabulário anfitrião/participante) e o teste com o App Sandbox.
