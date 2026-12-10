/**
 * Vinte-e-um (jogo de 21) da sala de espera (ADR-013), do lado do participante.
 *
 * O servidor decide tudo (mesas, vez, cartas, saldo); esta classe desenha o `GAME_STATE` recebido e
 * manda as jogadas (`GAME_JOIN`, `GAME_LEAVE`, `GAME_BET`, `GAME_ACTION`). Todo texto vindo do servidor
 * (nomes!) entra por `textContent`: nunca por `innerHTML`.
 *
 * A mesa NÃO é redesenhada a cada estado: cartas, assentos e fichas ficam vivos entre um estado e o
 * seguinte, e só o que mudou ganha animação (carta brotando de trás da mesa e virando, a carta da banca sendo
 * revelada, as cartas indo para o descarte, fichas voando na aposta e no pagamento). Com "reduzir
 * movimento" ligado no aparelho, tudo aparece sem animar.
 */

const NAIPES = { S: '♠', H: '♥', D: '♦', C: '♣' };
const NOMES_DOS_NAIPES = { S: 'espadas', H: 'copas', D: 'ouros', C: 'paus' };
const VERMELHOS = new Set(['H', 'D']);
const INTERVALO_DA_DISTRIBUICAO = 170;
const DURACAO_DA_ENTREGA = 560;
/** Quantas rodadas o painel do descarte mostra (as mais recentes primeiro). */
const RODADAS_NO_DESCARTE = 8;
/** Depois que os botões mudam, um clique que já vinha não vale (evita apostar ou jogar sem querer). */
const TRAVA_DE_CLIQUE = 400;
const SVG = 'http://www.w3.org/2000/svg';

/** "10H" -> { valor: '10', naipe: '♥', vermelha: true }; "??" -> carta fechada. */
export function descreverCarta(codigo) {
  if (codigo === '??') return { fechada: true, valor: '', naipe: '', vermelha: false };
  const naipe = codigo.slice(-1);
  return { fechada: false, valor: codigo.slice(0, -1), naipe: NAIPES[naipe] || '', vermelha: VERMELHOS.has(naipe) };
}

// MARK: Peças de DOM (sem innerHTML)

function el(tag, classeCss, texto) {
  const e = document.createElement(tag);
  if (classeCss) e.className = classeCss;
  if (texto !== undefined && texto !== null) e.textContent = String(texto);
  return e;
}

function limparFilhos(e) {
  while (e && e.firstChild) e.removeChild(e.firstChild);
}

function classe(e, nome, ligada) {
  const atuais = new Set(String(e.className || '').split(' ').filter(Boolean));
  if (ligada) atuais.add(nome); else atuais.delete(nome);
  e.className = [...atuais].join(' ');
}

/** Ícones desenhados (a fonte recortada de ícones não tem cartas nem fichas). Traço de 2 numa grade de 24. */
const ICONES = {
  pedir: 'M12 5v14M5 12h14',
  parar: 'M8 13V6.5a1.5 1.5 0 0 1 3 0V12m0-1V5a1.5 1.5 0 0 1 3 0v7m0-1V7a1.5 1.5 0 0 1 3 0v7.5a6.5 6.5 0 0 1-6.5 6.5h-.6a6 6 0 0 1-4.7-2.3l-2.6-3.3a1.6 1.6 0 0 1 2.4-2.1L8 15',
  dobrar: 'M4 8.5c0-1.7 3.6-3 8-3s8 1.3 8 3-3.6 3-8 3-8-1.3-8-3zm0 0V12c0 1.7 3.6 3 8 3s8-1.3 8-3V8.5M4 12v3.5c0 1.7 3.6 3 8 3s8-1.3 8-3V12',
  sair: 'M14 4h4a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-4M10 16l-4-4 4-4M6 12h10',
  ficha: 'M12 3a9 9 0 1 1 0 18 9 9 0 0 1 0-18zm0 4.5a4.5 4.5 0 1 1 0 9 4.5 4.5 0 0 1 0-9zM12 3v4.5m0 9V21M3 12h4.5m9 0H21',
  trofeu: 'M8 4h8v5a4 4 0 0 1-8 0V4zM8 6H5v1a3 3 0 0 0 3 3m8-4h3v1a3 3 0 0 1-3 3m-4 3v4m-4 4h8m-6-4h4'
};

function icone(nome) {
  if (typeof document.createElementNS !== 'function' || !ICONES[nome]) return null;
  const s = document.createElementNS(SVG, 'svg');
  s.setAttribute('viewBox', '0 0 24 24');
  s.setAttribute('aria-hidden', 'true');
  s.setAttribute('class', 'jogo-icone');
  const p = document.createElementNS(SVG, 'path');
  p.setAttribute('d', ICONES[nome]);
  s.appendChild(p);
  return s;
}

/** Põe o ícone antes do texto (no DOM de teste, sem insertBefore, o botão fica só com o texto). */
function comIcone(e, nome) {
  const i = icone(nome);
  if (i && typeof e.insertBefore === 'function') e.insertBefore(i, e.firstChild);
  return e;
}

function botao(texto, classeCss, aoClicar, { desligado = false, rotulo, icone: nomeDoIcone } = {}) {
  const b = el('button', classeCss, texto);
  b.type = 'button';
  b.disabled = desligado;
  if (rotulo) b.setAttribute('aria-label', rotulo);
  b.addEventListener('click', () => aoClicar(b));
  if (nomeDoIcone) comIcone(b, nomeDoIcone);
  return b;
}

// MARK: Movimento

function movimentoReduzido() {
  return Boolean(globalThis.matchMedia && globalThis.matchMedia('(prefers-reduced-motion: reduce)').matches);
}

function animar(e, quadros, opcoes) {
  if (!e || typeof e.animate !== 'function' || movimentoReduzido()) return null;
  try { return e.animate(quadros, opcoes); } catch { return null; }
}

function caixa(e) {
  if (!e || typeof e.getBoundingClientRect !== 'function') return null;
  const r = e.getBoundingClientRect();
  return r.width || r.height ? r : null;
}

function depois(ms, fn) {
  if (typeof setTimeout !== 'function') return;
  const t = setTimeout(fn, ms);
  if (t && typeof t.unref === 'function') t.unref();
}

const centro = (r) => ({ x: r.left + r.width / 2, y: r.top + r.height / 2 });
const MOLA = 'cubic-bezier(.38, 1.21, .22, 1)';
const SAIDA = 'cubic-bezier(.2, .8, .2, 1)';

function pular(e) {
  animar(e, [{ transform: 'scale(.6)', opacity: 0 }, { transform: 'scale(1.12)', opacity: 1, offset: 0.6 }, { transform: 'scale(1)' }],
    { duration: 380, easing: MOLA });
}

// MARK: Cartas

