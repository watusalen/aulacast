import test from 'node:test';
import assert from 'node:assert';

/**
 * Exercita o despachante de mensagens do cliente real (`handleServerMessage`), que é onde
 * a aula que volta ficava sem tratamento: o servidor mandava o aviso e ninguém o escutava.
 *
 * O vigia do vídeo e o módulo que mantém a tela acesa entram como dublês: aqui interessa
 * o que o app pede a eles, e cada um tem os próprios testes.
 */
function criarElemento(tag = 'div') {
  const filhos = {};
  const el = {
    tagName: tag.toUpperCase(),
    className: '',
    textContent: '',
    title: '',
    value: '',
    hidden: false,
    disabled: false,
    filhos: [],
    listeners: {},
    classes: new Set(),
    attrs: {},
    style: {},
    checked: false,
    scrollTop: 0,
    scrollHeight: 100,
    clientHeight: 0,
    classList: {
      add: (c) => el.classes.add(c),
      remove: (c) => el.classes.delete(c),
      toggle: (c) => (el.classes.has(c) ? (el.classes.delete(c), false) : (el.classes.add(c), true)),
      contains: (c) => el.classes.has(c)
    },
    filhosPorSeletor: filhos,
    querySelector: (seletor) => filhos[seletor] ?? null,
    get firstChild() { return el.filhos[0] || null; },
    appendChild(filho) { el.filhos.push(filho); },
    removeChild(filho) { el.filhos.splice(el.filhos.indexOf(filho), 1); },
    addEventListener(evt, fn) { (el.listeners[evt] ||= []).push(fn); },
    dispatch(evt, dados) { (el.listeners[evt] || []).forEach((fn) => fn(dados)); },
    setAttribute(nome, valor) { el.attrs[nome] = valor; },
    getAttribute(nome) { return el.attrs[nome] ?? null; },
    removeAttribute(nome) { delete el.attrs[nome]; },
    setSelectionRange() {},
    focus() {},
    blur() {}
  };
  return el;
}

const elementos = {};
const nomes = [
  'connectionStatus', 'videoStream', 'placeholder', 'reconnectOverlay', 'reconnectAttempt',
  'disconnectedState', 'pausedOverlay', 'fullscreenBtn', 'sidebar', 'sidebarBackdrop',
  'sidebarCloseBtn', 'panelTitle', 'app', 'studentBadge', 'retryConnectionBtn',
  'chatToggleBtn', 'filesToggleBtn', 'chatBadge', 'filesBadge', 'chatArea', 'filesArea',
  'filesList', 'filesEmpty', 'pollArea', 'pollToggleBtn', 'pollBadge',
  'chatForm', 'chatMessageInput', 'chatMessages', 'chatSendBtn', 'raiseHandBtn',
  'chatVisibilityText', 'chatPinned', 'chatPinnedText', 'chatPinnedMore',
  'entryGate', 'entryForm', 'entryName', 'entryError', 'entrySubmit'
];
for (const nome of nomes) elementos[nome] = criarElemento();

elementos.connectionStatus.filhosPorSeletor['.status-text'] = criarElemento();
for (const s of ['.placeholder-title', '.placeholder-sub', '.spinner', '.placeholder-icon']) {
  elementos.placeholder.filhosPorSeletor[s] = criarElemento();
}
elementos.chatPinned.hidden = true;

globalThis.document = {
  body: criarElemento('body'),
  getElementById: (id) => elementos[id] ?? null,
  createElement: (tag) => criarElemento(tag),
  createTextNode: (texto) => ({ tagName: '#text', textContent: texto }),
  addEventListener() {},
  documentElement: {},
  visibilityState: 'visible',
  hasFocus: () => true
};
globalThis.window = {
  location: { protocol: 'http:', host: '127.0.0.1:8080' },
  addEventListener() {},
  removeEventListener() {}
};
// Nenhum teste abre conexão de verdade: o Node 22 já traz um WebSocket que tentaria.
globalThis.WebSocket = class {
  constructor() { this.readyState = 0; }
  close() {}
};
globalThis.WebSocket.OPEN = 1;
globalThis.WebSocket.CONNECTING = 0;

const { AulaCastApp } = await import('../js/main.js');

