import test from 'node:test';
import assert from 'node:assert';

/** DOM mínimo. `innerHTML` falha de propósito: o painel nunca pode usá-lo com texto do servidor. */
let criados = [];
function criarElemento(tag = 'div') {
  const el = {
    tag, className: '', textContent: '', hidden: false, disabled: false, checked: false,
    filhos: [], attrs: {}, listeners: {}, style: {},
    get firstChild() { return el.filhos[0] || null; },
    set innerHTML(_) { throw new Error('innerHTML proibido'); },
    appendChild(f) { el.filhos.push(f); },
    removeChild(f) { el.filhos.splice(el.filhos.indexOf(f), 1); },
    setAttribute(n, v) { el.attrs[n] = v; },
    focus() { globalThis.focado = el; },
    addEventListener(e, fn) { (el.listeners[e] ||= []).push(fn); },
    dispatch(e) { (el.listeners[e] || []).forEach((fn) => fn()); }
  };
  criados.push(el);
  return el;
}

const raiz = criarElemento('section');
globalThis.document = { getElementById: (id) => (id === 'pollArea' ? raiz : null), createElement: criarElemento };

/** sessionStorage de mentira: o próprio voto fica no navegador (ADR-011). */
let guardado = new Map();
globalThis.sessionStorage = {
  getItem: (k) => (guardado.has(k) ? guardado.get(k) : null),
  setItem: (k, v) => guardado.set(k, String(v)),
  removeItem: (k) => guardado.delete(k)
};

const { PollPanel } = await import('../js/poll-panel.js');

const todos = (n) => [n, ...n.filhos.flatMap(todos)];
const textos = () => todos(raiz).map((n) => n.textContent).filter(Boolean);
const achar = (classe) => todos(raiz).filter((n) => n.className.split(' ').includes(classe));
const botao = (rotulo) => todos(raiz).find((n) => n.tag === 'button' && n.textContent === rotulo);

const abertura = (extra = {}) => ({
  id: 'p1', question: 'Qual linguagem?', options: [{ id: 'o0', text: 'Swift' }, { id: 'o1', text: 'JS' }, { id: 'o2', text: 'C' }],
  multiple: false, anonymous: false, ...extra
});

function novo({ limpar = true } = {}) {
  if (limpar) guardado = new Map();
  const enviadas = [];
  const novidades = [];
  const painel = new PollPanel({ enviar: (m) => enviadas.push(m), onNovidade: (t, e) => novidades.push([t, e.pergunta]) });
  return { painel, enviadas, novidades };
}

test('Sem enquete: estado vazio', () => {
  novo();
  assert.ok(textos().includes('Nenhuma enquete agora'));
});

test('Aberta e sem voto: opções, botão desligado até escolher, sem totais, e avisa a novidade', () => {
  const { painel, novidades } = novo();
  painel.aoAbrir(abertura());
  assert.deepStrictEqual(novidades, [['aberta', 'Qual linguagem?']]);
  assert.ok(textos().includes('Qual linguagem?'));
  assert.ok(!textos().includes('O anfitrião vê quem votou') && !textos().includes('Marque uma'), 'sem avisos: o participante só vota');
  assert.strictEqual(achar('poll-opcao').length, 3);
  assert.strictEqual(achar('poll-barra').length, 0, 'quem não votou não vê totais');
  assert.strictEqual(botao('Enviar voto').disabled, true);
});

test('Escolha única: marcar outra troca a seleção; envia POLL_VOTE com uma opção', () => {
  const { painel, enviadas } = novo();
  painel.aoAbrir(abertura());
  const radios = () => todos(raiz).filter((n) => n.tag === 'input');
  assert.strictEqual(radios()[0].attrs.type, 'radio');
  radios()[0].dispatch('change');
  radios()[2].dispatch('change');
  assert.deepStrictEqual(painel.enquete.rascunho, ['o2']);
  botao('Enviar voto').dispatch('click');
  assert.deepStrictEqual(enviadas, [{ type: 'POLL_VOTE', payload: { id: 'p1', options: ['o2'] } }]);
});

