import test from 'node:test';
import assert from 'node:assert';

/** DOM mínimo. `innerHTML` falha de propósito: nomes vêm do servidor e só podem entrar por textContent. */
function criarElemento(tag = 'div') {
  const el = {
    tag, className: '', textContent: '', hidden: false, disabled: false, type: '',
    filhos: [], attrs: {}, listeners: {},
    get firstChild() { return el.filhos[0] || null; },
    get lastChild() { return el.filhos[el.filhos.length - 1] || null; },
    set innerHTML(_) { throw new Error('innerHTML proibido'); },
    appendChild(f) { el.filhos.push(f); },
    removeChild(f) { el.filhos.splice(el.filhos.indexOf(f), 1); },
    setAttribute(n, v) { el.attrs[n] = v; },
    addEventListener(e, fn) { (el.listeners[e] ||= []).push(fn); },
    clicar() { (el.listeners.click || []).forEach((fn) => fn()); },
    querySelector(sel) { return todos(el).find((n) => n.className.split(' ').includes(sel.slice(1))) || null; }
  };
  return el;
}
globalThis.document = { createElement: criarElemento, getElementById: () => null };
const { GamePanel, descreverCarta, angulosDosLugares } = await import('../js/game-panel.js');

const todos = (n) => [n, ...n.filhos.flatMap(todos)];
function montar() {
  const raiz = criarElemento('div');
  const entrar = criarElemento('button');
  const enviadas = [];
  const painel = new GamePanel({ enviar: (m) => enviadas.push(m), raiz, botaoEntrar: entrar, relogio: () => 0, travaDeClique: 0 });
  const botao = (rotulo) => todos(raiz).find((n) => n.tag === 'button' && n.textContent === rotulo);
  return { painel, raiz, entrar, enviadas, botao, textos: () => todos(raiz).map((n) => n.textContent).filter(Boolean) };
}

const mesa = (extra = {}) => ({
  habilitado: true, estado: 'mesa', saldo: 450, lugares: 2, fichas: [10, 20, 50, 100],
  mesa: {
    id: 1, rodada: 1, fase: 'jogando', mensagem: 'Vez de Ana', restam: 12,
    banca: { cartas: ['10H', '??'], total: 10 },
    assentos: [
      { nome: 'Ana', voce: true, saldo: 450, aposta: 50, cartas: ['10S', '9S'], total: '19', estado: 'espera', vez: true },
      { nome: '<b>Bia</b>', voce: false, saldo: 480, aposta: 20, cartas: ['KD', '5C'], total: '15', estado: 'espera', vez: false }
    ],
    acoes: { pedir: true, parar: true, dobrar: true }
  },
  ...extra
});

test('descreverCarta traduz o código da rede', () => {
  assert.deepStrictEqual(descreverCarta('10H'), { fechada: false, valor: '10', naipe: '♥', vermelha: true });
  assert.strictEqual(descreverCarta('??').fechada, true);
  assert.strictEqual(descreverCarta('AS').naipe, '♠');
});

test('jogo ligado e fora da mesa mostra o botão de entrar; desligado, não', () => {
  const t = montar();
  t.painel.aplicarEstado({ habilitado: true, estado: 'fora' });
  assert.strictEqual(t.entrar.hidden, false);
  assert.strictEqual(t.raiz.hidden, true);
  t.entrar.clicar();
  assert.deepStrictEqual(t.enviadas, [{ type: 'GAME_JOIN' }]);
  t.painel.aplicarEstado({ habilitado: false, estado: 'fora' });
  assert.strictEqual(t.entrar.hidden, true);
});

test('com a transmissão no ar o jogo e o botão somem', () => {
  const t = montar();
  t.painel.aplicarEstado(mesa());
  assert.strictEqual(t.raiz.hidden, false);
  t.painel.transmissaoNoAr(true);
  assert.strictEqual(t.raiz.hidden, true);
  assert.strictEqual(t.entrar.hidden, true);
  t.painel.transmissaoNoAr(false);
  assert.strictEqual(t.raiz.hidden, false);
});

