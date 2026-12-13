using System.Windows.Input;

namespace Offside.App.Ui;

/// <summary>
/// Um ecrã da app (o destino da navegação na TV). A vista correspondente é escolhida por um
/// DataTemplate na janela principal.
/// </summary>
public abstract class Screen : Observable
{
    /// <summary>Os ecrãs do player mostram o vídeo e desenham por cima dele, na janela sobreposta.</summary>
    public virtual bool ShowsVideo => false;

    /// <summary>Tecla carregada. Devolve verdadeiro se a tratou. Esc chega como <see cref="OnBack"/>.</summary>
    public virtual bool OnKey(KeyEventArgs e) => false;

    /// <summary>Esc, Backspace fora de um campo de texto ou o botão "anterior" do rato. Falso deixa voltar atrás.</summary>
    public virtual bool OnBack() => false;

    /// <summary>A roda do rato fora de uma lista. Devolve verdadeiro se a tratou.</summary>
    public virtual bool OnWheel(int delta) => false;

    public virtual void OnShown()
    {
    }

    /// <summary>Saiu da pilha de navegação: liberta o que tiver aberto.</summary>
    public virtual void OnClosed()
    {
    }

    /// <summary>A janela foi minimizada: como o ON_STOP na TV, o player fecha a ligação.</summary>
    public virtual void OnMinimized()
    {
    }

    public virtual void OnRestored()
    {
    }
}

/// <summary>A pilha de ecrãs. O de cima é o que se vê.</summary>
public sealed class Navigator : Observable
{
    private readonly List<Screen> _stack = [];

    public Screen? Current => _stack.Count == 0 ? null : _stack[^1];

    public bool CanGoBack => _stack.Count > 1;

    public event Action? CurrentChanged;

    public void Push(Screen screen)
    {
        _stack.Add(screen);
        Changed();
    }

    /// <summary>Substitui toda a pilha, por exemplo ao entrar ou ao trocar de conta.</summary>
    public void Reset(Screen screen)
    {
        foreach (var old in _stack.AsEnumerable().Reverse()) old.OnClosed();
        _stack.Clear();
        _stack.Add(screen);
        Changed();
    }

    /// <summary>Troca o ecrã de cima, por exemplo o episódio seguinte no lugar do atual.</summary>
    public void Replace(Screen screen)
    {
        if (_stack.Count > 0)
        {
            var old = _stack[^1];
            _stack.RemoveAt(_stack.Count - 1);
            old.OnClosed();
        }
        _stack.Add(screen);
        Changed();
    }

    public bool Pop()
    {
        if (_stack.Count <= 1) return false;
        var old = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);
        old.OnClosed();
        Changed();
        return true;
    }

    /// <summary>Volta até ao primeiro ecrã do tipo pedido.</summary>
    public void PopTo<T>() where T : Screen
    {
        while (_stack.Count > 1 && _stack[^1] is not T) Pop();
    }

    private void Changed()
    {
        Raise(nameof(Current));
        Raise(nameof(CanGoBack));
        // A vista primeiro: o player precisa da janela do vídeo já no sítio quando começa a tocar.
        CurrentChanged?.Invoke();
        Current?.OnShown();
    }
}