test('Múltipla escolha: caixas de seleção acumulam e desmarcam', () => {
  const { painel, enviadas } = novo();
  painel.aoAbrir(abertura({ multiple: true }));
  const caixas = () => todos(raiz).filter((n) => n.tag === 'input');
  assert.strictEqual(caixas()[0].attrs.type, 'checkbox');
  assert.ok(!textos().includes('Marque uma ou mais'));
  caixas()[0].dispatch('change');
  caixas()[1].dispatch('change');
  caixas()[0].dispatch('change');
  assert.deepStrictEqual(painel.enquete.rascunho, ['o1']);
  caixas()[2].dispatch('change');
  botao('Enviar voto').dispatch('click');
  assert.deepStrictEqual(enviadas[0].payload.options, ['o1', 'o2']);
});

test('Depois de votar: confirmação, barras ao vivo e Mudar meu voto', () => {
  const { painel, enviadas } = novo();
  painel.aoAbrir(abertura());
  painel.marcar('o1');
  painel.enviarVoto();
  painel.aoReceberResultado({ id: 'p1', totals: { o0: 1, o1: 3, o2: 0 }, voters: 4 });
  assert.ok(textos().includes('Voto enviado: JS'));
  assert.ok(textos().includes('3 (75%)'));
  assert.ok(textos().includes('4 participantes já votaram'));
  assert.deepStrictEqual(achar('poll-barra-trilho').map((t) => t.filhos[0].style.width), ['25%', '75%', '0%']);
  assert.strictEqual(achar('meu').length, 1);

  // Resultado de outro voto não derruba quem está editando o próprio.
  botao('Mudar meu voto').dispatch('click');
  assert.deepStrictEqual(painel.enquete.rascunho, ['o1']);
  painel.aoReceberResultado({ id: 'p1', totals: { o0: 2, o1: 3, o2: 0 }, voters: 5 });
  assert.ok(botao('Salvar novo voto'), 'continua editando');
  painel.marcar('o0');
  painel.enviarVoto();
  assert.strictEqual(enviadas.length, 2);
  painel.aoReceberResultado({ id: 'p1', totals: { o0: 3, o1: 2, o2: 0 }, voters: 5 });
  assert.ok(textos().includes('Voto enviado: Swift'), 'a resposta ao meu envio fecha a edição');
});

test('Resultado de outra enquete é ignorado', () => {
  const { painel } = novo();
  painel.aoAbrir(abertura());
  painel.aoReceberResultado({ id: 'outra', totals: { o0: 9 }, voters: 9 });
  assert.strictEqual(achar('poll-barra').length, 0);
});

test('Encerrada: barras finais e "Você votou em" ou "Você não votou"', () => {
  const a = novo();
  a.painel.aoAbrir({ ...abertura(), multiple: true });
  a.painel.marcar('o0');
  a.painel.marcar('o2');
  a.painel.enviarVoto();
  a.painel.aoReceberResultado({ id: 'p1', totals: { o0: 2, o1: 1, o2: 1 }, voters: 3 });
  a.painel.aoEncerrar({ id: 'p1', totals: { o0: 2, o1: 1, o2: 1 }, voters: 3 });
  assert.deepStrictEqual(a.novidades.at(-1), ['encerrada', 'Qual linguagem?']);
  assert.ok(textos().includes('Encerrada'));
  assert.ok(textos().includes('Você votou em: Swift, C'));
  assert.strictEqual(botao('Enviar voto'), undefined);

  const b = novo();
  b.painel.aoAbrir(abertura());
  b.painel.aoEncerrar({ id: 'p1', totals: { o0: 1, o1: 0, o2: 0 }, voters: 1 });
  assert.ok(textos().includes('Você não votou'));
});

