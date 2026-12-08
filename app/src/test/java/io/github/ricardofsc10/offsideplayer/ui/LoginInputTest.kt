package io.github.ricardofsc10.offsideplayer.ui

import io.github.ricardofsc10.offsideplayer.data.xtream.XtreamCredentials
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class LoginInputTest {
    private fun input(mode: LoginMode, server: String, username: String = "", password: String = "") =
        LoginInput(mode, name = "", server = server, username = username, password = password, hideNewCategories = false)

    @Test
    fun `o link M3U chega sozinho`() {
        val link = "http://tv.example:8080/get.php?username=test&password=example&type=m3u_plus&output=ts"
        assertEquals(XtreamCredentials("http://tv.example:8080", "test", "example"), credentialsFrom(input(LoginMode.M3U, link)))
    }

    @Test
    fun `no modo M3U um link sem credenciais não serve, mesmo com campos escondidos preenchidos`() {
        assertNull(credentialsFrom(input(LoginMode.M3U, "http://tv.example:8080", "test", "example")))
    }

    @Test
    fun `no modo de servidor os campos contam`() {
        assertEquals(
            XtreamCredentials("http://tv.example:8080", "test", "example"),
            credentialsFrom(input(LoginMode.XTREAM, "tv.example:8080/", " test ", "example")),
        )
        assertNull(credentialsFrom(input(LoginMode.XTREAM, "tv.example:8080", "test", "")))
    }
}
