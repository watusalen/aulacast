# AulaCast

Transmita a tela do seu Mac para qualquer navegador da mesma rede. Quem assiste não instala nada, e
nada depende da internet.

Feito para lugares onde a internet é fraca ou bloqueada: sala de aula, treinamento, reunião,
laboratório, suporte técnico.

## Recursos

- **Tela inteira ou uma janela**, trocável durante a transmissão, com apps ocultos quando você quiser
- **Vídeo leve:** H.264 por hardware, com reserva automática para navegadores antigos
- **Sala de espera:** quem chega antes vê o aviso e entra sozinho quando a transmissão começa
- **Lista de presença** em CSV, com o tempo que cada pessoa passou vendo a tela
- **Chat** com o anfitrião, mensagem fixada e **levantar a mão**
- **Enquete** ao vivo, de escolha única ou múltipla
- **Arquivos** nos dois sentidos: o anfitrião compartilha e o participante envia
- **Vinte-e-um**, um jogo de cartas para a sala de espera e as pausas
- **Página do participante** para computador e celular, com tela cheia e reconexão automática

## Como usar

1. Abra o AulaCast no Mac. Na primeira vez, autorize a **Gravação de Tela** quando o app pedir.
2. Os participantes, na mesma rede (Wi-Fi ou cabo), abrem **`aulacast.local`** no navegador. Se o
   nome não abrir, use o botão **Copiar link** do app e mande o endereço com o IP.
3. Cada um digita o nome e espera na sala de espera.
4. Escolha a tela ou a janela e clique em **Iniciar transmissão**. Dá para pausar a qualquer momento.
5. Clique em **Encerrar transmissão** ao terminar. A lista de presença fica em
   `Documentos/AulaCast/Listas de presença`.

## Requisitos

- **Quem transmite:** Mac com macOS 13 (Ventura) ou mais recente.
- **Quem assiste:** navegador atual (Chrome, Edge, Firefox ou Safari), no computador ou no celular,
  na mesma rede do Mac.
- **Windows (em teste):** Windows 10 versão 1903 ou mais recente, ou Windows 11. O app de Windows tem o
  mesmo visual e as mesmas funções do Mac (ADR-015) e usa a mesma página do participante. Ainda falta a
  publicação na Microsoft Store e a conferida numa máquina real; o estado está em
  [windows/PROGRESSO.md](windows/PROGRESSO.md) e o plano em [docs/port-windows.md](docs/port-windows.md).

## Privacidade

Tudo fica no Mac de quem transmite. O AulaCast não envia nada para a internet nem para o
desenvolvedor: nomes, presença e métricas da sessão são gravados só em `Documentos/AulaCast`.

## Suporte e desenvolvimento

- Compilar, testar e publicar: [docs/desenvolvimento.md](docs/desenvolvimento.md)
- Port para Windows: [docs/port-windows.md](docs/port-windows.md)
- Requisitos, arquitetura e decisões: [docs/README.md](docs/README.md)

## Licença

Componentes de terceiros, com as licenças junto:
**Google Sans Flex** ([SIL Open Font License 1.1](src/web-assets/fonts/GoogleSansFlex-OFL.txt)) e
**Material Symbols Rounded** ([Apache License 2.0](src/web-assets/fonts/MaterialSymbols-LICENSE.txt)), © Google.
