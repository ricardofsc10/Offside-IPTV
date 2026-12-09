package io.github.ricardofsc10.offsideplayer.data.library

/** Regras da ordem das categorias escolhida pelo utilizador. */
object CategoryOrder {
    /**
     * A ordem completa depois de o utilizador reordenar só algumas categorias, por exemplo as
     * visíveis no ecrã principal. Essas ocupam os lugares que já tinham entre si, pela ordem nova,
     * e as outras, como as escondidas, ficam onde estavam.
     */
    fun merge(current: List<String>, reordered: List<String>): List<String> {
        val moved = reordered.filter { it in current.toSet() }.distinct()
        val movedSet = moved.toSet()
        val next = moved.iterator()
        return current.map { if (it in movedSet) next.next() else it }
    }
}
