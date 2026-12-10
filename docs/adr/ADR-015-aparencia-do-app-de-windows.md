# ADR-015: App de Windows com o visual do Mac (Material 3 Expressive), telas em C#

- **Status:** Proposto
- **Data:** 10/12/2026

## Contexto

O WinUI 3 vem com o Fluent, o desenho da Microsoft. O app de Mac usa Material 3 Expressive no desenho
do Google Meet (`src/sources/aulacast/views/Material`), com Google Sans Flex e Material Symbols Rounded.
O titular quer o mesmo visual e as mesmas funcionalidades nos dois apps. Boa parte do port é feita em
sessões na nuvem, que rodam em Linux, onde o compilador de XAML do WinUI não roda.

## Decisão

- **Material 3, não Fluent.** Os tokens do `M3.swift` (cores claras e escuras, cantos, tipos, molas)
  viram `Interface/M3.cs`. Os componentes do Mac (botão, botão de ícone com contador, interruptor,
  grupo conectado, campo contornado, snackbar, cartões) foram refeitos sobre `Grid` e `Border`, com a
  camada de estado do M3 (8% no hover, 10% ao apertar). Os controles do Fluent só aparecem por baixo
  (caixa de texto sem fundo nem borda, `ContentDialog` com as cores e os cantos do M3).
- **Uma tela do Windows para cada tela SwiftUI**, com o mesmo layout, textos e estados:
  `MainDashboardView` → `PainelPrincipal`, `SourcePickerView` → `PainelApresentar`, `ChatPanelView` →
  `PainelChat`, `FerramentasPanelView` → `PainelFerramentas`, `StudentListView` → `PainelParticipantes`,
  `StudentDetailOverlay` → `PerfilDoParticipante`, `SharedFilesPanelView` e `RecebidosPanelView` →
  `PainelArquivos`, `ConfiguracoesDeRecebimentoView` → `PainelConfiguracoes`, `EnquetePanelView` →
  `PainelEnquetes`, `JogoPanelView` → `PainelJogo`, `QualitySettingsView` → `Qualidade`, `SobreView` →
  `Sobre`, `M3Snackbar` → `Snackbar`.
- **Telas em C#, sem `.xaml`.** Assim o app inteiro compila no Linux (o pacote e o PRI só no Windows),
  e as sessões na nuvem conferem o código antes do CI. O `Main` é o do app e o provedor de metadados
  dos controles é ligado à mão.
- **Fontes geradas no build.** O XAML não escolhe eixos de fonte variável, e o Mac usa peso, tamanho
  óptico e preenchimento. `windows/scripts/gerar-fontes.py` (fontTools) cria instâncias estáticas das
  fontes de `src/web-assets/fonts` em `obj/fontes`: texto 400, 500 e 600 e ícones vazados e cheios.
  Os ícones vão pelo código do glifo, como no Mac; os poucos que faltam na fonte reduzida são
  desenhados (os mesmos traços do Mac).
- **Menus.** Sem barra de menus no Windows: "Sobre o AulaCast" e "Mostrar pasta de dados no Explorador"
  vão para o menu da janela (Alt+Espaço), e os atalhos do Mac viram Ctrl+Shift+D, Ctrl+W e Ctrl+Alt+I.
- **Prova visual no CI.** `AulaCast.exe --capturas <pasta>` monta cada cena com o view model de verdade e
  servidor e captura de exemplo, e salva um PNG por tela, em 1280×800, como artefato do CI.

## Alternativas consideradas

- **Fluent (o padrão do WinUI):** menos código, mas o app de Windows ficaria com outra cara, outros
  ícones e outra tipografia, e o material de divulgação e suporte precisaria de duas versões.
- **Telas em XAML:** o jeito usual do WinUI, mas só compila no Windows; cada ajuste de tela feito na
  nuvem dependeria de uma volta inteira do CI para saber se compila.
- **Fontes variáveis direto:** o XAML usa só a instância padrão (peso 400, ícone vazado); o peso 500
  dos títulos e os ícones cheios do estado ativo se perderiam.

## Consequências

- Os componentes M3 são nossos: correção de acessibilidade (nomes, foco, Enter e Espaço) e de
  animação fica por nossa conta, e foi feita junto (o "reduzir movimento" do Mac é o "efeitos de
  animação" do Windows).
- Mudança de tela no Mac precisa ser repetida no Windows; os nomes das classes apontam a origem.
- Não há capturas do Mac no repositório: a comparação é com o código SwiftUI. Uma conferida lado a lado
  numa máquina real fica para o titular.
