using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AulaCast.App.Interface;

/// Material 3 (Expressive) do app de Mac (`views/Material/M3.swift`), em C#: as mesmas cores, nos
/// modos claro e escuro, os mesmos cantos, a mesma escala de tipo e os mesmos ícones. Não é Fluent
/// (ADR-015). As telas são montadas em código, então os tokens são propriedades, não recursos XAML.
public static class M3
{
    /// Modo escuro do sistema. O app refaz a tela quando ele muda (como o `Color.dynamic` do Mac).
    public static bool Escuro { get; set; }

    private static readonly Dictionary<uint, SolidColorBrush> pinceis = new();

    public static Color Cor(uint hex, byte alfa = 255) =>
        Color.FromArgb(alfa, (byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);

    public static SolidColorBrush Pincel(uint hex)
    {
        if (!pinceis.TryGetValue(hex, out var p)) pinceis[hex] = p = new SolidColorBrush(Cor(hex));
        return p;
    }

    public static SolidColorBrush Pincel(uint hex, double opacidade) =>
        new(Cor(hex, (byte)Math.Round(255 * Math.Clamp(opacidade, 0, 1))));

    private static SolidColorBrush D(uint claro, uint escuro) => Pincel(Escuro ? escuro : claro);
    public static uint Hex(uint claro, uint escuro) => Escuro ? escuro : claro;

    // MARK: Cores (esquema do Google em Material 3)
    public static SolidColorBrush Primary => D(0x0B57D0, 0xA8C7FA);
    public static SolidColorBrush OnPrimary => D(0xFFFFFF, 0x062E6F);
    public static SolidColorBrush PrimaryContainer => D(0xD3E3FD, 0x0842A0);
    public static SolidColorBrush OnPrimaryContainer => D(0x041E49, 0xD3E3FD);
    public static SolidColorBrush SecondaryContainer => D(0xC2E7FF, 0x004A77);
    public static SolidColorBrush OnSecondaryContainer => D(0x001D35, 0xC2E7FF);
    public static SolidColorBrush Tertiary => D(0x146C2E, 0x6DD58C);
    public static SolidColorBrush TertiaryContainer => D(0xC4EED0, 0x0F5223);
    public static SolidColorBrush OnTertiaryContainer => D(0x072711, 0xC4EED0);
    public static SolidColorBrush Error => D(0xB3261E, 0xF2B8B5);
    public static SolidColorBrush OnError => D(0xFFFFFF, 0x601410);
    public static SolidColorBrush ErrorContainer => D(0xF9DEDC, 0x8C1D18);
    public static SolidColorBrush OnErrorContainer => D(0x410E0B, 0xF9DEDC);
    /// Vermelho do "encerrar" (o sair da chamada do Meet), igual nos dois modos.
    public static SolidColorBrush Danger => Pincel(0xDC362E);
    public static SolidColorBrush OnDanger => Pincel(0xFFFFFF);
    public static SolidColorBrush WarningContainer => D(0xFFDF99, 0x5C4300);
    public static SolidColorBrush OnWarningContainer => D(0x261A00, 0xFFDF99);
    /// Mão levantada: âmbar em tom de conteúdo.
    public static SolidColorBrush Atencao => D(0x7C5800, 0xF8BD2A);
    public static SolidColorBrush AtencaoForte => Pincel(0xFBBC04);
    public static SolidColorBrush OnAtencaoForte => Pincel(0x261A00);

    public static SolidColorBrush Surface => D(0xFFFFFF, 0x131314);
    public static SolidColorBrush SurfaceContainerLowest => D(0xFFFFFF, 0x0E0E0E);
    public static SolidColorBrush SurfaceContainerLow => D(0xF8FAFD, 0x1B1B1B);
    public static SolidColorBrush SurfaceContainer => D(0xF0F4F9, 0x1E1F20);
    public static SolidColorBrush SurfaceContainerHigh => D(0xE9EEF6, 0x282A2C);
    public static SolidColorBrush SurfaceContainerHighest => D(0xDDE3EA, 0x333537);
    public static SolidColorBrush OnSurface => D(0x1F1F1F, 0xE3E3E3);
    public static SolidColorBrush InverseSurface => D(0x303030, 0xE3E3E3);
    public static SolidColorBrush InverseOnSurface => D(0xF2F2F2, 0x303030);
    public static SolidColorBrush OnSurfaceVariant => D(0x444746, 0xC4C7C5);
    public static SolidColorBrush Outline => D(0x747775, 0x8E918F);
    public static SolidColorBrush OutlineVariant => D(0xC4C7C5, 0x444746);
    public static SolidColorBrush Transparente { get; } = new(Colors.Transparent);
    /// Fundo do palco, escuro nos dois modos.
    public static SolidColorBrush Palco => Pincel(0x0E0E0E);

    // MARK: Formas
    public static class Canto
    {
        public const double ExtraPequeno = 4, Pequeno = 8, Medio = 12, Grande = 16, ExtraGrande = 28;
    }

    // MARK: Movimento (molas do M3 Expressive: rigidez 1400/700/300, amortecimento 0,9)
    public static class Mola
    {
        public static readonly TimeSpan Rapida = TimeSpan.FromMilliseconds(170);
        public static readonly TimeSpan Padrao = TimeSpan.FromMilliseconds(240);
        public static readonly TimeSpan Lenta = TimeSpan.FromMilliseconds(360);
    }

    // MARK: Fontes (instâncias estáticas geradas de src/web-assets/fonts por gerar-fontes.py)
    private const string PastaDasFontes = "ms-appx:///Assets/Fonts/";
    private static readonly Dictionary<string, FontFamily> familias = new();

    private static FontFamily Familia(string arquivo, string nome)
    {
        var chave = arquivo + "#" + nome;
        if (!familias.TryGetValue(chave, out var f)) familias[chave] = f = new FontFamily(PastaDasFontes + chave);
        return f;
    }

    /// Google Sans Flex no peso pedido (400, 500 ou 600; o mais próximo).
    public static FontFamily FonteDeTexto(int peso) => peso >= 600
        ? Familia("AulaCastTexto600.ttf", "AulaCast Texto 600")
        : peso >= 500 ? Familia("AulaCastTexto500.ttf", "AulaCast Texto 500") : Familia("AulaCastTexto400.ttf", "AulaCast Texto 400");

    /// Material Symbols Rounded; preenchido marca estado ativo, como no Meet.
    public static FontFamily FonteDeIcones(bool preenchido) => preenchido
        ? Familia("AulaCastIconesCheios.ttf", "AulaCast Icones Cheios")
        : Familia("AulaCastIcones.ttf", "AulaCast Icones");
}

/// Escala de tipo do Material 3 em Google Sans Flex (`M3Tipo`).
public enum Tipo { DisplaySmall, HeadlineSmall, TitleLarge, TitleMedium, TitleSmall, BodyLarge, BodyMedium, BodySmall, LabelLarge, LabelMedium, LabelSmall }

public static class TipoExt
{
    public static double Tamanho(this Tipo t) => t switch
    {
        Tipo.DisplaySmall => 36, Tipo.HeadlineSmall => 24, Tipo.TitleLarge => 22,
        Tipo.TitleMedium => 16, Tipo.TitleSmall => 14, Tipo.BodyLarge => 16, Tipo.BodyMedium => 14,
        Tipo.BodySmall => 12, Tipo.LabelLarge => 14, Tipo.LabelMedium => 12, _ => 11,
    };