test('Votos anônimos: a etiqueta troca', () => {
  const { painel } = novo();
  painel.aoAbrir(abertura({ anonymous: true }));
  assert.ok(textos().includes('Votos anônimos'));
  assert.ok(!textos().includes('O anfitrião vê quem votou'));
});

test('Retrato do CONNECTED: sem novidade; aberta sem totais; reconexão preserva o voto já conhecido', () => {
  const { painel, novidades } = novo();
  painel.aplicarRetrato({ ...abertura(), state: 'open' });
  assert.strictEqual(novidades.length, 0);
  assert.strictEqual(achar('poll-barra').length, 0);

  painel.marcar('o0');
  painel.enviarVoto();
  painel.aoReceberResultado({ id: 'p1', totals: { o0: 1, o1: 0, o2: 0 }, voters: 1 });
  painel.aplicarRetrato({ ...abertura(), state: 'open' });
  assert.ok(textos().includes('Voto enviado: Swift'), 'reconectar não perde nem repete o voto');

  painel.aplicarRetrato({ ...abertura(), state: 'closed', totals: { o0: 1, o1: 0, o2: 0 }, voters: 1 });
  assert.ok(textos().includes('Você votou em: Swift'));
  painel.aplicarRetrato(null);
  assert.ok(textos().includes('Nenhuma enquete agora'));
});

test('Várias enquetes abertas: cada uma com o próprio voto; abrir outra não apaga a anterior', () => {
  const { painel, enviadas } = novo();
  painel.aoAbrir(abertura());
  painel.marcar('o1', 'p1');
  painel.aoAbrir(abertura({ id: 'p2', question: 'Outra?' }));
  assert.strictEqual(painel.enquetes.length, 2);
  assert.ok(textos().includes('Qual linguagem?') && textos().includes('Outra?'), 'as duas aparecem');
  assert.deepStrictEqual(painel.alvo('p1').rascunho, ['o1'], 'o rascunho da primeira fica');
  painel.marcar('o2', 'p2');
  painel.enviarVoto('p2');
  assert.deepStrictEqual(enviadas.at(-1), { type: 'POLL_VOTE', payload: { id: 'p2', options: ['o2'] } });
  painel.aoReceberResultado({ id: 'p2', totals: { o2: 1 }, voters: 1 });
  assert.deepStrictEqual(painel.alvo('p2').meu, ['o2']);
  assert.deepStrictEqual(painel.alvo('p1').meu, [], 'o voto de uma não vale na outra');
  painel.aoEncerrar({ id: 'p1', totals: {}, voters: 0 });
  assert.strictEqual(painel.alvo('p1').aberta, false);
  assert.strictEqual(painel.alvo('p2').aberta, true, 'encerrar uma deixa a outra aberta');
});

test('CONNECTED.polls restaura todas as abertas e reenvia só os votos guardados', () => {
  const { painel, enviadas } = novo();
  painel.aoAbrir(abertura());
  painel.marcar('o0', 'p1'); painel.enviarVoto('p1');
  painel.aoReceberResultado({ id: 'p1', totals: { o0: 1 }, voters: 1 });
  painel.aplicarRetrato(null, [
    { ...abertura({ id: 'p2', question: 'Outra?' }), state: 'open' },
    { ...abertura(), state: 'open' }
  ]);
  assert.deepStrictEqual(painel.enquetes.map((e) => e.id), ['p2', 'p1']);
  enviadas.length = 0;
  painel.reenviarVotoGuardado();
  assert.deepStrictEqual(enviadas, [{ type: 'POLL_VOTE', payload: { id: 'p1', options: ['o0'] } }]);
});