function criarDubles() {
  const vigia = {
    chamadas: [],
    start() { vigia.chamadas.push('start'); },
    stop() { vigia.chamadas.push('stop'); },
    congelar() { vigia.chamadas.push('congelar'); }
  };
  const telaAcesa = {
    chamadas: [],
    ativar() { telaAcesa.chamadas.push('ativar'); },
    instalarNoPrimeiroGesto() { telaAcesa.chamadas.push('instalarNoPrimeiroGesto'); }
  };
  return { vigia, telaAcesa };
}

function novoApp() {
  // Os ouvintes de clique dos apps anteriores continuam nos mesmos elementos falsos.
  for (const nome of nomes) elementos[nome].listeners = {};
  const { vigia, telaAcesa } = criarDubles();
  const app = new AulaCastApp({ criarVigia: () => vigia, telaAcesa });
  const enviadas = [];
  // Sem rede nos testes: o despachante de mensagens não depende da conexão.
  app.socket.isConnected = () => false;
  app.socket.send = (m) => { enviadas.push(m); return true; };
  return { app, vigia, telaAcesa, enviadas };
}

test('STREAM_ENDED coloca o aluno na tela de aula encerrada', () => {
  const { app, vigia } = novoApp();
  app.handleServerMessage({ type: 'STREAM_ENDED', payload: { reason: 'Monitor desconectado.' } });

  assert.strictEqual(elementos.placeholder.querySelector('.placeholder-title').textContent, 'Transmissão encerrada');
  assert.strictEqual(vigia.chamadas.at(-1), 'stop');
});

test('STREAM_STARTED devolve o vídeo a quem já estava conectado', () => {
  const { app, vigia } = novoApp();
  app.handleServerMessage({ type: 'STREAM_ENDED', payload: { reason: 'Monitor desconectado.' } });
  app.handleServerMessage({ type: 'STREAM_STARTED' });

  assert.strictEqual(vigia.chamadas.at(-1), 'start', 'o vídeo volta a ser pedido');
  assert.strictEqual(elementos.placeholder.querySelector('.placeholder-title').textContent, 'A transmissão vai começar em breve');
});

test('Sala de espera: CONNECTED idle mostra "A transmissão vai começar em breve" e não pede vídeo', () => {
  const { app, vigia } = novoApp();
  app.handleServerMessage({ type: 'CONNECTED', payload: { stream: 'idle' } });

  assert.strictEqual(elementos.placeholder.querySelector('.placeholder-title').textContent, 'A transmissão vai começar em breve');
  assert.notStrictEqual(elementos.placeholder.querySelector('.placeholder-title').textContent, 'Transmissão encerrada');
  assert.ok(!vigia.chamadas.includes('start'), 'nenhum pedido de vídeo em nenhum momento');
  assert.strictEqual(vigia.chamadas.at(-1), 'stop', 'nenhum pedido de vídeo');
  assert.strictEqual(app.estadoDaTransmissao, 'idle', 'as métricas (só com "live") não correm');
});

test('Sala de espera: STREAM_STARTED depois do idle liga o vídeo', () => {
  const { app, vigia } = novoApp();
  app.handleServerMessage({ type: 'CONNECTED', payload: { stream: 'idle' } });
  app.handleServerMessage({ type: 'STREAM_STARTED' });

  assert.strictEqual(vigia.chamadas.at(-1), 'start');
  assert.strictEqual(app.estadoDaTransmissao, 'live');
});

test('Sala de espera: STREAM_ENDED depois do idle ainda mostra a tela de encerrada', () => {
  const { app } = novoApp();
  app.handleServerMessage({ type: 'CONNECTED', payload: { stream: 'idle' } });
  app.handleServerMessage({ type: 'STREAM_ENDED', payload: { reason: '' } });

  assert.strictEqual(elementos.placeholder.querySelector('.placeholder-title').textContent, 'Transmissão encerrada');
});

test('CONNECTED sem payload não derruba o cliente', () => {
  const { app } = novoApp();
  assert.doesNotThrow(() => app.handleServerMessage({ type: 'CONNECTED' }));
});

test('CONNECTED leva o estado atual da visibilidade para a turma ao aviso do chat', () => {
  const { app } = novoApp();
  app.handleServerMessage({ type: 'CONNECTED', payload: { chatVisibleToClass: true, stream: 'live' } });
  assert.strictEqual(
    elementos.chatVisibilityText.textContent,
    'Chat visível para os participantes. Os outros participantes veem as mensagens que você manda.'
  );
});