test('fila mostra as vagas preenchidas (sem texto de posição) e permite sair', () => {
  const t = montar();
  t.painel.aplicarEstado({ habilitado: true, estado: 'fila', fila: { posicao: 2, total: 2, lugares: 4 }, saldo: 500 });
  assert.ok(!t.textos().some((x) => x.includes('ª da fila') || x.includes('A mesa abre')));
  const vagas = todos(t.raiz).find((n) => n.className === 'jogo-vagas');
  assert.strictEqual(vagas.attrs['aria-label'], '2 de 4 lugares preenchidos');
  assert.strictEqual(vagas.filhos.filter((v) => v.className.includes('jogo-vaga-cheia')).length, 2);
  t.botao('Sair da fila').clicar();
  assert.deepStrictEqual(t.enviadas, [{ type: 'GAME_LEAVE' }]);
});

test('mesa: ações só ligadas na vez, jogadas saem no formato da rede', () => {
  const t = montar();
  t.painel.aplicarEstado(mesa());
  assert.strictEqual(t.botao('Pedir').disabled, false);
  t.botao('Pedir').clicar();
  t.botao('Parar').clicar();
  t.botao('Dobrar').clicar();
  assert.deepStrictEqual(t.enviadas.map((m) => m.payload.action), ['hit', 'stand', 'double']);
  const sem = mesa();
  sem.mesa.acoes = { pedir: false, parar: false, dobrar: false };
  t.painel.aplicarEstado(sem);
  assert.strictEqual(t.botao('Pedir').disabled, true);
});

test('mesa: nome do colega entra como texto, nunca como HTML', () => {
  const t = montar();
  t.painel.aplicarEstado(mesa());
  assert.ok(t.textos().includes('<b>Bia</b>'));
});

test('apostas: fichas acima do saldo ficam desligadas e a aposta sai com o valor', () => {
  const t = montar();
  const e = mesa({ saldo: 30 });
  e.mesa.fase = 'apostando';
  e.mesa.podeApostar = true;
  e.mesa.apostou = 0;
  t.painel.aplicarEstado(e);
  assert.strictEqual(t.botao('50').disabled, true);
  t.botao('20').clicar();
  assert.deepStrictEqual(t.enviadas[0], { type: 'GAME_BET', payload: { amount: 20 } });
});

test('quem saiu vê o custo de voltar e pode voltar', () => {
  const t = montar();
  t.painel.aplicarEstado({ habilitado: true, estado: 'fora', podeVoltar: true, penalidade: 25, saldo: 300 });
  assert.ok(t.textos().some((x) => x.includes('25%')));
  t.botao('Voltar à mesa').clicar();
  assert.deepStrictEqual(t.enviadas, [{ type: 'GAME_JOIN' }]);
});

test('ranking só aparece quando o servidor o manda', () => {
  const t = montar();
  t.painel.aplicarEstado(mesa());
  assert.ok(!t.textos().includes('Ranking da aula'));
  t.painel.aplicarEstado(mesa({ ranking: { top: [{ posicao: 1, nome: 'Ana', ganhos: 80, voce: true }], voce: { posicao: 1, ganhos: 80 }, total: 1 } }));
  assert.ok(t.textos().includes('Ranking da aula'));
  assert.ok(t.textos().includes('1. Ana · +80'));
});

test('lugares: você fica sempre embaixo à direita; com duas pessoas a outra fica embaixo à esquerda', () => {
  const p = (nomes, eu) => nomes.map((nome, i) => ({ nome, voce: i === eu }));
  assert.deepStrictEqual(angulosDosLugares(p(['Ana', 'Bia'], 0), 'm1'), [72, 108]);
  assert.deepStrictEqual(angulosDosLugares(p(['Ana', 'Bia'], 1), 'm1'), [108, 72]);
  for (let eu = 0; eu < 4; eu += 1) {
    const a = angulosDosLugares(p(['Ana', 'Bia', 'Caio', 'Duda'], eu), 'mesa 7');
    assert.strictEqual(a[eu], 72);
    assert.strictEqual(new Set(a).size, 4);
  }
  const tres = angulosDosLugares(p(['Ana', 'Bia', 'Caio'], 2), 'mesa 3');
  assert.strictEqual(tres[2], 72);
  assert.ok(tres.every((g) => [142, 108, 72, 38].includes(g)));
  assert.deepStrictEqual(angulosDosLugares(p(['Ana', 'Bia', 'Caio'], 2), 'mesa 3'), tres, 'o sorteio é estável');
});

