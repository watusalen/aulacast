# Histórias de Usuário (User Stories) & Critérios de Aceite
## Projeto: AulaCast - Transmissão de Tela em Rede Local (IFPI)

---

### US-01: Início Rápido da Transmissão de Tela
- **Como** Professor de Computação do IFPI,
- **Eu quero** iniciar a transmissão da minha tela em 1 clique no meu Mac,
- **Para que** eu possa mostrar o código que estou escrevendo sem perder tempo configurando equipamentos ou depender do projetor da sala.

#### Critérios de Aceite (Gherkin):
```gherkin
Cenário: Iniciar transmissão com sucesso
  Dado que o aplicativo AulaCast está aberto no meu Mac
  E as permissões de Gravação de Tela do macOS estão ativadas
  Quando eu selecionar a fonte "Monitor Principal" e clicar em "Iniciar Transmissão"
  Então o status do aplicativo deve mudar para "Transmitindo" em verde
  E o endereço IP/URL da sala deve ser exibido com destaque na tela (durante a sessão, aulacast.local:8080; antes dela, o IP, ex: 192.168.1.15:8080)
  E a captura de tela deve consumir menos de 15% de CPU.
  # Nota: a medição atual é ~16% de um núcleo (monitor 1470x956, 30 fps; docs/04). Meta em aberto (docs/01, RNF-03).
```

---

### US-02: Acesso Imediato via Navegador Web (Contornando o Firewall Institucional)
- **Como** Aluno do laboratório do IFPI,
- **Eu quero** acessar a transmissão da aula digitando apenas o endereço web local fornecido pelo professor,
- **Para que** eu possa assistir à aula em qualquer computador (Linux/Windows) sem depender da internet externa e sem ser bloqueado pelo firewall da instituição (que impede o uso de Discord, Meet ou Zoom).

#### Critérios de Aceite (Gherkin):
```gherkin
Cenário: Acesso ao player web pelo aluno em rede com firewall restrito
  Dado que o professor iniciou a transmissão na rede local da sala
  E a rede de internet da instituição está instável ou com firewall bloqueando serviços de chamadas externas
  Quando eu abrir o navegador Chrome ou Firefox no Linux do laboratório
  E digitar o endereço local "aulacast.local:8080" (ou o IP, "192.168.1.15:8080")
  Então a página web do AulaCast deve carregar em menos de 2 segundos via tráfego exclusivamente local
  E a transmissão de tela do professor deve ser exibida no player central sem bloqueios.
```

---

### US-03: Transmissão de Janela Específica de Aplicativo
- **Como** Professor,
- **Eu quero** selecionar para transmitir apenas a janela do Xcode (ou VS Code),
- **Para que** meus alunos vejam apenas o ambiente de desenvolvimento e minhas notificações pessoais/e-mails continuem privados.

#### Critérios de Aceite (Gherkin):
```gherkin
Cenário: Transmitir apenas uma janela específica
  Dado que eu tenho o Xcode e o Safari abertos no meu Mac
  Quando eu abrir a lista de fontes de captura no AulaCast
  E selecionar especificamente a janela "Xcode - ProjetoFinal"
  Então o streaming enviado para os alunos deve conter apenas o conteúdo dessa janela do Xcode
  E quaisquer outras janelas sobrepostas ou áreas da área de trabalho não devem ser visíveis para os alunos.
```

---

### US-04: Notificação de Dúvida ("Levantar a Mão") e US-05: Acompanhar Dúvidas da Turma
**Como** aluno, **quero** levantar a mão sem precisar escrever, **para que** o professor saiba que tenho uma dúvida.
**Como** professor, **quero** ver quem levantou a mão, na ordem, e abaixá-la depois de atender, **para que** ninguém fique esquecido.

Retiradas numa rodada anterior e de volta a pedido da turma, agora como um ícone discreto no chat do aluno.

---

### US-06: Identificação do Aluno na Entrada
- **Como** Professor,
- **Eu quero** que cada aluno informe o nome antes de assistir,
- **Para que** eu saiba exatamente quem está na aula, e não apenas quantos dispositivos se conectaram.

#### Critérios de Aceite (Gherkin):
```gherkin
Cenário: Aluno entra na aula identificado
  Dado que eu abri o endereço da sala no navegador
  Quando eu informar o nome "Ana Beatriz Sousa"
  Então a transmissão deve ser liberada para mim
  E meu nome deve aparecer na lista do professor.

Cenário: Nome não preenchido
  Dado que eu estou na tela de entrada
  Quando eu enviar o formulário com o campo vazio
  Então devo ver a mensagem "Digite seu nome para entrar."
  E a transmissão não deve ser liberada.

Cenário: Validação também no servidor
  Dado que um cliente adulterado envia um IDENTIFY sem nome direto pelo WebSocket
  Então o servidor deve recusar a identificação
  E o aluno não deve aparecer na lista de presença.
```