test('O professor liga/desliga a visibilidade no meio da aula: o aviso do chat muda na hora', () => {
  const { app } = novoApp();
  app.handleServerMessage({ type: 'CONNECTED', payload: { chatVisibleToClass: false, stream: 'live' } });

  app.handleServerMessage({ type: 'CHAT_VISIBILITY', payload: { visible: 'true' } });
  assert.strictEqual(
    elementos.chatVisibilityText.textContent,
    'Chat visível para os participantes. Os outros participantes veem as mensagens que você manda.'
  );

  app.handleServerMessage({ type: 'CHAT_VISIBILITY', payload: { visible: 'false' } });
  assert.strictEqual(
    elementos.chatVisibilityText.textContent,
    'Conversa privada com o anfitrião. Suas mensagens não são vistas pelos outros participantes.'
  );
});

test('Quem conecta com a aula pausada vê o aviso de pausa', () => {
  const { app } = novoApp();
  app.handleServerMessage({ type: 'CONNECTED', payload: { chatEnabled: true, stream: 'paused' } });
  assert.strictEqual(elementos.pausedOverlay.hidden, false);
});

test('Quem conecta depois da queda vê "Transmissão encerrada", não um quadro velho', () => {
  const { app, vigia } = novoApp();
  app.handleServerMessage({ type: 'CONNECTED', payload: { stream: 'ended', reason: 'Monitor desconectado.' } });

  assert.strictEqual(elementos.placeholder.querySelector('.placeholder-title').textContent, 'Transmissão encerrada');
  assert.strictEqual(vigia.chamadas.at(-1), 'stop');
});

test('Reconectar tira o aviso de pausa que ficou de antes da queda', () => {
  const { app } = novoApp();
  app.handleServerMessage({ type: 'STREAM_PAUSED' });
  app.ui.updateState('connected');
  app.handleServerMessage({ type: 'CONNECTED', payload: { stream: 'live' } });

  assert.strictEqual(elementos.pausedOverlay.hidden, true);
});

test('Queda do WebSocket congela o vídeo em vez de apagá-lo', () => {
  const { app, vigia } = novoApp();
  app.handleStateChange('connected', 0);
  elementos.videoStream.dispatch('load');
  app.handleStateChange('reconnecting', 1);

  assert.strictEqual(vigia.chamadas.at(-1), 'congelar');
  assert.strictEqual(elementos.reconnectOverlay.hidden, false);
});

// MARK: - Levantar a mão

test('Ao reconectar, o aluno se identifica de novo e só então reenvia a mão levantada', () => {
  const { app, enviadas } = novoApp();
  app.identidade = { name: 'Ana Beatriz' };

  app.enviarIdentificacao();
  assert.ok(enviadas.some((m) => m.type === 'IDENTIFY'));
  assert.ok(!enviadas.some((m) => m.type === 'RAISE_HAND'), 'mão baixada não vai');

  elementos.raiseHandBtn.dispatch('click');
  enviadas.length = 0;
  app.handleStateChange('connected', 0);
  assert.deepStrictEqual(enviadas.map((m) => m.type).filter((t) => t !== 'PRESENCE'), ['IDENTIFY', 'RAISE_HAND'],
    'o servidor só aceita a mão de quem já se identificou');
  assert.deepStrictEqual(enviadas.at(-1).payload, { active: true });
});

test('RAISE_HAND_ACK confirma o estado do botão', () => {
  const { app } = novoApp();
  elementos.raiseHandBtn.dispatch('click');
  assert.strictEqual(elementos.raiseHandBtn.attrs['aria-pressed'], 'true');

  app.handleServerMessage({ type: 'RAISE_HAND_ACK', payload: { active: false } });
  assert.strictEqual(elementos.raiseHandBtn.attrs['aria-pressed'], 'false');
});

test('HAND_LOWERED volta o botão ao normal e deixa uma linha curta no chat', () => {
  const { app } = novoApp();
  elementos.raiseHandBtn.dispatch('click');
  const antes = elementos.chatMessages.filhos.length;

  app.handleServerMessage({ type: 'HAND_LOWERED' });
  assert.strictEqual(elementos.raiseHandBtn.attrs['aria-pressed'], 'false');
  assert.strictEqual(elementos.raiseHandBtn.attrs['aria-label'], 'Levantar a mão');
  const linha = elementos.chatMessages.filhos.at(-1);
  assert.strictEqual(linha.filhos[0].textContent, 'O anfitrião abaixou sua mão');

  app.handleServerMessage({ type: 'HAND_LOWERED' });
  assert.strictEqual(elementos.chatMessages.filhos.length, antes + 1, 'repetido não repete a linha');
});