function criarCarta(codigo) {
  const c = el('span', 'carta');
  c.miolo = el('span', 'carta-miolo');
  c.frente = el('span', 'carta-frente');
  c.miolo.appendChild(c.frente);
  c.miolo.appendChild(el('span', 'carta-verso'));
  c.appendChild(c.miolo);
  preencherCarta(c, codigo);
  return c;
}

function preencherCarta(c, codigo) {
  const d = descreverCarta(codigo);
  c.className = `carta${d.fechada ? ' carta-fechada' : ''}${d.vermelha ? ' carta-vermelha' : ''}`;
  limparFilhos(c.frente);
  c.setAttribute('role', 'img');
  if (d.fechada) {
    c.setAttribute('aria-label', 'carta fechada');
    return;
  }
  c.setAttribute('aria-label', `${d.valor} de ${NOMES_DOS_NAIPES[codigo.slice(-1)] || d.naipe}`);
  // Índice no canto de cima (valor sobre o naipe) e o mesmo, de ponta-cabeça, no canto de baixo.
  const canto = (css) => {
    const k = el('span', css);
    k.appendChild(el('span', 'carta-valor', d.valor));
    k.appendChild(el('span', 'carta-naipe', d.naipe));
    return k;
  };
  c.frente.appendChild(canto('carta-canto'));
  c.frente.appendChild(el('span', 'carta-centro', d.naipe));
  const baixo = canto('carta-canto carta-canto-baixo');
  baixo.setAttribute('aria-hidden', 'true');
  c.frente.appendChild(baixo);
}

// MARK: Lugares na mesa em meia-lua

/** Vagas na curva da mesa (graus; 90 é o meio, embaixo) e a de quem está olhando: embaixo, à direita. */
const VAGAS = {
  ate4: { vagas: [142, 108, 72, 38], minha: 72, aoLado: 108 },
  5: { vagas: [148, 119, 90, 61, 32], minha: 61 },
  6: { vagas: [152, 127.2, 102.4, 77.6, 52.8, 28], minha: 77.6 }
};

/** Número de 0 a 1 que depende só do texto (o sorteio dos lugares fica igual a cada estado da mesma mesa). */
function sorteador(texto) {
  let h = 2166136261;
  for (let i = 0; i < texto.length; i += 1) h = Math.imul(h ^ texto.charCodeAt(i), 16777619);
  return () => {
    h = Math.imul(h ^ (h >>> 15), 2246822507) ^ Math.imul(h ^ (h >>> 13), 3266489909);
    return ((h ^= h >>> 16) >>> 0) / 4294967296;
  };
}

/**
 * Ângulo de cada assento (na ordem do servidor). Quem olha fica sempre embaixo, à direita; com duas
 * pessoas a outra fica embaixo, à esquerda; com mais, as outras são sorteadas entre as vagas que sobram
 * (o sorteio usa `semente`, então a mesma mesa mantém os lugares).
 */
export function angulosDosLugares(assentos, semente = '') {
  const n = assentos.length;
  const { vagas, minha, aoLado } = VAGAS[n] || VAGAS.ate4;
  const eu = assentos.findIndex((a) => a && a.voce);
  if (eu < 0 || n > 6) return assentos.map((_, i) => vagas[i % vagas.length]);
  let livres = vagas.filter((v) => v !== minha);
  if (n === 2) {
    livres = [aoLado];
  } else {
    const sortear = sorteador(semente);
    for (let i = livres.length - 1; i > 0; i -= 1) {
      const j = Math.floor(sortear() * (i + 1));
      [livres[i], livres[j]] = [livres[j], livres[i]];
    }
  }
  let k = 0;
  return assentos.map((_, i) => (i === eu ? minha : livres[k++]));
}

function estilo(e, nome, valor) {
  if (e && e.style && typeof e.style.setProperty === 'function') e.style.setProperty(nome, valor);
}

/** Quanto um elemento está girado (o lugar gira de frente para o jogador), em radianos. */
function giroDe(e) {
  const ler = globalThis.getComputedStyle;
  if (!e || typeof ler !== 'function') return 0;
  try {
    const n = parseFloat(ler(e).rotate);
    return Number.isFinite(n) ? (n * Math.PI) / 180 : 0;
  } catch { return 0; }
}

/** Um deslocamento da tela convertido para dentro de um lugar girado (para a carta voar do lugar certo). */
function paraDentro(ang, dx, dy) {
  const c = Math.cos(ang);
  const s = Math.sin(ang);
  return { x: dx * c + dy * s, y: -dx * s + dy * c };
}

const ROTULO_DO_DESFECHO = {
  blackjack: 'Blackjack!', vitoria: 'Ganhou', empate: 'Empate', derrota: 'Perdeu', estouro: 'Estourou'
};

/** Texto e tom do selo de cada jogador (o tom vira classe: nota-ganhou, nota-perdeu…). */
function selo(a, m) {
  if (a.ausente) return ['Saiu da mesa', 'neutra'];
  if (m.fase === 'fim' && a.desfecho) {
    const sinal = a.delta > 0 ? `+${a.delta}` : a.delta < 0 ? `−${-a.delta}` : '';
    const tom = { blackjack: 'blackjack', vitoria: 'ganhou', empate: 'neutra', derrota: 'perdeu', estouro: 'estourou' }[a.desfecho] || 'neutra';
    return [`${ROTULO_DO_DESFECHO[a.desfecho] || ''} ${sinal}`.trim(), tom];
  }
  if (a.castigo > 0) return ['Espera uma rodada', 'neutra'];
  if (a.participa === false && m.fase !== 'apostando') return ['Fora desta rodada', 'neutra'];
  if (a.estado === 'blackjack') return ['Blackjack!', 'blackjack'];
  if (a.estado === 'estourou') return ['Estourou', 'estourou'];
  if (a.estado === 'parou' && m.fase !== 'apostando') return [a.tempoEsgotado ? 'Tempo esgotado' : 'Parou', 'neutra'];
  if (a.apostaRepetida && m.fase === 'jogando' && !a.vez) return ['Aposta repetida', 'neutra'];
  if (a.vez) return ['Na vez', 'vez'];
  return ['', ''];
}

