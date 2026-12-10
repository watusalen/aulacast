using AulaCast.Core;
using Xunit;

public class CodificadorH264Tests
{
    private sealed class MotorFalso : IMotorH264
    {
        public readonly List<ConfiguracaoH264> Aberturas = new(), Atualizacoes = new();
        public readonly List<(TimeSpan Tempo, bool Chave)> Quadros = new();
        public bool Fechado;
        public bool Segurar;   // simula o aquecimento: não devolve nada
        public void Abrir(ConfiguracaoH264 c) => Aberturas.Add(c);
        public void AtualizarTaxa(ConfiguracaoH264 c) => Atualizacoes.Add(c);
        public IReadOnlyList<SaidaH264> Codificar(byte[] nv12, TimeSpan tempo, bool forcarChave)
        {
            Quadros.Add((tempo, forcarChave));
            if (Segurar) return Array.Empty<SaidaH264>();
            var chave = forcarChave || Quadros.Count == 1;
            return new[] { new SaidaH264(chave ? new byte[] { 0, 0, 0, 1, 0x67, 0, 0, 0, 1, 0x68, 0, 0, 0, 1, 0x65 } : new byte[] { 0, 0, 0, 1, 0x41 }, chave, tempo) };
        }
        public void Dispose() => Fechado = true;
    }

    private static QuadroDeTela Quadro(int w, int h, double s) => new(w, h, TimeSpan.FromSeconds(s), ImagemBGRA.Vazia(w, h));

    private static (CodificadorH264 C, List<MotorFalso> Motores, List<H264AccessUnit> Saida, List<Action> Agenda) Novo()
    {
        var motores = new List<MotorFalso>();
        var c = new CodificadorH264(() => { var m = new MotorFalso(); motores.Add(m); return m; }, sincrono: true);
        var saida = new List<H264AccessUnit>();
        var agenda = new List<Action>();
        c.OutputReceiver = saida.Add;
        c.Agendar = (_, a) => agenda.Add(a);
        return (c, motores, saida, agenda);
    }

    [Fact]
    public void AbreNoPrimeiroQuadroComATaxaDoMac()
    {
        var (c, motores, saida, _) = Novo();
        c.FramesPerSecond = 15;
        c.Encode(Quadro(1280, 720, 0));
        var cfg = Assert.Single(motores).Aberturas.Single();
        Assert.Equal(CodificadorH264.Configuracao(1280, 720, 15), cfg);
        Assert.Equal(30, cfg.IntervaloChaveQuadros);   // a cada 2 s
        Assert.Equal((15, cfg.TaxaMediaBps), c.Aplicado);
        Assert.True(Assert.Single(saida).IsKeyFrame);
        Assert.Equal(15, saida[0].FramesPerSecond);
    }

    [Fact]
    public void SemQuadroNaoHaAplicado()
    {
        var (c, _, _, _) = Novo();
        Assert.Null(c.Aplicado);
    }

    [Fact]
    public void FpsNovoAtualizaASessaoNoLugar()
    {
        var (c, motores, _, _) = Novo();
        c.FramesPerSecond = 15;
        c.Encode(Quadro(1280, 720, 0));
        c.FramesPerSecond = 30;
        Assert.Single(motores);
        Assert.Equal(30, motores[0].Atualizacoes.Single().Fps);
        Assert.Equal(30, c.Aplicado!.Value.Fps);
    }

    [Fact]
    public void TamanhoNovoRefazASessao()
    {
        var (c, motores, _, _) = Novo();
        c.Encode(Quadro(1280, 720, 0));
        c.Encode(Quadro(1920, 1080, 1));
        Assert.Equal(2, motores.Count);
        Assert.True(motores[0].Fechado);
        Assert.Equal(1920, motores[1].Aberturas[0].Largura);
    }

    [Fact]
    public void PedidoDeChaveValeNoProximoQuadro()
    {
        var (c, motores, saida, agenda) = Novo();
        c.Encode(Quadro(64, 64, 0));
        c.Encode(Quadro(64, 64, 0.1));
        c.ForceNextKeyFrame();
        c.Encode(Quadro(64, 64, 0.2));
        Assert.Equal(new[] { false, false, true }, motores[0].Quadros.Select(q => q.Chave));
        agenda.ForEach(a => a());   // o quadro real já atendeu: nada é reenviado
        Assert.Equal(3, motores[0].Quadros.Count);
        Assert.True(saida[2].IsKeyFrame);
    }

    [Fact]
    public void TelaParadaReenviaOUltimoQuadroComoChaveETempoCrescente()
    {
        var (c, motores, _, agenda) = Novo();
        c.Encode(Quadro(64, 64, 5));
        c.ForceNextKeyFrame();
        Assert.Single(agenda);
        agenda[0]();
        var q = motores[0].Quadros;
        Assert.Equal(2, q.Count);
        Assert.True(q[1].Chave);
        Assert.True(q[1].Tempo > q[0].Tempo);
    }

    [Fact]
    public void SemQuadroRetidoNaoAgendaReenvio()
    {
        var (c, _, _, agenda) = Novo();
        c.ForceNextKeyFrame();
        Assert.Empty(agenda);
    }

    [Fact]
    public void ResetSoltaOQuadroRetido()
    {
        var (c, motores, _, agenda) = Novo();
        c.Encode(Quadro(64, 64, 0));
        c.Reset();
        c.ForceNextKeyFrame();
        Assert.Empty(agenda);
        Assert.Single(motores[0].Quadros);
    }

    [Fact]
    public void TempoQueVoltaAtrasViraCrescente()
    {
        var (c, motores, _, _) = Novo();
        c.Encode(Quadro(64, 64, 2));
        c.Encode(Quadro(64, 64, 1));
        var q = motores[0].Quadros;
        Assert.Equal(TimeSpan.FromSeconds(2) + TimeSpan.FromMilliseconds(1), q[1].Tempo);
    }

    [Fact]
    public void FalhaAoAbrirDevolveOPedidoDeChave()
    {
        var falhas = 0;
        var tentativas = 0;
        var motor = new MotorFalso();
        var c = new CodificadorH264(() => { if (tentativas++ == 0) throw new InvalidOperationException(); return motor; }, sincrono: true);
        c.OnFalha = _ => falhas++;
        c.ForceNextKeyFrame();
        c.Encode(Quadro(64, 64, 0));
        Assert.Equal(1, falhas);
        c.Encode(Quadro(64, 64, 1));
        Assert.True(motor.Quadros.Single().Chave);
    }

    [Fact]
    public void ComOEmpacotadorSaiInitEFragmento()
    {
        var (c, _, _, _) = Novo();
        var p = new FMP4Packager();
        var partes = new List<(bool Init, bool Chave)>();
        p.OutputReceiver = (_, init, chave) => partes.Add((init, chave));
        c.OutputReceiver = p.DidReceiveAccessUnit;
        c.Encode(Quadro(64, 64, 0));
        c.Encode(Quadro(64, 64, 0.1));
        Assert.Equal(new[] { (true, true), (false, true), (false, false) }, partes);
    }
}