test('Levantar a mão funciona com o chat desligado: não é escrever', () => {
  const { app, enviadas } = novoApp();
  app.handleServerMessage({ type: 'CHAT_STATE', payload: { enabled: 'false' } });
  assert.strictEqual(elementos.chatMessageInput.disabled, true);

  elementos.raiseHandBtn.dispatch('click');
  assert.deepStrictEqual(enviadas.at(-1), { type: 'RAISE_HAND', payload: { active: true } });
});

// MARK: - Contadores

test('Arquivo novo aparece na lista e soma no contador de Arquivos', () => {
  const { app } = novoApp();
  app.handleServerMessage({ type: 'CONNECTED', payload: { stream: 'live', files: [] } });
  app.handleServerMessage({ type: 'FILES', payload: { files: [{ id: 'f1', name: 'Lista 1.pdf', size: 2048 }] } });

  assert.strictEqual(elementos.filesList.hidden, false);
  assert.strictEqual(elementos.filesBadge.hidden, false, 'o botão de Arquivos mostra o contador');
  assert.strictEqual(elementos.filesBadge.textContent, '1');

  // E o chat ganha um cartão baixável (redundância com a aba Arquivos), não só um aviso.
  const cartao = elementos.chatMessages.filhos.at(-1);
  assert.strictEqual(cartao.className, 'chat-arquivo');
  const [link] = cartao.filhos;
  assert.strictEqual(link.href, '/arquivos/f1');
  assert.strictEqual(link.filhos[1].filhos[0].textContent, 'Lista 1.pdf');
});

test('Resposta do professor com o chat fechado soma no contador do Chat', () => {
  const { app } = novoApp();
  app.identidade = { name: 'Ana Beatriz' };
  app.ui.zerarNaoLidas('chat');
  app.handleServerMessage({ type: 'CHAT_MESSAGE', payload: { sender: 'Professor', text: 'Oi', isProf: true } });
  // O eco da própria mensagem do aluno não é novidade: ele já sabe o que escreveu.
  app.handleServerMessage({ type: 'CHAT_MESSAGE', payload: { sender: 'Ana Beatriz', text: 'eco da minha', isProf: false } });
  assert.strictEqual(elementos.chatBadge.textContent, '1', 'só a mensagem do professor conta, o próprio eco não');
});

test('Mensagem de colega (chat visível para a turma) soma no contador do Chat, mas o próprio eco não', () => {
  const { app } = novoApp();
  app.identidade = { name: 'Ana Beatriz' };
  app.ui.zerarNaoLidas('chat');

  // Colega escreveu: com o painel fechado, o aviso de novidade tem que aparecer — antes
  // só a resposta do professor fazia isso, e mensagem de colega não existia (chat era
  // sempre privado com o professor).
  app.handleServerMessage({ type: 'CHAT_MESSAGE', payload: { sender: 'Carlos Eduardo', text: 'Alguém entendeu o exercício 3?', isProf: false } });
  assert.strictEqual(elementos.chatBadge.textContent, '1', 'mensagem de colega conta como novidade');

  // O próprio eco (a mensagem que ela mesma mandou, devolvida ou espalhada pelo servidor)
  // não soma de novo.
  app.handleServerMessage({ type: 'CHAT_MESSAGE', payload: { sender: 'Ana Beatriz', text: 'Também travei', isProf: false } });
  assert.strictEqual(elementos.chatBadge.textContent, '1', 'o próprio eco não conta como novidade');
});

// MARK: - Mensagem fixada

test('CHAT_PINNED fixa no topo do chat e, com o chat fechado, conta no botão', () => {
  const { app } = novoApp();
  app.ui.zerarNaoLidas('chat');
  app.handleServerMessage({ type: 'CHAT_PINNED', payload: { text: 'Portal: https://portal.edu.br' } });

  assert.strictEqual(elementos.chatPinned.hidden, false);
  assert.strictEqual(elementos.chatPinnedText.filhos[1].href, 'https://portal.edu.br');
  assert.strictEqual(elementos.chatBadge.textContent, '1');

  app.handleServerMessage({ type: 'CHAT_PINNED', payload: { text: null } });
  assert.strictEqual(elementos.chatPinned.hidden, true, 'text null desafixa');
  assert.strictEqual(elementos.chatBadge.textContent, '1', 'desafixar não é novidade');
});

