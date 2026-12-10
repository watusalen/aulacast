import test from 'node:test';
import assert from 'node:assert';

function criarElemento(tag = 'div') {
  const el = {
    tag, className: '', textContent: '', hidden: false, filhos: [], attrs: {}, listeners: {}, value: 0, max: 0, files: null,
    get firstChild() { return el.filhos[0] || null; },
    set innerHTML(_) { throw new Error('innerHTML proibido'); },
    appendChild(f) { el.filhos.push(f); },
    removeChild(f) { el.filhos.splice(el.filhos.indexOf(f), 1); },
    setAttribute(n, v) { el.attrs[n] = v; },
    addEventListener(e, fn) { (el.listeners[e] ||= []).push(fn); },
    clicar() { (el.listeners.click || []).forEach((fn) => fn()); },
    click() { el.clicado = true; },
    querySelector(sel) { return todos(el).find((n) => n.className.split(' ').includes(sel.slice(1))) || null; }
  };
  return el;
}
globalThis.document = { createElement: criarElemento, getElementById: () => null };
const { FileUploader } = await import('../js/file-uploader.js');
const todos = (n) => [n, ...n.filhos.flatMap(todos)];

function xhrFalso() {
  const x = { upload: {}, aberto: null, enviado: null, abortou: false, status: 0, responseText: '',
    open(m, u) { x.aberto = [m, u]; }, send(c) { x.enviado = c; }, abort() { x.abortou = true; } };
  return x;
}
function montar() {
  const raiz = criarElemento('div');
  const enviadas = [], agenda = [], xhrs = [];
  const u = new FileUploader({
    enviar: (m) => enviadas.push(m), raiz,
    criarXhr: () => { const x = xhrFalso(); xhrs.push(x); return x; },
    agendar: (fn) => agenda.push(fn)
  });
  const textos = () => todos(raiz).map((n) => n.textContent).filter(Boolean);
  const botao = (t) => todos(raiz).find((n) => n.tag === 'button' && n.textContent === t);
  return { u, raiz, enviadas, agenda, xhrs, textos, botao };
}
const arq = (size, name = 'trabalho.pdf') => ({ name, size });

test('mostra a zona de envio com o limite de 10 MB e quem recebe', () => {
  const t = montar();
  assert.ok(t.textos().includes('Arraste arquivos até aqui'));
  assert.ok(t.textos().some((x) => x.includes('Até 10 MB por arquivo. Só o anfitrião recebe.')));
  assert.ok(t.botao('Escolher arquivo'));
});

test('arquivo acima do limite entra na lista já recusado, sem pedir nada ao servidor', () => {
  const t = montar();
  t.u.adicionar([arq(11_000_000)]);
  assert.strictEqual(t.enviadas.length, 0);
  assert.ok(t.textos().includes('SEUS ENVIOS · 1'));
  assert.ok(t.textos().some((x) => x.includes('limite é 10 MB')));
  assert.strictEqual(t.botao('Tentar de novo'), undefined);
  t.botao('Remover da lista').clicar();
  assert.ok(!t.textos().some((x) => x.startsWith('SEUS ENVIOS')));
});

test('arquivo vazio é recusado', () => {
  const t = montar();
  t.u.adicionar([arq(0)]);
  assert.strictEqual(t.enviadas.length, 0);
  assert.ok(t.textos().includes('O arquivo está vazio'));
});

test('limite maior vem do anfitrião (UPLOAD_CONFIG)', () => {
  const t = montar();
  t.u.definirConfig({ enabled: true, maxBytes: 50_000_000 });
  t.u.adicionar([arq(30_000_000)]);
  assert.deepStrictEqual(t.enviadas[0], { type: 'UPLOAD_REQUEST', payload: { name: 'trabalho.pdf', size: 30_000_000 } });
});

test('fluxo feliz: pedido, bilhete, progresso e conclusão com a hora', () => {
  const t = montar();
  t.u.adicionar([arq(2_000_000)]);
  t.u.aoPronto({ token: 'abc 123' });
  const x = t.xhrs[0];
  assert.deepStrictEqual(x.aberto, ['POST', '/upload/abc%20123']);
  assert.ok(x.enviado);
  x.upload.onprogress({ lengthComputable: true, loaded: 1, total: 2 });
  assert.ok(t.textos().includes('Enviando… 50%'));
  x.status = 200;
  x.onload();
  assert.ok(t.textos().some((x2) => x2.startsWith('✓ Enviado ao anfitrião')));
});

test('vários arquivos sobem um de cada vez, na ordem', () => {
  const t = montar();
  t.u.adicionar([arq(1000, 'a.pdf'), arq(2000, 'b.pdf')]);
  assert.strictEqual(t.enviadas.length, 1);
  assert.strictEqual(t.enviadas[0].payload.name, 'a.pdf');
  assert.ok(t.textos().includes('Na fila para enviar'));
  t.u.aoPronto({ token: '1' });
  t.xhrs[0].status = 200;
  t.xhrs[0].onload();
  assert.strictEqual(t.enviadas.length, 2);
  assert.strictEqual(t.enviadas[1].payload.name, 'b.pdf');
});

test('servidor recusa o pedido: mostra o motivo e oferece tentar de novo', () => {
  const t = montar();
  t.u.adicionar([arq(2_000_000)]);
  t.u.aoRecusado({ reason: 'desligado', message: 'O anfitrião não está recebendo arquivos agora' });
  assert.ok(t.textos().includes('O anfitrião não está recebendo arquivos agora'));
  t.botao('Tentar de novo').clicar();
  assert.strictEqual(t.enviadas.length, 2);
});

test('sem resposta do anfitrião, falha com mensagem', () => {
  const t = montar();
  t.u.adicionar([arq(1000)]);
  t.agenda[0]();
  assert.ok(t.textos().some((x) => x.includes('não respondeu')));
});

test('queda da conexão no meio do envio falha e permite tentar de novo ou remover', () => {
  const t = montar();
  t.u.adicionar([arq(1000)]);
  t.u.aoPronto({ token: 't' });
  t.xhrs[0].onerror();
  assert.ok(t.textos().includes('A conexão caiu e o arquivo não foi enviado.'));
  assert.ok(t.botao('Tentar de novo'));
  assert.ok(t.botao('Remover'));
});

test('cancelar aborta o envio e tira o item; resposta tardia é ignorada', () => {
  const t = montar();
  t.u.adicionar([arq(1000)]);
  t.u.aoPronto({ token: 't' });
  t.botao('Cancelar').clicar();
  assert.strictEqual(t.xhrs[0].abortou, true);
  t.xhrs[0].status = 200;
  t.xhrs[0].onload();
  assert.ok(!t.textos().some((x) => x.startsWith('✓')));
  assert.ok(!t.textos().some((x) => x.startsWith('SEUS ENVIOS')));
});

test('erro do servidor no corpo mostra o texto dele', () => {
  const t = montar();
  t.u.adicionar([arq(1000)]);
  t.u.aoPronto({ token: 't' });
  t.xhrs[0].status = 413;
  t.xhrs[0].responseText = '{"ok":false,"erro":"Arquivo maior que o combinado"}';
  t.xhrs[0].onload();
  assert.ok(t.textos().includes('Arquivo maior que o combinado'));
});

test('recebimento desligado: mostra aviso e não oferece escolher', () => {
  const t = montar();
  t.u.definirConfig({ enabled: false, maxBytes: 10_000_000 });
  assert.ok(t.textos().includes('Envio indisponível'));
  assert.strictEqual(t.botao('Escolher arquivo'), undefined);
});