test('Texto hostil vira só texto: nenhum elemento é criado a partir dele', () => {
  criados = [];
  const { painel } = novo();
  const hostil = '<img src=x onerror=alert(1)><script>x</script>';
  painel.aoAbrir(abertura({ question: hostil, options: [{ id: 'o0', text: hostil }, { id: 'o1', text: '"><b>' }] }));
  assert.ok(textos().includes(hostil));
  assert.ok(!criados.some((e) => ['img', 'script'].includes(e.tag)));
  painel.marcar('o0');
  painel.enviarVoto();
  painel.aoReceberResultado({ id: 'p1', totals: { o0: 1 }, voters: 1 });
  painel.aoEncerrar({ id: 'p1', totals: { o0: 1 }, voters: 1 });
  assert.ok(textos().includes(`Você votou em: ${hostil}`));
});

test('Mensagens malformadas não quebram o painel', () => {
  const { painel } = novo();
  assert.doesNotThrow(() => {
    painel.aoAbrir(null);
    painel.aoAbrir({ id: 1 });
    painel.aoAbrir({ id: 'x', question: 'q', options: [] });
    painel.aoReceberResultado(undefined);
    painel.aoEncerrar({});
    painel.aplicarRetrato('lixo');
  });
  assert.ok(textos().includes('Nenhuma enquete agora'));
});

// CONTRATO com o Swift: estes literais são os MESMOS de testesEnquete() em EnqueteTests.swift
// (seção "Contrato do fio"). Mudou um, mude o outro.
const FIO = {
  connectedAberta: '{"id":"p1","question":"Qual?","options":[{"id":"o0","text":"Swift"},{"id":"o1","text":"JS"}],"multiple":false,"anonymous":true,"state":"open"}',
  connectedEncerrada: '{"id":"p1","question":"Qual?","options":[{"id":"o0","text":"Swift"},{"id":"o1","text":"JS"}],"multiple":false,"anonymous":true,"state":"closed","totals":{"o0":0,"o1":1},"voters":1}',
  pollOpened: '{"type":"POLL_OPENED","payload":{"id":"p1","question":"Qual?","options":[{"id":"o0","text":"Swift"},{"id":"o1","text":"JS"}],"multiple":false,"anonymous":true}}',
  pollResult: '{"type":"POLL_RESULT","payload":{"id":"p1","totals":{"o0":0,"o1":1},"voters":1}}',
  pollClosed: '{"type":"POLL_CLOSED","payload":{"id":"p1","totals":{"o0":0,"o1":1},"voters":1}}',
  pollVote: '{"type":"POLL_VOTE","payload":{"id":"p1","options":["o1"]}}'
};

test('Contrato do fio: o painel entende o que o Swift envia e envia o POLL_VOTE que o Swift aceita', () => {
  const { painel, enviadas } = novo();
  painel.aplicarRetrato(JSON.parse(FIO.connectedAberta));
  assert.strictEqual(painel.enquete.aberta, true, 'state "open" é enquete aberta');
  assert.ok(botao('Enviar voto'));
  painel.aoAbrir(JSON.parse(FIO.pollOpened).payload);
  painel.marcar('o1');
  painel.enviarVoto();
  assert.deepStrictEqual(enviadas.at(-1), JSON.parse(FIO.pollVote));
  painel.aoReceberResultado(JSON.parse(FIO.pollResult).payload);
  assert.ok(textos().includes('Voto enviado: JS'));
  painel.aoEncerrar(JSON.parse(FIO.pollClosed).payload);
  assert.strictEqual(painel.enquete.aberta, false);
  painel.aplicarRetrato(JSON.parse(FIO.connectedEncerrada));
  assert.strictEqual(painel.enquete.aberta, false, 'state "closed" é enquete encerrada');
  assert.ok(textos().includes('Você votou em: JS'));
});