test('A fixada que vem no CONNECTED aparece, mas não conta como novidade', () => {
  const { app } = novoApp();
  app.ui.zerarNaoLidas('chat');
  app.handleServerMessage({ type: 'CONNECTED', payload: { stream: 'live', pinned: 'Prova na sexta' } });

  assert.strictEqual(elementos.chatPinned.hidden, false);
  assert.strictEqual(elementos.chatPinnedText.filhos[0].textContent, 'Prova na sexta');
  assert.strictEqual(elementos.chatBadge.hidden, true);

  app.handleServerMessage({ type: 'CONNECTED', payload: { stream: 'live' } });
  assert.strictEqual(elementos.chatPinned.hidden, true, 'sem pinned, sem fixada');
});

// MARK: - Manter a tela acesa

test('Entrar pelo formulário ativa a tela acesa dentro do gesto do aluno', () => {
  const { app, telaAcesa } = novoApp();
  app.socket.retryNow = () => {};
  elementos.entryName.value = 'Ana Beatriz';
  app.entryGate.handleSubmit({ preventDefault() {} });

  assert.deepStrictEqual(telaAcesa.chamadas, ['ativar']);
});

test('Quem entra sozinho com a identidade salva ativa a tela acesa no primeiro toque', () => {
  globalThis.sessionStorage = { getItem: () => JSON.stringify({ name: 'Ana Beatriz' }), setItem() {}, removeItem() {} };
  try {
    const { telaAcesa } = novoApp();
    assert.deepStrictEqual(telaAcesa.chamadas, ['instalarNoPrimeiroGesto']);
  } finally {
    delete globalThis.sessionStorage;
  }
});

test('CONNECTED sem metricas: nenhum painel de depuração, nó, relógio nem global', () => {
  const { app } = novoApp();
  const antes = globalThis.document.body.filhos.length;
  app.handleServerMessage({ type: 'CONNECTED', payload: { chatEnabled: true } });
  assert.strictEqual(app.debug, null);
  assert.strictEqual(globalThis.AulaCastDebug, undefined);
  assert.strictEqual(globalThis.document.body.filhos.length, antes);
});

test('CONNECTED só com metricas:"true" (release): reporta em silêncio, sem painel nem console', () => {
  const { app } = novoApp();
  app.handleServerMessage({ type: 'CONNECTED', payload: { metricas: 'true' } });
  assert.strictEqual(app.metricas.habilitado, true);
  assert.strictEqual(app.debug, null);
  assert.strictEqual(globalThis.AulaCastDebug, undefined);
});

test('CONNECTED com debugConsole:"true": o debug nasce (só console) e explica ao identificar; chat nunca é logado', () => {
  const { app } = novoApp();
  try {
    app.handleServerMessage({ type: 'CONNECTED', payload: { metricas: 'true', debugConsole: 'true' } });
    assert.ok(app.debug.ativo);
    assert.strictEqual(typeof globalThis.AulaCastDebug.log, 'function');
    assert.strictEqual(app.debug.jaExplicou, false);
    app.entrarNaAula({ name: 'Ana' }, {});
    assert.strictEqual(app.debug.jaExplicou, true, 'o texto explicativo vai ao console uma vez');
    app.handleServerMessage({ type: 'CHAT_MESSAGE', payload: { sender: 'Bia', text: 'segredo', isProf: false } });
    assert.ok(app.debug.linhas.some((l) => l.includes('[srv] CHAT_MESSAGE')));
    assert.ok(!app.debug.linhas.some((l) => l.includes('segredo')));
  } finally {
    app.debug?.desativar();
  }
});

const enquete = (extra = {}) => ({
  id: 'p1', question: 'Qual linguagem?', options: [{ id: 'o0', text: 'Swift' }, { id: 'o1', text: 'JS' }],
  multiple: false, anonymous: false, ...extra
});