export class GamePanel {
  /**
   * @param {{ enviar: Function, raiz?: HTMLElement, botaoEntrar?: HTMLElement, relogio?: Function, travaDeClique?: number }} opcoes
   */
  constructor({ enviar, raiz, botaoEntrar, relogio, travaDeClique = TRAVA_DE_CLIQUE } = {}) {
    this.enviar = enviar;
    this.travaDeClique = travaDeClique;
    this.raiz = raiz || document.getElementById('gameStage');
    this.botaoEntrar = botaoEntrar || document.getElementById('gameJoinBtn');
    // O mesmo convite aparece na tela de pausa (o anfitrião pode ligar o jogo enquanto a transmissão está pausada).
    const naPausa = botaoEntrar ? null : document.getElementById('gameJoinBtnPausa');
    this.botoesEntrar = [this.botaoEntrar, naPausa].filter(Boolean);
    this.estado = null;
    this.noAr = false;
    this.restam = null;
    this.prazoTotal = null;
    this.relogio = relogio || ((fn) => setInterval(fn, 1000));
    this.timer = null;
    /** Apertou Jogar e o servidor ainda não respondeu: a mesa já aparece, sem esperar a rede. */
    this.entrando = false;
    this.tela = null;
    this.vista = null;
    this.ultimaFicha = null;
    /** Cartas que já saíram, por mesa: ficam guardadas mesmo se a pessoa sai e volta (a mesa é refeita). */
    this.descartes = new Map();
    this.chaveDaTela = null;
    this.botoesEntrar.forEach((b) => {
      b.addEventListener('click', () => {
        this.enviar({ type: 'GAME_JOIN' });
        this.entrando = true;
        this.desenhar();
        depois(6000, () => { if (this.entrando) { this.entrando = false; this.desenhar(); } });
      });
    });
    this.desenhar();
  }

  /** Estado novo vindo do servidor (`GAME_STATE`). */
  aplicarEstado(payload) {
    this.estado = payload && typeof payload === 'object' ? payload : null;
    const e = this.estado && this.estado.estado;
    if (!this.estado || !this.estado.habilitado || e === 'fila' || e === 'mesa') this.entrando = false;
    const novo = this.estado && this.estado.mesa && typeof this.estado.mesa.restam === 'number' ? this.estado.mesa.restam : null;
    if (novo !== null && (this.restam === null || novo > this.restam)) this.prazoTotal = novo;
    this.restam = novo;
    this.desenhar();
    this.ajustarRelogio();
  }

  /** Transmissão no ar (ao vivo ou pausada): o jogo some e o botão também. */
  transmissaoNoAr(noAr) {
    if (this.noAr === Boolean(noAr)) return;
    this.noAr = Boolean(noAr);
    this.desenhar();
    this.ajustarRelogio();
  }

  get habilitado() { return Boolean(this.estado && this.estado.habilitado) && !this.noAr; }

  get jogando() {
    const e = this.estado && this.estado.estado;
    return this.habilitado && (this.entrando || e === 'fila' || e === 'mesa' || (e === 'fora' && this.estado.podeVoltar));
  }

  ajustarRelogio() {
    const precisa = this.jogando && this.restam !== null && this.restam > 0;
    if (precisa && !this.timer) {
      this.timer = this.relogio(() => this.tic());
    } else if (!precisa && this.timer) {
      clearInterval(this.timer);
      this.timer = null;
    }
  }

  tic() {
    if (this.restam === null || this.restam <= 0) return;
    this.restam -= 1;
    this.mostrarPrazo();
    if (this.restam <= 0) this.ajustarRelogio();
  }

  /** Segundos que faltam, num anel que esvazia (fica vermelho nos últimos 5). */
  mostrarPrazo() {
    const t = this.raiz && this.raiz.querySelector ? this.raiz.querySelector('.jogo-prazo') : null;
    if (t) t.textContent = `${this.restam} s`;
    const anel = this.vista && this.vista.anel;
    if (!anel) return;
    // Some sem deixar buraco: o ranking e o saldo não pulam de lugar entre as fases.
    classe(anel, 'jogo-prazo-oculto', !(this.restam > 0));
    const frac = this.prazoTotal ? Math.max(0, Math.min(1, this.restam / this.prazoTotal)) : 0;
    if (anel.style && typeof anel.style.setProperty === 'function') anel.style.setProperty('--frac', String(frac));
    classe(anel, 'jogo-prazo-urgente', this.restam > 0 && this.restam <= 5);
  }

  limpar() {
    limparFilhos(this.raiz);
    this.vista = null;
  }

  desenhar() {
    this.botoesEntrar.forEach((b) => { b.hidden = !(this.habilitado && !this.jogando); });
    if (!this.raiz) return;
    this.raiz.hidden = !this.jogando;
    if (!this.jogando) {
      this.limpar();
      this.tela = null;
      return;
    }
    const e = this.estado.estado;
    if (e === 'mesa') {
      const m = this.estado.mesa;
      const chave = `${m.id}|${(m.assentos || []).map((a) => a.nome).join('|')}`;
      if (this.vista && this.vista.chave === chave) {
        this.atualizarMesa(m, false);
      } else {
        const veioDeOutraTela = this.tela !== 'mesa';
        this.limpar();
        this.construirMesa(m, chave);
        if (veioDeOutraTela) this.entrarNaTela();
      }
      this.tela = 'mesa';
      this.chaveDaTela = null;
      return;
    }
    const tela = e === 'fila' ? 'fila' : this.entrando ? 'entrando' : 'volta';
    const f = this.estado.fila || {};
    const chaveDaTela = JSON.stringify([tela, f.total, f.lugares, this.estado.lugares, this.estado.saldo, this.estado.penalidade]);
    if (this.tela === tela && this.chaveDaTela === chaveDaTela) return;
    this.chaveDaTela = chaveDaTela;
    this.limpar();
    if (tela === 'fila') this.desenharFila();
    else if (tela === 'entrando') this.desenharEntrando();
    else this.desenharVolta();
    if (this.tela !== tela) this.entrarNaTela();
    this.tela = tela;
  }

  entrarNaTela() {
    animar(this.raiz, [{ opacity: 0, transform: 'scale(.98)' }, { opacity: 1, transform: 'none' }], { duration: 280, easing: SAIDA });
  }

  topo(titulo) {
    const topo = el('div', 'jogo-topo');
    topo.appendChild(el('h3', 'jogo-titulo', titulo));
    if (this.estado && typeof this.estado.saldo === 'number') {
      const saldo = el('span', 'jogo-saldo');
      saldo.valor = el('span', 'jogo-saldo-valor', `${this.estado.saldo} pontos`);
      saldo.appendChild(saldo.valor);
      comIcone(saldo, 'ficha');
      topo.appendChild(saldo);
      topo.saldo = saldo;
    }
    return topo;
  }

  /** Três cartas viradas se embaralhando (fila e entrada). */
  baralhoEmbaralhando() {
    const b = el('div', 'jogo-embaralhando');
    b.setAttribute('aria-hidden', 'true');
    for (let i = 0; i < 3; i += 1) b.appendChild(el('span', 'carta-solta'));
    return b;
  }

  desenharEntrando() {
    this.raiz.appendChild(this.topo('Vinte-e-um'));
    const corpo = el('div', 'jogo-centro');
    corpo.appendChild(this.baralhoEmbaralhando());
    corpo.appendChild(el('p', 'jogo-destaque', 'Entrando na fila'));
    this.raiz.appendChild(corpo);
  }

