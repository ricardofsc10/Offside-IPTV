namespace Offside.Core.Xtream;

/// <summary>
/// O resultado de testar uma conta antes de a guardar. <see cref="StreamMs"/> é o tempo até chegarem os
/// primeiros dados de um canal; quando o canal falha, vem <see cref="StreamError"/> em vez dele.
/// </summary>
public sealed record ConnectionReport(
    AccountInfo Account,
    int Channels,
    long? StreamMs,
    XtreamException? StreamError);

/// <summary>Testa a conta como a app a vai usar: entra, lê a lista de canais e abre o primeiro canal.</summary>
public static class ConnectionTest
{
    /// <param name="chooseFormat">O formato que o leitor escolheria, a partir dos formatos que o servidor permite.</param>
    /// <param name="onProgress">Quantos canais já foram lidos.</param>
    public static async Task<ConnectionReport> RunAsync(
        XtreamClient client,
        XtreamCredentials credentials,
        Func<IReadOnlyList<string>, StreamFormat> chooseFormat,
        Action<int>? onProgress = null,
        CancellationToken ct = default)
    {
        var account = await client.LoginAsync(credentials, ct).ConfigureAwait(false);
        long? firstStream = null;
        var read = 0;
        var total = await client.ForEachChannelBatchAsync(
            credentials,
            XtreamClient.DefaultBatchSize,
            batch =>
            {
                if (firstStream is null && batch.Count > 0) firstStream = batch[0].StreamId;
                read += batch.Count;
                onProgress?.Invoke(read);
                return Task.CompletedTask;
            },
            ct).ConfigureAwait(false);

        if (total == 0 || firstStream is not { } streamId) throw new XtreamException.EmptyLibrary();
        var format = chooseFormat(account.AllowedFormats);
        try
        {
            var ms = await client.ProbeStreamAsync(credentials, streamId, format, ct).ConfigureAwait(false);
            return new ConnectionReport(account, total, ms, null);
        }
        catch (XtreamException e)
        {
            return new ConnectionReport(account, total, null, e);
        }
    }
}
