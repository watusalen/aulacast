using AulaCast.Core;
using AulaCast.Plataforma;

// Uso: AulaCast.Sonda <pasta de saída>. Sai com 1 se o H.264 ou o JPEG falhar; a captura de tela
// só é relatada (o agente do CI pode não ter área de trabalho).
var pasta = args.Length > 0 ? args[0] : "sonda";
Directory.CreateDirectory(pasta);
var log = new StreamWriter(Path.Combine(pasta, "sonda.log")) { AutoFlush = true };
void Log(string s) { Console.WriteLine(s); log.WriteLine(s); }
var falhou = false;

Nativo_DPI();

// 1. Captura
Log($"captura suportada: {CapturaDeTelaService.Suportada}");
List<DisplaySource> fontes = new();
try
{
    fontes = FontesDeCaptura.Listar();
    foreach (var f in fontes) Log($"fonte: {f.Type} {f.Name} ({f.Width}x{f.Height})");
}
catch (Exception e) { Log($"fontes: erro {e.Message}"); }

var quadros = new List<QuadroDeTela>();
if (CapturaDeTelaService.Suportada && fontes.FirstOrDefault(f => f.Type == CaptureSourceType.Display) is { } monitor)
{
    using var captura = new CapturaDeTelaService(new HiddenAppsStore(Path.Combine(pasta, "ocultos.json")));
    var receptor = new Receptor(quadros);
    captura.FrameReceiver = receptor;
    captura.FrameRate = 15;
    await captura.FetchAvailableSources();
    captura.SelectedSource = monitor;
    await captura.StartCapture();
    Log($"captura iniciada: {captura.IsRecording} {captura.ErrorMessage}");
    // Algo mudando na tela, para haver quadros.
    for (var i = 0; i < 20; i++) { await Task.Delay(100); Console.Write("."); }
    Console.WriteLine();
    await captura.StopCapture();
    Log($"quadros capturados: {quadros.Count}" + (quadros.Count > 0 ? $" ({quadros[0].Width}x{quadros[0].Height})" : ""));
}

// 2. Codificadores
Log("codificadores H.264: " + string.Join("; ", Safe(MotorMediaFoundation.Disponiveis)));
var imagem = quadros.LastOrDefault()?.Superficie as ImagemBGRA ?? Sintetica(1280, 720, 0);

try
{
    var jpeg = await CodificadorJPEG.Codificar(imagem);
    File.WriteAllBytes(Path.Combine(pasta, "quadro.jpg"), jpeg);
    var ok = jpeg.Length > 2 && jpeg[0] == 0xFF && jpeg[1] == 0xD8;
    Log($"jpeg: {(ok ? "ok" : "erro")} {jpeg.Length} bytes");
    falhou |= !ok;
}
catch (Exception e) { Log($"jpeg: erro {e}"); falhou = true; }

try
{
    using var h264 = new CodificadorH264(() => new MotorMediaFoundation(), sincrono: true) { FramesPerSecond = 15 };
    var pacote = new FMP4Packager();
    var mp4 = new MemoryStream();
    int inits = 0, chaves = 0, fragmentos = 0;
    pacote.OutputReceiver = (dados, init, chave) => { mp4.Write(dados); if (init) inits++; else { fragmentos++; if (chave) chaves++; } };
    h264.OutputReceiver = pacote.DidReceiveAccessUnit;
    h264.OnFalha = e => Log($"h264 falha: {e}");
    var origem = quadros.Count > 10 ? quadros.Select(q => (ImagemBGRA)q.Superficie!).ToList() : null;
    for (var i = 0; i < 45; i++)
    {
        var img = origem?[i % origem.Count] ?? Sintetica(1280, 720, i);
        if (i == 30) h264.ForceNextKeyFrame();
        h264.Encode(new QuadroDeTela(img.Largura, img.Altura, TimeSpan.FromSeconds(i / 15.0), img));
    }
    File.WriteAllBytes(Path.Combine(pasta, "video.mp4"), mp4.ToArray());
    var ok = inits == 1 && fragmentos >= 30 && chaves >= 2;
    Log($"h264: {(ok ? "ok" : "erro")} init={inits} fragmentos={fragmentos} chaves={chaves} aplicado={h264.Aplicado} bytes={mp4.Length}");
    falhou |= !ok;
}
catch (Exception e) { Log($"h264: erro {e}"); falhou = true; }

// Resistência: um minuto de vídeo a 15 fps. Um erro na posse das amostras da Media Foundation (liberar
// duas vezes) só derruba o processo depois de centenas de quadros; os 45 acima não bastam.
try
{
    using var h264 = new CodificadorH264(() => new MotorMediaFoundation(), sincrono: true) { FramesPerSecond = 15 };
    long bytes = 0;
    var saidas = 0;
    h264.OutputReceiver = u => { bytes += u.Data.Length; saidas++; };
    h264.OnFalha = e => Log($"h264 resistência falha: {e}");
    var imagens = Enumerable.Range(0, 8).Select(n => Sintetica(1280, 720, n)).ToList();
    const int total = 900;
    for (var i = 0; i < total; i++)
    {
        var img = imagens[i % imagens.Count];
        h264.Encode(new QuadroDeTela(img.Largura, img.Altura, TimeSpan.FromSeconds(i / 15.0), img));
        if (i % 150 == 0) { GC.Collect(); GC.WaitForPendingFinalizers(); }
    }
    var ok = saidas >= total - 5;
    Log($"h264 resistência: {(ok ? "ok" : "erro")} quadros={total} saídas={saidas} bytes={bytes}");
    falhou |= !ok;
}
catch (Exception e) { Log($"h264 resistência: erro {e}"); falhou = true; }

Log($"modelo do PC: {InformacoesDoPC.Modelo()}");
Log($"wifi: {(InformacoesDoPC.Wifi() is { } w ? string.Join(", ", w) : "nenhum")}");
var atividade = new AtividadeDoSistema();
atividade.BeginTransmission("Sonda do AulaCast");
Log($"proteção contra o sono: {atividade.IsHoldingActivity}");
atividade.EndTransmission();
Log(falhou ? "resultado: erro" : "resultado: ok");
return falhou ? 1 : 0;

static IEnumerable<string> Safe(Func<List<string>> f) { try { return f(); } catch (Exception e) { return new[] { "erro " + e.Message }; } }

static ImagemBGRA Sintetica(int w, int h, int n)
{
    var img = ImagemBGRA.Vazia(w, h);
    for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var o = y * img.Stride + x * 4;
            img.Pixels[o] = (byte)(x + n * 8); img.Pixels[o + 1] = (byte)(y + n * 4); img.Pixels[o + 2] = (byte)((x ^ y) + n); img.Pixels[o + 3] = 255;
        }
    return img;
}

static void Nativo_DPI() { try { Dpi.PorMonitor(); } catch { } }

sealed class Receptor(List<QuadroDeTela> lista) : IReceptorDeQuadros
{
    public void DidReceiveFrame(QuadroDeTela quadro) { lock (lista) if (lista.Count < 60) lista.Add(quadro); }
}