  desenharFila() {
    const f = this.estado.fila || {};
    const lugares = f.lugares || this.estado.lugares || 0;
    this.raiz.appendChild(this.topo('Vinte-e-um'));
    const corpo = el('div', 'jogo-centro');
    corpo.appendChild(this.baralhoEmbaralhando());
    corpo.appendChild(el('p', 'jogo-destaque', 'Esperando jogadores'));
    // Só as pedrinhas das vagas (cheias e vazias); o texto delas fica para o leitor de tela.
    if (lugares > 0) {
      const vagas = el('div', 'jogo-vagas');
      const cheias = Math.min(lugares, f.total || 1);
      vagas.setAttribute('role', 'img');
      vagas.setAttribute('aria-label', `${cheias} de ${lugares} lugares preenchidos`);
      for (let i = 0; i < lugares; i += 1) vagas.appendChild(el('span', `jogo-vaga${i < cheias ? ' jogo-vaga-cheia' : ''}`));
      corpo.appendChild(vagas);
    }
    const desde = Date.now();
    corpo.appendChild(botao('Sair da fila', 'botao jogo-botao jogo-botao-neutro', () => {
      if (Date.now() - desde < this.travaDeClique) return;
      this.enviar({ type: 'GAME_LEAVE' });
    }));
    this.raiz.appendChild(corpo);
  }

  desenharVolta() {
    this.raiz.appendChild(this.topo('Vinte-e-um'));
    const corpo = el('div', 'jogo-centro');
    corpo.appendChild(el('p', 'jogo-destaque', 'Você saiu da mesa'));
    const pct = this.estado.penalidade || 25;
    const custo = typeof this.estado.saldo === 'number' ? Math.round((this.estado.saldo * pct) / 100) : null;
    corpo.appendChild(el('p', 'jogo-sub', custo !== null
      ? `A mesa segue sem você. Voltar custa ${custo} pontos (${pct}%) e você espera uma rodada`
      : `A mesa segue sem você. Para voltar, você perde ${pct}% dos pontos e espera uma rodada`));
    const acoes = el('div', 'jogo-acoes');
    acoes.appendChild(botao('Voltar à mesa', 'botao jogo-botao jogo-botao-pedir', () => this.enviar({ type: 'GAME_JOIN' })));
    acoes.appendChild(botao('Fechar', 'botao jogo-botao jogo-botao-neutro', () => this.enviar({ type: 'GAME_LEAVE' })));
    corpo.appendChild(acoes);
    this.raiz.appendChild(corpo);
  }

  // MARK: Mesa

  construirMesa(m, chave) {
    const v = { chave, saldoMostrado: this.estado.saldo };
    v.topo = this.topo('Vinte-e-um');
    // Topo: nome do jogo, mesa e rodada, ranking, saldo e o anel do tempo (nessa ordem).
    v.titulo = el('span', 'jogo-rodada', '');
    v.ranking = el('div', 'jogo-ranking');
    const antesDoSaldo = (e) => {
      if (v.topo.saldo && typeof v.topo.insertBefore === 'function') v.topo.insertBefore(e, v.topo.saldo);
      else v.topo.appendChild(e);
    };
    antesDoSaldo(v.titulo);
    antesDoSaldo(v.ranking);
    v.anel = el('span', 'jogo-prazo-anel');
    v.anel.setAttribute('role', 'timer');
    v.anel.appendChild(el('span', 'jogo-prazo', ''));
    v.topo.appendChild(v.anel);
    this.raiz.appendChild(v.topo);

    // A mesa: borda de couro com filete dourado e o feltro em meia-lua; a banca fica no lado reto,
    // com o sapato de um lado e o monte de descarte do outro.
    const mesa = el('div', 'jogo-mesa');
    const feltro = el('div', 'jogo-feltro');
    mesa.appendChild(feltro);

    // Sapato (de onde saem as cartas) à direita da banca e o monte de descarte à esquerda. O monte é um
    // botão: mostra as cartas que já saíram nesta mesa (a página anota o que viu ser recolhido).
    v.baralho = el('div', 'jogo-baralho');
    v.baralho.setAttribute('aria-hidden', 'true');
    for (let i = 0; i < 3; i += 1) v.baralho.appendChild(el('span', 'carta-solta'));
    v.baralhoTopo = v.baralho.lastChild;
    feltro.appendChild(v.baralho);
    if (!this.descartes.has(m.id)) this.descartes.set(m.id, []);
    v.descartadas = this.descartes.get(m.id);
    v.descarte = botao('', 'jogo-descarte', () => this.alternarDescarte());
    v.descarte.setAttribute('aria-controls', 'jogoDescartePainel');
    feltro.appendChild(v.descarte);
    v.painelDescarte = el('div', 'jogo-descarte-painel');
    v.painelDescarte.id = 'jogoDescartePainel';
    v.painelDescarte.hidden = true;
    v.painelDescarte.addEventListener('keydown', (ev) => { if (ev && ev.key === 'Escape') this.alternarDescarte(false); });
    const topoDoPainel = el('div', 'jogo-descarte-topo');
    topoDoPainel.appendChild(el('span', 'jogo-rotulo', 'Descarte'));
    v.contaDescarte = el('span', 'jogo-descarte-conta', '');
    topoDoPainel.appendChild(v.contaDescarte);
    topoDoPainel.appendChild(botao('Fechar', 'jogo-descarte-fechar', () => this.alternarDescarte(false)));
    v.painelDescarte.appendChild(topoDoPainel);
    v.listaDescarte = el('div', 'jogo-descarte-lista');
    v.painelDescarte.appendChild(v.listaDescarte);
    feltro.appendChild(v.painelDescarte);

    const banca = el('div', 'jogo-banca');
    banca.appendChild(el('span', 'jogo-rotulo', 'Banca'));
    const linha = el('div', 'jogo-jogada-linha');
    v.banca = { el: el('div', 'jogo-mao'), cartas: [], codigos: [] };
    linha.appendChild(v.banca.el);
    v.banca.total = el('span', 'jogo-total', '');
    linha.appendChild(v.banca.total);
    banca.appendChild(linha);
    v.bancaCaixa = banca;
    feltro.appendChild(banca);
    v.mensagem = el('p', 'jogo-mensagem', '');
    v.mensagem.setAttribute('role', 'status');
    feltro.appendChild(v.mensagem);
    // O que acontece com a sua mão, dito ao leitor de tela (cartas, total, vez e resultado).
    v.aviso = el('p', 'jogo-so-leitor', '');
    v.aviso.setAttribute('aria-live', 'polite');
    feltro.appendChild(v.aviso);

    // Cada lugar gira inteiro (selo, cartas, total, aposta e plaquinha) de frente para quem está sentado nele.
    const assentos = el('div', 'jogo-assentos');
    const angulos = angulosDosLugares(m.assentos || [], chave);
    v.assentos = (m.assentos || []).map((_, i) => {
      const s = { el: el('div', 'jogo-assento') };
      s.el.setAttribute('role', 'group');
      const ang = angulos[i];
      const r = (ang * Math.PI) / 180;
      estilo(s.el, '--c', Math.cos(r).toFixed(4));
      estilo(s.el, '--s', Math.sin(r).toFixed(4));
      estilo(s.el, '--giro', `${(ang - 90).toFixed(1)}deg`);

      s.giro = el('div', 'jogo-giro');
      s.circulo = el('div', 'jogo-circulo');
      s.aposta = el('span', 'jogo-aposta', '');
      s.circulo.appendChild(s.aposta);
      s.giro.appendChild(s.circulo);

      const jogada = el('div', 'jogo-jogada');
      s.nota = el('span', 'jogo-nota', '');
      jogada.appendChild(s.nota);
      const fila = el('div', 'jogo-jogada-linha');
      s.mao = { el: el('div', 'jogo-mao'), cartas: [], codigos: [], giroEl: s.giro };
      fila.appendChild(s.mao.el);
      s.total = el('span', 'jogo-total', '');
      fila.appendChild(s.total);
      jogada.appendChild(fila);
      s.giro.appendChild(jogada);
      s.el.appendChild(s.giro);

      s.placa = el('div', 'jogo-placa');
      s.nome = el('span', 'jogo-nome', '');
      s.voce = el('span', 'jogo-nome-voce', '');
      s.pontos = el('span', 'jogo-pontos', '');
      s.placa.appendChild(s.nome);
      s.placa.appendChild(s.voce);
      s.placa.appendChild(s.pontos);
      s.el.appendChild(s.placa);
      assentos.appendChild(s.el);
      return s;
    });
    feltro.appendChild(assentos);
    this.raiz.appendChild(mesa);

    v.controles = el('div', 'jogo-controles');
    this.raiz.appendChild(v.controles);
    this.vista = v;
    this.atualizarMesa(m, true);
    this.atualizarDescarte();
  }

