package io.github.ricardofsc10.offsideplayer.data.library

import org.junit.Assert.assertEquals
import org.junit.Test

class CategoryOrderTest {
    @Test
    fun ordemCompletaSubstituiTudo() {
        assertEquals(listOf("c", "a", "b"), CategoryOrder.merge(listOf("a", "b", "c"), listOf("c", "a", "b")))
    }

    @Test
    fun escondidasFicamNoSeuLugar() {
        // "h" está escondida, por isso o ecrã principal só mostra a, b e c.
        assertEquals(
            listOf("c", "h", "a", "b"),
            CategoryOrder.merge(listOf("a", "h", "b", "c"), listOf("c", "a", "b")),
        )
    }

    @Test
    fun idsQueJaNaoExistemSaoIgnorados() {
        assertEquals(listOf("b", "a"), CategoryOrder.merge(listOf("a", "b"), listOf("x", "b", "a")))
    }
}
