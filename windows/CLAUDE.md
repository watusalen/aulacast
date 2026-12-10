# AulaCast para Windows: guia do port

Este diretório é o app de Windows do anfitrião, em C# e .NET 8 (ADR-014). Plano, fases e riscos em
`docs/port-windows.md`; comece por ele e faça uma fase por vez.

## Regras
- **O Mac é a referência.** Antes de portar algo, leia o Swift equivalente em `src/sources/aulacast/` e
  porte os testes dele (`src/tests/aulacast-tests/`) junto. Comportamento diferente do Mac é defeito,
  a não ser que um ADR diga o contrário.
- **Não mexer no app de Mac** (`src/sources`, `src/tests`, `scripts/`) num trabalho do port. Se o port
  revelar um defeito no Mac, avise o titular.
- **A página do participante é uma só** (`src/web-assets`). Não copie para `windows/`; o build do app
  aponta para ela. Mudança nela precisa passar em `node --test` e funcionar no Mac também.
- **O protocolo é o contrato:** `docs/04-arquitetura-e-design.md`, seção 3. Mensagem nova ou mudada
  entra lá antes do código.
- **Tudo que não depende do Windows vai para `AulaCast.Core`** (`net8.0`), para testar no Linux. Só
  captura, codificador, mDNS e telas ficam no projeto de Windows.
- Texto da interface em português do Brasil, sem ponto final nas frases curtas. O vocabulário é
  **anfitrião**, **participante**, **transmissão** e **lista de presença** (ADR-008).
- Commits em Conventional Commits, em português. Branch por fase e PR para a `main`; nada de push
  direto na `main` nem push forçado.
- **Todo PR passa por revisão e a branch é apagada depois.** Fluxo de cada branch:
  1. abrir a branch a partir da `main` e o PR para a `main`;
  2. um agente revisor confere o PR contra o código (o Mac é a referência) e publica **um
     comentário no PR** com o veredito ("Aceito" ou "Mudanças necessárias") e o motivo;
  3. aplicar as mudanças pedidas e as sugestões pequenas;
  4. fazer o merge na `main` e **apagar a branch** no GitHub.
- **O comportamento do Mac é o contrato, inclusive o que parece estranho.** Os pontos listados em
  `docs/04-arquitetura-e-design.md`, seção 3.19, foram decididos pelo titular: o Windows reproduz
  igual. Não "corrigir" no port; mudar exige ADR.
- Nunca colocar certificado, chave ou senha no repositório (o mesmo vale para a assinatura do MSIX).

## Testes
```bash
cd windows && dotnet test tests/AulaCast.Core.Tests     # núcleo (Linux ou Windows)
cd src/web-assets && node --test "tests/*.test.js"      # página do participante
```
O CI (`.github/workflows/windows.yml`) roda os dois em Linux e Windows a cada PR.

## Estrutura
```
windows/
  src/AulaCast.Core/          # regras, estado, protocolo, servidor, mDNS, H.264 (net8.0, sem Windows)
  src/AulaCast.Plataforma/    # captura, Media Foundation, JPEG, miniaturas, sono, Wi-Fi (só Windows)
  src/AulaCast.App/           # app WinUI 3: telas M3 em C# (Interface/), capturas do CI, MSIX
  tests/AulaCast.Core.Tests/  # xUnit, espelhando os testes Swift
  tools/AulaCast.Sonda/       # sonda do CI: captura real, H.264 e JPEG no windows-latest
  scripts/preparar-nuvem.sh   # instala o .NET na sessão da nuvem (gancho em .claude/settings.json)
  scripts/gerar-icones.py     # ícones do app e do MSIX, gerados no build (Pillow)
  scripts/gerar-fontes.py     # instâncias estáticas das fontes da página (fontTools)
  PROGRESSO.md                # estado do port, decisões e o que falta
```

## Telas (ADR-015)
- Visual do Mac: Material 3 Expressive, não Fluent. Tokens em `Interface/M3.cs`, componentes em
  `Interface/Componentes.cs`; cada tela SwiftUI tem uma classe com o nome apontando a origem.
- Sem `.xaml`: tudo em C#, para compilar no Linux. Para conferir o app aqui:
  ```bash
  pip install fonttools && python3 windows/scripts/gerar-fontes.py src/web-assets/fonts windows/src/AulaCast.App/obj/fontes
  cd windows/src/AulaCast.App && dotnet build -p:Platform=x64 -p:RuntimeIdentifier=win-x64 -p:WindowsPackageType=None \
    -p:AppxGeneratePriEnabled=false -p:WindowsAppSDKSelfContained=false
  ```
- Tela nova ou mudada ganha uma cena em `Capturas.cs` (dados de `Demo.cs`); o CI salva os PNG no
  artefato `capturas`. Compare com o SwiftUI antes de dar por pronta.
