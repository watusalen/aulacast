/**
 * Painel "Enquete" do participante (ADR-011). Recebe `POLL_OPENED`, `POLL_RESULT` e `POLL_CLOSED`
 * (e o retrato `polls` do `CONNECTED`), desenha tudo dentro de `#pollArea` e envia `POLL_VOTE`.
 * Várias enquetes podem estar abertas ao mesmo tempo: cada uma tem o próprio voto e o próprio estado.
 *
 * Todo texto vindo do servidor (pergunta, opções) entra só por `textContent`, nunca como HTML.
 * Os totais só chegam depois que o participante votou, ou com a enquete encerrada.
 * O servidor NUNCA devolve o voto de ninguém: o próprio voto fica aqui (sessionStorage, por id da
 * enquete) e é reenviado ao reconectar, o que também o liga à identidade atual (ADR-011).
 */

const PREFIXO_VOTO = 'aulacast.enquete.';

function lerVotoGuardado(id) {
  try {
    const lista = JSON.parse(sessionStorage.getItem(PREFIXO_VOTO + id));
    return Array.isArray(lista) ? lista.filter((x) => typeof x === 'string') : [];
  } catch { return []; }
}

function guardarVoto(id, opcoes) {
  try { sessionStorage.setItem(PREFIXO_VOTO + id, JSON.stringify(opcoes)); } catch { /* sem armazenamento: segue sem */ }
}

function el(tag, classe, texto) {
  const e = document.createElement(tag);
  if (classe) e.className = classe;
  if (texto !== undefined) e.textContent = texto;
  return e;
}

const plural = (n, um, varios) => `${n} ${n === 1 ? um : varios}`;

/** O ícone de enquete do botão da barra (a fonte recortada de ícones não tem um): três barras. */
function iconeDeEnquete() {
  if (typeof document.createElementNS !== 'function') return null;
  const SVG = 'http://www.w3.org/2000/svg';
  const s = document.createElementNS(SVG, 'svg');
  s.setAttribute('viewBox', '0 0 24 24');
  s.setAttribute('aria-hidden', 'true');
  s.setAttribute('class', 'icone');
  for (const [x, y, h] of [[4, 12, 8], [10, 4, 16], [16, 9, 11]]) {
    const r = document.createElementNS(SVG, 'rect');
    r.setAttribute('x', String(x)); r.setAttribute('y', String(y));
    r.setAttribute('width', '4'); r.setAttribute('height', String(h));
    r.setAttribute('rx', '1.5'); r.setAttribute('fill', 'currentColor');
    s.appendChild(r);
  }
  return s;
}

export class PollPanel {
  /**
   * @param {{ enviar: Function, onNovidade?: Function }} opcoes
   *   `onNovidade(tipo, enquete)` avisa 'aberta' (nova enquete) e 'encerrada' (resultado pronto).
   */
  constructor({ enviar, onNovidade } = {}) {
    this.raiz = document.getElementById('pollArea');
    this.enviar = enviar || (() => {});
    this.onNovidade = onNovidade || (() => {});
    /**
     * Da mais nova para a mais antiga. Cada uma: { id, pergunta, opcoes:[{id,texto}], multipla, anonima, aberta,
     * totais, votantes, meu, rascunho, editando, aguardando, enviado, entradas, botaoEnviar, titulo }.
     */
    this.enquetes = [];
    /** Região anunciada pelo leitor de tela; fica fora do que o render() recria. */
    this.aviso = el('div', 'so-leitor');
    this.aviso.setAttribute('role', 'status');
    this.aviso.setAttribute('aria-live', 'polite');
    this.focarEm = null;
    this.render();
  }

  /** A enquete mais recente (compatível com quem só conhece uma). */
  get enquete() { return this.enquetes[0] || null; }

  /** A que os atalhos sem id usam: a aberta mais nova, ou a mais recente. */
  alvo(id) {
    if (id) return this.enquetes.find((e) => e.id === id) || null;
    return this.enquetes.find((e) => e.aberta) || this.enquete;
  }

  anunciar(texto) {
    this.aviso.textContent = '';
    this.aviso.textContent = texto;
  }

