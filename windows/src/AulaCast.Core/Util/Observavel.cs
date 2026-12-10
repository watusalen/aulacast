using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace AulaCast.Core;

/// Equivalente ao `ObservableObject` do SwiftUI: avisa a tela quando uma propriedade muda.
public abstract class Observavel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Avisar([CallerMemberName] string? propriedade = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propriedade));

    /// Troca o valor e avisa só se mudou (como `@Published` com Equatable).
    protected bool Definir<T>(ref T campo, T valor, [CallerMemberName] string? propriedade = null)
    {
        if (EqualityComparer<T>.Default.Equals(campo, valor)) return false;
        campo = valor;
        Avisar(propriedade);
        return true;
    }
}