test('Reconexão: o voto guardado é reenviado (o servidor não devolve nada) e a tela volta ao estado de votado', () => {
  const a = novo();
  a.painel.aoAbrir(abertura());
  a.painel.marcar('o1');
  a.painel.enviarVoto();
  a.painel.aoReceberResultado({ id: 'p1', totals: { o0: 0, o1: 1, o2: 0 }, voters: 1 });
  // Página recarregada: painel novo, mesmo sessionStorage, nenhum voto vindo do servidor.
  const b = novo({ limpar: false });
  b.painel.aplicarRetrato({ ...abertura(), state: 'open' });
  assert.deepStrictEqual(b.painel.enquete.meu, ['o1']);
  assert.ok(textos().includes('Voto enviado: JS'));
  b.painel.reenviarVotoGuardado();
  assert.deepStrictEqual(b.enviadas, [{ type: 'POLL_VOTE', payload: { id: 'p1', options: ['o1'] } }]);
  const c = novo();
  c.painel.aplicarRetrato({ ...abertura(), state: 'open' });
  c.painel.reenviarVotoGuardado();
  assert.strictEqual(c.enviadas.length, 0, 'sem voto guardado, nada a reenviar');
  b.painel.aoEncerrar({ id: 'p1', totals: { o0: 0, o1: 1, o2: 0 }, voters: 1 });
  b.painel.reenviarVotoGuardado();
  assert.strictEqual(b.enviadas.length, 1, 'encerrada: não reenvia');
});

test('Quem está escolhendo não perde o foco: resultado de outro voto e marcação não recriam as opções', () => {
  const { painel } = novo();
  painel.aoAbrir(abertura());
  painel.marcar('o1');
  painel.enviarVoto();
  painel.aoReceberResultado({ id: 'p1', totals: { o0: 0, o1: 1, o2: 0 }, voters: 1 });
  botao('Mudar meu voto').dispatch('click');
  const antes = todos(raiz).filter((n) => n.tag === 'input');
  painel.aoReceberResultado({ id: 'p1', totals: { o0: 3, o1: 1, o2: 0 }, voters: 4 });
  painel.marcar('o0');
  const depois = todos(raiz).filter((n) => n.tag === 'input');
  assert.ok(antes.length === 3 && antes.every((n, i) => n === depois[i]), 'os mesmos elementos continuam na tela');
  assert.strictEqual(depois[0].checked, true);
  assert.strictEqual(depois[1].checked, false);
  assert.strictEqual(botao('Salvar novo voto').disabled, false);
});

test('Acessibilidade: grupo rotulado, barras com valor, região anunciada e foco no título', () => {
  const { painel } = novo();
  painel.aoAbrir(abertura());
  const grupo = todos(raiz).find((n) => n.attrs.role === 'radiogroup');
  assert.ok(grupo, 'escolha única vira radiogroup');
  assert.strictEqual(grupo.attrs['aria-labelledby'], 'pollPergunta-p1');
  const aviso = todos(raiz).find((n) => n.attrs.role === 'status');
  assert.ok(aviso && aviso.attrs['aria-live'] === 'polite');
  assert.ok(aviso.textContent.startsWith('Nova enquete'));

  painel.marcar('o1');
  botao('Enviar voto').dispatch('click');
  painel.aoReceberResultado({ id: 'p1', totals: { o0: 1, o1: 3, o2: 0 }, voters: 4 });
  const barras = achar('poll-barra-trilho');
  assert.strictEqual(barras[1].attrs.role, 'progressbar');
  assert.strictEqual(barras[1].attrs['aria-valuenow'], '75');
  assert.strictEqual(barras[1].attrs['aria-valuetext'], 'JS: 3 votos, 75%');
  assert.ok(textos().includes('✓ Seu voto'));
  assert.strictEqual(globalThis.focado.id, 'pollPergunta-p1', 'o foco volta ao título depois de votar');
  assert.ok(todos(raiz).find((n) => n.attrs.role === 'status').textContent.startsWith('Voto enviado'));
});

test('Chips de tipo e legenda de múltipla escolha', () => {
  const { painel } = novo();
  painel.aoAbrir(abertura({ multiple: true }));
  assert.ok(textos().includes('Múltipla escolha'));
  assert.ok(todos(raiz).find((n) => n.attrs.role === 'group'));
});