  /** `CONNECTED.polls` (ou só `poll`): quem entra ou reconecta. Não é novidade; mantém o que já se sabe de cada uma. */
  aplicarRetrato(poll, polls) {
    const retratos = Array.isArray(polls) && polls.length > 0 ? polls : (poll ? [poll] : []);
    const novas = [];
    for (const r of retratos) {
      const nova = this.lerEnquete(r);
      if (!nova) continue;
      const antiga = this.enquetes.find((e) => e.id === nova.id);
      if (antiga) {
        if (nova.aberta) { nova.totais = antiga.totais; nova.votantes = antiga.votantes; }
        nova.meu = antiga.meu;
        nova.rascunho = antiga.rascunho;
        nova.editando = antiga.editando;
        nova.aguardando = antiga.aguardando;
        nova.enviado = antiga.enviado;
      }
      if (r.state === 'closed') {
        nova.aberta = false;
        this.lerResultado(nova, r);
      }
      novas.push(nova);
    }
    this.enquetes = novas;
    this.render();
  }

  aoAbrir(payload) {
    const nova = this.lerEnquete(payload);
    if (!nova) return;
    this.enquetes = this.enquetes.filter((e) => e.id !== nova.id);
    this.enquetes.unshift(nova);
    this.render();
    this.anunciar(`Nova enquete: ${nova.pergunta}`);
    this.onNovidade('aberta', nova);
  }

  aoReceberResultado(payload) {
    const e = payload ? this.alvo(payload.id) : null;
    if (!e || e.id !== payload.id) return;
    this.lerResultado(e, payload);
    // Só a resposta ao NOSSO envio fecha a edição; o resultado de outro voto não a interrompe.
    if (e.aguardando) {
      e.aguardando = false;
      e.editando = false;
      e.meu = e.enviado.slice();
      guardarVoto(e.id, e.meu);
      this.focarEm = e.id;
      this.anunciar(`Voto enviado: ${this.textoDe(e, e.meu)}`);
    } else if (e.editando) {
      return; // escolhendo: a tela só tem as opções, e recriá-las tiraria o foco de quem usa o teclado
    }
    this.render();
  }

  /** Depois de (re)conectar e identificar: reenvia o voto guardado de cada enquete aberta (idempotente; religa o voto à identidade atual). */
  reenviarVotoGuardado() {
    for (const e of this.enquetes) {
      if (!e.aberta || e.meu.length === 0) continue;
      this.enviar({ type: 'POLL_VOTE', payload: { id: e.id, options: e.meu.filter((o) => e.opcoes.some((x) => x.id === o)) } });
    }
  }

  aoEncerrar(payload) {
    const e = payload ? this.alvo(payload.id) : null;
    if (!e || e.id !== payload.id) return;
    const estavaAberta = e.aberta;
    e.aberta = false;
    this.lerResultado(e, payload);
    e.editando = false;
    e.aguardando = false;
    this.focarEm = e.id;
    if (estavaAberta) this.anunciar('Enquete encerrada. Resultado final disponível');
    this.render();
    if (estavaAberta) this.onNovidade('encerrada', e);
  }

  // MARK: - Leitura do que chega (validada: o servidor é confiável, mas a página não quebra com lixo)

  lerEnquete(p) {
    if (!p || typeof p.id !== 'string' || typeof p.question !== 'string' || !Array.isArray(p.options)) return null;
    const opcoes = p.options
      .filter((o) => o && typeof o.id === 'string' && typeof o.text === 'string')
      .map((o) => ({ id: o.id, texto: o.text }));
    if (opcoes.length === 0) return null;
    return {
      id: p.id, pergunta: p.question, opcoes, multipla: p.multiple === true, anonima: p.anonymous === true,
      aberta: true, totais: null, votantes: 0, meu: lerVotoGuardado(p.id),
      rascunho: [], editando: false, aguardando: false, enviado: [], entradas: [], botaoEnviar: null, titulo: null
    };
  }

  lerResultado(enquete, p) {
    if (p.totals && typeof p.totals === 'object') enquete.totais = p.totals;
    if (Number.isFinite(p.voters)) enquete.votantes = p.voters;
  }

