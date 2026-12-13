using System.Globalization;
using System.Windows.Input;
using Offside.App.Player;
using Offside.Core.Text;

namespace Offside.App.Screens.Live;

/// <summary>
/// O que os dois players partilham no teclado e no rato: o volume (roda, + e −, M), o ecrã
/// inteiro (F) e saber se uma tecla está a repetir por estar premida.
/// </summary>
public sealed class PlayerInput(AppModel app)
{
    private const int VolumeStep = 5;
    private const int WheelNotch = 120;
    private const long SaveDelayMs = 1_000;

    private readonly HashSet<Key> _down = [];
    private readonly Later _save = new();
    private Key _lastKey = Key.None;
    private int _repeats;
    private int _wheel;
    private int? _pendingVolume;

    private int Volume => _pendingVolume ?? app.Settings.Volume;

    /// <summary>
    /// As teclas que já estão em baixo quando o player abre, como o Enter que o abriu na lista.
    /// A repetição delas não pode abrir o painel nem pausar.
    /// </summary>
    public void SeedHeldKeys()
    {
        // Uma tecla largada antes de a vista começar a ouvir as teclas largadas não fica presa.
        _down.RemoveWhere(key => !Keyboard.IsKeyDown(key));
        foreach (var key in new[] { Key.Enter, Key.Space })
        {
            if (Keyboard.IsKeyDown(key)) _down.Add(key);
        }
    }

    /// <summary>
    /// Devolve 0 no primeiro toque e a contagem de repetições enquanto a tecla está premida, como
    /// o repeatCount do Android. A janela sobreposta reenvia as teclas sem o IsRepeat, por isso a
    /// repetição sabe-se também pela tecla ainda não ter sido largada.
    /// </summary>
    public int KeyDown(Key key, bool isRepeat)
    {
        var repeat = !_down.Add(key) || isRepeat;
        if (repeat && key == _lastKey) return ++_repeats;
        _lastKey = key;
        _repeats = repeat ? 1 : 0;
        return _repeats;
    }

    public void KeyUp(Key key)
    {
        _down.Remove(key);
        if (key == _lastKey) _repeats = 0;
    }

    /// <summary>A janela perdeu o foco: as teclas largadas lá fora não chegam aqui.</summary>
    public void ReleaseAll()
    {
        _down.Clear();
        _repeats = 0;
        _lastKey = Key.None;
    }

    /// <summary>As teclas que valem em qualquer estado do player. Devolve verdadeiro se tratou.</summary>
    public bool Shortcut(Key key, bool repeat)
    {
        var plain = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0;
        switch (key)
        {
            case Key.F when plain:
                if (!repeat) app.ToggleFullScreen();
                return true;
            case Key.M when plain:
                if (!repeat) ToggleMute();
                return true;
            case Key.OemPlus or Key.Add:
                ChangeVolume(VolumeStep);
                return true;
            case Key.OemMinus or Key.Subtract:
                ChangeVolume(-VolumeStep);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Cada passo da roda muda o volume 5 pontos. Os touchpads mandam passos mais pequenos, que se somam.</summary>
    public void Wheel(int delta)
    {
        _wheel += delta;
        var notches = _wheel / WheelNotch;
        if (notches == 0) return;
        _wheel -= notches * WheelNotch;
        ChangeVolume(notches * VolumeStep);
    }

    public void ChangeVolume(int delta)
    {
        var volume = Math.Clamp(Volume + delta, 0, 100);
        _pendingVolume = volume;
        if (app.Services.Mpv?.Player is { } player)
        {
            player.Set("volume", (double)volume);
            // Mudar o volume tira o som do silêncio, como nos outros players.
            player.Set("mute", false);
        }
        app.ShowToast(Strings.Get("volume_level", volume));
        // A roda dá muitos passos seguidos: o ficheiro das definições só se grava quando para.
        _save.Run(SaveDelayMs, Flush);
    }

    public void ToggleMute()
    {
        if (app.Services.Mpv?.Player is not { } player) return;
        var muted = !(player.GetFlag("mute") ?? false);
        player.Set("mute", muted);
        app.ShowToast(muted ? Strings.Get("muted") : Strings.Get("volume_level", Volume));
    }

    /// <summary>Grava já o volume que estiver por gravar, por exemplo ao sair do player.</summary>
    public void Flush()
    {
        _save.Cancel();
        if (_pendingVolume is not { } volume) return;
        _pendingVolume = null;
        if (volume != app.Settings.Volume) app.UpdateSettings(app.Settings with { Volume = volume });
    }

    /// <summary>A hora como no Android, "HH:mm", na hora local.</summary>
    public static string Time(long epochMs) =>
        DateTimeOffset.FromUnixTimeMilliseconds(epochMs).ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);

    public static long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}
