namespace AulaCast.Core.Tests;

// TestRunnerMain.swift, seções 1 (ClientManagerService), 2 (ChatManagerService), 28 (mão levantada, parte de domínio)
// e 29 (mensagem fixada, parte de domínio). As partes que passam pelo MainViewModel e pelo servidor ficam em
// OrquestracaoTests e nos testes de ponta a ponta.
public class ClientManagerTests
{
    [Fact]
    public void RegistraIdentificaERemove()
    {
        var cm = new ClientManagerService();
        cm.AddOrUpdateClient("Carlos - PC 04", "192.168.1.50");
        Assert.Single(cm.Clients);
        Assert.Equal("Carlos - PC 04", cm.Clients[0].Name);
        cm.AddOrUpdateClient("Mariana - PC 08", "192.168.1.51");
        Assert.Equal(2, cm.Clients.Count);

        cm.Identify(cm.Clients[0].Id, "Carlos Eduardo");
        Assert.Equal(2, cm.Clients.Count); // não duplica
        Assert.Equal("Carlos Eduardo", cm.Clients[0].Name);

        cm.Identify("id-inexistente", "Fantasma");
        Assert.Equal(2, cm.Clients.Count);

        cm.RemoveClient(cm.Clients[0].Id);
        Assert.Single(cm.Clients);
        Assert.Equal("Mariana - PC 08", cm.Clients[0].Name);
    }

    [Fact]
    public void IdDoHandshakeEPreservadoESoIdentificadosAparecem()
    {
        var cm = new ClientManagerService();
        var c = new ConnectedClient("Aluno-1.99", "192.168.1.99");
        cm.AddOrUpdateClient(c);
        Assert.Empty(cm.IdentifiedClients);
        cm.Identify(c.Id, "Ana");
        Assert.Equal(c.Id, cm.Clients[0].Id);
        Assert.Equal("Ana", cm.IdentifiedClients[0].Name);
    }

    [Fact]
    public void NomeVazioEIgnorado()
    {
        var cm = new ClientManagerService();
        var c = new ConnectedClient("Aluno-1.99", "192.168.1.99");
        cm.AddOrUpdateClient(c);
        cm.Identify(c.Id, "");
        Assert.Empty(cm.IdentifiedClients);
    }

    [Fact]
    public void HistoricoPermanentePorIp()
    {
        var t = new ClientManagerService();
        t.AddOrUpdateClient("Beto", "192.168.1.10");
        t.AddOrUpdateClient("Carla", "192.168.1.11");
        t.AddOrUpdateClient("Dudu", "192.168.1.12");
        Assert.Equal(3, t.TotalIdentificadosNaAula);
        t.RemoveClient(t.Clients.First(c => c.Name == "Beto").Id);
        Assert.Equal(3, t.TotalIdentificadosNaAula);
        Assert.Equal(2, t.IdentifiedClients.Count);
        t.AddOrUpdateClient("Beto", "192.168.1.10");
        Assert.Equal(3, t.TotalIdentificadosNaAula);
        t.ReiniciarHistoricoDaAula();
        Assert.Equal(0, t.TotalIdentificadosNaAula);
        Assert.Equal(3, t.Clients.Count);
        t.ReiniciarHistoricoMantendoConectados();
        Assert.Equal(3, t.TotalIdentificadosNaAula);
    }

    [Fact]
    public void IpComXNaoAtualiza()
    {
        var t = new ClientManagerService();
        t.AddOrUpdateClient("Beto", "192.168.1.10");
        t.AddOrUpdateClient("Beto");
        Assert.Equal("192.168.1.10", t.Clients[0].IpAddress);
        t.AddOrUpdateClient("Beto", "192.168.1.20");
        Assert.Equal("192.168.1.20", t.Clients[0].IpAddress);
    }

    [Fact]
    public void MaoLevantadaFilaEContagem()
    {
        var s = new ClientManagerService();
        var bia = new ConnectedClient("Aluno-0.31", "192.168.0.31");
        var caio = new ConnectedClient("Aluno-0.32", "192.168.0.32");
        var davi = new ConnectedClient("Aluno-0.33", "192.168.0.33");
        var semNome = new ConnectedClient("Aluno-0.34", "192.168.0.34");
        foreach (var c in new[] { bia, caio, davi, semNome }) s.AddOrUpdateClient(c);
        s.Identify(bia.Id, "Bia"); s.Identify(caio.Id, "Caio"); s.Identify(davi.Id, "Davi");
        string[] Ordem() => s.IdentifiedClientsInListOrder.Select(c => c.Name).ToArray();

        Assert.Equal(0, s.HandRaisedCount);
        var t0 = DateTime.Now;
        s.SetHandRaised(davi.Id, true, t0);
        s.SetHandRaised(bia.Id, true, t0.AddSeconds(5));
        Assert.Equal(2, s.HandRaisedCount);
        Assert.Equal(new[] { "Davi", "Bia", "Caio" }, Ordem());

        s.SetHandRaised(davi.Id, true, t0.AddSeconds(10));
        Assert.Equal("Davi", Ordem()[0]);

        s.SetHandRaised(davi.Id, false);
        Assert.Equal(1, s.HandRaisedCount);
        Assert.Equal(new[] { "Bia", "Caio", "Davi" }, Ordem());

        s.SetHandRaised(davi.Id, true, t0.AddSeconds(20));
        Assert.Equal(new[] { "Bia", "Davi", "Caio" }, Ordem());

        var total = s.Clients.Count;
        s.SetHandRaised("id-inexistente", true);
        Assert.Equal(total, s.Clients.Count);
        s.SetHandRaised(semNome.Id, true);
        Assert.Equal(2, s.HandRaisedCount);

        s.RemoveClient(bia.Id);
        Assert.Equal(1, s.HandRaisedCount);
    }