  // MARK: Descarte

  /** O monte cresce com as cartas recolhidas (até quatro versos) e diz quantas são. */
  atualizarDescarte() {
    const v = this.vista;
    if (!v) return;
    const n = v.descartadas.reduce((t, r) => t + r.cartas.length, 0);
    limparFilhos(v.descarte);
    for (let i = 0; i < Math.min(4, Math.ceil(n / 6)); i += 1) v.descarte.appendChild(el('span', 'carta-solta'));
    classe(v.descarte, 'jogo-descarte-vazio', n === 0);
    v.descarte.setAttribute('aria-label', n ? `Ver o descarte: ${n === 1 ? '1 carta' : `${n} cartas`}` : 'Descarte vazio');
    v.descarte.setAttribute('aria-expanded', v.painelAberto ? 'true' : 'false');
    this.desenharPainelDescarte();
  }

  /** Abre ou fecha o painel. Ao fechar, o foco volta para o monte (quem usa teclado não se perde). */
  alternarDescarte(aberto) {
    const v = this.vista;
    if (!v) return;
    const antes = Boolean(v.painelAberto);
    v.painelAberto = typeof aberto === 'boolean' ? aberto : !antes;
    this.atualizarDescarte();
    if (antes && !v.painelAberto && typeof v.descarte.focus === 'function') v.descarte.focus();
  }

  /** Painel do descarte: as cartas de cada rodada, da mais recente para a mais antiga. */
  desenharPainelDescarte() {
    const v = this.vista;
    const p = v.listaDescarte;
    v.painelDescarte.hidden = !v.painelAberto;
    // Só a lista é refeita: o topo (com o Fechar) fica, e o foco nele não se perde quando chega carta nova.
    limparFilhos(p);
    if (!v.painelAberto) return;
    const n = v.descartadas.reduce((t, r) => t + r.cartas.length, 0);
    v.contaDescarte.textContent = n === 1 ? '1 carta' : `${n} cartas`;
    if (!n) {
      p.appendChild(el('p', 'jogo-descarte-nada', 'Nenhuma carta saiu ainda'));
      return;
    }
    v.descartadas.slice(-RODADAS_NO_DESCARTE).reverse().forEach((r) => {
      const linha = el('div', 'jogo-descarte-rodada');
      linha.appendChild(el('span', 'jogo-descarte-nome', `Rodada ${r.rodada}`));
      const cartas = el('div', 'jogo-descarte-cartas');
      r.cartas.forEach((codigo) => cartas.appendChild(criarCarta(codigo)));
      linha.appendChild(cartas);
      p.appendChild(linha);
    });
  }

  atualizarMesa(m, primeira) {
    const v = this.vista;
    if (v.rodada !== m.rodada) {
      v.rodadaQueAcabou = v.rodada;
      v.rodada = m.rodada;
    }
    v.titulo.textContent = `Mesa ${m.id} · rodada ${m.rodada}`;
    this.atualizarSaldo(primeira);
    this.mostrarPrazo();

    const entregas = [];
    const recebem = new Set();
    this.sincronizarMao(v.banca, (m.banca && m.banca.cartas) || [], entregas, 99, primeira, recebem);
    const temBanca = Boolean(m.banca && m.banca.cartas && m.banca.cartas.length);
    const totais = [[v.banca.total, temBanca ? String(m.banca.rotulo || m.banca.total) : '', v.banca]];

    const eu = (m.assentos || []).find((a) => a.voce);
    const mensagem = eu && eu.vez ? 'Sua vez' : (m.mensagem || '');
    if (v.mensagem.textContent !== mensagem) {
      v.mensagem.textContent = mensagem;
      // "Vez de Fulano" e "Sua vez" ficam só para o leitor de tela: na mesa, a vez aparece no lugar.
      classe(v.mensagem, 'jogo-so-leitor', /^(Vez de |Sua vez)/.test(mensagem));
      if (!primeira) animar(v.mensagem, [{ opacity: 0, transform: 'translateY(6px) scale(.96)' }, { opacity: 1, transform: 'none' }], { duration: 260, easing: MOLA });
    }

    (m.assentos || []).forEach((a, i) => this.atualizarAssento(v.assentos[i], a, m, i, entregas, primeira, recebem, totais));

    // Antes de pôr as cartas novas: onde estavam as que já estão na mesa (para deslizarem, não pularem).
    const antes = [...recebem].flatMap((mao) => mao.cartas.filter(Boolean).map((c) => [c, caixa(c), mao]));
    const agora = Date.now();
    entregas.sort((x, y) => x.idx - y.idx || x.ordem - y.ordem).forEach((t, k) => {
      const atraso = primeira ? 0 : k * INTERVALO_DA_DISTRIBUICAO;
      this.entregar(t, atraso, primeira);
      t.mao.chegaEm = primeira ? agora : agora + atraso + DURACAO_DA_ENTREGA - 40;
    });
    // O total de cada mão só aparece quando a última carta dela chega (mesmo que outro estado chegue antes).
    totais.forEach(([span, texto, mao, css]) => this.mostrarTotal(span, texto, primeira ? 0 : Math.max(0, (mao.chegaEm || 0) - agora), primeira, css));
    if (!primeira) {
      antes.forEach(([c, r, mao]) => {
        const n = caixa(c);
        if (!r || !n) return;
        const a = centro(r);
        const b = centro(n);
        if (Math.abs(a.x - b.x) + Math.abs(a.y - b.y) < 1) return;
        const d = paraDentro(giroDe(mao.giroEl), a.x - b.x, a.y - b.y);
        animar(c, [{ transform: `translate(${d.x}px, ${d.y}px)` }, { transform: 'none' }], { duration: 300, easing: SAIDA });
      });
    }

    this.desenharControles(m);
    this.desenharRanking();
    this.anunciar(m, eu);
    // Na sua vez o painel do descarte fecha (ele cobre um lugar da mesa).
    if (eu && eu.vez && v.painelAberto && !v.vezAnterior) this.alternarDescarte(false);
    v.vezAnterior = Boolean(eu && eu.vez);
  }