  // MARK: - Ações

  marcar(id, enqueteId) {
    const e = this.alvo(enqueteId);
    if (!e || !e.aberta) return;
    if (!e.multipla) {
      e.rascunho = [id];
    } else {
      e.rascunho = e.rascunho.includes(id) ? e.rascunho.filter((x) => x !== id) : e.rascunho.concat(id);
    }
    // Sem recriar as opções: quem usa o teclado não perde o foco a cada marcação.
    for (const { id: opcao, entrada, rotulo } of e.entradas) {
      const marcada = e.rascunho.includes(opcao);
      entrada.checked = marcada;
      rotulo.className = marcada ? 'poll-opcao selecionada' : 'poll-opcao';
    }
    if (e.botaoEnviar) e.botaoEnviar.disabled = e.rascunho.length === 0;
  }

  enviarVoto(enqueteId) {
    const e = this.alvo(enqueteId);
    if (!e || !e.aberta || e.rascunho.length === 0) return;
    e.aguardando = true;
    e.enviado = e.rascunho.slice();
    this.enviar({ type: 'POLL_VOTE', payload: { id: e.id, options: e.rascunho.slice() } });
  }

  mudarVoto(enqueteId) {
    const e = this.alvo(enqueteId);
    if (!e) return;
    e.editando = true;
    e.rascunho = e.meu.slice();
    this.focarEm = e.id;
    this.render();
  }

  // MARK: - Desenho

  render() {
    if (!this.raiz) return;
    while (this.raiz.firstChild) this.raiz.removeChild(this.raiz.firstChild);
    this.raiz.appendChild(this.aviso);
    if (this.enquetes.length === 0) {
      const vazio = el('div', 'vazio');
      const icone = iconeDeEnquete();
      if (icone) vazio.appendChild(icone);
      vazio.appendChild(el('p', 'vazio-titulo', 'Nenhuma enquete agora'));
      vazio.appendChild(el('p', 'vazio-sub', 'Quando o anfitrião abrir uma, ela aparece aqui'));
      this.raiz.appendChild(vazio);
      return;
    }
    // As abertas primeiro (mais nova no topo); as encerradas depois, na mesma ordem.
    const ordem = this.enquetes.filter((e) => e.aberta).concat(this.enquetes.filter((e) => !e.aberta));
    for (const e of ordem) this.raiz.appendChild(this.desenharEnquete(e));
    if (this.focarEm) {
      const alvo = this.enquetes.find((e) => e.id === this.focarEm);
      this.focarEm = null;
      if (alvo && alvo.titulo && typeof alvo.titulo.focus === 'function') alvo.titulo.focus();
    }
  }

  desenharEnquete(e) {
    e.entradas = [];
    e.botaoEnviar = null;
    const bloco = el('section', 'poll-bloco');
    bloco.appendChild(this.cabecalho(e));
    const votou = e.meu.length > 0;
    if (!e.aberta) {
      bloco.appendChild(this.barras(e));
      bloco.appendChild(el('p', 'poll-meta', votou
        ? `Você votou em: ${this.textoDe(e, e.meu)}`
        : 'Você não votou'));
      if (e.multipla) bloco.appendChild(el('p', 'poll-meta', 'Percentuais sobre quem votou; cada um podia marcar mais de uma opção'));
    } else if (!votou || e.editando) {
      bloco.appendChild(this.opcoes(e));
      const rodape = el('div', 'poll-rodape');
      rodape.appendChild(this.botaoDeEnvio(e, votou));
      bloco.appendChild(rodape);
    } else {
      bloco.appendChild(el('div', 'poll-confirmacao', `Voto enviado: ${this.textoDe(e, e.meu)}`));
      bloco.appendChild(this.barras(e));
      bloco.appendChild(el('p', 'poll-meta', `${plural(e.votantes, 'participante já votou', 'participantes já votaram')}${e.multipla ? '. Cada um pode marcar mais de uma opção, então a soma pode passar de 100%' : ''}`));
      const mudar = el('button', 'botao botao-grande botao-texto', 'Mudar meu voto');
      mudar.setAttribute('type', 'button');
      mudar.addEventListener('click', () => this.mudarVoto(e.id));
      bloco.appendChild(mudar);
    }
    return bloco;
  }

