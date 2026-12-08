package io.github.ricardofsc10.offsideplayer.data.xtream

import java.util.concurrent.TimeUnit
import kotlinx.coroutines.runBlocking
import mockwebserver3.MockResponse
import mockwebserver3.MockWebServer
import okhttp3.OkHttpClient
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

class ConnectionTestTest {
    private val server = MockWebServer()
    private val client = XtreamClient(OkHttpClient.Builder().readTimeout(300, TimeUnit.MILLISECONDS).build())
    private lateinit var credentials: XtreamCredentials

    @Before
    fun setUp() {
        server.start()
        credentials = XtreamCredentials(server.url("/").toString().trimEnd('/'), "user", "pass")
    }

    @After
    fun tearDown() {
        server.close()
    }

    @Test
    fun `entra, conta os canais e abre o primeiro no formato escolhido`() = runBlocking {
        respond(200, """{"user_info":{"auth":1,"status":"Active","max_connections":"2","active_cons":"1","allowed_output_formats":["m3u8"]}}""")
        respond(200, """[{"name":"Um","stream_id":101},{"name":"Dois","stream_id":102}]""")
        respond(200, "#EXTM3U")

        val report = ConnectionTest.run(client, credentials, chooseFormat = { StreamFormat.HLS })

        assertEquals(2, report.channels)
        assertEquals(2, report.account.maxConnections)
        assertNull(report.streamError)
        server.takeRequest()
        server.takeRequest()
        assertEquals("/live/user/pass/101.m3u8", server.takeRequest().url.encodedPath)
    }

    @Test
    fun `um canal que não abre não esconde que a conta funciona`() = runBlocking {
        respond(200, """{"user_info":{"auth":1,"status":"Active"}}""")
        respond(200, """[{"name":"Um","stream_id":101}]""")
        respond(503, "")

        val report = ConnectionTest.run(client, credentials, chooseFormat = { StreamFormat.MPEG_TS })

        assertEquals(1, report.channels)
        assertNull(report.streamMs)
        assertTrue(report.streamError is XtreamException.ServerError)
    }

    @Test(expected = XtreamException.EmptyLibrary::class)
    fun `sem canais é erro`(): Unit = runBlocking {
        respond(200, """{"user_info":{"auth":1,"status":"Active"}}""")
        respond(200, "[]")
        ConnectionTest.run(client, credentials, chooseFormat = { StreamFormat.MPEG_TS })
    }

    private fun respond(code: Int, body: String) {
        server.enqueue(MockResponse.Builder().code(code).body(body).build())
    }
}