---

### US-07: Chat Local para Perguntas Textuais
- **Como** Aluno reservado,
- **Eu quero** enviar uma pergunta em texto no chat da sala,
- **Para que** eu possa colar uma linha de código que está dando erro e pedir auxílio.

#### Critérios de Aceite (Gherkin):
```gherkin
Cenário: Envio de mensagem no chat local
  Dado que estou com a página da aula aberta
  Quando eu digitar "Professor, qual a diferença entre let e var?" e pressionar Enter
  Então a mensagem deve aparecer no meu próprio histórico
  E o professor deve recebê-la no aplicativo dele
  E, com a opção de chat entre alunos desligada (padrão), nenhum colega deve ver essa mensagem.

Cenário: Resposta do professor
  Dado que o professor respondeu no chat do aplicativo
  Então todos os alunos conectados devem ver a resposta.
```

---

### US-08: Reconexão Automática em caso de Oscilação de Sinal
- **Como** Aluno em um computador com Wi-Fi oscilando,
- **Eu quero** que a página tente reconectar sozinha se o sinal cair por alguns segundos,
- **Para que** eu não precise ficar recarregando a página manualmente.

#### Critérios de Aceite (Gherkin):
```gherkin
Cenário: Reconexão transparente após queda de sinal
  Dado que a conexão Wi-Fi do aluno oscilou e perdeu pacotes WebSocket por 3 segundos
  Quando a conexão for restaurada pelo sistema operacional
  Então o cliente Web deve reconectar automaticamente ao servidor do professor em até 2 segundos
  E o vídeo deve voltar a ser reproduzido sem necessidade de dar F5 na página.

Cenário: Queda longa da rede
  Dado que a rede do laboratório ficou fora por mais de um minuto
  Quando ela voltar
  Então o cliente deve continuar tentando em intervalos maiores e reconectar sozinho
  E a turma não deve precisar recarregar a página.

Cenário: Queda apenas do fluxo de vídeo
  Dado que o vídeo trafega numa conexão separada do canal de mensagens
  Quando somente a conexão de vídeo cair, permanecendo o WebSocket ativo
  Então o cliente deve restabelecer o vídeo por conta própria
  E a imagem não deve ficar congelada indicando "Conectado".
```

---

### US-09: Saber Quem Está Realmente Assistindo
- **Como** Professor,
- **Eu quero** distinguir os alunos que estão com a aula à vista dos que apenas deixaram a página aberta,
- **Para que** a lista de presença reflita quem está de fato acompanhando.

#### Critérios de Aceite (Gherkin):
```gherkin
Cenário: Aluno sai da tela da aula
  Dado que a aluna "Ana Beatriz" está assistindo à transmissão
  Quando ela minimizar a janela, trocar de aba ou clicar em outro aplicativo
  Então a linha dela deve passar a exibir o ícone de olho cortado
  E o contador de alunos assistindo deve diminuir em 1.

Cenário: Aluno retorna à aula
  Dado que a aluna "Ana Beatriz" estava fora da tela da aula
  Quando ela voltar para a página da transmissão
  Então a linha dela deve voltar a exibir o ícone de olho aberto
  E o contador de alunos assistindo deve aumentar em 1.
```

---

### US-10: Receber Arquivos do Professor (RF-17)
- **Como** Aluno,
- **Eu quero** baixar pela página da aula os arquivos que o professor compartilhar,
- **Para que** eu tenha o material (lista de exercícios, projeto inicial, slides) sem depender de internet, e-mail ou pendrive.

#### Critérios de Aceite (Gherkin):
```gherkin
Cenário: Professor compartilha um arquivo durante a aula
  Dado que estou assistindo à aula
  Quando o professor compartilhar "Lista 3.pdf"
  Então devo ver "Lista 3.pdf" em "Arquivos do professor", com o tamanho
  E ao tocar nele o navegador deve baixar o arquivo com esse nome.

Cenário: Professor para de compartilhar
  Dado que "Lista 3.pdf" está na minha lista
  Quando o professor remover o arquivo
  Então ele deve sumir da minha página
  E o link antigo não deve mais baixar nada.
```

---

### US-11: Conversa Aberta entre Alunos (RF-18)
**Status: Proposto (já implementado na main).**
- **Como** Professor,
- **Eu quero** liberar, quando eu decidir, que os alunos vejam as mensagens uns dos outros,
- **Para que** a turma possa tirar dúvidas entre si sem eu ter de repetir cada resposta.

#### Critérios de Aceite (Gherkin):
```gherkin
Cenário: Opção desligada por padrão
  Dado que acabei de abrir o AulaCast
  Então a conversa entre alunos deve estar desligada
  E as mensagens dos alunos só chegam a mim.

Cenário: Professor liga a conversa entre alunos
  Dado que há alunos conectados e o chat está ligado
  Quando eu ligar "chat entre alunos"
  Então os alunos devem ser avisados na hora
  E a mensagem de um aluno deve aparecer para toda a turma, sem duplicar para quem a escreveu.
```