  /** Diz ao leitor de tela o que mudou na sua mão: cartas novas, a vez e o resultado da rodada. */
  anunciar(m, eu) {
    const v = this.vista;
    if (!v.aviso || !eu) return;
    const nomeDa = (c) => {
      const d = descreverCarta(c);
      return d.fechada ? 'carta fechada' : `${d.valor} de ${NOMES_DOS_NAIPES[c.slice(-1)] || d.naipe}`;
    };
    const cartas = eu.cartas || [];
    const banca = (m.banca && m.banca.cartas) || [];
    const partes = [];
    const chaveDaMao = `${m.rodada}|${cartas.join(',')}`;
    if (cartas.length && v.maoAnunciada !== chaveDaMao) {
      const novas = v.maoAnunciada && v.maoAnunciada.startsWith(`${m.rodada}|`) ? cartas.slice(v.maoAnunciada.split('|')[1].split(',').filter(Boolean).length) : cartas;
      if (novas.length) partes.push(`Você recebeu ${novas.map(nomeDa).join(' e ')}, total ${eu.total}`);
      if (novas.length === cartas.length && banca.length) partes.push(`A banca mostra ${nomeDa(banca[0])}`);
      v.maoAnunciada = chaveDaMao;
    }
    if (eu.vez && !v.vezAnunciada) partes.push('Sua vez');
    v.vezAnunciada = Boolean(eu.vez);
    const fim = m.fase === 'fim' && eu.desfecho ? `${m.rodada}:${eu.desfecho}` : '';
    if (fim && v.fimAnunciado !== fim) {
      const sinal = eu.delta > 0 ? `mais ${eu.delta}` : eu.delta < 0 ? `menos ${-eu.delta}` : 'sem ganho';
      partes.push(`${ROTULO_DO_DESFECHO[eu.desfecho] || ''}, ${sinal}. Saldo ${this.estado.saldo} pontos`);
      v.fimAnunciado = fim;
    }
    if (partes.length) v.aviso.textContent = partes.join('. ');
  }

  /** Troca o total ou o selo da mão (depois que as cartas chegam) com um pulinho. */
  mostrarTotal(span, texto, atraso, primeira, css) {
    const pedido = `${css || ''}|${texto}`;
    span.pendente = pedido;
    const aplicar = () => {
      if (span.pendente !== pedido) return;
      if (css) span.className = css;
      else classe(span, 'jogo-total-duplo', texto.includes('/'));
      if (span.textContent === texto) {
        span.hidden = !texto;
        return;
      }
      span.textContent = texto;
      span.hidden = !texto;
      if (!primeira && texto) pular(span);
    };
    if (atraso > 0 && !movimentoReduzido()) depois(atraso, aplicar); else aplicar();
  }

  /** O saldo conta até o valor novo e pisca verde (subiu) ou vermelho (desceu). */
  atualizarSaldo(primeira) {
    const v = this.vista;
    const s = v && v.topo.saldo;
    if (!s || typeof this.estado.saldo !== 'number') return;
    const de = typeof v.saldoMostrado === 'number' ? v.saldoMostrado : this.estado.saldo;
    const para = this.estado.saldo;
    v.saldoMostrado = para;
    const escrever = (n) => { s.valor.textContent = `${n} pontos`; };
    const raf = globalThis.requestAnimationFrame;
    if (primeira || de === para || typeof raf !== 'function' || movimentoReduzido()) {
      escrever(para);
      return;
    }
    const inicio = performance.now();
    const passo = (agora) => {
      const t = Math.min(1, (agora - inicio) / 700);
      escrever(Math.round(de + (para - de) * (1 - (1 - t) ** 3)));
      if (t < 1) raf(passo);
    };
    raf(passo);
    const tom = para > de ? 'jogo-saldo-subiu' : 'jogo-saldo-desceu';
    classe(s, tom, true);
    pular(s);
    depois(900, () => classe(s, tom, false));
  }

  /** Compara as cartas da mão com as novas: vira a fechada, recolhe na rodada nova e agenda as que chegaram. */
  sincronizarMao(mao, codigos, entregas, ordem, primeira, recebem) {
    if (codigos.length < mao.codigos.length) this.recolher(mao, primeira);
    codigos.forEach((c, i) => {
      if (i < mao.codigos.length) {
        if (mao.codigos[i] !== c) {
          const antes = mao.codigos[i];
          mao.codigos[i] = c;
          preencherCarta(mao.cartas[i], c);
          if (!primeira && antes === '??') {
            this.virar(mao.cartas[i]);
            mao.chegaEm = Math.max(mao.chegaEm || 0, Date.now() + 560);
          }
        }
      } else {
        mao.codigos.push(c);
        mao.cartas.push(null);
        entregas.push({ mao, codigo: c, idx: i, ordem });
        recebem.add(mao);
      }
    });
  }