    [Fact]
    public void AvisaATelaQuandoMuda()
    {
        var s = new ClientManagerService();
        var avisos = 0;
        s.PropertyChanged += (_, _) => avisos++;
        s.AddOrUpdateClient("Ana", "10.0.0.1");
        Assert.True(avisos > 0);
    }
}

public class ChatManagerTests
{
    [Fact]
    public void HistoricoEMensagemDoAnfitriao()
    {
        var chat = new ChatManagerService();
        chat.AddMessage(new ChatMessage("Mariana", "Dúvida no loop"));
        Assert.Single(chat.Messages);
        Assert.Equal("Mariana", chat.Messages[0].Sender);
        Assert.False(chat.Messages[0].IsProf);
        chat.SendProfMessage("Use o comando for-in em Swift.");
        Assert.Equal(2, chat.Messages.Count);
        Assert.True(chat.Messages[^1].IsProf);
        Assert.Equal("Anfitrião", chat.Messages[^1].Sender);
        chat.SendProfMessage("   \n\t  ");
        Assert.Equal(2, chat.Messages.Count);
    }

    [Fact]
    public void FixarEDesafixar()
    {
        var chat = new ChatManagerService();
        chat.SendProfMessage("Portal do Aluno: https://portal.exemplo.edu.br");
        chat.AddMessage(new ChatMessage("Gabi", "posso fixar?"));
        var doAnfitriao = chat.Messages[0];
        var daParticipante = chat.Messages[1];
        Assert.False(chat.Pin(daParticipante));
        Assert.Null(chat.PinnedMessage);
        Assert.True(chat.Pin(doAnfitriao));
        Assert.Equal(doAnfitriao.Id, chat.PinnedMessage!.Id);
        Assert.False(chat.Pin(doAnfitriao));

        for (var i = 0; i < ChatManagerService.MaxMessages + 1; i++) chat.AddMessage(new ChatMessage("Gabi", $"m{i}"));
        Assert.Equal(ChatManagerService.MaxMessages, chat.Messages.Count);
        Assert.Equal(doAnfitriao.Id, chat.PinnedMessage!.Id);

        Assert.True(chat.Unpin());
        Assert.False(chat.Unpin());
    }
}

public class ModelosTests
{
    [Theory]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.2 Safari/605.1.15", "Safari no Mac")]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36", "Chrome no Mac")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:121.0) Gecko/20100101 Firefox/121.0", "Firefox no Windows")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36 Edg/120.0.0.0", "Edge no Windows")]
    [InlineData("Mozilla/5.0 (Linux; Android 13; Pixel 7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Mobile Safari/537.36", "Chrome no Android")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 17_2 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.2 Mobile/15E148 Safari/604.1", "Safari no iPhone")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 17_2 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) CriOS/120.0.6099.119 Mobile/15E148 Safari/604.1", "Chrome no iPhone")]
    [InlineData("Mozilla/5.0 (iPad; CPU OS 17_2 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.2 Mobile/15E148 Safari/604.1", "Safari no iPad")]
    [InlineData("", null)]
    [InlineData("lixo qualquer 123", null)]
    [InlineData("Mozilla/5.0 Firefox/121.0", "Firefox")]
    public void NavegadorDetectadoDescreve(string ua, string? esperado) => Assert.Equal(esperado, NavegadorDetectado.Descrever(ua));

    [Fact]
    public void TextoContaGrafemas()
    {
        Assert.Equal(1, Texto.Comprimento("👍🏽"));
        Assert.Equal(1, Texto.Comprimento("é"));
        Assert.Equal("ab", Texto.Prefixo("abc", 2));
        Assert.Equal("👍🏽", Texto.Prefixo("👍🏽x", 1));
        Assert.Equal("bc", Texto.Sufixo("abc", 2));
    }

    [Fact]
    public void Resolucoes()
    {
        Assert.Equal((1280, 720), (VideoResolution.P720.Width(), VideoResolution.P720.Height()));
        Assert.Equal((1920, 1080), (VideoResolution.P1080.Width(), VideoResolution.P1080.Height()));
    }
}

public class TamanhoDeArquivoTests
{
    [Theory]
    [InlineData(0, "Zero KB")]
    [InlineData(532, "532 bytes")]
    [InlineData(48_200, "48 KB")]
    [InlineData(1_234_567, "1,2 MB")]
    [InlineData(10_000_000, "10 MB")]
    [InlineData(3_456_789_012, "3,46 GB")]
    public void FormataComoOFinder(long bytes, string esperado) => Assert.Equal(esperado, TamanhoDeArquivo.Formatar(bytes));
}
