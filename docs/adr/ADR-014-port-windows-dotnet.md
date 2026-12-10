# ADR-014: Port para Windows em C# e .NET 8, na pasta `windows/` do mesmo repositório

- **Status:** Proposto
- **Data:** 10/12/2026

## Contexto

O AulaCast vai ser vendido e precisa de uma versão de Windows para o anfitrião. O app de Mac é Swift
com frameworks só da Apple (ScreenCaptureKit, VideoToolbox, Network.framework, SwiftUI), então não há
como reaproveitar o código do anfitrião. A página do participante e o protocolo, por outro lado, já
são independentes de sistema. O trabalho vai ser feito em boa parte por sessões na nuvem, que rodam
em Linux e não abrem um app de Windows.

## Decisão

- **Linguagem:** C# com .NET 8 (versão de suporte longo). Telas em WinUI 3, captura por
  `Windows.Graphics.Capture`, H.264 por Media Foundation, servidor com Kestrel.
- **Separação:** um núcleo (`AulaCast.Core`, `net8.0`) com regras, estado, protocolo, servidor e
  empacotador fMP4, que compila e testa no Linux. Só captura, codificador, mDNS e telas ficam no projeto
  de Windows.
- **Repositório:** pasta `windows/` neste repositório. A página do participante (`src/web-assets`) é
  servida pelos dois apps a partir da mesma pasta, sem cópia versionada.
- **Referência:** o app de Mac define o comportamento. Cada parte portada leva os mesmos casos de teste
  do Swift.
- **Verificação:** CI no GitHub Actions, com o núcleo testado em Linux e Windows e a página testada com Node.

## Alternativas consideradas

- **Rust ou C++:** acesso direto às APIs do Windows, mas o núcleo e as telas custariam bem mais, e o
  ecossistema de UI nativa é mais fraco.
- **Electron ou Tauri** com a página atual: telas rápidas, mas captura e H.264 por hardware continuariam
  nativos, e o app ficaria pesado para as máquinas modestas que o projeto mira.
- **Repositório separado:** isola o Windows, mas duplica a página do participante e os documentos, e o
  protocolo tende a divergir.

## Consequências

- Duas bases de código do anfitrião para manter; o protocolo documentado em `docs/04` vira o contrato
  entre elas.
- Mudança na página do participante precisa funcionar nos dois apps (o CI roda os testes da página).
- O app de Windows só é conferido de verdade numa máquina Windows; a nuvem cobre núcleo e servidor.
- Plano e riscos em [port-windows.md](../port-windows.md).
- Atualização durante o port: o servidor ficou sobre `System.Net.Sockets`, com o HTTP/1.1 escrito à mão
  como no Mac, e não Kestrel (decisão 7 de `windows/PROGRESSO.md`); o visual das telas está no ADR-015.