  /** A carta sai do sapato e desliza até a mão, girando para ficar de frente para o jogador; aberta, vira no caminho. */
  entregar({ mao, codigo, idx }, atraso, primeira) {
    const c = criarCarta(codigo);
    mao.el.appendChild(c);
    mao.cartas[idx] = c;
    if (primeira) return;
    const de = caixa(this.vista.baralhoTopo);
    const para = caixa(c);
    if (!de || !para) return;
    const g = giroDe(mao.giroEl);
    const a = centro(de);
    const b = centro(para);
    const d = paraDentro(g, a.x - b.x, a.y - b.y);
    const reta = -(g * 180) / Math.PI - 6;
    animar(c, [
      { transform: `translate(${d.x}px, ${d.y}px) rotate(${reta}deg) scale(.7)`, opacity: 0 },
      { opacity: 1, offset: 0.1 },
      { transform: 'translate(0, 0) rotate(0) scale(1)', opacity: 1 }
    ], { duration: DURACAO_DA_ENTREGA, delay: atraso, easing: SAIDA, fill: 'backwards' });
    if (codigo !== '??') {
      animar(c.miolo, [
        { transform: 'rotateY(180deg)' }, { transform: 'rotateY(180deg)', offset: 0.4 }, { transform: 'rotateY(0deg)' }
      ], { duration: DURACAO_DA_ENTREGA, delay: atraso, easing: 'ease-out', fill: 'backwards' });
    }
    animar(this.vista.baralhoTopo, [
      { transform: 'translate(0, 0)' }, { transform: 'translate(-6px, 4px)' }, { transform: 'translate(0, 0)' }
    ], { duration: 200, delay: atraso });
  }

  /** A carta fechada da banca vira: sobe, gira e assenta. */
  virar(c) {
    animar(c.miolo, [{ transform: 'rotateY(180deg)' }, { transform: 'rotateY(0deg)' }], { duration: 560, easing: 'cubic-bezier(.3, .7, .2, 1)' });
    animar(c, [{ transform: 'none' }, { transform: 'translateY(-12px) scale(1.1)', offset: 0.5 }, { transform: 'none' }], { duration: 560, easing: SAIDA });
  }

  /** Rodada nova: as cartas da mão voam para o monte de descarte (e ficam anotadas nele). */
  recolher(mao, primeira) {
    const cartas = mao.cartas.filter(Boolean);
    this.anotarDescarte(mao.codigos.filter((c) => c !== '??'));
    mao.cartas = [];
    mao.codigos = [];
    const alvo = primeira ? null : caixa(this.vista && this.vista.descarte);
    const g = giroDe(mao.giroEl);
    cartas.forEach((c, k) => {
      const r = alvo ? caixa(c) : null;
      const tirar = () => { try { mao.el.removeChild(c); } catch { /* já saiu */ } };
      const a = r ? centro(r) : null;
      const b = alvo ? centro(alvo) : null;
      const d = a ? paraDentro(g, b.x - a.x, b.y - a.y) : null;
      const anim = r ? animar(c, [
        { transform: 'none', opacity: 1 },
        { transform: `translate(${d.x}px, ${d.y}px) rotate(${k * 9 - 12 - (g * 180) / Math.PI}deg) scale(.75)`, opacity: 0 }
      ], { duration: 460, delay: k * 50, easing: 'cubic-bezier(.5, 0, .75, .3)', fill: 'forwards' }) : null;
      if (anim) anim.onfinish = tirar; else tirar();
    });
  }

  anotarDescarte(codigos) {
    const v = this.vista;
    if (!v || !codigos.length) return;
    const rodada = v.rodadaQueAcabou || v.rodada || 0;
    let r = v.descartadas[v.descartadas.length - 1];
    if (!r || r.rodada !== rodada) {
      r = { rodada, cartas: [] };
      v.descartadas.push(r);
    }
    r.cartas.push(...codigos);
    depois(500, () => this.atualizarDescarte());
    if (typeof setTimeout !== 'function') this.atualizarDescarte();
  }

  atualizarAssento(s, a, m, i, entregas, primeira, recebem, totais) {
    if (!s) return;
    classe(s.el, 'jogo-voce', Boolean(a.voce));
    classe(s.el, 'jogo-vez', Boolean(a.vez));
    classe(s.el, 'jogo-ausente', Boolean(a.ausente));
    if (s.nome.textContent !== a.nome) {
      s.nome.textContent = a.nome;
      s.nome.title = a.nome;
    }
    const voce = a.voce ? '(você)' : '';
    if (s.voce.textContent !== voce) s.voce.textContent = voce;
    s.el.setAttribute('aria-label', a.voce ? `${a.nome} (você)` : a.nome);
    const pontos = typeof a.saldo === 'number' ? String(a.saldo) : '';
    if (s.pontos.textContent !== pontos) s.pontos.textContent = pontos;

    totais.push([s.total, a.total ? String(a.total) : '', s.mao]);

    const aposta = a.aposta ? String(a.aposta) : '';
    if (s.aposta.textContent !== aposta) {
      s.aposta.textContent = aposta;
      s.aposta.className = `jogo-aposta ${this.corDaFicha(a.aposta || 10)}`;
      if (!primeira && aposta) {
        if (a.voce && this.ultimaFicha) this.voarFicha(this.ultimaFicha, caixa(s.circulo), a.aposta, 0);
        else pular(s.aposta);
        if (a.voce) this.ultimaFicha = null;
      }
    }
    s.aposta.hidden = !aposta;

    const [texto, tom] = selo(a, m);
    totais.push([s.nota, texto, s.mao, `jogo-nota${tom ? ` nota-${tom}` : ''}`]);

    this.sincronizarMao(s.mao, a.cartas || [], entregas, i, primeira, recebem);

    // Fim da rodada: brilho, tremida e fichas indo ou vindo da banca.
    const efeito = m.fase === 'fim' && a.desfecho
      ? { vitoria: 'ganhou', blackjack: 'blackjack', derrota: 'perdeu', estouro: 'perdeu' }[a.desfecho] : null;
    ['ganhou', 'blackjack', 'perdeu'].forEach((c) => classe(s.el, `jogo-${c}`, c === efeito));
    const desfecho = efeito ? `${m.rodada}:${a.desfecho}` : '';
    if (!primeira && desfecho && s.desfecho !== desfecho) this.efeitoDoFim(s, a);
    s.desfecho = desfecho;
  }

  efeitoDoFim(s, a) {
    // As fichas vêm da (e vão para a) banca, e saem do círculo de aposta do lugar.
    const banca = caixa(this.vista.bancaCaixa);
    const lugar = caixa(s.circulo) || caixa(s.aposta);
    if (a.desfecho === 'vitoria' || a.desfecho === 'blackjack') {
      for (let k = 0; k < (a.desfecho === 'blackjack' ? 4 : 3); k += 1) this.voarFicha(banca, lugar, a.aposta || 10, 120 + k * 110);
      animar(s.giro, [{ transform: 'none' }, { transform: 'translateY(-6px) scale(1.03)', offset: 0.4 }, { transform: 'none' }], { duration: 600, delay: 200, easing: MOLA });
    } else {
      this.voarFicha(lugar, banca, a.aposta || 10, 150);
      if (a.desfecho === 'estouro') {
        animar(s.mao.el, [
          { transform: 'translateX(0)' }, { transform: 'translateX(-7px)' }, { transform: 'translateX(6px)' },
          { transform: 'translateX(-4px)' }, { transform: 'translateX(2px)' }, { transform: 'translateX(0)' }
        ], { duration: 460, easing: 'ease-in-out' });
      }
    }
  }

