using AulaCast.App.Interface;
using AulaCast.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Storage.Streams;

namespace AulaCast.App;

/// Modo do CI (`AulaCast.exe --capturas <pasta>`): abre cada tela com dados de exemplo, salva um PNG
/// por tela e fecha o app. As imagens vão como artefato do CI para comparar com o app de Mac.
internal static class Capturas
{
    private static string pasta = "";
    private static string log = "";
    private static JanelaPrincipal janela = null!;

    public static async Task ExecutarAsync(string destino)
    {
        pasta = destino;
        Directory.CreateDirectory(pasta);
        log = Path.Combine(pasta, "capturas.log");
        Preferencias.Persistir = false;
        try
        {
            var fontes = Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts");
            Registrar("fontes: " + (Directory.Exists(fontes) ? string.Join(", ", Directory.GetFiles(fontes).Select(Path.GetFileName)) : "pasta ausente"));
            janela = new JanelaPrincipal();
            janela.Activate();
            await Task.Delay(1000);
            await SalvarAsync(janela.Conteudo, Path.Combine(pasta, "componentes.png"));
            Registrar("ok componentes");

            await Cena("01-sala-de-espera", false, Aba.Apresentar, async (vm, cap, p) => { p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide())); await Task.CompletedTask; });
            await Cena("02-sala-sem-tela", false, Aba.Apresentar, (vm, cap, p) => { cap.SelectedSource = null; return Task.CompletedTask; });
            await Cena("03-escolher-tela", true, Aba.Apresentar, (vm, cap, p) => { p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide())); return Task.CompletedTask; },
                aba => aba == Aba.Apresentar ? ApresentarComMiniaturas() : null);
            await Cena("04-ao-vivo-chat", true, Aba.Chat, async (vm, cap, p) =>
            {
                await vm.StartStream();
                Demo.Conectar(vm);
                Demo.Conversa(vm);
                vm.PinMessage(vm.ChatManager.Messages.First(m => m.IsProf));
                p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide()));
            });
            await Cena("05-pausada", false, Aba.Chat, async (vm, cap, p) =>
            {
                await vm.StartStream();
                Demo.Conectar(vm, 3);
                vm.TogglePause();
                p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide()));
            });
            await Cena("06-aviso", false, Aba.Apresentar, async (vm, cap, p) =>
            {
                p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide()));
                vm.CaptureDidReportError("A janela escolhida foi fechada. Escolha outra tela para continuar");
                await Task.CompletedTask;
            });
            await Cena("21-permissao", false, Aba.Apresentar, async (vm, cap, p) =>
            {
                p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide()));
                cap.Recusar = true;
                await vm.StartStream();
            });
            await Cena("22-app-oculto", true, Aba.Apresentar, (vm, cap, p) =>
            {
                cap.OcultarApp("excel.exe", "Excel");
                p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide()));
                return Task.CompletedTask;
            }, aba => aba == Aba.Apresentar ? ApresentarComMiniaturas() : null);
            await Cena("07-ao-vivo-escuro", true, Aba.Chat, async (vm, cap, p) =>
            {
                await vm.StartStream();
                Demo.Conectar(vm);
                Demo.Conversa(vm);
                p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide()));
            }, escuro: true);
            await Cena("10-participantes", true, Aba.Alunos, async (vm, cap, p) =>
            {
                await vm.StartStream();
                Demo.Conectar(vm);
                vm.DidToggleHandRaise("C3", "Camila Duarte", true);
                vm.DidChangeWatching("D4", false);
                p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide()));
            });
            await Cena("11-perfil", true, Aba.Alunos, async (vm, cap, p) =>
            {
                await vm.StartStream();
                Demo.Conectar(vm);
                vm.DidChangeWatching("A1", false);
                vm.DidChangeWatching("A1", true);
                p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide()));
                vm.AbrirPerfil("A1");
            });
            await Cena("12-ferramentas", true, Aba.Ferramentas, async (vm, cap, p) =>
            {
                Demo.Conectar(vm);
                vm.DidToggleHandRaise("B2", "Bruno Carvalho", true);
                Demo.Recebidos();
                p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide()));
                await Task.CompletedTask;
            });
            await Cena("13-arquivos", true, Aba.Arquivos, async (vm, cap, p) =>
            {
                Demo.Conectar(vm);
                Demo.Arquivos(vm);
                p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide()));
                await Task.CompletedTask;
            });
            await Cena("14-recebidos", true, Aba.Arquivos, async (vm, cap, p) =>
            {
                Demo.Conectar(vm);
                Demo.Recebidos();
                p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide()));
                await Task.CompletedTask;
            }, aba => aba == Aba.Arquivos && atual != null ? new PainelArquivos(atual, comecarNosRecebidos: true) : null);
            await Cena("15-configuracoes", true, Aba.Configuracoes, (vm, cap, p) => { p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide())); return Task.CompletedTask; });
            await Cena("16-aviso-salvo", false, Aba.Apresentar, (vm, cap, p) =>
            {
                p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide()));
                vm.AvisoDaChamada = new AvisoDaChamada("Lista dos participantes salva", Path.Combine(PastasDoApp.Chamadas, "exemplo.csv"));
                return Task.CompletedTask;
            });
            string? enquete = null;
            await Cena("17-enquete-aberta", true, Aba.Enquete, (vm, cap, p) =>
            {
                Demo.Conectar(vm);
                enquete = Demo.Enquetes(vm);
                p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide()));
                return Task.CompletedTask;
            }, aba => aba == Aba.Enquete && atual != null ? new PainelEnquetes(atual, abrirDetalhe: atual.Vm.Enquetes.Atual?.Id) : null);
            await Cena("18-enquetes", true, Aba.Enquete, (vm, cap, p) =>
            {
                Demo.Conectar(vm);
                Demo.Enquetes(vm);
                p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide()));
                return Task.CompletedTask;
            });
            await Cena("19-nova-enquete", true, Aba.Enquete, (vm, cap, p) =>
            {
                Demo.Conectar(vm);
                vm.RascunhoDaEnquete.Pergunta = "Qual linguagem vamos ver primeiro?";
                vm.RascunhoDaEnquete.Campos[0].Texto = "Python";
                p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide()));
                return Task.CompletedTask;
            }, aba => aba == Aba.Enquete && atual != null ? new PainelEnquetes(atual, criando: true) : null);
            await Cena("20-vinte-e-um", true, Aba.Jogo, async (vm, cap, p) =>
            {
                Demo.Conectar(vm);
                Demo.Jogo(vm);
                p.DefinirPrevia(Imagens.DeBGRA(Demo.Slide()));
                await Task.Delay(2500);
            });
            await Avulsa("08-qualidade", ctx => Interface.Qualidade.Montar(ctx));
            await Avulsa("09-sobre", _ => Sobre.Conteudo());
            janela.Close();
        }
        catch (Exception e)
        {
            Registrar("erro " + e);
            Environment.ExitCode = 1;
        }
        Application.Current.Exit();
    }

    private static void Registrar(string linha) => File.AppendAllText(log, linha + "\n");

    private static Contexto NovoContexto(bool painelAberto, Aba aba, out MainViewModel vm, out CapturaDeExemplo cap)
    {
        (vm, cap) = Demo.Servicos();
        var prefs = new Preferencias { PainelAberto = painelAberto, AbaDoPainel = aba.Chave() };
        return Demo.Contexto(vm, cap, janela.DispatcherQueue, prefs);
    }

    private static Contexto? atual;

    private static IPainelLateral? ApresentarComMiniaturas()
    {
        if (atual == null) return null;
        var painel = new PainelApresentar(atual);
        var cores = new uint[] { 0x0B57D0, 0x146C2E, 0xB3261E, 0x7D5260, 0x8E4E00 };
        var i = 0;
        painel.DefinirMiniaturas(atual.Captura.AvailableSources.ToDictionary(f => f.Id,
            f => (Microsoft.UI.Xaml.Media.ImageSource?)Imagens.DeBGRA(Demo.Slide(400, 250, cores[i++ % cores.Length]))));
        return painel;
    }

    /// Uma cena da janela principal: view model de verdade, sala aberta, estado montado por `preparar`.
    private static async Task Cena(string nome, bool painelAberto, Aba aba,
        Func<MainViewModel, CapturaDeExemplo, PainelPrincipal, Task> preparar,
        Func<Aba, IPainelLateral?>? painelDaCena = null, bool escuro = false)
    {
        try
        {
            M3.Escuro = escuro;
            var ctx = NovoContexto(painelAberto, aba, out var vm, out var cap);
            atual = ctx;
            vm.AbrirSala();
            janela.MostrarParaCaptura(ctx, painelDaCena);
            var painel = janela.Painel!;
            painel.RequestedTheme = escuro ? ElementTheme.Dark : ElementTheme.Light;
            await preparar(vm, cap, painel);
            // O painel lateral é montado de novo com os dados da cena (ex.: a enquete aberta no detalhe).
            painel.CriarPainel = painel.CriarPainel;
            await Task.Delay(500);
            painel.AtualizarTudo();
            await Task.Delay(700);
            await SalvarAsync(painel, Path.Combine(pasta, nome + ".png"));
            painel.Desligar();
            Registrar("ok " + nome);
        }
        catch (Exception e)
        {
            Registrar($"erro {nome}: {e}");
            Environment.ExitCode = 1;
        }
        finally { M3.Escuro = false; }
    }

    /// Um elemento sozinho (o popover de qualidade, o "Sobre"), no tamanho dele.
    private static async Task Avulsa(string nome, Func<Contexto, FrameworkElement> montar)
    {
        try
        {
            var ctx = NovoContexto(false, Aba.Apresentar, out _, out _);
            var elemento = montar(ctx);
            var raiz = (Microsoft.UI.Xaml.Controls.Grid)janela.Conteudo;
            raiz.Children.Clear();
            var tela = new Microsoft.UI.Xaml.Controls.Canvas();
            tela.Children.Add(elemento);
            raiz.Children.Add(tela);
            await Task.Delay(800);
            await SalvarAsync(elemento, Path.Combine(pasta, nome + ".png"));
            Registrar("ok " + nome);
        }
        catch (Exception e)
        {
            Registrar($"erro {nome}: {e}");
            Environment.ExitCode = 1;
        }
    }

    public static async Task SalvarAsync(UIElement elemento, string arquivo)
    {
        var rtb = new RenderTargetBitmap();
        await rtb.RenderAsync(elemento);
        var pixels = await rtb.GetPixelsAsync();
        using var fluxo = new InMemoryRandomAccessStream();
        var codificador = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, fluxo);
        codificador.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            (uint)rtb.PixelWidth, (uint)rtb.PixelHeight, 96, 96, pixels.ToArray());
        await codificador.FlushAsync();
        fluxo.Seek(0);
        var bytes = new byte[fluxo.Size];
        await fluxo.ReadAsync(bytes.AsBuffer(), (uint)fluxo.Size, InputStreamOptions.None);
        await File.WriteAllBytesAsync(arquivo, bytes);
    }
}
