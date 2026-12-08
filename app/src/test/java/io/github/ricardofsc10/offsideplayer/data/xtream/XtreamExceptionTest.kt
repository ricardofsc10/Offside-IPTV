package io.github.ricardofsc10.offsideplayer.data.xtream

import io.github.ricardofsc10.offsideplayer.data.epg.networkReason
import java.io.IOException
import java.net.SocketTimeoutException
import java.net.UnknownHostException
import org.junit.Assert.assertEquals
import org.junit.Test

class XtreamExceptionTest {
    @Test
    fun `reasons are fixed codes that survive R8`() {
        assertEquals("network", XtreamException.Network().reason)
        assertEquals("timeout", XtreamException.Timeout().reason)
        assertEquals("invalid_credentials", XtreamException.InvalidCredentials().reason)
        assertEquals("account_inactive", XtreamException.AccountInactive("Expired").reason)
        assertEquals("server_error_503", XtreamException.ServerError(503).reason)
        assertEquals("malformed_response", XtreamException.MalformedResponse().reason)
        assertEquals("empty_library", XtreamException.EmptyLibrary().reason)
    }

    @Test
    fun `network reasons for the guide download`() {
        assertEquals("timeout", networkReason(SocketTimeoutException()))
        assertEquals("dns", networkReason(UnknownHostException()))
        assertEquals("io", networkReason(IOException()))
    }
}