  textoDe(e, ids) {
    return e.opcoes.filter((o) => ids.includes(o.id)).map((o) => o.texto).join(', ');
  }

  cabecalho(e) {
    const cartao = el('div', 'poll-cartao');
    const pergunta = el('h2', 'poll-pergunta', e.pergunta);
    pergunta.id = `pollPergunta-${e.id}`;
    pergunta.setAttribute('tabindex', '-1');
    e.titulo = pergunta;
    cartao.appendChild(pergunta);
    const tags = el('div', 'poll-tags');
    // Os mesmos chips do app do anfitrião (Mac), para os dois lados contarem a mesma história.
    tags.appendChild(el('span', 'poll-tag', e.multipla ? 'Múltipla escolha' : 'Escolha única'));
    if (e.anonima) tags.appendChild(el('span', 'poll-tag poll-tag-anonima', 'Votos anônimos'));
    if (!e.aberta) tags.appendChild(el('span', 'poll-tag', 'Encerrada'));
    cartao.appendChild(tags);
    return cartao;
  }

  opcoes(e) {
    const lista = el('div', 'poll-opcoes');
    lista.setAttribute('role', e.multipla ? 'group' : 'radiogroup');
    lista.setAttribute('aria-labelledby', `pollPergunta-${e.id}`);
    for (const o of e.opcoes) {
      const marcada = e.rascunho.includes(o.id);
      const rotulo = el('label', marcada ? 'poll-opcao selecionada' : 'poll-opcao');
      const entrada = el('input');
      entrada.setAttribute('type', e.multipla ? 'checkbox' : 'radio');
      entrada.setAttribute('name', `poll-${e.id}`);
      entrada.checked = marcada;
      entrada.addEventListener('change', () => this.marcar(o.id, e.id));
      rotulo.appendChild(entrada);
      e.entradas.push({ id: o.id, entrada, rotulo });
      rotulo.appendChild(el('span', 'poll-opcao-texto', o.texto));
      lista.appendChild(rotulo);
    }
    return lista;
  }

  botaoDeEnvio(e, jaVotou) {
    const botao = el('button', 'botao botao-grande botao-preenchido', jaVotou ? 'Salvar novo voto' : 'Enviar voto');
    botao.setAttribute('type', 'button');
    botao.disabled = e.rascunho.length === 0;
    botao.addEventListener('click', () => this.enviarVoto(e.id));
    e.botaoEnviar = botao;
    return botao;
  }

  barras(e) {
    const grupo = el('div', 'poll-barras');
    const totais = e.totais || {};
    for (const o of e.opcoes) {
      const n = Number(totais[o.id]) || 0;
      const pct = e.votantes > 0 ? Math.min(100, Math.round((n / e.votantes) * 100)) : 0;
      const meu = e.meu.includes(o.id);
      const linha = el('div', meu ? 'poll-barra meu' : 'poll-barra');
      const topo = el('div', 'poll-barra-topo');
      topo.appendChild(el('span', 'poll-barra-texto', o.texto));
      if (meu) topo.appendChild(el('span', 'poll-seu-voto', '✓ Seu voto'));
      topo.appendChild(el('b', 'poll-barra-valor', `${n} (${pct}%)`));
      const trilho = el('div', 'poll-barra-trilho');
      trilho.setAttribute('role', 'progressbar');
      trilho.setAttribute('aria-valuemin', '0');
      trilho.setAttribute('aria-valuemax', '100');
      trilho.setAttribute('aria-valuenow', String(pct));
      trilho.setAttribute('aria-valuetext', `${o.texto}: ${plural(n, 'voto', 'votos')}, ${pct}%`);
      const preenchida = el('i');
      preenchida.style.width = `${pct}%`;
      trilho.appendChild(preenchida);
      linha.appendChild(topo);
      linha.appendChild(trilho);
      grupo.appendChild(linha);
    }
    return grupo;
  }
}
