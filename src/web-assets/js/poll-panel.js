/**
 * Painel "Enquete" do participante (ADR-011). Recebe `POLL_OPENED`, `POLL_RESULT` e `POLL_CLOSED`
 * (e o retrato `poll` do `CONNECTED`), desenha tudo dentro de `#pollArea` e envia `POLL_VOTE`.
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

export class PollPanel {
  /**
   * @param {{ enviar: Function, onNovidade?: Function }} opcoes
   *   `onNovidade(tipo, enquete)` avisa 'aberta' (nova enquete) e 'encerrada' (resultado pronto).
   */
  constructor({ enviar, onNovidade } = {}) {
    this.raiz = document.getElementById('pollArea');
    this.enviar = enviar || (() => {});
    this.onNovidade = onNovidade || (() => {});
    /** { id, pergunta, opcoes:[{id,texto}], multipla, anonima, aberta, totais, votantes, meu } */
    this.enquete = null;
    this.rascunho = [];
    this.editando = false;
    this.aguardandoResposta = false;
    this.enviado = [];
    this.entradas = [];
    this.botaoEnviar = null;
    this.render();
  }

  /** `CONNECTED.poll`: quem entra ou reconecta. Não é novidade; mantém o que já se sabe da mesma enquete. */
  aplicarRetrato(poll) {
    const nova = this.lerEnquete(poll);
    if (!nova) {
      this.enquete = null;
    } else {
      const mesma = this.enquete && this.enquete.id === nova.id;
      if (mesma && nova.aberta) {
        nova.totais = this.enquete.totais;
        nova.votantes = this.enquete.votantes;
      }
      if (mesma) nova.meu = this.enquete.meu;
      if (!mesma) this.rascunho = [];
      if (poll.state === 'closed') {
        nova.aberta = false;
        this.lerResultado(nova, poll);
      }
      this.enquete = nova;
    }
    this.render();
  }

  aoAbrir(payload) {
    const nova = this.lerEnquete(payload);
    if (!nova) return;
    this.enquete = nova;
    this.rascunho = [];
    this.editando = false;
    this.aguardandoResposta = false;
    this.render();
    this.onNovidade('aberta', nova);
  }

  aoReceberResultado(payload) {
    if (!this.enquete || !payload || payload.id !== this.enquete.id) return;
    this.lerResultado(this.enquete, payload);
    // Só a resposta ao NOSSO envio fecha a edição; o resultado de outro voto não a interrompe.
    if (this.aguardandoResposta) {
      this.aguardandoResposta = false;
      this.editando = false;
      this.enquete.meu = this.enviado.slice();
      guardarVoto(this.enquete.id, this.enquete.meu);
    } else if (this.editando) {
      return; // escolhendo: a tela só tem as opções, e recriá-las tiraria o foco de quem usa o teclado
    }
    this.render();
  }

  /** Depois de (re)conectar e identificar: reenvia o voto guardado (idempotente; religa o voto à identidade atual). */
  reenviarVotoGuardado() {
    const e = this.enquete;
    if (!e || !e.aberta || e.meu.length === 0) return;
    this.enviar({ type: 'POLL_VOTE', payload: { id: e.id, options: e.meu.slice() } });
  }

  aoEncerrar(payload) {
    if (!this.enquete || !payload || payload.id !== this.enquete.id) return;
    const estavaAberta = this.enquete.aberta;
    this.enquete.aberta = false;
    this.lerResultado(this.enquete, payload);
    this.editando = false;
    this.aguardandoResposta = false;
    this.render();
    if (estavaAberta) this.onNovidade('encerrada', this.enquete);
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
      aberta: true, totais: null, votantes: 0, meu: lerVotoGuardado(p.id)
    };
  }

  lerResultado(enquete, p) {
    if (p.totals && typeof p.totals === 'object') enquete.totais = p.totals;
    if (Number.isFinite(p.voters)) enquete.votantes = p.voters;
  }

  // MARK: - Ações

  marcar(id) {
    const e = this.enquete;
    if (!e || !e.aberta) return;
    if (!e.multipla) {
      this.rascunho = [id];
    } else {
      this.rascunho = this.rascunho.includes(id) ? this.rascunho.filter((x) => x !== id) : this.rascunho.concat(id);
    }
    // Sem recriar as opções: quem usa o teclado não perde o foco a cada marcação.
    for (const { id: opcao, entrada, rotulo } of this.entradas) {
      const marcada = this.rascunho.includes(opcao);
      entrada.checked = marcada;
      rotulo.className = marcada ? 'poll-opcao selecionada' : 'poll-opcao';
    }
    if (this.botaoEnviar) this.botaoEnviar.disabled = this.rascunho.length === 0;
  }

  enviarVoto() {
    const e = this.enquete;
    if (!e || !e.aberta || this.rascunho.length === 0) return;
    this.aguardandoResposta = true;
    this.enviado = this.rascunho.slice();
    this.enviar({ type: 'POLL_VOTE', payload: { id: e.id, options: this.rascunho.slice() } });
  }

  mudarVoto() {
    this.editando = true;
    this.rascunho = this.enquete ? this.enquete.meu.slice() : [];
    this.render();
  }

  // MARK: - Desenho

  render() {
    if (!this.raiz) return;
    while (this.raiz.firstChild) this.raiz.removeChild(this.raiz.firstChild);
    this.entradas = [];
    this.botaoEnviar = null;
    const e = this.enquete;
    if (!e) {
      const vazio = el('div', 'vazio');
      vazio.appendChild(el('p', 'vazio-titulo', 'Nenhuma enquete agora'));
      vazio.appendChild(el('p', 'vazio-sub', 'Quando o anfitrião abrir uma, ela aparece aqui'));
      this.raiz.appendChild(vazio);
      return;
    }

    this.raiz.appendChild(this.cabecalho(e));
    const votou = e.meu.length > 0;
    if (!e.aberta) {
      this.raiz.appendChild(this.barras(e));
      this.raiz.appendChild(el('p', 'poll-meta', votou
        ? `Você votou em: ${this.textoDe(e, e.meu)}`
        : 'Você não votou'));
    } else if (!votou || this.editando) {
      this.raiz.appendChild(this.opcoes(e));
      this.raiz.appendChild(this.botaoDeEnvio(votou));
    } else {
      this.raiz.appendChild(el('div', 'poll-confirmacao', `Voto enviado: ${this.textoDe(e, e.meu)}`));
      this.raiz.appendChild(this.barras(e));
      this.raiz.appendChild(el('p', 'poll-meta', `${plural(e.votantes, 'participante já votou', 'participantes já votaram')}`));
      const mudar = el('button', 'botao botao-texto', 'Mudar meu voto');
      mudar.setAttribute('type', 'button');
      mudar.addEventListener('click', () => this.mudarVoto());
      this.raiz.appendChild(mudar);
    }
  }

  textoDe(e, ids) {
    return e.opcoes.filter((o) => ids.includes(o.id)).map((o) => o.texto).join(', ');
  }

  cabecalho(e) {
    const cartao = el('div', 'poll-cartao');
    cartao.appendChild(el('p', 'poll-pergunta', e.pergunta));
    const tags = el('div', 'poll-tags');
    tags.appendChild(el('span', 'poll-tag', e.multipla ? 'Marque uma ou mais' : 'Marque uma'));
    tags.appendChild(el('span', e.anonima ? 'poll-tag poll-tag-anonima' : 'poll-tag',
      e.anonima ? 'Votos anônimos' : 'O anfitrião vê quem votou'));
    if (!e.aberta) tags.appendChild(el('span', 'poll-tag', 'Encerrada'));
    cartao.appendChild(tags);
    return cartao;
  }

  opcoes(e) {
    const lista = el('div', 'poll-opcoes');
    for (const o of e.opcoes) {
      const marcada = this.rascunho.includes(o.id);
      const rotulo = el('label', marcada ? 'poll-opcao selecionada' : 'poll-opcao');
      const entrada = el('input');
      entrada.setAttribute('type', e.multipla ? 'checkbox' : 'radio');
      entrada.setAttribute('name', 'poll-opcao');
      entrada.checked = marcada;
      entrada.addEventListener('change', () => this.marcar(o.id));
      rotulo.appendChild(entrada);
      this.entradas.push({ id: o.id, entrada, rotulo });
      rotulo.appendChild(el('span', 'poll-opcao-texto', o.texto));
      lista.appendChild(rotulo);
    }
    return lista;
  }

  botaoDeEnvio(jaVotou) {
    const botao = el('button', 'botao botao-preenchido', jaVotou ? 'Salvar novo voto' : 'Enviar voto');
    botao.setAttribute('type', 'button');
    botao.disabled = this.rascunho.length === 0;
    botao.addEventListener('click', () => this.enviarVoto());
    this.botaoEnviar = botao;
    return botao;
  }

  barras(e) {
    const grupo = el('div', 'poll-barras');
    const totais = e.totais || {};
    for (const o of e.opcoes) {
      const n = Number(totais[o.id]) || 0;
      const pct = e.votantes > 0 ? Math.round((n / e.votantes) * 100) : 0;
      const linha = el('div', e.meu.includes(o.id) ? 'poll-barra meu' : 'poll-barra');
      const topo = el('div', 'poll-barra-topo');
      topo.appendChild(el('span', 'poll-barra-texto', o.texto));
      topo.appendChild(el('b', 'poll-barra-valor', `${n} (${pct}%)`));
      const trilho = el('div', 'poll-barra-trilho');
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
