using System.Globalization;
using System.Text;

namespace Offside.Core.Diagnostics;

/// <summary>
/// Registo curto de acontecimentos, uma linha por acontecimento, num ficheiro que só guarda as
/// últimas <c>maxLines</c>. As linhas já chegam sem endereços nem credenciais.
/// </summary>
public sealed class DiagnosticLog
{
    private readonly string file;
    private readonly int maxLines;
    private readonly Func<long> clock;
    private readonly object gate = new();
    private int writes;

    public DiagnosticLog(string file, int maxLines = 400, Func<long>? clock = null)
    {
        this.file = file;
        this.maxLines = maxLines;
        this.clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    public void Append(string line)
    {
        lock (gate)
        {
            var parent = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            File.AppendAllText(file, $"{TimeText.Stamp(clock())} {line.Replace('\n', ' ')}\n");
            // Cortar a cada linha obrigava a reescrever o ficheiro sempre. Assim cresce no máximo 25%.
            if (++writes % Math.Max(maxLines / 4, 1) == 0) Trim();
        }
    }

    public IReadOnlyList<string> Lines()
    {
        lock (gate)
        {
            if (!File.Exists(file)) return [];
            return File.ReadAllLines(file).Where(l => !string.IsNullOrWhiteSpace(l)).TakeLast(maxLines).ToList();
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            if (File.Exists(file)) File.Delete(file);
        }
    }

    private void Trim()
    {
        var lines = File.ReadAllLines(file);
        if (lines.Length > maxLines)
        {
            File.WriteAllText(file, string.Join("\n", lines.TakeLast(maxLines)) + "\n");
        }
    }
}

/// <summary>Os erros que fecharam a app, um ficheiro por erro, só os <c>keep</c> mais recentes.</summary>
public sealed class CrashStore(string dir, int keep = 3)
{
    public void Save(string text, long atMs)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, $"crash-{atMs}.txt"), text);
        foreach (var old in Files().SkipLast(keep)) File.Delete(old);
    }

    /// <summary>Do mais recente para o mais antigo.</summary>
    public IReadOnlyList<string> All() => Files().AsEnumerable().Reverse().Select(File.ReadAllText).ToList();

    public void Clear()
    {
        foreach (var f in Files()) File.Delete(f);
    }

    private List<string> Files()
    {
        if (!Directory.Exists(dir)) return [];
        return Directory.GetFiles(dir)
            .Where(f => Path.GetFileName(f).StartsWith("crash-", StringComparison.Ordinal))
            .OrderBy(f => Order(Path.GetFileName(f)))
            .ToList();
    }

    private static long Order(string name)
    {
        var middle = name["crash-".Length..];
        if (middle.EndsWith(".txt", StringComparison.Ordinal)) middle = middle[..^".txt".Length];
        return long.TryParse(middle, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }
}

public static class CrashFormat
{
    private const string AppNamespace = "Offside";
    private const int TopFrames = 6;
    private const int AppFrames = 10;
    private const int MaxCauses = 4;
    private const int MaxMessage = 200;

    /// <summary>
    /// A pilha do erro em poucas linhas: as primeiras chamadas e as da app, em cada causa. As
    /// mensagens passam por <see cref="Redact"/>, porque às vezes citam o servidor.
    /// </summary>
    public static string Format(Exception error, long atMs, string thread, IEnumerable<string> secrets)
    {
        var secretList = secrets as IReadOnlyCollection<string> ?? secrets.ToList();
        var sb = new StringBuilder();
        sb.Append("crash ").Append(TimeText.Stamp(atMs)).Append(" thread=").Append(thread).Append('\n');
        Exception? current = error;
        var depth = 0;
        while (current != null && depth < MaxCauses)
        {
            if (depth > 0) sb.Append("caused by ");
            sb.Append(current.GetType().FullName ?? current.GetType().Name);
            var message = Redact.Text(current.Message, secretList);
            sb.Append(": ").Append(message.Length > MaxMessage ? message[..MaxMessage] : message);
            sb.Append('\n');
            var frames = Frames(current.StackTrace);
            var shown = frames.Take(TopFrames)
                .Concat(frames.Skip(TopFrames).Where(f => f.Contains(AppNamespace + ".", StringComparison.Ordinal)).Take(AppFrames))
                .ToList();
            foreach (var frame in shown) sb.Append(' ').Append(frame).Append('\n');
            if (frames.Count > shown.Count) sb.Append(" … ").Append(frames.Count - shown.Count).Append(" more\n");
            var next = current.InnerException;
            current = ReferenceEquals(next, current) ? null : next;
            depth++;
        }
        return sb.ToString();
    }

    /// <summary>Uma linha por chamada, sem as linhas que só separam partes assíncronas.</summary>
    private static List<string> Frames(string? stackTrace)
    {
        if (string.IsNullOrEmpty(stackTrace)) return [];
        return stackTrace.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith("---", StringComparison.Ordinal))
            .ToList();
    }
}

internal static class TimeText
{
    /// <summary>Mês, dia e hora locais, como no registo da app Android.</summary>
    internal static string Stamp(long ms) =>
        DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
}
