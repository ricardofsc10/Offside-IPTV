using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Offside.App.Ui;
using Offside.Core.Diagnostics;
using Offside.Core.Text;
using QRCoder;

namespace Offside.App.Screens.Settings;

/// <summary>
/// O relatório de diagnóstico. No PC abre-se no email ou no GitHub; o QR fica para quem o quiser
/// enviar do telemóvel. O texto é exatamente o que vai no relatório, para o utilizador ver o que envia.
/// </summary>
public sealed class DiagnosticScreen : Screen
{
    // Um módulo do QR por cima do branco, como na TV.
    private const int QrMargin = 1;

    private readonly AppModel _app;
    private DiagnosticExport? _export;
    // Email por defeito: a maioria das pessoas não tem conta GitHub.
    private bool _byEmail = true;
    private ImageSource? _qr;
    private int _qrVersion;

    public DiagnosticScreen(AppModel app)
    {
        _app = app;
        Load();
    }

    public DiagnosticExport? Export
    {
        get => _export;
        private set
        {
            if (!Set(ref _export, value)) return;
            Raise(nameof(Text));
            Raise(nameof(IsReady));
            Raise(nameof(QrMessage));
        }
    }

    public bool IsReady => Export != null;
    public string Text => Export?.Text ?? "";

    public bool ByEmail
    {
        get => _byEmail;
        set
        {
            if (!Set(ref _byEmail, value)) return;
            Raise(nameof(ByGithub));
            Raise(nameof(Instructions));
            BuildQr();
        }
    }

    public bool ByGithub
    {
        get => !_byEmail;
        set => ByEmail = !value;
    }

    public string Instructions => ByEmail
        ? Strings.Get("diagnostics_instructions_email", DiagnosticReport.Email)
        : Strings.Get("diagnostics_instructions");

    /// <summary>O QR, ou nulo enquanto prepara ou se o relatório não couber.</summary>
    public ImageSource? Qr
    {
        get => _qr;
        private set
        {
            if (Set(ref _qr, value)) Raise(nameof(QrMessage));
        }
    }

    public string? QrMessage => Qr != null ? null : Strings.Get(Export == null ? "preparing" : "report_too_big");

    public Command Back => new(() => _app.Back());

    public Command OpenEmail => new(() =>
    {
        if (Export is { } export) Open(export.MailUrl);
    });

    public Command OpenGithub => new(() =>
    {
        if (Export is { } export) Open(export.IssueUrl);
    });

    public Command Copy => new(() =>
    {
        if (Export is not { } export) return;
        try
        {
            Clipboard.SetText(export.Text);
            _app.ShowToast(Strings.Get("copied"));
        }
        catch (ExternalException)
        {
            // A área de transferência está ocupada por outra app. Volta-se a tentar com outro clique.
        }
    });

    private async void Load()
    {
        Export = await _app.DiagnosticExportAsync();
        BuildQr();
    }

    /// <summary>O link no programa de email ou no browser do Windows.</summary>
    private static void Open(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            // Sem programa de email associado. O QR e "Copiar texto" continuam a servir.
        }
    }

    private async void BuildQr()
    {
        if (Export is not { } export) return;
        var version = ++_qrVersion;
        var url = ByEmail ? export.MailUrl : export.IssueUrl;
        var image = await Task.Run(() => QrImage(url));
        if (version == _qrVersion) Qr = image;
    }

    /// <summary>Pixel a pixel, com uma margem de um módulo. Nulo se o texto não couber num QR.</summary>
    private static ImageSource? QrImage(string text)
    {
        try
        {
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.L);
            var matrix = data.ModuleMatrix;
            var full = matrix.Count;
            // A matriz do QRCoder já traz a zona branca à volta. Fica só um módulo dela.
            var modules = 21 + 4 * (data.Version - 1);
            var quiet = Math.Max(0, (full - modules) / 2);
            var skip = Math.Max(0, quiet - QrMargin);
            var size = full - 2 * skip;
            var pixels = new byte[size * size];
            for (var y = 0; y < size; y++)
            {
                var row = matrix[y + skip];
                for (var x = 0; x < size; x++) pixels[y * size + x] = row[x + skip] ? (byte)0 : (byte)255;
            }
            var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Gray8, null, pixels, size);
            bitmap.Freeze();
            return bitmap;
        }
        catch (QRCoder.Exceptions.DataTooLongException)
        {
            return null;
        }
    }
}
