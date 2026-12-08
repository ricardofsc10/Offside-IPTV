package io.github.ricardofsc10.offsideplayer.data.xtream

/**
 * O resultado de testar uma conta antes de a guardar. [streamMs] é o tempo até chegarem os
 * primeiros dados de um canal; quando o canal falha, vem [streamError] em vez dele.
 */
data class ConnectionReport(
    val account: AccountInfo,
    val channels: Int,
    val streamMs: Long?,
    val streamError: XtreamException?,
)

/** Testa a conta como a app a vai usar: entra, lê a lista de canais e abre o primeiro canal. */
object ConnectionTest {
    suspend fun run(
        client: XtreamClient,
        credentials: XtreamCredentials,
        /** O formato que o player escolheria, a partir dos formatos que o servidor permite. */
        chooseFormat: (allowed: List<String>) -> StreamFormat,
        onProgress: (channels: Int) -> Unit = {},
    ): ConnectionReport {
        val account = client.login(credentials)
        var firstStream: Long? = null
        var read = 0
        val total = client.forEachChannelBatch(credentials) { batch ->
            if (firstStream == null) firstStream = batch.firstOrNull()?.streamId
            read += batch.size
            onProgress(read)
        }
        val streamId = firstStream
        if (total == 0 || streamId == null) throw XtreamException.EmptyLibrary()
        val format = chooseFormat(account.allowedFormats)
        return try {
            ConnectionReport(account, total, client.probeStream(credentials, streamId, format), null)
        } catch (e: XtreamException) {
            ConnectionReport(account, total, null, e)
        }
    }
}