test('POLL_OPENED: badge no botão, cartão "Nova enquete" no chat e "Ver enquete" abre o painel', () => {
  const { app } = novoApp();
  elementos.chatMessages.filhos.length = 0;
  app.handleServerMessage({ type: 'POLL_OPENED', payload: enquete() });
  assert.strictEqual(elementos.pollBadge.textContent, '1');
  assert.strictEqual(elementos.pollBadge.hidden, false);
  const cartao = elementos.chatMessages.filhos.at(-1);
  assert.strictEqual(cartao.className, 'chat-enquete');
  assert.strictEqual(cartao.filhos[0].textContent, 'Nova enquete: Qual linguagem?');
  cartao.filhos[1].dispatch('click');
  assert.strictEqual(app.ui.area, 'enquete');
  assert.strictEqual(elementos.pollArea.hidden, false);
  assert.strictEqual(elementos.pollBadge.hidden, true, 'abrir o painel zera o contador');
});

test('Votar manda POLL_VOTE; POLL_RESULT e POLL_CLOSED chegam ao painel', () => {
  const { app, enviadas } = novoApp();
  app.handleServerMessage({ type: 'POLL_OPENED', payload: enquete() });
  app.enquete.marcar('o1');
  app.enquete.enviarVoto();
  assert.deepStrictEqual(enviadas.at(-1), { type: 'POLL_VOTE', payload: { id: 'p1', options: ['o1'] } });
  app.handleServerMessage({ type: 'POLL_RESULT', payload: { id: 'p1', totals: { o0: 0, o1: 1 }, voters: 1 } });
  assert.deepStrictEqual(app.enquete.enquete.meu, ['o1'], 'o voto é o que este navegador enviou, não algo do servidor');
  app.handleServerMessage({ type: 'POLL_CLOSED', payload: { id: 'p1', totals: { o0: 0, o1: 1 }, voters: 1 } });
  assert.strictEqual(app.enquete.enquete.aberta, false);
});

// CONTRATO com o Swift: mesmos literais de testesEnquete() em EnqueteTests.swift ("Contrato do fio").
const FIO_CONNECTED_ENCERRADA = '{"id":"p1","question":"Qual?","options":[{"id":"o0","text":"Swift"},{"id":"o1","text":"JS"}],"multiple":false,"anonymous":true,"state":"closed","totals":{"o0":0,"o1":1},"voters":1}';
const FIO_CONNECTED_ABERTA = '{"id":"p1","question":"Qual?","options":[{"id":"o0","text":"Swift"},{"id":"o1","text":"JS"}],"multiple":false,"anonymous":true,"state":"open"}';
const FIO_POLL_OPENED = '{"type":"POLL_OPENED","payload":{"id":"p1","question":"Qual?","options":[{"id":"o0","text":"Swift"},{"id":"o1","text":"JS"}],"multiple":false,"anonymous":true}}';

test('Contrato do fio: CONNECTED com state open/closed e POLL_OPENED do Swift chegam ao painel', () => {
  const { app } = novoApp();
  app.handleServerMessage({ type: 'CONNECTED', payload: { poll: JSON.parse(FIO_CONNECTED_ABERTA) } });
  assert.strictEqual(app.enquete.enquete.aberta, true);
  app.handleServerMessage({ type: 'CONNECTED', payload: { poll: JSON.parse(FIO_CONNECTED_ENCERRADA) } });
  assert.strictEqual(app.enquete.enquete.aberta, false);
  assert.strictEqual(app.enquete.enquete.votantes, 1);
  app.handleServerMessage(JSON.parse(FIO_POLL_OPENED));
  assert.strictEqual(app.enquete.enquete.aberta, true);
});

test('CONNECTED com poll: o painel mostra a enquete sem contar como novidade', () => {
  const { app } = novoApp();
  elementos.pollBadge.hidden = true;
  const antes = elementos.chatMessages.filhos.length;
  app.handleServerMessage({ type: 'CONNECTED', payload: { poll: { ...enquete(), state: 'open' } } });
  assert.strictEqual(app.enquete.enquete.id, 'p1');
  assert.strictEqual(elementos.chatMessages.filhos.length, antes, 'sem cartão no chat');
  assert.strictEqual(elementos.pollBadge.hidden, true);
  app.handleServerMessage({ type: 'CONNECTED', payload: {} });
  assert.strictEqual(app.enquete.enquete, null, 'CONNECTED sem poll limpa a enquete');
});
