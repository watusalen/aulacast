using System.Text.Json;

namespace AulaCast.App.Interface;

/// O que o Mac guarda no `@AppStorage`: painel aberto e área do painel, lembrados entre aberturas.
/// Num JSON em `%LOCALAPPDATA%\AulaCast\preferencias.json` (o exe solto não tem `ApplicationData`).
public sealed class Preferencias
{
    public bool PainelAberto { get; set; } = true;
    public string AbaDoPainel { get; set; } = "apresentar";

    private static string Caminho => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AulaCast", "preferencias.json");

    /// Desligado no modo de capturas do CI (não grava nada na máquina).
    public static bool Persistir { get; set; } = true;

    public static Preferencias Carregar()
    {
        if (!Persistir) return new();
        try { return JsonSerializer.Deserialize<Preferencias>(File.ReadAllText(Caminho)) ?? new(); }
        catch { return new(); }
    }

    public void Salvar()
    {
        if (!Persistir) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Caminho)!);
            File.WriteAllText(Caminho, JsonSerializer.Serialize(this));
        }
        catch { }
    }
}

/// As áreas do painel lateral (`AbaDoPainel` do Mac).
public enum Aba { Apresentar, Alunos, Chat, Arquivos, Enquete, Jogo, Ferramentas, Configuracoes }

public static class AbaExt
{
    public static bool EhFerramenta(this Aba a) => a is Aba.Alunos or Aba.Arquivos or Aba.Enquete or Aba.Jogo or Aba.Configuracoes;
    public static bool PertenceAFerramentas(this Aba a) => a == Aba.Ferramentas || a.EhFerramenta();

    public static string Titulo(this Aba a) => a switch
    {
        Aba.Apresentar => "Escolher tela",
        Aba.Alunos => "Participantes",
        Aba.Chat => "Chat da transmissão",
        Aba.Arquivos => "Arquivos",
        Aba.Enquete => "Enquetes",
        Aba.Jogo => "Jogos",
        Aba.Ferramentas => "Ferramentas",
        _ => "Configurações",
    };

    public static string Chave(this Aba a) => a switch
    {
        Aba.Apresentar => "apresentar", Aba.Alunos => "alunos", Aba.Chat => "chat", Aba.Arquivos => "arquivos",
        Aba.Enquete => "enquete", Aba.Jogo => "jogo", Aba.Ferramentas => "ferramentas", _ => "configuracoes",
    };

    public static Aba DeChave(string? s) => Enum.GetValues<Aba>().FirstOrDefault(a => a.Chave() == s, Aba.Apresentar);
}
