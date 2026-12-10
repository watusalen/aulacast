# ADR-012: A enquete aberta atravessa o início da transmissão

- **Status:** Proposto (implementado na branch `integracao-teste`; **sem teste em navegador nem rede reais**)
- **Substitui em parte:** ADR-011 (a regra "o início de uma transmissão encerra a enquete aberta")
- **Relaciona:** RF-22, UC-12, ADR-005 (identidade por pessoa), ADR-010 (sala de espera)

## Contexto
O ADR-011 encerrava a enquete aberta na sala de espera quando a transmissão começava, porque o `ledger.reset()` apaga quem já saiu: quem votou, saiu e voltasse ganharia id novo e poderia votar de novo. Na prática isso atrapalha: o anfitrião abre a enquete na espera e vê ela sumir ao iniciar.

## Decisão
- A enquete aberta **continua aberta** quando a transmissão começa: votos, painel e o retrato do `CONNECTED` ficam, e ninguém recebe `POLL_CLOSED` nessa hora.
- O `ledger.reset(preservando:)` mantém, mesmo desconectadas, as pessoas da enquete (quem votou e quem ainda faltava), com id e registro de conexões. Quem votou, saiu e voltou continua a mesma pessoa e só troca o voto.
- A enquete segue encerrando ao parar a transmissão, na queda da captura e ao fechar a sala (como no ADR-011). Sem enquete aberta, o retrato do `CONNECTED` é limpo como antes.
- **Contagem por pessoa:** "x de y votaram" usa quem votou mais toda pessoa com nome que teve conexão enquanto a enquete esteve aberta (`Enquete.turma`). Quem cai e volta é uma pessoa só; quem saiu sem votar continua entre os que não votaram. Em enquete nominal, tocar na linha abre um pop-up com todos e o status de cada um, e o perfil abre ao tocar na pessoa. Na anônima não há lista.

## Consequências
- Pessoas preservadas que não estão mais conectadas aparecem na presença da transmissão com tempo zero.
- **Limite:** não foi verificado em navegador real que a página do participante mantém a enquete aberta ao receber o início da transmissão.
