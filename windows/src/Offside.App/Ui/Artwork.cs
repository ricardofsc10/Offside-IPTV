using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Offside.App.Ui;

/// <summary>
/// Imagens de capas e logótipos: descarregadas uma vez para o disco, descodificadas já no tamanho
/// em que aparecem (uma capa de 2000 px ocupava 16 MB em memória) e guardadas numa cache pequena.
/// Uso: <c>ui:Artwork.Url="{Binding PosterUrl}"</c> numa Image, com <c>ui:Artwork.DecodeWidth</c>.
/// </summary>
public static class Artwork
{
    public static readonly DependencyProperty UrlProperty = DependencyProperty.RegisterAttached(
        "Url", typeof(string), typeof(Artwork), new PropertyMetadata(null, OnUrlChanged));

    public static readonly DependencyProperty DecodeWidthProperty = DependencyProperty.RegisterAttached(
        "DecodeWidth", typeof(int), typeof(Artwork), new PropertyMetadata(240));

    public static string? GetUrl(DependencyObject o) => (string?)o.GetValue(UrlProperty);
    public static void SetUrl(DependencyObject o, string? value) => o.SetValue(UrlProperty, value);
    public static int GetDecodeWidth(DependencyObject o) => (int)o.GetValue(DecodeWidthProperty);
    public static void SetDecodeWidth(DependencyObject o, int value) => o.SetValue(DecodeWidthProperty, value);

    private const int MemoryItems = 400;
    private const long DiskLimitBytes = 400L * 1024 * 1024;
    private static readonly SemaphoreSlim Downloads = new(6);
    private static readonly LinkedList<string> Order = new();
    private static readonly Dictionary<string, (ImageSource Image, LinkedListNode<string> Node)> Memory = new();
    private static readonly Dictionary<string, Task<byte[]?>> Pending = new();
    private static HttpClient? _http;
    private static string? _dir;

    public static void Initialize(HttpClient http, string cacheDir)
    {
        _http = http;
        _dir = cacheDir;
        Directory.CreateDirectory(cacheDir);
        // Limpa por trás, sem atrasar o arranque.
        _ = Task.Run(() => TrimDisk(cacheDir));
    }

    private static async void OnUrlChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not Image image) return;
        var url = e.NewValue as string;
        image.Source = null;
        if (string.IsNullOrWhiteSpace(url) || _http == null) return;
        var width = GetDecodeWidth(image);
        var key = $"{width}:{url}";
        if (Memory.TryGetValue(key, out var cached))
        {
            Touch(key, cached.Node);
            image.Source = cached.Image;
            return;
        }
        var bytes = await Fetch(url);
        // A linha da lista pode já mostrar outro título.
        if (bytes == null || GetUrl(image) != url) return;
        var source = await Task.Run(() => Decode(bytes, width));
        if (source == null || GetUrl(image) != url) return;
        Remember(key, source);
        image.Source = source;
    }

    private static Task<byte[]?> Fetch(string url)
    {
        lock (Pending)
        {
            if (Pending.TryGetValue(url, out var running)) return running;
            var task = Load(url);
            Pending[url] = task;
            _ = task.ContinueWith(_ => { lock (Pending) Pending.Remove(url); }, TaskScheduler.Default);
            return task;
        }
    }

    private static async Task<byte[]?> Load(string url)
    {
        var file = Path.Combine(_dir!, Hash(url));
        try
        {
            if (File.Exists(file))
            {
                File.SetLastAccessTimeUtc(file, DateTime.UtcNow);
                return await File.ReadAllBytesAsync(file);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Lê da rede.
        }
        await Downloads.WaitAsync();
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var bytes = await _http!.GetByteArrayAsync(url, cancel.Token);
            if (bytes.Length == 0 || bytes.Length > 8 * 1024 * 1024) return null;
            try
            {
                await File.WriteAllBytesAsync(file, bytes);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Sem cache em disco, a imagem aparece na mesma.
            }
            return bytes;
        }
        // Os logótipos vêm do fornecedor e às vezes não são http (data:, ftp:, caminhos locais): o HttpClient
        // lança NotSupportedException ou ArgumentException. Uma exceção que escape fecha a app.
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidOperationException
                                      or UriFormatException or NotSupportedException or ArgumentException
                                      or IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            Downloads.Release();
        }
    }

    private static ImageSource? Decode(byte[] bytes, int width)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.DecodePixelWidth = width;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static void Remember(string key, ImageSource image)
    {
        if (Memory.ContainsKey(key)) return;
        var node = Order.AddFirst(key);
        Memory[key] = (image, node);
        while (Memory.Count > MemoryItems && Order.Last != null)
        {
            Memory.Remove(Order.Last.Value);
            Order.RemoveLast();
        }
    }

    private static void Touch(string key, LinkedListNode<string> node)
    {
        Order.Remove(node);
        Order.AddFirst(node);
    }

    private static string Hash(string url) =>
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(url))).ToLowerInvariant();

    private static void TrimDisk(string dir)
    {
        try
        {
            var files = new DirectoryInfo(dir).GetFiles().OrderByDescending(f => f.LastAccessTimeUtc).ToList();
            long total = 0;
            foreach (var file in files)
            {
                total += file.Length;
                if (total > DiskLimitBytes) file.Delete();
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
