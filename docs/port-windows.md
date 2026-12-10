# Port do AulaCast para Windows

Decisão em [ADR-014](adr/ADR-014-port-windows-dotnet.md). O código fica em `windows/`; as regras de
trabalho para quem mexe nele (pessoa ou agente) estão em `windows/CLAUDE.md`.

## O que muda e o que fica

O participante não percebe diferença: a página dele (`src/web-assets`) e o protocolo (WebSocket JSON
e rotas HTTP) são os mesmos. O app do Mac é a referência de comportamento; o de Windows reescreve só
o lado do anfitrião.

| Mac (Swift) | Windows (C# / .NET 8) | Onde roda o teste |
| :--- | :--- | :--- |
| Regras e estado: `models/`, `managers/` | `AulaCast.Core` | Linux e Windows |
| Servidor HTTP/WebSocket (`Network.framework`) | `System.Net.Sockets`, HTTP escrito à mão como no Mac, no mesmo núcleo | Linux e Windows |
| Empacotador fMP4 (`FMP4Packager`) | Porte direto, no núcleo | Linux e Windows |
| Captura (`ScreenCaptureKit`) | `Windows.Graphics.Capture` | só Windows |
| H.264 por hardware (`VideoToolbox`) | Media Foundation (codificador H.264 do sistema) | só Windows |
| MJPEG de reserva (`CoreImage`) | `Windows.Graphics.Imaging` (`CodificadorJPEG`) | só Windows |
| Bonjour e `aulacast.local` (`MDNSHostnameService`) | Respondedor mDNS próprio no núcleo (`MdnsHostnameService`: sonda, anuncia, responde) | Linux e Windows |
| Telas SwiftUI (Material 3) | WinUI 3 com componentes M3 próprios, telas em C# (ADR-015) | compila no Linux; capturas no CI do Windows |
| Mac App Store (sandbox) | MSIX na Microsoft Store | só Windows |

## Fases

Cada fase termina com o CI verde (`.github/workflows/windows.yml`). As três primeiras dão para fazer
inteiras na nuvem, sem Windows; as duas últimas precisam de uma máquina Windows para conferir na tela.

**Estado:** as cinco fases estão feitas na branch `port-windows`, com o CI do Windows compilando o app,
abrindo cada tela (capturas como artefato), gerando o MSIX de teste e rodando a sonda de captura e
H.264. O detalhe, as decisões e o que falta conferir numa máquina real estão em `windows/PROGRESSO.md`.

0. **Base (feita).** Pasta `windows/`, CI no Linux e no Windows, regras do 21 portadas com os mesmos
   casos de teste do Swift.
1. **Contrato.** Documentar em `docs/04`, seção 3, as mensagens que faltam (`GAME_*`, `UPLOAD_*`,
   `STREAM_*`, `ENV`, `EVENT`) a partir do código Swift. Esse texto é o contrato dos dois apps.
2. **Núcleo.** Portar, cada um com os testes do Swift equivalentes: lista de presença e identidade
   (`AttendanceLedger`, `ChamadaCSV`), chat, enquete (`EnqueteManagerService`, `EnqueteCSV`), jogo
   (`JogoManagerService`), métricas e pastas de dados.
3. **Servidor.** Sockets TCP com o HTTP/1.1 do Mac (não Kestrel: ver a decisão 7 de `windows/PROGRESSO.md`) servindo `src/web-assets` (copiado no build, nunca duplicado no repositório)
   e as rotas `/ws`, `/stream.mp4`, `/stream`, `/arquivos/<id>` e `/upload/`. Porta 80 com reserva na
   8080 (ADR-002). Teste de ponta a ponta no Linux: um cliente WebSocket real faz IDENTIFY, chat,
   enquete e uma rodada de 21. Os testes da página (`node --test`) continuam valendo para os dois apps.
4. **Vídeo e rede no Windows.** Captura de monitor e de janela, H.264 por hardware empacotado em fMP4
   pelo núcleo, MJPEG de reserva, `aulacast.local` e anúncio do serviço. Conferir com navegadores reais
   na mesma rede.
5. **App.** Telas em WinUI 3 com o mesmo vocabulário e os mesmos fluxos do Mac, pacote MSIX e
   publicação na Microsoft Store.

## Riscos conhecidos

- **Firewall do Windows.** O MSIX declara as regras de entrada (TCP 80 e 8080, UDP 5353) para todos os
  perfis, porque o Wi-Fi de uma sala costuma ser "público". O exe solto (sem pacote) recebe a pergunta
  normal do Firewall na primeira vez. Conferir numa máquina real que a instalação pela loja não pergunta.
- **Porta 80.** O Windows não reserva portas baixas, mas o IIS ou outro serviço do `http.sys` pode
  estar ocupando a 80. Vale a mesma reserva na 8080 do Mac.
- **mDNS.** O próprio Windows já responde na porta 5353; publicar `aulacast.local` pode exigir a API do
  sistema em vez de um respondedor próprio. Conferir em Windows 10 e 11 antes de prometer o nome.
- **Codificador.** Nem toda máquina tem H.264 por hardware; o Media Foundation cai para o codificador
  por software, que pesa mais. Medir em máquina modesta.
- **Aparência (decidido).** O app de Windows segue o desenho do Mac, Material 3 Expressive, e não o
  Fluent do WinUI ([ADR-015](adr/ADR-015-aparencia-do-app-de-windows.md)). Os componentes M3 são
  nossos, então foco, leitor de tela e animações precisam ser conferidos numa máquina real.

## Como trabalhar na nuvem (claude.ai/code)

1. Em claude.ai/code, conecte o repositório `watusalen/aulacast`.
2. Ao abrir a sessão, o gancho de `.claude/settings.json` roda `windows/scripts/preparar-nuvem.sh`,
   que instala o .NET 8 se faltar. Se a rede do ambiente bloquear o download, libere o acesso à
   internet nas configurações do ambiente.
3. Peça uma fase por vez, por exemplo: "faça a fase 1 do docs/port-windows.md". Cada fase vai numa
   branch com PR para a `main`.

Comandos de teste:

```bash
cd windows && dotnet test tests/AulaCast.Core.Tests     # núcleo
cd src/web-assets && node --test "tests/*.test.js"      # página do participante
```
