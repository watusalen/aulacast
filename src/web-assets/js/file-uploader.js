import { formatarTamanho } from './files-list.js';

/**
 * Envio de arquivos do participante ao anfitrião (ADR-013), na aba "Enviar ao anfitrião".
 *
 * Uma lista de envios ("SEUS ENVIOS"): vários arquivos podem ser escolhidos ou arrastados, e sobem um de
 * cada vez. Cada um passa por duas etapas: `UPLOAD_REQUEST` pelo WebSocket (o servidor confere nome,
 * tamanho e se o recebimento está ligado) devolve um bilhete (`UPLOAD_READY`); então o arquivo vai em
 * `POST /upload/<bilhete>`, com progresso. O tamanho é conferido aqui antes, para recusar sem gastar a
 * rede; o servidor confere de novo. Todo texto vindo do servidor entra por `textContent`.
 */
export const LIMITE_PADRAO = 10_000_000;
const ESPERA_DO_BILHETE_MS = 10_000;

function el(tag, classe, texto) {
  const e = document.createElement(tag);
  if (classe) e.className = classe;
  if (texto !== undefined && texto !== null) e.textContent = String(texto);
  return e;
}

function hora() {
  try { return new Date().toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' }); } catch (_) { return ''; }
}

export class FileUploader {
  /**
   * @param {{ enviar: Function, raiz?: HTMLElement, criarXhr?: Function, agendar?: Function }} opcoes
   */
  constructor({ enviar, raiz, criarXhr, agendar } = {}) {
    this.enviar = enviar;
    this.raiz = raiz || document.getElementById('uploadPane');
    this.criarXhr = criarXhr || (() => new XMLHttpRequest());
    this.agendar = agendar || ((fn, ms) => setTimeout(fn, ms));
    this.config = { enabled: true, maxBytes: LIMITE_PADRAO };
    /** Cada item: { id, arquivo, fase: 'fila'|'pedindo'|'enviando'|'enviado'|'recusado'|'falhou', progresso, erro, hora } */
    this.itens = [];
    this.proximoId = 1;
    this.entrada = null;
    this.refs = new Map();
    this.desenhar();
  }

  get ativo() { return this.itens.find((i) => i.fase === 'pedindo' || i.fase === 'enviando') || null; }

  definirConfig(config) {
    if (!config || typeof config !== 'object') return;
    const maxBytes = Number(config.maxBytes);
    this.config = { enabled: Boolean(config.enabled), maxBytes: Number.isFinite(maxBytes) && maxBytes > 0 ? maxBytes : LIMITE_PADRAO };
    this.desenhar();
  }

  /** Erro de validação do arquivo, ou `null` se pode seguir. */
  validar(arquivo) {
    if (!arquivo) return 'Escolha um arquivo';
    if (!arquivo.size) return 'O arquivo está vazio';
    if (arquivo.size > this.config.maxBytes) {
      return `O arquivo tem ${formatarTamanho(arquivo.size)} e o limite é ${formatarTamanho(this.config.maxBytes)}. Escolha um arquivo menor`;
    }
    return null;
  }

  /** Arquivos escolhidos ou arrastados: os inválidos entram na lista já recusados, os demais na fila. */
  adicionar(arquivos) {
    for (const arquivo of Array.from(arquivos || [])) {
      const erro = this.validar(arquivo);
      this.itens.push({ id: this.proximoId++, arquivo, fase: erro ? 'recusado' : 'fila', progresso: 0, erro, hora: '' });
    }
    this.desenhar();
    this.seguir();
  }

  /** Compatível com o envio de um arquivo só. */
  escolher(arquivo) { this.adicionar(arquivo ? [arquivo] : []); }

  /** Começa o próximo da fila, se nenhum estiver subindo. */
  seguir() {
    if (this.ativo || !this.config.enabled) return;
    const item = this.itens.find((i) => i.fase === 'fila');
    if (!item) return;
    item.fase = 'pedindo';
    item.progresso = 0;
    item.erro = null;
    item.xhr = null;
    this.desenhar();
    this.enviar({ type: 'UPLOAD_REQUEST', payload: { name: item.arquivo.name, size: item.arquivo.size } });
    this.agendar(() => {
      if (item.fase === 'pedindo') this.falhar(item, 'O anfitrião não respondeu. Tente de novo');
    }, ESPERA_DO_BILHETE_MS);
  }

  /** `UPLOAD_READY`: o servidor deu o bilhete; sobe o arquivo. */
  aoPronto(payload) {
    const item = this.ativo;
    if (!item || item.fase !== 'pedindo' || !payload || typeof payload.token !== 'string') return;
    const xhr = this.criarXhr();
    item.xhr = xhr;
    item.fase = 'enviando';
    xhr.open('POST', `/upload/${encodeURIComponent(payload.token)}`);
    if (xhr.upload) {
      xhr.upload.onprogress = (e) => {
        if (item.fase !== 'enviando' || !e.lengthComputable) return;
        item.progresso = Math.min(100, Math.round((e.loaded / e.total) * 100));
        this.atualizarProgresso(item);
      };
    }
    xhr.onload = () => {
      if (item.fase !== 'enviando') return;
      if (xhr.status === 200) {
        item.fase = 'enviado';
        item.hora = hora();
        item.xhr = null;
        this.desenhar();
        this.seguir();
      } else {
        let motivo = 'Não foi possível enviar. Tente de novo';
        try { motivo = JSON.parse(xhr.responseText).erro || motivo; } catch (_) { /* resposta sem JSON */ }
        this.falhar(item, motivo);
      }
    };
    xhr.onerror = () => { if (item.fase === 'enviando') this.falhar(item, 'A conexão caiu e o arquivo não foi enviado.'); };
    xhr.send(item.arquivo);
    this.desenhar();
  }

  /** `UPLOAD_REJECTED`: o servidor recusou o pedido (texto já pronto). */
  aoRecusado(payload) {
    const item = this.ativo;
    if (!item || item.fase !== 'pedindo') return;
    const motivo = payload && typeof payload.message === 'string' ? payload.message : 'O envio foi recusado';
    this.falhar(item, motivo, payload && payload.reason === 'grande');
  }

  falhar(item, motivo, definitivo = false) {
    item.fase = definitivo ? 'recusado' : 'falhou';
    item.erro = motivo;
    item.xhr = null;
    this.desenhar();
    this.seguir();
  }

  cancelar(item) {
    if (item.xhr) { try { item.xhr.abort(); } catch (_) { /* já terminou */ } }
    item.xhr = null;
    this.remover(item);
  }

  remover(item) {
    this.itens = this.itens.filter((i) => i !== item);
    this.desenhar();
    this.seguir();
  }

  tentarDeNovo(item) {
    item.fase = 'fila';
    item.erro = null;
    this.desenhar();
    this.seguir();
  }

  abrirSeletor() {
    if (!this.entrada) {
      this.entrada = document.createElement('input');
      this.entrada.type = 'file';
      this.entrada.multiple = true;
      this.entrada.addEventListener('change', () => {
        const lista = Array.from(this.entrada.files || []);
        this.entrada.value = '';
        if (lista.length) this.adicionar(lista);
      });
    }
    this.entrada.click();
  }

  atualizarProgresso(item) {
    const r = this.refs.get(item.id);
    if (!r) return;
    r.barra.value = item.progresso;
    r.rotulo.textContent = `Enviando… ${item.progresso}%`;
  }

  botao(texto, classe, fn) {
    const b = el('button', classe, texto);
    b.type = 'button';
    b.addEventListener('click', fn);
    return b;
  }

  desenhar() {
    if (!this.raiz) return;
    while (this.raiz.firstChild) this.raiz.removeChild(this.raiz.firstChild);
    this.refs = new Map();
    this.raiz.appendChild(this.zona());
    if (this.itens.length) {
      const lista = el('div', 'upload-lista');
      lista.setAttribute('aria-live', 'polite');
      lista.appendChild(el('div', 'upload-rotulo', `SEUS ENVIOS · ${this.itens.length}`));
      this.itens.forEach((i) => lista.appendChild(this.cartao(i)));
      this.raiz.appendChild(lista);
    }
  }

  zona() {
    const z = el('div', 'upload-zona');
    if (!this.config.enabled) {
      z.appendChild(el('p', 'vazio-titulo', 'Envio indisponível'));
      z.appendChild(el('p', 'upload-dica', 'O anfitrião não está recebendo arquivos agora'));
      return z;
    }
    const icone = el('span', 'icone upload-icone', String.fromCodePoint(0xE9FC));
    icone.setAttribute('aria-hidden', 'true');
    z.appendChild(icone);
    z.appendChild(el('p', 'upload-arraste', 'Arraste arquivos até aqui'));
    z.appendChild(this.botao('Escolher arquivo', 'botao botao-preenchido', () => this.abrirSeletor()));
    z.appendChild(el('p', 'upload-dica', `Até ${formatarTamanho(this.config.maxBytes)} por arquivo. Só o anfitrião recebe.`));
    z.addEventListener('dragover', (e) => { if (e.preventDefault) e.preventDefault(); });
    z.addEventListener('drop', (e) => {
      if (e.preventDefault) e.preventDefault();
      const arquivos = e.dataTransfer && e.dataTransfer.files;
      if (arquivos && arquivos.length) this.adicionar(arquivos);
    });
    return z;
  }

  cartao(i) {
    const c = el('div', 'upload-item');
    const topo = el('div', 'upload-topo');
    const icone = el('span', 'icone upload-arquivo', String.fromCodePoint(0xE873));
    icone.setAttribute('aria-hidden', 'true');
    topo.appendChild(icone);
    const textos = el('div', 'upload-textos');
    textos.appendChild(el('div', 'upload-nome', i.arquivo.name));
    textos.appendChild(el('div', 'upload-tamanho', formatarTamanho(i.arquivo.size)));
    topo.appendChild(textos);
    c.appendChild(topo);

    if (i.fase === 'fila') {
      c.appendChild(el('div', 'upload-estado', 'Na fila para enviar'));
    } else if (i.fase === 'pedindo' || i.fase === 'enviando') {
      const linha = el('div', 'upload-linha');
      const rotulo = el('span', '', i.fase === 'pedindo' ? 'Pedindo permissão ao anfitrião…' : `Enviando… ${i.progresso}%`);
      rotulo.setAttribute('role', 'status');
      linha.appendChild(rotulo);
      linha.appendChild(this.botao('Cancelar', 'upload-link', () => this.cancelar(i)));
      c.appendChild(linha);
      const barra = el('progress', 'upload-barra');
      barra.max = 100;
      barra.value = i.progresso;
      barra.setAttribute('aria-label', `Progresso do envio de ${i.arquivo.name}`);
      c.appendChild(barra);
      this.refs.set(i.id, { barra, rotulo });
    } else if (i.fase === 'enviado') {
      const ok = el('div', 'upload-ok', `✓ Enviado ao anfitrião · ${i.hora}`);
      ok.setAttribute('role', 'status');
      c.appendChild(ok);
    } else {
      const aviso = el('div', 'upload-erro', i.erro);
      aviso.setAttribute('role', 'alert');
      c.appendChild(aviso);
      const acoes = el('div', 'upload-acoes');
      if (i.fase === 'falhou') acoes.appendChild(this.botao('Tentar de novo', 'upload-link upload-link-forte', () => this.tentarDeNovo(i)));
      acoes.appendChild(this.botao(i.fase === 'falhou' ? 'Remover' : 'Remover da lista', 'upload-link', () => this.remover(i)));
      c.appendChild(acoes);
    }
    return c;
  }
}
