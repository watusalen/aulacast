# Política de privacidade do AulaCast

Vale para o AulaCast para Mac e para Windows. Última atualização: 10 de dezembro de 2026.

## Resumo
O AulaCast transmite a tela de um computador (o **anfitrião**) para quem está na mesma rede local
(os **participantes**), que assistem pelo navegador. **Nada é enviado para a internet**: não há conta,
servidor externo, publicidade, rastreamento nem coleta de dados pelo desenvolvedor. O que o app grava
fica só no computador do anfitrião, nas pastas indicadas abaixo, e quem decide o que fazer com esses
dados é o anfitrião.

## O que fica no computador do anfitrião
Em `Documentos/AulaCast` (no Mac, dentro do contêiner do app):

- **Lista de presença** (`Listas de presença`, CSV): o nome que cada participante digitou, quando
  entrou e saiu e por quanto tempo assistiu.
- **Métricas da transmissão** (`Metricas`, JSONL): dados técnicos da sessão (qualidade do vídeo,
  quadros por segundo, uso de rede) e, por participante, o nome, o endereço IP na rede local e o
  navegador. Não há texto do chat nem títulos de janelas.
- **Enquetes** (`Enquetes`, CSV): as perguntas, as opções e os totais de votos.
- **Arquivos recebidos** (`Recebidos`): só os arquivos que um participante escolher enviar ao anfitrião,
  numa pasta com o nome dele.

As mensagens do chat passam pelo computador do anfitrião para chegar aos outros participantes, mas não
são gravadas.

O anfitrião pode apagar esses arquivos a qualquer momento. Desinstalar o app não apaga a pasta
`Documentos/AulaCast`.

## O que fica no navegador do participante
A página guarda no próprio navegador o nome digitado e o voto na enquete, só enquanto a aba está
aberta, e algumas preferências de exibição. Nada disso é enviado a terceiros.

## Rede
O app abre um servidor na rede local (portas 80 ou 8080) e anuncia o nome `aulacast.local` (mDNS). Ele
só fica acessível para aparelhos da mesma rede. A transmissão não é criptografada (é `http://`): use o
AulaCast em redes em que você confia.

## Dados de crianças e de terceiros
O AulaCast não pede dados além do nome digitado pelo participante. Se o app for usado com menores de
idade ou numa instituição, cabe ao anfitrião seguir as regras que se aplicam a ele (por exemplo, a LGPD)
ao guardar ou compartilhar a lista de presença e as métricas.

## Contato
Dúvidas ou pedidos sobre esta política: abra uma *issue* em
<https://github.com/watusalen/aulacast/issues>.

Mudanças nesta política serão publicadas nesta mesma página.