  /** Uma ficha voa de um ponto a outro da tela, num arco, e some. */
  voarFicha(de, para, valor, atraso) {
    if (!de || !para || movimentoReduzido() || !document.body) return;
    const f = el('span', `ficha-voando ${this.corDaFicha(valor)}`);
    if (!f.style) return;
    const a = centro(de);
    const b = centro(para);
    f.style.left = `${a.x - 12}px`;
    f.style.top = `${a.y - 12}px`;
    document.body.appendChild(f);
    const dx = b.x - a.x;
    const dy = b.y - a.y;
    const anim = animar(f, [
      { transform: 'translate(0, 0) scale(.6)', opacity: 0 },
      { transform: `translate(${dx / 2}px, ${dy / 2 - 40}px) scale(1.1)`, opacity: 1, offset: 0.5 },
      { transform: `translate(${dx}px, ${dy}px) scale(.9)`, opacity: 1 }
    ], { duration: 560, delay: atraso, easing: 'cubic-bezier(.4, 0, .2, 1)', fill: 'both' });
    const tirar = () => { try { document.body.removeChild(f); } catch { /* já saiu */ } };
    if (anim) anim.onfinish = tirar; else tirar();
  }

  corDaFicha(valor) {
    const fichas = (this.estado && this.estado.fichas) || [10, 20, 50, 100];
    const i = fichas.findIndex((v) => valor <= v);
    return `ficha-cor-${Math.min(i < 0 ? 3 : i, 3)}`;
  }

  desenharControles(m) {
    const c = this.vista.controles;
    const acoes = m.acoes || {};
    // Só refaz os botões quando algo neles muda (assim o foco e o hover não se perdem a cada estado).
    const chave = JSON.stringify([m.fase, m.podeApostar, m.apostou, this.estado.saldo, this.estado.fichas, acoes]);
    if (c.chave === chave) return;
    c.chave = chave;
    const focado = globalThis.document && document.activeElement && c.contains && c.contains(document.activeElement)
      ? document.activeElement.textContent : null;
    limparFilhos(c);
    // Um clique que já vinha quando os botões mudaram não vale (a ficha vira Pedir no mesmo lugar).
    const desde = Date.now();
    const travado = () => Date.now() - desde < this.travaDeClique;
    const eu = (m.assentos || []).find((a) => a.voce);
    if (m.fase === 'apostando' && m.podeApostar) {
      const fichas = el('div', 'jogo-fichas');
      (this.estado.fichas || []).forEach((v) => {
        const f = botao(String(v), `ficha ${this.corDaFicha(v)}${m.apostou === v ? ' ficha-ativa' : ''}`,
          (b) => {
            if (travado()) return;
            this.ultimaFicha = caixa(b);
            this.enviar({ type: 'GAME_BET', payload: { amount: v } });
          },
          { desligado: v > (this.estado.saldo || 0), rotulo: `Apostar ${v} pontos` });
        f.setAttribute('aria-pressed', m.apostou === v ? 'true' : 'false');
        fichas.appendChild(f);
      });
      c.appendChild(fichas);
    } else if (m.fase === 'jogando' && (!eu || eu.participa !== false)) {
      const acoesEl = el('div', 'jogo-acoes');
      const jogada = (acao) => () => { if (!travado()) this.enviar({ type: 'GAME_ACTION', payload: { action: acao } }); };
      const botoes = [
        [botao('Pedir', 'botao jogo-botao jogo-botao-pedir', jogada('hit'), { desligado: true, icone: 'pedir' }), acoes.pedir],
        [botao('Parar', 'botao jogo-botao jogo-botao-neutro', jogada('stand'), { desligado: true, icone: 'parar' }), acoes.parar],
        [botao('Dobrar', 'botao jogo-botao jogo-botao-dobrar', jogada('double'), { desligado: true, icone: 'dobrar' }), acoes.dobrar]
      ];
      botoes.forEach(([b]) => acoesEl.appendChild(b));
      c.appendChild(acoesEl);
      // Os botões só acendem depois que as suas cartas chegam na mesa.
      const minha = eu && this.vista.assentos[(m.assentos || []).indexOf(eu)];
      const espera = minha ? Math.max(0, (minha.mao.chegaEm || 0) - Date.now()) : 0;
      const ligar = () => {
        if (c.chave !== chave) return;
        botoes.forEach(([b, pode]) => { b.disabled = !pode; });
        if (focado && !(globalThis.document && c.contains && c.contains(document.activeElement))) this.focarControle(c, focado);
      };
      if (espera > 0 && !movimentoReduzido()) depois(espera, ligar); else ligar();
    }
    const sair = botao('Sair da mesa', 'botao jogo-sair', () => { if (!travado()) this.enviar({ type: 'GAME_LEAVE' }); }, { icone: 'sair' });
    sair.title = `Para voltar depois, você perde ${this.estado.penalidade || 25}% dos pontos`;
    c.appendChild(sair);
    if (focado) this.focarControle(c, focado);
  }

  /** Devolve o foco ao botão de mesmo nome; se ele sumiu ou desligou, ao primeiro que dá para usar. */
  focarControle(c, texto) {
    if (!c.querySelectorAll) return;
    const todos = [...c.querySelectorAll('button')].filter((x) => !x.disabled);
    const alvo = todos.find((x) => x.textContent === texto) || todos[0];
    if (alvo && typeof alvo.focus === 'function') alvo.focus();
  }

  desenharRanking() {
    const e = this.vista.ranking;
    limparFilhos(e);
    const r = this.estado.ranking;
    // Sem ninguém no ranking ainda, nem o troféu aparece.
    e.hidden = !r || (!(r.top || []).length && !r.voce);
    if (e.hidden) return;
    e.appendChild(comIcone(el('span', 'jogo-rotulo', 'Ranking da aula'), 'trofeu'));
    (r.top || []).forEach((l) => {
      const linha = el('span', `jogo-rank-linha jogo-rank-${l.posicao}${l.voce ? ' jogo-voce' : ''}`,
        `${l.posicao}. ${l.nome} · ${l.ganhos > 0 ? '+' : ''}${l.ganhos}`);
      if (l.voce) linha.appendChild(el('span', 'jogo-so-leitor', ' (você)'));
      e.appendChild(linha);
    });
    if (r.voce && !(r.top || []).some((l) => l.voce)) {
      e.appendChild(el('span', 'jogo-rank-linha jogo-voce', `${r.voce.posicao}. você · ${r.voce.ganhos > 0 ? '+' : ''}${r.voce.ganhos}`));
    }
  }
}
