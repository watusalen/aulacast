using System.Net.NetworkInformation;
using AulaCast.App.Interface;
using AulaCast.Core;
using AulaCast.Plataforma;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.XamlTypeInfo;

namespace AulaCast.App;

/// O app, sem App.xaml. Como não há passagem do compilador de XAML, o provedor de metadados dos
/// controles do WinUI é ligado à mão (`IXamlMetadataProvider`).
public sealed class App : Application, IXamlMetadataProvider
{
    private readonly XamlControlsXamlMetaDataProvider provedor = new();
    private JanelaPrincipal? janela;

    public IXamlType GetXamlType(Type type) => provedor.GetXamlType(type);
    public IXamlType GetXamlType(string fullName) => provedor.GetXamlType(fullName);
    public XmlnsDefinition[] GetXmlnsDefinitions() => provedor.GetXmlnsDefinitions();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Resources.MergedDictionaries.Add(new XamlControlsResources());
        LigarFilaDaTela(DispatcherQueue.GetForCurrentThread());
        InformacoesDoPC.Ligar();

        var argumentos = Environment.GetCommandLineArgs();
        var i = Array.IndexOf(argumentos, "--capturas");
        if (i >= 0 && i + 1 < argumentos.Length)
        {
            // Modo do CI: desenha cada tela com dados de exemplo, salva PNG e fecha.
            _ = Capturas.ExecutarAsync(argumentos[i + 1]);
            return;
        }

        var servicos = Servicos.Reais();
        janela = new JanelaPrincipal();
        janela.Ligar(Contextos.Real(servicos, janela));
        janela.Activate();
        // A janela do AulaCast fica fora da transmissão (a menos que o anfitrião ligue a opção).
        servicos.Captura.AtualizarAfinidade();
        SobreJanela.AoAbrir = servicos.Captura.AtualizarAfinidade;
        _ = servicos.Captura.FetchAvailableSources();
        // Sala de espera: servidor e nome na rede sobem com o app, não com a transmissão.
        servicos.Vm.AbrirSala();
    }

    /// A fila da tela do núcleo passa a ser a do WinUI (antes de criar o view model).
    public static void LigarFilaDaTela(DispatcherQueue fila)
    {
        Despachante.NaTela = acao =>
        {
            if (fila.HasThreadAccess) acao();
            else fila.TryEnqueue(() => acao());
        };
        Despachante.Depois = (segundos, acao) =>
        {
            var t = fila.CreateTimer();
            t.Interval = TimeSpan.FromSeconds(Math.Max(0, segundos));
            t.IsRepeating = false;
            t.Tick += (_, _) => { t.Stop(); acao(); };
            t.Start();
        };
    }
}

/// Os serviços de verdade do Windows, ligados ao view model do núcleo.
public sealed record Servicos(MainViewModel Vm, CapturaDeTelaService Captura)
{
    public static Servicos Reais()
    {
        var captura = new CapturaDeTelaService();
        var pagina = Path.Combine(AppContext.BaseDirectory, "web-assets");
        // Porta 80 com reserva na 8080, como no Mac.
        var servidor = new NetworkListenerService(80, pagina, 8080);
        var h264 = new CodificadorH264(() => new MotorMediaFoundation());
        var vm = new MainViewModel(captura, new CodificadorJPEG(), servidor,
            advertiserService: null, systemActivity: new AtividadeDoSistema(), permission: new PermissaoConcedida(),
            hostnameService: new MdnsHostnameService(), h264Encoder: h264);
        // Rede trocada (Wi-Fi novo, cabo): o endereço e o nome na rede acompanham.
        NetworkChange.NetworkAddressChanged += (_, _) => Despachante.NaTela(vm.UpdateServerURL);
        return new Servicos(vm, captura);
    }
}
