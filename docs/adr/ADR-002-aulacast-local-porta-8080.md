# ADR-002: `aulacast.local` na porta 80, com a 8080 de reserva; redirecionamento por `pf` revertido

- **Status:** Proposto (retroativo: a decisão já está na main; falta a aprovação do usuário)
- **Relaciona:** RF-03, RF-05, RNF-05, RNF-09, UC-01, UC-02

## Contexto
Digitar um IP que muda a cada rede é ruim para a turma.

## Decisão
O app registra o nome `aulacast.local` por mDNS (`MDNSHostnameService`), e o painel mostra `aulacast.local:8080` com a sessão aberta. O IP:8080 segue como alternativa. O servidor tenta abrir a porta 80 direto (desde o macOS 10.14 um app comum abre portas baixas no endereço curinga, sem root; o sandbox da Mac App Store com `network.server` permite) e, se outro aplicativo a estiver usando, NÃO cai logo na 8080: a sala mostra o recado e tenta de novo sozinha (5 s, 10 s); só depois de 3 falhas seguidas usa a 8080. Motivo: quem digitou `aulacast.local` (porta 80) ficaria reconectando sem parar se a sala subisse em outra porta. Na 80 o painel mostra só `aulacast.local` (sem `:porta`); na 8080, `aulacast.local:8080`. A porta escolhida vale também para o anúncio Bonjour (`BonjourAdvertiserService`, no próprio listener). A cada tentativa o servidor espera ~0,5 s pelo socket antigo (o app anterior leva alguns segundos para soltar a porta).

## Consequências
- O aluno digita um nome estável. Em redes que bloqueiam mDNS, usa o IP, que o professor copia com "Copiar link" (UC-02, EX-00); o painel não o mostra durante a sessão.
- **Conflito de nome tratado sozinho:** o sistema não renomeia um registro único, ele avisa `NameConflict`. O `MDNSHostnameService` tenta `aulacast-2.local`, `-3` e assim por diante (até 20), só divulga o nome confirmado e o retira ao perdê-lo; sem nome, o painel mostra o IP. Verificado com três registros na mesma máquina; falta testar com dois Macs reais (pergunta 5 em `docs/01`, seção 4).
- O `:8080` só aparece quando a 80 está ocupada. Não verificado em dois Macs reais nem com o app assinado para a Mac App Store.

## Alternativas
- Redirecionar a porta 80 para a 8080 por `pf` para esconder o `:8080`: foi implementado e **revertido** (commit `0d38433`; comentário em `MainViewModel.swift:21-24`). O motivo detalhado está nesse commit e não foi reexaminado aqui.
