using AulaCast.Core;
using Xunit;

public class RegioesTests
{
    [Fact]
    public void SubtrairSemIntersecaoDevolveOOriginal()
    {
        var a = new Retangulo(0, 0, 10, 10);
        Assert.Equal(new[] { a }, Regioes.Subtrair(a, new Retangulo(20, 20, 5, 5)));
    }

    [Fact]
    public void SubtrairNoMeioDeixaQuatroPedacosComAMesmaArea()
    {
        var r = Regioes.Subtrair(new Retangulo(0, 0, 10, 10), new Retangulo(3, 3, 4, 4));
        Assert.Equal(4, r.Count);
        Assert.Equal(100 - 16, r.Sum(p => p.Largura * p.Altura));
    }

    [Fact]
    public void SubtrairTudoNaoDeixaNada() =>
        Assert.Empty(Regioes.Subtrair(new Retangulo(2, 2, 4, 4), new Retangulo(0, 0, 10, 10)));

    [Fact]
    public void OcultaCobertaPorOutraJanelaSoTapaOQueAparece()
    {
        var frente = new Retangulo(0, 0, 50, 100);
        var oculta = new Retangulo(0, 0, 100, 100);
        var r = Regioes.VisiveisDasOcultas(new[] { (frente, false), (oculta, true) });
        Assert.Single(r);
        Assert.Equal(new Retangulo(50, 0, 50, 100), r[0]);
    }

    [Fact]
    public void OcultaNaFrenteETapadaInteira()
    {
        var oculta = new Retangulo(10, 10, 20, 20);
        var r = Regioes.VisiveisDasOcultas(new[] { (oculta, true), (new Retangulo(0, 0, 100, 100), false) });
        Assert.Equal(new[] { oculta }, r);
    }

    [Fact]
    public void NaImagemEscalaEDescontaAOrigemDoMonitor()
    {
        var monitor = new Retangulo(1920, 0, 1920, 1080);
        var r = Regioes.NaImagem(new[] { new Retangulo(1920 + 960, 540, 960, 540), new Retangulo(0, 0, 100, 100) }, monitor, 1280, 720).ToList();
        Assert.Single(r);
        Assert.Equal((640, 360, 640, 360), r[0]);
    }

    [Fact]
    public void NomeDaFonteComoNoMac()
    {
        var janela = new DisplaySource("w", "[Bloco de Notas] nota.txt", CaptureSourceType.Window);
        var monitor = new DisplaySource("d", "Monitor 1 (1920x1080)", CaptureSourceType.Display);
        Assert.Equal("Bloco de Notas", NomeDaFonte.Titulo(janela));
        Assert.Equal("nota.txt", NomeDaFonte.Legenda(janela));
        Assert.Equal("Tela inteira", NomeDaFonte.Titulo(monitor));
        Assert.Equal("Monitor 1 (1920x1080)", NomeDaFonte.Legenda(monitor));
        var semColchete = new DisplaySource("w2", "Sem app", CaptureSourceType.Window);
        Assert.Equal("Sem app", NomeDaFonte.Titulo(semColchete));
        Assert.Equal("", NomeDaFonte.Legenda(semColchete));
    }

    [Theory]
    [InlineData(300, 2)]
    [InlineData(800, 4)]
    [InlineData(5000, 6)]
    public void ColunasPelaLargura(double largura, int esperado) => Assert.Equal(esperado, NomeDaFonte.Colunas(largura));
}

public class EncaixarTests
{
    [Fact]
    public void JanelaMaisEstreitaFicaCentralizadaComFaixasPretas()
    {
        var origem = ImagemBGRA.Vazia(100, 100);
        Array.Fill(origem.Pixels, (byte)200);
        var r = Imagem.Encaixar(origem, 200, 100);
        Assert.Equal((200, 100), (r.Largura, r.Altura));
        Assert.Equal(0, r.Pixels[0]);                       // faixa da esquerda
        Assert.Equal(255, r.Pixels[3]);
        Assert.Equal(200, r.Pixels[(50 * 200 + 100) * 4]);  // meio
        Assert.Equal(0, r.Pixels[(50 * 200 + 199) * 4]);    // faixa da direita
    }

    [Fact]
    public void MesmoTamanhoNaoMuda()
    {
        var origem = ImagemBGRA.Vazia(8, 4);
        Assert.Same(origem, Imagem.Encaixar(origem, 8, 4));
    }
}

public class WifiDoNetshTests
{
    [Fact]
    public void LeAsChavesEmIngles()
    {
        var w = WifiDoNetsh.Ler("    Name                   : Wi-Fi\r\n    State                  : connected\r\n    Channel                : 36\r\n    Receive rate (Mbps)    : 866.7\r\n    Transmit rate (Mbps)   : 780\r\n    Signal                 : 90%\r\n");
        Assert.NotNull(w);
        Assert.Equal(-55, w!["rssi"]);
        Assert.Equal(780.0, w["taxaTxMbps"]);
        Assert.Equal(36, w["canal"]);
        Assert.Equal(0, w["ruido"]);
    }

    [Fact]
    public void LeAsChavesEmPortuguesEORssiQuandoExiste()
    {
        var w = WifiDoNetsh.Ler("    Estado                 : conectado\n    Canal                  : 6\n    Taxa de transmissão (Mbps) : 144,4\n    Sinal                  : 70%\n    Rssi                   : -61\n");
        Assert.Equal(-61, w!["rssi"]);
        Assert.Equal(144.4, w["taxaTxMbps"]);
        Assert.Equal(6, w["canal"]);
    }

    [Fact]
    public void ForaDoWifiENulo()
    {
        Assert.Null(WifiDoNetsh.Ler("There is no wireless interface on the system."));
        Assert.Null(WifiDoNetsh.Ler("    State                  : disconnected\n"));
    }
}
