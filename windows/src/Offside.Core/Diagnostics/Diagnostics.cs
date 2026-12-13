using System.Collections.Concurrent;
using Offside.Core.Player;

namespace Offside.Core.Diagnostics;

/// <summary>
/// O diagnóstico que o utilizador escolhe ligar. Desligado, nada fica guardado e <see cref="Note"/>
/// só escreve no Trace. Ligado, guarda neste computador as sessões dos canais, os acontecimentos e
/// os erros que fecharam a app. Nada sai daqui sem o utilizador enviar o relatório.
/// </summary>
/// <remarks>
/// Dentro de <c>Offside.Core.*</c>, o nome <c>Diagnostics</c> é o do namespace: usar
/// <c>Offside.Core.Diagnostics.Diagnostics</c> ou um alias.
/// </remarks>
public static class Diagnostics
{
    private static volatile bool enabled;
    private static volatile IReadOnlyList<string> secrets = [];
    private static int hooked;

    // Uma só thread escreve nos ficheiros, pela ordem em que as linhas chegam.
    private static readonly BlockingCollection<Action> Io = StartWorker();

    public static bool Enabled => enabled;

    /// <summary>Servidores, utilizadores e passwords das contas, para nunca entrarem no que fica guardado.</summary>
    public static IReadOnlyList<string> Secrets
    {
        get => secrets;
        set => secrets = value;
    }

    public static DiagnosticLog Log { get; private set; } = null!;

    public static CrashStore Crashes { get; private set; } = null!;

    public static SessionStore Sessions { get; private set; } = null!;

    public static void Init(string dir)
    {
        Log = new DiagnosticLog(Path.Combine(dir, "diagnostics", "log.txt"));
        Crashes = new CrashStore(Path.Combine(dir, "diagnostics"));
        // A pasta das sessões é a mesma da app Android, para as ferramentas lerem igual.
        Sessions = new SessionStore(Path.Combine(dir, "sessions"));
        if (Interlocked.Exchange(ref hooked, 1) == 1) return;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception error)
            {
                SaveCrash(error, Thread.CurrentThread.Name ?? $"#{Environment.CurrentManagedThreadId}");
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) => SaveCrash(e.Exception, "task");
    }

    /// <summary>Ao desligar, apaga tudo o que estava guardado.</summary>
    public static void SetEnabled(bool value)
    {
        if (enabled == value) return;
        enabled = value;
        if (!value) Run(Clear);
    }

    /// <summary>Uma linha para o Trace e, com o diagnóstico ligado, para o registo. Sem URLs nem credenciais.</summary>
    public static void Note(string tag, string line)
    {
        System.Diagnostics.Trace.WriteLine($"{tag}: {line}");
        if (!enabled) return;
        var clean = Redact.Text(line, secrets);
        Run(() => Log?.Append(clean));
    }

    private static void SaveCrash(Exception error, string thread)
    {
        if (!enabled) return;
        // Sem passar pela thread do registo: a app fecha logo a seguir.
        try
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Crashes?.Save(CrashFormat.Format(error, now, thread, secrets), now);
        }
        catch
        {
            // Nada a fazer: guardar o erro não pode causar outro.
        }
    }

    private static void Clear()
    {
        Log?.Clear();
        Crashes?.Clear();
        Sessions?.Clear();
    }

    private static void Run(Action action)
    {
        try
        {
            Io.Add(action);
        }
        catch (InvalidOperationException)
        {
            // A fila já fechou.
        }
    }

    private static BlockingCollection<Action> StartWorker()
    {
        var queue = new BlockingCollection<Action>();
        var worker = new Thread(() =>
        {
            foreach (var action in queue.GetConsumingEnumerable())
            {
                try
                {
                    action();
                }
                catch
                {
                    // Um disco cheio ou um ficheiro bloqueado não pode fechar a app.
                }
            }
        })
        {
            IsBackground = true,
            Name = "diagnostics",
        };
        worker.Start();
        return queue;
    }
}