---

### US-12: Ocultar Apps da Transmissão (RF-19)
**Status: Proposto.**
- **Como** Professor transmitindo o monitor inteiro,
- **Eu quero** tirar da transmissão apps que não devem aparecer (e-mail, mensagens),
- **Para que** eu possa compartilhar a tela sem expor o que é pessoal, mesmo em tela cheia.

#### Critérios de Aceite (Gherkin):
```gherkin
Cenário: Ocultar um app
  Dado que transmito o monitor
  Quando eu clicar com o botão direito no cartão de um app e escolher "Ocultar da transmissão"
  Então o app deve sumir da imagem dos alunos, inclusive em tela cheia
  E a transmissão não deve ser interrompida.

Cenário: Escolha é lembrada
  Dado que ocultei um app
  Quando eu fechar e reabrir o AulaCast
  E iniciar a transmissão do monitor
  Então o app não deve aparecer na imagem dos alunos.
```

---

### US-13: Vídeo Fluido numa Turma de 40 (RNF-10)
**Status: Proposto.** Objetivo: o máximo possível (fps alto, latência baixa, banda por aluno baixa); sem número fixo, medido com as linhas `[Métricas]` (`docs/01`, RNF-10).
- **Como** Aluno numa sala com 40 colegas no mesmo Wi-Fi,
- **Eu quero** ver a tela do professor sem travar nem picotar,
- **Para que** eu consiga acompanhar o código e os slides, sem perder o que foi digitado.

#### Critérios de Aceite (Gherkin):
```gherkin
Cenário: Turma cheia
  Dado que 40 alunos estão conectados à mesma transmissão pelo Wi-Fi da sala
  Quando o professor transmitir
  Então cada aluno deve receber o máximo de quadros por segundo que a rede permitir (fps médio e mínimo no log `[Métricas]`)
  E a latência deve ser a menor possível
  E a banda por aluno deve ser menor que a do MJPEG nas mesmas condições
  E o texto na tela deve continuar legível.

Cenário: Aluno com sinal fraco
  Dado que um aluno tem Wi-Fi ruim
  Então a imagem dele pode ficar com menos qualidade ou fps
  Mas os outros 39 alunos não devem ser prejudicados.
```

---

### US-14: Tempo do aluno na aula (Proposto)
Como professor, quero ver quanto tempo cada aluno ficou na aula e com ela à vista, para saber quem acompanhou. Liga a RF-20 e UC-10. Um segundo navegador ou aba do mesmo IP é a mesma pessoa: uma linha só na lista, com "N conexões" na linha de apoio.
```gherkin
Cenário: Painel do aluno
  Dado que o aluno Ana está conectada e a transmissão corre
  Quando o professor clica na linha dela
  Então vê "Na aula", "Com a aula à vista", a porcentagem, as saídas, o maior trecho sem sair e as desconexões e voltas
  E durante uma pausa os tempos não avançam.
```

---

### US-16: Enquete (Proposto)
Como anfitrião, quero perguntar algo à turma e ver as respostas na hora, para decidir o rumo da aula. Liga a RF-22, UC-12 e ADR-011.
```gherkin
Cenário: Votar e acompanhar
  Dado que a transmissão está no ar e Ana e Bia estão identificadas
  Quando o anfitrião abre a enquete "Qual linguagem?" com as opções Swift e JS
  E Ana vota em Swift
  Então Ana vê as barras com 1 voto, Bia só vê as opções e o anfitrião vê "1 de 2 participantes votaram"

Cenário: Um voto por pessoa
  Dado que Ana votou em Swift no notebook
  Quando ela abre a página no celular e vota em JS
  Então a enquete conta 1 voto, o de JS

Cenário: Encerrar
  Quando o anfitrião para a transmissão com a enquete aberta
  Então ela é encerrada, todos veem o resultado e o arquivo enquetes-AAAA-MM-DD-HHmm.csv é salvo com o aviso "Enquetes salvas (1)"
```

---

### US-15: Chamada em CSV (Proposto)
Como professor, quero uma planilha de presença ao encerrar a aula, para lançar a chamada sem digitar. Liga a RF-21 e UC-11.
```gherkin
Cenário: Encerrar com alunos identificados
  Dado que Ana e Bia se identificaram na aula
  Quando o professor para a transmissão
  Então o arquivo lista-de-presenca-AAAA-MM-DD-HHmm.csv aparece em ~/Documents/AulaCast/Listas de presença
  E um aviso (sem botão) mostra "Lista dos participantes salva", e clicar nele mostra o arquivo no Finder.
```