test('descarte: as cartas recolhidas ficam no monte e aparecem ao clicar nele', () => {
  const t = montar();
  t.painel.aplicarEstado(mesa());
  const nova = mesa();
  nova.mesa.rodada = 2;
  nova.mesa.fase = 'apostando';
  nova.mesa.banca = { cartas: [], total: 0 };
  nova.mesa.assentos.forEach((a) => { a.cartas = []; a.total = ''; });
  t.painel.aplicarEstado(nova);
  const monte = todos(t.raiz).find((n) => n.tag === 'button' && n.className.split(' ').includes('jogo-descarte'));
  assert.ok(monte, 'o monte de descarte é um botão');
  monte.clicar();
  const textos = t.textos();
  assert.ok(textos.includes('Rodada 1'));
  assert.ok(textos.includes('5 cartas'), 'a carta fechada da banca não entra');
  assert.ok(textos.includes('K'));
  t.botao('Fechar').clicar();
  assert.ok(!t.textos().includes('Rodada 1'));
});

test('"Sua vez", "Vez de…" e "Na vez" ficam só para o leitor de tela; as outras mensagens aparecem', () => {
  const t = montar();
  t.painel.aplicarEstado(mesa());
  const msg = todos(t.raiz).find((n) => n.className.split(' ').includes('jogo-mensagem'));
  // Ana é quem olha e está na vez: a mensagem vira "Sua vez", só para o leitor de tela.
  assert.strictEqual(msg.textContent, 'Sua vez');
  assert.ok(msg.className.includes('jogo-so-leitor'));
  const outra = mesa();
  outra.mesa.mensagem = 'Façam suas apostas';
  outra.mesa.assentos[0].vez = false;
  t.painel.aplicarEstado(outra);
  assert.ok(!msg.className.includes('jogo-so-leitor'));
});

test('fora desta rodada: sem botões de jogada, e o selo explica', () => {
  const t = montar();
  const e = mesa();
  e.mesa.assentos[0] = { ...e.mesa.assentos[0], participa: false, vez: false, cartas: [], total: '', estado: 'fora' };
  t.painel.aplicarEstado(e);
  assert.strictEqual(t.botao('Pedir'), undefined);
  assert.ok(t.textos().includes('Fora desta rodada'));
});

test('tempo esgotado e aposta repetida aparecem no selo', () => {
  const t = montar();
  const e = mesa();
  e.mesa.assentos[0] = { ...e.mesa.assentos[0], estado: 'parou', tempoEsgotado: true, vez: false };
  e.mesa.assentos[1] = { ...e.mesa.assentos[1], apostaRepetida: true };
  t.painel.aplicarEstado(e);
  assert.ok(t.textos().includes('Tempo esgotado'));
  assert.ok(t.textos().includes('Aposta repetida'));
});

test('você saiu: diz quanto custa voltar em pontos', () => {
  const t = montar();
  t.painel.aplicarEstado({ habilitado: true, estado: 'fora', podeVoltar: true, penalidade: 25, saldo: 448 });
  assert.ok(t.textos().some((x) => x.includes('Voltar custa 112 pontos')));
});

test('descarte fica guardado quando a mesa é refeita (saiu e voltou)', () => {
  const t = montar();
  t.painel.aplicarEstado(mesa());
  const r2 = mesa();
  r2.mesa.rodada = 2;
  r2.mesa.fase = 'apostando';
  r2.mesa.banca = { cartas: [], total: 0 };
  r2.mesa.assentos = r2.mesa.assentos.map((a) => ({ ...a, cartas: [], total: '', vez: false }));
  t.painel.aplicarEstado(r2);
  t.painel.aplicarEstado({ habilitado: true, estado: 'fora', podeVoltar: true, penalidade: 25, saldo: 400 });
  t.painel.aplicarEstado(r2);
  const monte = todos(t.raiz).find((n) => n.className.split(' ').includes('jogo-descarte'));
  assert.ok(/Ver o descarte: 5 cartas/.test(monte.attrs['aria-label']));
});

test('leitor de tela ouve as suas cartas e a sua vez', () => {
  const t = montar();
  t.painel.aplicarEstado(mesa());
  const aviso = todos(t.raiz).find((n) => n.attrs && n.attrs['aria-live'] === 'polite');
  assert.ok(aviso.textContent.includes('Você recebeu 10 de espadas e 9 de espadas, total 19'));
  assert.ok(aviso.textContent.includes('Sua vez'));
});