    public static int Peso(this Tipo t) => t is Tipo.TitleMedium or Tipo.TitleSmall or Tipo.LabelLarge or Tipo.LabelMedium or Tipo.LabelSmall ? 500 : 400;
}

/// Códigos dos ícones na fonte recortada (`M3Icone.codigos` do Mac). Os que faltam na fonte são desenhados.
public static class Icones
{
    public static readonly IReadOnlyDictionary<string, int> Codigos = new Dictionary<string, int>
    {
        ["add"] = 0xE145, ["arrow_forward"] = 0xE5C8, ["attach_file"] = 0xE226, ["back_hand"] = 0xE764,
        ["cancel"] = 0xE888, ["cast"] = 0xE307, ["cast_for_education"] = 0xEFEC, ["chat"] = 0xE0C9,
        ["check"] = 0xE668, ["check_circle"] = 0xF0BE, ["chevron_right"] = 0xE5CC, ["circle"] = 0xEF4A,
        ["close"] = 0xE5CD, ["expand_more"] = 0xE5CF, ["cloud_off"] = 0xE2C1, ["co_present"] = 0xEAF0,
        ["content_copy"] = 0xE14D, ["description"] = 0xE873, ["desktop_windows"] = 0xE30C, ["download"] = 0xF090,
        ["draft"] = 0xE66D, ["error"] = 0xF8B6, ["file_present"] = 0xEA0E, ["folder"] = 0xE2C7,
        ["forum"] = 0xE8AF, ["fullscreen"] = 0xE5D0, ["fullscreen_exit"] = 0xE5D1, ["group"] = 0xEA21,
        ["info"] = 0xE88E, ["ios_share"] = 0xE6B8, ["keep"] = 0xF027, ["keep_off"] = 0xE6F9,
        ["keyboard_arrow_down"] = 0xE313, ["lan"] = 0xEB2F, ["link"] = 0xE250, ["logout"] = 0xE9BA,
        ["mark_chat_unread"] = 0xF189, ["more_vert"] = 0xE5D4, ["open_in_new"] = 0xE89E, ["pause"] = 0xE034,
        ["pause_circle"] = 0xE1A2, ["person"] = 0xF0D3, ["play_arrow"] = 0xE037, ["play_circle"] = 0xE1C4,
        ["present_to_all"] = 0xE0DF, ["push_pin"] = 0xF10D, ["radio_button_checked"] = 0xE837, ["refresh"] = 0xE5D5,
        ["schedule"] = 0xEFD6, ["screen_share"] = 0xE0E2, ["send"] = 0xE163, ["sensors"] = 0xE51E,
        ["slideshow"] = 0xE41B, ["stop"] = 0xE047, ["stop_circle"] = 0xEF71, ["sync"] = 0xE627,
        ["tune"] = 0xE429, ["upload_file"] = 0xE9FC, ["visibility"] = 0xE8F4, ["visibility_off"] = 0xE8F5,
        ["warning"] = 0xF083, ["web_asset"] = 0xE069, ["wifi"] = 0xE63E, ["wifi_off"] = 0xE648,
    };

    /// Desenhados como forma no Mac (não estão na fonte reduzida).
    public static readonly ISet<string> Desenhados = new HashSet<string> { "bar_chart", "gamepad", "apps", "upload", "carta", "chevron_left", "remove" };
}
